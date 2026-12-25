using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace SixSeven.Core;

/// <summary>A project cannot be opened without its password.</summary>
/// <param name="isWrong">A password was given, and it is another one.</param>
public sealed class PasswordException(bool isWrong) : IOException(isWrong ? "This is not the password of the project." : "The project is protected by a password.")
{
    public bool IsWrong { get; } = isWrong;
}

/// <summary>
/// An archive whose files are encrypted, as ETS puts the data of a protected project into one: with AES since ETS 6, and with the old cipher
/// of ZIP before. .NET knows neither of them. The formats are those of the notes of PKWARE and WinZip.
/// </summary>
internal static class ProtectedZip
{
    private const ushort Deflated = 8, Aes = 99;
    private const int Salt = 16, Key = 32, Check = 2, Mark = 10;

    /// <summary>ETS 6 does not take the password as it is.</summary>
    internal static string Derive(string password) =>
        Convert.ToBase64String(Rfc2898DeriveBytes.Pbkdf2(Encoding.Unicode.GetBytes(password), "21.project.ets.knx.org"u8, 65536, HashAlgorithmName.SHA256, 32));

    // ------------------------------------------------------------ reading

    /// <param name="password">Null when none is known: that is enough if nothing is encrypted.</param>
    public static Dictionary<string, byte[]> Read(byte[] zip, string? password)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        byte[]? secret = null;
        foreach (var e in Entries(zip))
        {
            var data = zip.AsSpan(e.At, e.Packed);
            if (e.IsEncrypted)
            {
                if (password == null) throw new PasswordException(false);
                // The first file tells in which of the two ways the password is meant.
                secret ??= new[] { Derive(password), password }.Select(Encoding.UTF8.GetBytes).FirstOrDefault(s => Fits(e, zip.AsSpan(e.At, e.Packed), s)) ?? throw new PasswordException(true);
                data = Decrypt(e, data, secret);
            }
            files[e.Name] = Unpack(e, data);
        }
        return files;
    }

    private sealed record Entry(string Name, ushort Method, bool IsEncrypted, int Strength, byte Proof, uint Sum, int At, int Packed, int Size);

    private static IEnumerable<Entry> Entries(byte[] zip)
    {
        ushort Short(int at) => BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(at));
        uint Long(int at) => BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(at));
        InvalidDataException Broken() => new("The data of the project are no archive.");
        var end = zip.AsSpan().LastIndexOf("PK\u0005\u0006"u8);
        if (end < 0 || end + 22 > zip.Length) throw Broken();
        var at = (long)Long(end + 16);
        for (int i = 0, count = Short(end + 10); i < count; i++)
        {
            if (at + 46 > zip.Length || Long((int)at) != 0x02014B50) throw Broken();
            var here = (int)at;
            ushort flags = Short(here + 8), method = Short(here + 10), time = Short(here + 12);
            uint sum = Long(here + 16), packed = Long(here + 20), size = Long(here + 24), local = Long(here + 42);
            int name = Short(here + 28), extra = Short(here + 30), strength = 0;
            at += 46 + name + extra + Short(here + 32);
            if (at > zip.Length || (long)local + 30 > zip.Length) throw Broken();
            for (var x = here + 46 + name; x + 4 <= here + 46 + name + extra; x += 4 + Short(x + 2))
                if (Short(x) == 0x9901 && Short(x + 2) >= 7) (strength, method) = (zip[x + 8], method == Aes ? Short(x + 9) : method);
            var start = local + 30L + Short((int)local + 26) + Short((int)local + 28);
            if (start + packed > zip.Length || size > int.MaxValue) throw Broken();
            var path = Encoding.UTF8.GetString(zip, here + 46, name).Replace('\\', '/').TrimStart('/');
            if (!path.EndsWith('/')) yield return new(path, method, (flags & 1) != 0, strength, (flags & 8) != 0 ? (byte)(time >> 8) : (byte)(sum >> 24), sum, (int)start, (int)packed, (int)size);
        }
    }

    /// <summary>The salt, the proof that the password is right, the data and their signature stand one after the other.</summary>
    private static (int Salt, int Key) Lengths(int strength) => strength switch { 1 => (8, 16), 2 => (12, 24), _ => (16, 32) };

    private static bool Fits(Entry e, ReadOnlySpan<byte> data, byte[] secret)
    {
        if (e.Strength == 0) return data.Length >= 12 && new OldCipher(secret).Decrypt(data[..12])[11] == e.Proof && (data.Length == 12 || IsWhole(e, data, secret));
        var (salt, key) = Lengths(e.Strength);
        return data.Length >= salt + Check + Mark && CryptographicOperations.FixedTimeEquals(Keys(secret, data[..salt], key).AsSpan(2 * key), data.Slice(salt, Check));
    }

    /// <summary>The old cipher has only one byte to tell whether the password is right, and one in 256 others would do as well.</summary>
    private static bool IsWhole(Entry e, ReadOnlySpan<byte> data, byte[] secret)
    {
        try { return Sum(Unpack(e, new OldCipher(secret).Decrypt(data).AsSpan(12))) == e.Sum; }
        catch (InvalidDataException) { return false; }
    }

    private static byte[] Keys(byte[] secret, ReadOnlySpan<byte> salt, int key) => Rfc2898DeriveBytes.Pbkdf2(secret, salt, 1000, HashAlgorithmName.SHA1, 2 * key + Check);

    private static Span<byte> Decrypt(Entry e, ReadOnlySpan<byte> data, byte[] secret)
    {
        if (e.Strength == 0) return new OldCipher(secret).Decrypt(data).AsSpan(12);
        var (salt, key) = Lengths(e.Strength);
        var keys = Keys(secret, data[..salt], key);
        var body = data[(salt + Check)..^Mark].ToArray();
        if (!CryptographicOperations.FixedTimeEquals(HMACSHA1.HashData(keys.AsSpan(key, key), body).AsSpan(0, Mark), data[^Mark..])) throw new InvalidDataException($"{e.Name} is damaged, or somebody has changed it.");
        Mix(keys[..key], body);
        return body;
    }

    private static byte[] Unpack(Entry e, ReadOnlySpan<byte> data)
    {
        if (e.Method == 0) return data.ToArray();
        if (e.Method != Deflated) throw new InvalidDataException($"{e.Name} is packed in a way that is not known.");
        var to = new byte[e.Size];
        using var from = new DeflateStream(new MemoryStream(data.ToArray()), CompressionMode.Decompress);
        try { from.ReadExactly(to); } catch (EndOfStreamException) { throw new InvalidDataException($"{e.Name} is shorter than it should be."); }
        return to;
    }

    /// <summary>AES makes a stream of bytes out of a counter, the same in both directions.</summary>
    private static void Mix(byte[] key, Span<byte> data)
    {
        using var aes = System.Security.Cryptography.Aes.Create();
        aes.Key = key;
        var blocks = new byte[(data.Length + 15) / 16 * 16];
        for (var i = 0; i < blocks.Length; i += 16) BinaryPrimitives.WriteInt64LittleEndian(blocks.AsSpan(i), i / 16 + 1);
        var stream = aes.EncryptEcb(blocks, PaddingMode.None);
        for (var i = 0; i < data.Length; i++) data[i] ^= stream[i];
    }

    // ------------------------------------------------------------ writing

    /// <param name="isNew">True for the way of ETS 6, false for that of the versions before.</param>
    public static byte[] Write(IEnumerable<(string Name, byte[] Data)> files, string password, bool isNew)
    {
        var secret = Encoding.UTF8.GetBytes(isNew ? Derive(password) : password);
        var now = DateTime.Now;
        var (time, day) = ((ushort)(now.Hour << 11 | now.Minute << 5 | now.Second / 2), (ushort)(now.Year - 1980 << 9 | now.Month << 5 | now.Day));
        var zip = new MemoryStream();
        var list = new MemoryStream();
        using var w = new BinaryWriter(zip);
        using var l = new BinaryWriter(list);
        ushort count = 0;
        foreach (var (name, data) in files)
        {
            var packed = new MemoryStream();
            using (var d = new DeflateStream(packed, CompressionLevel.Optimal, true)) d.Write(data);
            var body = isNew ? Encrypt(packed.ToArray(), secret) : new OldCipher(secret).Encrypt([.. RandomNumberGenerator.GetBytes(11), (byte)(Sum(data) >> 24), .. packed.ToArray()]);
            var path = Encoding.UTF8.GetBytes(name);
            var at = (uint)zip.Position;
            // What both lists of the archive say of a file. With AES the sum stays out, for it would tell something.
            void Head(BinaryWriter to)
            {
                to.Write((ushort)(isNew ? 51 : 20)); to.Write((ushort)0x801); to.Write(isNew ? Aes : Deflated); to.Write(time); to.Write(day);
                to.Write(isNew ? 0 : Sum(data)); to.Write(body.Length); to.Write(data.Length); to.Write((ushort)path.Length); to.Write((ushort)(isNew ? 11 : 0));
            }
            void Tail(BinaryWriter to) { to.Write(path); if (isNew) { to.Write((ushort)0x9901); to.Write((ushort)7); to.Write((ushort)2); to.Write("AE"u8); to.Write((byte)3); to.Write(Deflated); } }
            w.Write(0x04034B50); Head(w); Tail(w); w.Write(body);
            l.Write(0x02014B50); l.Write((ushort)(isNew ? 51 : 20)); Head(l); l.Write(new byte[10]); l.Write(at); Tail(l);
            count++;
        }
        var begin = (uint)zip.Position;
        w.Write(list.ToArray());
        w.Write(0x06054B50); w.Write(0); w.Write(count); w.Write(count); w.Write((uint)list.Length); w.Write(begin); w.Write((ushort)0);
        return zip.ToArray();
    }

    private static byte[] Encrypt(byte[] data, byte[] secret)
    {
        var salt = RandomNumberGenerator.GetBytes(Salt);
        var keys = Keys(secret, salt, Key);
        Mix(keys[..Key], data);
        return [.. salt, .. keys.AsSpan(2 * Key), .. data, .. HMACSHA1.HashData(keys.AsSpan(Key, Key), data).AsSpan(0, Mark)];
    }

    private static readonly uint[] Table = [.. Enumerable.Range(0, 256).Select(i => { var c = (uint)i; for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ c >> 1 : c >> 1; return c; })];
    private static uint Add(uint sum, byte b) => Table[(byte)(sum ^ b)] ^ sum >> 8;
    private static uint Sum(ReadOnlySpan<byte> data) { var c = uint.MaxValue; foreach (var b in data) c = Add(c, b); return ~c; }

    /// <summary>The cipher that ZIP has had from the beginning. It is weak, but ETS 4 and 5 expect it.</summary>
    private sealed class OldCipher
    {
        private uint _a = 0x12345678, _b = 0x23456789, _c = 0x34567890;
        public OldCipher(byte[] secret) { foreach (var b in secret) Next(b); }
        private void Next(byte plain) { _a = Add(_a, plain); _b = (_b + (byte)_a) * 134775813 + 1; _c = Add(_c, (byte)(_b >> 24)); }
        private byte Stream { get { var t = (ushort)(_c | 2); return (byte)(t * (t ^ 1) >> 8); } }
        public byte[] Decrypt(ReadOnlySpan<byte> data) { var to = data.ToArray(); for (var i = 0; i < to.Length; i++) { to[i] ^= Stream; Next(to[i]); } return to; }
        public byte[] Encrypt(byte[] data) { for (var i = 0; i < data.Length; i++) { var p = data[i]; data[i] ^= Stream; Next(p); } return data; }
    }
}
