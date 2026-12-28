using System.Buffers.Binary;
using System.Security.Cryptography;

namespace SixSeven.Bus;

/// <summary>The service inside a KNX Data Secure (0x3F1) frame.</summary>
public enum SecureService : byte
{
    Data = 0,
    SyncRequest = 2,
    SyncResponse = 3,
}

/// <summary>The Security Control Field (SCF) of KNX Data Secure (Application Layer, 5.2).</summary>
public readonly record struct SecurityControlField(byte Value)
{
    public bool IsTool => (Value & 0x80) != 0;
    public bool IsConfidential => (Value & 0x70) == 0x10;
    /// <summary>Whether it is signed only, or signed and encrypted: there is nothing else.</summary>
    public bool IsKnown => (Value & 0x70) is 0 or 0x10;
    public bool IsSystemBroadcast => (Value & 0x08) != 0;
    public SecureService Service => (SecureService)(Value & 0x07);

    public static SecurityControlField Make(SecureService service, bool isTool = false, bool isConfidential = true, bool isSystemBroadcast = false) =>
        new((byte)((isTool ? 0x80 : 0) | (isConfidential ? 0x10 : 0) | (isSystemBroadcast ? 0x08 : 0) | ((byte)service & 0x07)));
}

/// <summary>
/// The frames of KNX Data Secure and their AES-128-CCM, as the Application Layer has them in 5.1.3 and 5.3.2:
/// S-A_Data (signed, or signed and encrypted) and S-A_Sync, which tells both sides the sequence numbers.
/// </summary>
public static class DataSecure
{
    private const int MacLength = 4;
    private const int SyncLength = 25;

    /// <summary>How much longer a telegram is when it is secured.</summary>
    public const int Overhead = 13;

    /// <summary>Seals a plain KNX telegram into an S-A_Data (0x3F1) secure telegram.</summary>
    public static Telegram Seal(byte[] key, Telegram plain, ulong sequenceNumber, bool isTool = false, bool isConfidential = true, bool isSystemBroadcast = false)
    {
        CheckKey(key);
        if (plain.Content.Length < 2) throw new ArgumentException("A secure telegram needs at least 2 APDU bytes.", nameof(plain));
        var tpci = (byte)(plain.Content[0] & 0xFC | 0x03);
        var apdu = (byte[])plain.Content.Clone();
        apdu[0] &= 0x03;

        var scf = SecurityControlField.Make(SecureService.Data, isTool, isConfidential, isSystemBroadcast);
        Span<byte> number = stackalloc byte[6];
        WriteSeq(number, sequenceNumber);
        var frame = new Frame(number, plain.Source, plain.Destination, plain.IsGroup, tpci);
        var body = isConfidential ? Encrypt(key, frame, [scf.Value], apdu) : [.. apdu, .. Encrypt(key, frame, [scf.Value, .. apdu], [])];
        return new Telegram
        {
            Source = plain.Source,
            Destination = plain.Destination,
            IsGroup = plain.IsGroup,
            Priority = plain.Priority,
            Hops = plain.Hops,
            Content = [tpci, 0xF1, scf.Value, .. number, .. body],
            Who = plain.Who,
            IsSecure = true,
        };
    }

    /// <summary>Authenticates and decrypts an S-A_Data (0x3F1) telegram. Returns null when invalid or tampered.</summary>
    public static Telegram? Open(byte[] key, Telegram secured, out SecurityControlField scf, out ulong sequenceNumber)
    {
        CheckKey(key);
        scf = default;
        sequenceNumber = 0;
        if (secured.Service != Service.Secure || secured.Content.Length < 15) return null;
        scf = new(secured.Content[2]);
        if (scf.Service != SecureService.Data || !scf.IsKnown) return null;
        var number = secured.Content.AsSpan(3, 6);
        sequenceNumber = ReadSeq(number);
        var frame = new Frame(number, secured.Source, secured.Destination, secured.IsGroup, secured.Content[0]);
        var body = secured.Content.AsSpan(9);
        byte[] apdu;
        if (scf.IsConfidential)
        {
            if (Decrypt(key, frame, [scf.Value], body) is not { } opened) return null;
            apdu = opened;
        }
        else
        {
            apdu = body[..^MacLength].ToArray();
            if (Decrypt(key, frame, [scf.Value, .. apdu], body[^MacLength..]) == null) return null;
        }

        apdu[0] = (byte)((secured.Content[0] & 0xFC) | (apdu[0] & 0x03));
        return new Telegram
        {
            Source = secured.Source,
            Destination = secured.Destination,
            IsGroup = secured.IsGroup,
            Priority = secured.Priority,
            Hops = secured.Hops,
            IsRepeated = secured.IsRepeated,
            IsOwn = secured.IsOwn,
            IsFailed = secured.IsFailed,
            IsSecure = true,
            Who = secured.Who,
            Content = apdu,
        };
    }

