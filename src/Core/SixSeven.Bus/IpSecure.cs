using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace SixSeven.Bus;

/// <summary>The cryptography of KNX IP Secure, as AN159 describes it.</summary>
internal static class IpSecure
{
    /// <summary>The key that the password of a user stands for.</summary>
    public static byte[] UserKey(string password) => Derive(password, "user-password.1.secure.ip.knx.org");
    /// <summary>The key that the authentication code of the interface stands for.</summary>
    public static byte[] DeviceKey(string code) => Derive(code, "device-authentication-code.1.secure.ip.knx.org");

    private static byte[] Derive(string password, string salt) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.Latin1.GetBytes(password), Encoding.ASCII.GetBytes(salt), 65536, HashAlgorithmName.SHA256, 16);

    /// <summary>Proves who made a packet of the handshake.</summary>
    public static byte[] Prove(byte[] key, ReadOnlySpan<byte> about)
    {
        var count = new byte[16];
        count[14] = 0xFF;
        var mac = Mac(key, new byte[16], about, []);
        Mix(key, count, mac, []);
        return mac;
    }

    /// <summary>What a wrapped packet is bound to.</summary>
    public readonly record struct Nonce(ulong Number, byte[] Serial, ushort Tag)
    {
        public byte[] Block(int last)
        {
            var b = new byte[16];
            BinaryPrimitives.WriteUInt64BigEndian(b, Number << 16);
            Serial.CopyTo(b, 6);
            BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(12), Tag);
            BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(14), (ushort)last);
            return b;
        }
    }

    public static (byte[] Data, byte[] Mac) Close(byte[] key, Nonce n, ReadOnlySpan<byte> about, ReadOnlySpan<byte> packet)
    {
        var (mac, data) = (Mac(key, n.Block(packet.Length), about, packet), packet.ToArray());
        Mix(key, n.Block(0xFF00), mac, data);
        return (data, mac);
    }

    /// <returns>Null when it was not made with this key, or was changed.</returns>
    public static byte[]? Open(byte[] key, Nonce n, ReadOnlySpan<byte> about, ReadOnlySpan<byte> data, ReadOnlySpan<byte> mac)
    {
        var (got, packet) = (mac.ToArray(), data.ToArray());
        Mix(key, n.Block(0xFF00), got, packet);
        return CryptographicOperations.FixedTimeEquals(got, Mac(key, n.Block(packet.Length), about, packet)) ? packet : null;
    }

    /// <summary>Builds a KNX IP Secure multicast wrapper (session 0) around a routing packet.</summary>
    public static byte[] WrapRouting(byte[] key, Nonce n, byte[] packet)
    {
        var about = Packet.Make(IpService.SecureWrapper, [0, 0]);
        BinaryPrimitives.WriteUInt16BigEndian(about.AsSpan(4), (ushort)(packet.Length + 38));
        var (data, mac) = Close(key, n, about, packet);
        return Packet.Make(IpService.SecureWrapper, [0, 0], n.Block(0)[..14], data, mac);
    }

    /// <summary>Opens a KNX IP Secure multicast wrapper (session 0). Returns null when the MAC is invalid.</summary>
    public static (byte[] Packet, Nonce Nonce)? UnwrapRouting(byte[] key, ReadOnlySpan<byte> body)
    {
        if (body.Length < 38 || BinaryPrimitives.ReadUInt16BigEndian(body) != 0) return null;
        var timer = BinaryPrimitives.ReadUInt64BigEndian(body[2..]) >> 16;
        var serial = body[8..14].ToArray();
        var tag = BinaryPrimitives.ReadUInt16BigEndian(body[14..]);
        var data = body[16..^16];
        var about = Packet.Make(IpService.SecureWrapper, [0, 0]);
        BinaryPrimitives.WriteUInt16BigEndian(about.AsSpan(4), (ushort)(data.Length + 38));
        var n = new Nonce(timer, serial, tag);
        return Open(key, n, about, data, body[^16..]) is { } plain ? (plain, n) : null;
    }

    /// <summary>Builds a TIMER_NOTIFY (0x0955) multicast timer synchronization packet.</summary>
    public static byte[] MakeTimerNotify(byte[] key, Nonce n)
    {
        byte[] header = [6, 0x10, 0x09, 0x55, 0, 36];
        var (_, mac) = Close(key, n, header, []);
        return Packet.Make(IpService.TimerNotify, n.Block(0)[..14], mac);
    }

    /// <summary>Verifies a TIMER_NOTIFY (0x0955) body and returns its nonce when authentic.</summary>
    public static Nonce? VerifyTimerNotify(byte[] key, ReadOnlySpan<byte> body)
    {
        if (body.Length != 30) return null;
        byte[] header = [6, 0x10, 0x09, 0x55, 0, 36];
        var timer = BinaryPrimitives.ReadUInt64BigEndian(body) >> 16;
        var serial = body[6..12].ToArray();
        var tag = BinaryPrimitives.ReadUInt16BigEndian(body[12..]);
        var n = new Nonce(timer, serial, tag);
        return Open(key, n, header, [], body[14..]) != null ? n : null;
    }

    /// <summary>CBC-MAC, where what it is about and the packet are padded together.</summary>
    private static byte[] Mac(byte[] key, byte[] first, ReadOnlySpan<byte> about, ReadOnlySpan<byte> packet)
    {
        var all = new byte[(16 + 2 + about.Length + packet.Length + 15) / 16 * 16];
        first.CopyTo(all, 0);
        BinaryPrimitives.WriteUInt16BigEndian(all.AsSpan(16), (ushort)about.Length);
        about.CopyTo(all.AsSpan(18));
        packet.CopyTo(all.AsSpan(18 + about.Length));
        using var aes = Aes.Create();
        aes.Key = key;
        return aes.EncryptCbc(all, new byte[16], PaddingMode.None)[^16..];
    }

    /// <summary>Counter mode over both parts, one after the other.</summary>
    private static void Mix(byte[] key, byte[] count, Span<byte> a, Span<byte> b)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        var blocks = (a.Length + b.Length + 15) / 16;
        var stream = new byte[blocks * 16];
        for (var i = 0; i < blocks; i++)
        {
            count.CopyTo(stream, i * 16);
            for (var j = 15; j >= 0 && ++count[j] == 0; j--) { }
        }
        aes.EncryptEcb(stream, stream, PaddingMode.None);
        for (var i = 0; i < a.Length; i++) a[i] ^= stream[i];
        for (var i = 0; i < b.Length; i++) b[i] ^= stream[a.Length + i];
    }

    // ------------------------------------------------------------ X25519

    // .NET 10 has no such key exchange. It is made new for each session, so it does not matter here that the time of this depends on the numbers.
    private static readonly BigInteger P = BigInteger.Pow(2, 255) - 19;

    public static byte[] PublicOf(byte[] own) { var nine = new byte[32]; nine[0] = 9; return Share(own, nine); }

    public static byte[] Share(byte[] own, byte[] other)
    {
        var k = (byte[])own.Clone();
        k[0] &= 248;
        k[31] = (byte)(k[31] & 127 | 64);
        var u = (byte[])other.Clone();
        u[31] &= 127;
        var x1 = new BigInteger(u, true) % P;
        static BigInteger M(BigInteger v) { v %= P; return v.Sign < 0 ? v + P : v; }
        BigInteger x2 = 1, z2 = 0, x3 = x1, z3 = 1;
        var swap = false;
        for (var t = 254; t >= 0; t--)
        {
            var bit = (k[t / 8] >> t % 8 & 1) != 0;
            if (bit != swap) ((x2, x3), (z2, z3)) = ((x3, x2), (z3, z2));
            swap = bit;
            var (a, b) = (x2 + z2, x2 - z2);
            var (aa, bb) = (M(a * a), M(b * b));
            var e = aa - bb;
            var (da, cb) = (M((x3 - z3) * a), M((x3 + z3) * b));
            x3 = M((da + cb) * (da + cb));
            z3 = M(x1 * M((da - cb) * (da - cb)));
            x2 = M(aa * bb);
            z2 = M(e * (aa + 121665 * e));
        }
        if (swap) (x2, z2) = (x3, z3);
        var result = new byte[32];
        M(x2 * BigInteger.ModPow(z2, P - 2, P)).TryWriteBytes(result, out _, true);
        return result;
    }
}