    // ------------------------------------------------------------ S-A_Sync

    /// <summary>Asks a device for the sequence numbers.</summary>
    /// <param name="sequenceNumber">The number that is to be used next.</param>
    /// <param name="serial">Whom it is for. To everyone it has to be told; to one address it may be left out.</param>
    public static Telegram MakeSyncRequest(byte[] key, ushort source, ushort destination, bool isGroup, ulong sequenceNumber, ReadOnlySpan<byte> challenge, ReadOnlySpan<byte> serial = default, bool isTool = true, int? numberedSequence = null, bool isSystemBroadcast = false)
    {
        CheckKey(key);
        if (challenge.Length != 6) throw new ArgumentException("A sync challenge must be 6 bytes.", nameof(challenge));
        if (serial.Length is not (0 or 6)) throw new ArgumentException("A serial number must be 6 bytes.", nameof(serial));
        var tpci = SyncTpci(numberedSequence);
        var scf = SecurityControlField.Make(SecureService.SyncRequest, isTool, isSystemBroadcast: isSystemBroadcast);
        Span<byte> number = stackalloc byte[6];
        WriteSeq(number, sequenceNumber);
        byte[] about = [scf.Value, .. serial.Length == 6 ? serial.ToArray() : new byte[6]];
        var body = Encrypt(key, new(number, source, destination, isGroup, tpci), about, challenge);
        return Sync(source, destination, isGroup, [tpci, 0xF1, scf.Value, .. number, .. about[1..], .. body]);
    }

    /// <summary>Verifies an S-A_Sync request.</summary>
    /// <param name="serial">Whom it is for: zeros when it does not tell.</param>
    public static bool TryOpenSyncRequest(byte[] key, Telegram secured, out ulong senderSequence, out byte[] serial, out byte[] challenge, out SecurityControlField scf)
    {
        CheckKey(key);
        (senderSequence, serial, challenge) = (0, [], []);
        if (!IsSync(secured, SecureService.SyncRequest, out scf)) return false;
        var number = secured.Content.AsSpan(3, 6);
        var about = secured.Content.AsSpan(9, 6);
        if (Decrypt(key, new(number, secured.Source, secured.Destination, secured.IsGroup, secured.Content[0]), [scf.Value, .. about], secured.Content.AsSpan(15)) is not { } opened) return false;
        (senderSequence, serial, challenge) = (ReadSeq(number), about.ToArray(), opened);
        return true;
    }

    /// <summary>Answers an S-A_Sync request.</summary>
    /// <param name="ownSequence">The number that the one who answers uses next.</param>
    /// <param name="expectedPeerSequence">The number that is expected next from the one who has asked.</param>
    /// <param name="random">Six bytes that nobody can guess.</param>
    public static Telegram MakeSyncResponse(byte[] key, ushort source, ushort destination, bool isGroup, ulong ownSequence, ulong expectedPeerSequence, ReadOnlySpan<byte> challenge, ReadOnlySpan<byte> random, bool isTool = true, int? numberedSequence = null, bool isSystemBroadcast = false)
    {
        CheckKey(key);
        if (challenge.Length != 6) throw new ArgumentException("A sync challenge must be 6 bytes.", nameof(challenge));
        if (random.Length != 6) throw new ArgumentException("The random number must be 6 bytes.", nameof(random));
        var tpci = SyncTpci(numberedSequence);
        var scf = SecurityControlField.Make(SecureService.SyncResponse, isTool, isSystemBroadcast: isSystemBroadcast);
        Span<byte> numbers = stackalloc byte[12];
        WriteSeq(numbers, ownSequence);
        WriteSeq(numbers[6..], expectedPeerSequence);
        var body = Encrypt(key, new(random, source, destination, isGroup, tpci), [scf.Value], numbers);
        return Sync(source, destination, isGroup, [tpci, 0xF1, scf.Value, .. Xor(challenge, random), .. body]);
    }

    /// <summary>Verifies the answer to an S-A_Sync request with the challenge that was sent.</summary>
    /// <param name="responderSequence">The number that the device uses next.</param>
    /// <param name="expectedOwnSequence">The number that the device expects next.</param>
    public static bool TryOpenSyncResponse(byte[] key, Telegram secured, ReadOnlySpan<byte> challenge, out ulong responderSequence, out ulong expectedOwnSequence)
    {
        CheckKey(key);
        (responderSequence, expectedOwnSequence) = (0, 0);
        if (challenge.Length != 6 || !IsSync(secured, SecureService.SyncResponse, out var scf)) return false;
        var random = Xor(secured.Content.AsSpan(3, 6), challenge);
        if (Decrypt(key, new(random, secured.Source, secured.Destination, secured.IsGroup, secured.Content[0]), [scf.Value], secured.Content.AsSpan(9)) is not { } numbers) return false;
        (responderSequence, expectedOwnSequence) = (ReadSeq(numbers), ReadSeq(numbers.AsSpan(6)));
        return true;
    }

    /// <summary>Whether a telegram has the form of a sync: its key is not needed for that.</summary>
    public static bool IsSync(Telegram t, SecureService service, out SecurityControlField scf)
    {
        scf = t.Service == Service.Secure && t.Content.Length == SyncLength ? new(t.Content[2]) : default;
        return scf.IsConfidential && scf.Service == service;
    }

    private static byte SyncTpci(int? sequence) => (byte)((sequence is { } n ? 0x40 | (n & 15) << 2 : 0) | 0x03);
    private static Telegram Sync(ushort source, ushort destination, bool isGroup, byte[] content) =>
        new() { Source = source, Destination = destination, IsGroup = isGroup, Priority = Priority.System, Content = content, IsSecure = true };

    // ------------------------------------------------------------ AES-128-CCM blocks (Application Layer, 5.1.3.2 and annex A)

    private static void CheckKey(byte[] key)
    {
        if (key == null || key.Length != 16) throw new ArgumentException("A KNX Data Secure key must be 16 bytes.", nameof(key));
    }

    internal static void WriteSeq(Span<byte> to, ulong seq)
    {
        for (var i = 0; i < 6; i++) to[i] = (byte)(seq >> (40 - 8 * i));
    }

    internal static ulong ReadSeq(ReadOnlySpan<byte> from)
    {
        var seq = 0UL;
        for (var i = 0; i < 6; i++) seq = seq << 8 | from[i];
        return seq;
    }

    private static byte[] Xor(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        var x = a.ToArray();
        for (var i = 0; i < x.Length; i++) x[i] ^= b[i];
        return x;
    }