/// <summary>Packets that nobody between can read or change: a session with the interface, opened with the password of a user.</summary>
internal sealed class SecureWire : Wire
{
    private readonly Wire _wire;
    private readonly byte[] _key;
    private readonly ushort _session;
    private readonly SemaphoreSlim _order = new(1);
    private ulong _next, _least;

    private SecureWire(Wire wire, byte[] key, ushort session) => (_wire, _key, _session) = (wire, key, session);

    public override bool IsTcp => _wire.IsTcp;
    public override byte[] Here => _wire.Here;

    /// <param name="code">The authentication code of the interface; without one it is not checked that it is the right one.</param>
    public static async Task<SecureWire> Open(Wire wire, byte user, string password, string? code, CancellationToken cancel)
    {
        using var over = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        over.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            var own = RandomNumberGenerator.GetBytes(32);
            var shown = IpSecure.PublicOf(own);
            await wire.Send(Packet.Make(IpService.SessionRequest, wire.Here, shown), over.Token);
            byte[] answer;
            while (true)
            {
                if (await wire.Read(over.Token) is not { } p) throw new BusException("The interface has closed the connection: it may have no secure tunnels.") { IsNoBus = true };
                if (p.Service == IpService.SessionResponse) { answer = p.Body; break; }
            }
            // An answer that is too short has no session either.
            var session = answer.Length < 50 ? (ushort)0 : BinaryPrimitives.ReadUInt16BigEndian(answer);
            if (session == 0) throw new BusException("The interface has no free secure session.") { IsNoBus = true };
            var other = answer[2..34];
            var both = shown.Zip(other, (a, b) => (byte)(a ^ b)).ToArray();
            if (code != null && !CryptographicOperations.FixedTimeEquals(answer.AsSpan(34, 16), IpSecure.Prove(IpSecure.DeviceKey(code), [6, 0x10, 9, 0x52, 0, 0x38, answer[0], answer[1], .. both])))
                throw new BusException("The authentication code is not that of this interface.") { IsNoBus = true };
            var made = new SecureWire(wire, SHA256.HashData(IpSecure.Share(own, other))[..16], session);
            await made.Send(Packet.Make(IpService.SessionAuthenticate, [0, user], IpSecure.Prove(IpSecure.UserKey(password), [6, 0x10, 9, 0x53, 0, 0x18, 0, user, .. both])), over.Token);
            while (true)
                switch (await made.Read(over.Token))
                {
                    case null: throw new BusException("The interface has closed the connection.") { IsNoBus = true };
                    case { Service: IpService.SessionStatus, Body: [0, ..] }: return made;
                    case { Service: IpService.SessionStatus }: throw new BusException($"The password is not that of user {user} of this interface.") { IsNoBus = true };
                }
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { throw new BusException("The interface does not answer: it may have no secure tunnels.") { IsNoBus = true }; }
        // Over TCP it is the stream that tells of the network.
        catch (IOException e) when (e is not BusException) { throw new BusException($"The interface has closed the connection: {(e.InnerException ?? e).Message}", e) { IsNoBus = true }; }
    }

    private byte[] About(int length)
    {
        var b = Packet.Make(IpService.SecureWrapper, [(byte)(_session >> 8), (byte)_session]);
        BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(4), (ushort)(length + 38));
        return b;
    }

    public override async ValueTask Send(byte[] packet, CancellationToken cancel)
    {
        // The numbers have to arrive in order.
        await _order.WaitAsync(cancel);
        try
        {
            var n = new IpSecure.Nonce(_next++, new byte[6], 0);
            var (data, mac) = IpSecure.Close(_key, n, About(packet.Length), packet);
            await _wire.Send(Packet.Make(IpService.SecureWrapper, [(byte)(_session >> 8), (byte)_session], n.Block(0)[..14], data, mac), cancel);
        }
        finally { _order.Release(); }
    }

    public override async Task<Packet?> Read(CancellationToken cancel)
    {
        while (true)
        {
            if (await _wire.Read(cancel) is not { } p) return null;
            // What comes in the open is not from the session.
            if (p.Service != IpService.SecureWrapper || p.Body.Length < 32 + 6 || BinaryPrimitives.ReadUInt16BigEndian(p.Body) != _session) continue;
            var number = BinaryPrimitives.ReadUInt64BigEndian(p.Body.AsSpan(2)) >> 16;
            if (number < _least) continue;
            var n = new IpSecure.Nonce(number, p.Body[8..14], BinaryPrimitives.ReadUInt16BigEndian(p.Body.AsSpan(14)));
            var data = p.Body.AsSpan(16, p.Body.Length - 32);
            if (IpSecure.Open(_key, n, About(data.Length), data, p.Body.AsSpan(^16..)) is not { } packet) continue;
            _least = number + 1;
            switch (Packet.Read(packet))
            {
                case null or { Service: IpService.SessionStatus, Body: [4, ..] }: continue;
                case { Service: IpService.SessionStatus, Body: [3 or 5, ..] }: return null;
                case { } inner: return inner;
            }
        }
    }

    public override void Dispose()
    {
        try { Send(Packet.Make(IpService.SessionStatus, [5, 0]), new CancellationTokenSource(500).Token).AsTask().Wait(500); }
        catch (Exception e) when (e is AggregateException or ObjectDisposedException or IOException) { }
        _wire.Dispose();
    }
}