    /// <summary>What of the telegram around it is signed too, so that nobody can change it on the way.</summary>
    private readonly ref struct Frame(ReadOnlySpan<byte> number, ushort source, ushort destination, bool isGroup, byte tpci)
    {
        private readonly ReadOnlySpan<byte> _number = number;

        /// <summary>The first block of the signature.</summary>
        public byte[] First(int payload)
        {
            var b = Begin();
            b[11] = (byte)(isGroup ? 0x80 : 0);
            (b[12], b[13], b[15]) = (tpci, 0xF1, (byte)payload);
            return b;
        }

        /// <summary>The first block of the key stream; the others count on from it in the last byte.</summary>
        public byte[] Counter()
        {
            var b = Begin();
            b[14] = 1;
            return b;
        }

        private byte[] Begin()
        {
            var b = new byte[16];
            _number.CopyTo(b);
            BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(6), source);
            BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(8), destination);
            return b;
        }
    }

    /// <returns>The payload encrypted, and the signature behind it.</returns>
    private static byte[] Encrypt(byte[] key, Frame frame, ReadOnlySpan<byte> about, ReadOnlySpan<byte> payload)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        var mac = Sign(aes, frame, about, payload);
        byte[] all = [.. mac, .. payload];
        Mix(aes, frame, all);
        return [.. all[MacLength..], .. all[..MacLength]];
    }

    /// <returns>The payload, null when the signature is not right.</returns>
    private static byte[]? Decrypt(byte[] key, Frame frame, ReadOnlySpan<byte> about, ReadOnlySpan<byte> secured)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        byte[] all = [.. secured[^MacLength..], .. secured[..^MacLength]];
        Mix(aes, frame, all);
        var payload = all[MacLength..];
        return CryptographicOperations.FixedTimeEquals(all.AsSpan(0, MacLength), Sign(aes, frame, about, payload)) ? payload : null;
    }

    private static byte[] Sign(Aes aes, Frame frame, ReadOnlySpan<byte> about, ReadOnlySpan<byte> payload)
    {
        var all = new byte[(16 + 2 + about.Length + payload.Length + 15) / 16 * 16];
        frame.First(payload.Length).CopyTo(all, 0);
        BinaryPrimitives.WriteUInt16BigEndian(all.AsSpan(16), (ushort)about.Length);
        about.CopyTo(all.AsSpan(18));
        payload.CopyTo(all.AsSpan(18 + about.Length));
        return aes.EncryptCbc(all, new byte[16], PaddingMode.None)[^16..][..MacLength];
    }

    /// <summary>One key stream goes over the signature first and then, without a gap, over the payload.</summary>
    private static void Mix(Aes aes, Frame frame, Span<byte> all)
    {
        var stream = new byte[(all.Length + 15) / 16 * 16];
        for (var i = 0; i * 16 < stream.Length; i++)
        {
            frame.Counter().CopyTo(stream, i * 16);
            stream[i * 16 + 15] = (byte)i;
        }
        aes.EncryptEcb(stream, stream, PaddingMode.None);
        for (var i = 0; i < all.Length; i++) all[i] ^= stream[i];
    }
}

/// <summary>
/// Active KNX Secure keys and replay counters for a bus connection: group keys, device tool keys, FDSKs, and backbone key.
/// </summary>
public sealed class SecurityRing
{
    private readonly Lock _lock = new();
    private readonly Dictionary<ushort, byte[]> _groupKeys = [];
    private readonly Dictionary<ushort, byte[]> _toolKeys = [];
    private readonly Dictionary<ushort, byte[]> _fdsks = [];
    // A sender has one number for all that it sends to whomever; what goes with the tool key is counted apart (Application Layer, 5.3.1).
    private readonly Dictionary<(ushort Sender, bool IsTool), ulong> _seen = [];
    private ulong _next = Now;
    private const ulong Last = 0xFFFF_FFFF_FFFF;

    /// <summary>The number that a tool begins with: the milliseconds since KNX Data Secure was published. So it is never less than the last time, and nothing has to be kept.</summary>
    public static ulong Now => (ulong)Math.Max(1, (long)(DateTime.UtcNow - new DateTime(2018, 1, 5, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds);

    public KeyringBackbone? Backbone { get; private set; }
    public IReadOnlyList<KeyringInterface> Interfaces { get; private set; } = [];

    public int GroupKeyCount { get { lock (_lock) return _groupKeys.Count; } }
    public int DeviceKeyCount { get { lock (_lock) return _toolKeys.Count; } }

    public void SetBackbone(KeyringBackbone? backbone) { lock (_lock) Backbone = backbone; }
    public void SetGroupKey(ushort groupAddress, byte[] key) { lock (_lock) _groupKeys[groupAddress] = key.ToArray(); }
    public void SetToolKey(ushort deviceAddress, byte[] key) { lock (_lock) _toolKeys[deviceAddress] = key.ToArray(); }
    public void SetFdsk(ushort deviceAddress, byte[] fdsk) { lock (_lock) _fdsks[deviceAddress] = fdsk.ToArray(); }

    public byte[]? GroupKey(ushort groupAddress) { lock (_lock) return _groupKeys.TryGetValue(groupAddress, out var k) ? k : null; }
    public byte[]? ToolKey(ushort deviceAddress) { lock (_lock) return _toolKeys.TryGetValue(deviceAddress, out var k) ? k : null; }
    public byte[]? Fdsk(ushort deviceAddress) { lock (_lock) return _fdsks.TryGetValue(deviceAddress, out var k) ? k : null; }

    /// <summary>Merges all keys from a loaded .knxkeys keyring into this ring.</summary>
    public void Add(Keyring keyring)
    {
        lock (_lock)
        {
            if (keyring.Backbone != null) Backbone = keyring.Backbone;
            if (keyring.Interfaces.Count > 0) Interfaces = keyring.Interfaces;
            foreach (var (ga, key) in keyring.GroupAddresses) _groupKeys[ga] = key.ToArray();
            foreach (var d in keyring.Devices)
            {
                if (d.ToolKey != null) _toolKeys[d.Address] = d.ToolKey.ToArray();
                if (d.Fdsk != null) _fdsks[d.Address] = d.Fdsk.ToArray();
                // It is the number of the device, and not ours: what is older was sent before.
                if (d.SequenceNumber > 0 && (!_seen.TryGetValue((d.Address, false), out var last) || last < d.SequenceNumber - 1)) _seen[(d.Address, false)] = d.SequenceNumber - 1;
            }
        }
    }

    /// <summary>
    /// Whoever has given these keys has others now. What has come from elsewhere since then stays, as long as there is nothing new for it.
    /// </summary>
    public void Change(Keyring before, Keyring now)
    {
        lock (_lock)
        {
            if (!IsSame(before.Backbone, now.Backbone) && (now.Backbone != null || IsSame(Backbone, before.Backbone))) Backbone = now.Backbone;
            Change(_groupKeys, before.GroupAddresses, now.GroupAddresses);
            Change(_fdsks, KeysOf(before, d => d.Fdsk), KeysOf(now, d => d.Fdsk));
            // Another device may have the address now. Its numbers have nothing to do with those that were seen before.
            foreach (var address in Change(_toolKeys, KeysOf(before, d => d.ToolKey), KeysOf(now, d => d.ToolKey)))
            {
                _seen.Remove((address, true));
                _seen.Remove((address, false));
            }
        }
    }

    /// <returns>The addresses that have another key now, or none any more.</returns>
    private static List<ushort> Change(Dictionary<ushort, byte[]> keys, IReadOnlyDictionary<ushort, byte[]> before, IReadOnlyDictionary<ushort, byte[]> now)
    {
        var changed = new List<ushort>();
        foreach (var (address, key) in before)
        {
            if (now.ContainsKey(address) || !IsSame(keys.GetValueOrDefault(address), key)) continue;
            keys.Remove(address);
            changed.Add(address);
        }
        foreach (var (address, key) in now)
        {
            if (IsSame(before.GetValueOrDefault(address), key)) continue;
            keys[address] = key.ToArray();
            changed.Add(address);
        }
        return changed;
    }

    /// <summary>One kind of keys of the devices. Of several with one address the last one counts, as in <see cref="Add"/>.</summary>
    private static Dictionary<ushort, byte[]> KeysOf(Keyring keyring, Func<KeyringDevice, byte[]?> which)
    {
        var all = new Dictionary<ushort, byte[]>();
        foreach (var d in keyring.Devices) if (which(d) is { } key) all[d.Address] = key;
        return all;
    }

    private static bool IsSame(byte[]? a, byte[]? b) => a == null || b == null ? a == b : a.AsSpan().SequenceEqual(b);
    private static bool IsSame(KeyringBackbone? a, KeyringBackbone? b) => a == null || b == null ? a == b : a.Latency == b.Latency && a.Multicast.Equals(b.Multicast) && IsSame(a.Key, b.Key);

    /// <summary>All that it knows, for another connection to the same installation.</summary>
    public Keyring ToKeyring()
    {
        lock (_lock) return new()
        {
            Backbone = Backbone,
            Interfaces = Interfaces,
            GroupAddresses = new Dictionary<ushort, byte[]>(_groupKeys),
            Devices = [.. _toolKeys.Keys.Union(_fdsks.Keys).Union(_seen.Keys.Where(s => !s.IsTool).Select(s => s.Sender))
                .Select(a => new KeyringDevice(a, _toolKeys.GetValueOrDefault(a), _fdsks.GetValueOrDefault(a), SequenceNumber: _seen.TryGetValue((a, false), out var last) ? last + 1 : 0))],
        };
    }

    public void Clear()
    {
        lock (_lock)
        {
            Backbone = null;
            Interfaces = [];
            _groupKeys.Clear();
            _toolKeys.Clear();
            _fdsks.Clear();
            _seen.Clear();
        }
    }

    /// <summary>The number that is used next. Asking for it, or telling it in a sync, does not use it up.</summary>
    public ulong OwnSequence { get { lock (_lock) return _next; } }

    /// <summary>Takes the next number to send with.</summary>
    /// <exception cref="BusException">There is none left: it never begins again.</exception>
    public ulong NextSequence()
    {
        lock (_lock) return _next < Last ? _next++ : throw new BusException("The sequence number of KNX Data Secure is exhausted. No more secure telegrams can be sent.");
    }

    /// <summary>Goes on with a number that a device expects, if it is higher than the own.</summary>
    public void AdvanceOwnSequence(ulong least)
    {
        lock (_lock) _next = Math.Min(Math.Max(_next, least), Last);
    }

    /// <summary>Notes the last number that a device has used with the tool key, after a sync also a lower one than before.</summary>
    public void RememberPeerSequence(ushort sender, ulong seq)
    {
        lock (_lock) _seen[(sender, true)] = seq;
    }

    /// <summary>The last number that a device has used to talk to groups, 0 when it is not known.</summary>
    public ulong PeerSequence(ushort sender) { lock (_lock) return _seen.GetValueOrDefault((sender, false)); }

    /// <summary>Wraps a group telegram with Data Secure when a key for its destination group address is known.</summary>
    public Telegram WrapIfSecured(Telegram plain, ushort source, bool isConfidential = true)
    {
        if (!plain.IsGroup || plain.Destination == 0 || plain.Service == Service.Secure) return plain;
        var key = GroupKey(plain.Destination);
        if (key == null) return plain;
        var withSource = plain.Source == 0 ? new Telegram { Source = source, Destination = plain.Destination, IsGroup = true, Priority = plain.Priority, Hops = plain.Hops, Content = plain.Content, Who = plain.Who } : plain;
        // Another connection may have sent with the same address since. All of them go by the clock.
        AdvanceOwnSequence(Now);
        return DataSecure.Seal(key, withSource, NextSequence(), isTool: false, isConfidential: isConfidential);
    }

    /// <summary>
    /// Attempts to decrypt and authenticate an incoming Data Secure telegram using the known group or device keys.
    /// Returns the original telegram unchanged if it is not secure or no matching key is available.
    /// </summary>
    public bool TryUnwrap(Telegram t, out Telegram plain, bool checkReplay = true)
    {
        plain = t;
        if (t.Service != Service.Secure || t.Content.Length < 15) return false;
        var scf = new SecurityControlField(t.Content[2]);
        if (scf.Service != SecureService.Data) return false;

        byte[]? key = t.IsGroup
            ? GroupKey(t.Destination)
            : scf.IsTool ? (ToolKey(t.Source) ?? ToolKey(t.Destination) ?? Fdsk(t.Source) ?? Fdsk(t.Destination)) : null;
        if (key == null) return false;

        if (DataSecure.Open(key, t, out _, out var seq) is not { } opened) return false;
        if (checkReplay && !t.IsOwn)
        {
            lock (_lock)
            {
                if (_seen.TryGetValue((t.Source, scf.IsTool), out var last) && seq <= last) return false;
                _seen[(t.Source, scf.IsTool)] = seq;
            }
        }
        // The interface has sent it, but that may have been for another program of the same session. The devices take no lower number after it.
        if (t.IsOwn) AdvanceOwnSequence(seq + 1);
        plain = opened;
        return true;
    }
}
