using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace SixSeven.Bus;

/// <summary>A keyring file (.knxkeys) could not be opened with the given password.</summary>
public sealed class KeyringException(string message, Exception? inner = null) : IOException(message, inner);

/// <summary>The secure multicast backbone in a keyring.</summary>
public sealed record KeyringBackbone(IPAddress Multicast, byte[] Key, int Latency = 2000);

/// <summary>A secure KNXnet/IP interface in a keyring.</summary>
public sealed record KeyringInterface(
    string Type,
    ushort Host,
    ushort Address,
    byte User,
    string? Password,
    string? Authentication,
    IReadOnlyDictionary<ushort, IReadOnlyList<ushort>> Groups);

/// <summary>The security keys of one device in a keyring.</summary>
public sealed record KeyringDevice(
    ushort Address,
    byte[]? ToolKey,
    byte[]? Fdsk = null,
    string? ManagementPassword = null,
    string? Authentication = null,
    ulong SequenceNumber = 0);

/// <summary>
/// A KNX keyring file (.knxkeys) as ETS exports and imports it. Keys and passwords are encrypted with AES-128-CBC
/// using a key derived from the keyring password via PBKDF2-HMAC-SHA256 and an IV derived from the Created timestamp.
/// </summary>
public sealed class Keyring
{
    private const string DefaultNamespace = "http://knx.org/xml/keyring/1";
    private const string Salt = "1.keyring.ets.knx.org";

    public string Project { get; init; } = "";
    public string Created { get; init; } = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
    public string CreatedBy { get; init; } = "SixSeven";
    public KeyringBackbone? Backbone { get; init; }
    public IReadOnlyList<KeyringInterface> Interfaces { get; init; } = [];
    public IReadOnlyDictionary<ushort, byte[]> GroupAddresses { get; init; } = new Dictionary<ushort, byte[]>();
    public IReadOnlyList<KeyringDevice> Devices { get; init; } = [];

    /// <summary>Reads a .knxkeys file from disk and decrypts its secrets.</summary>
    public static Keyring Load(string path, string password)
    {
        using var s = File.OpenRead(path);
        return Load(s, password);
    }

    /// <summary>Reads a .knxkeys XML stream and decrypts its secrets.</summary>
    public static Keyring Load(Stream stream, string password)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(password);
        XDocument doc;
        try
        {
            using var r = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, IgnoreComments = true, IgnoreProcessingInstructions = true });
            doc = XDocument.Load(r);
        }
        catch (XmlException e) { throw new KeyringException("This is not a valid .knxkeys XML file.", e); }

        var root = doc.Root;
        if (root == null || root.Name.LocalName != "Keyring") throw new KeyringException("This file does not contain a KNX Keyring.");
        var created = (string?)root.Attribute("Created") ?? throw new KeyringException("The keyring has no Created timestamp.");
        var key = DeriveKey(password);
        var iv = DeriveIv(created);

        if ((string?)root.Attribute("Signature") is { Length: > 0 } sig)
        {
            byte[] given;
            try { given = Convert.FromBase64String(sig); }
            catch (FormatException e) { throw new KeyringException("The keyring signature is not valid Base64.", e); }
            if (!VerifySignature(root, password, key, given))
                throw new KeyringException("The keyring password is wrong, or the file has been modified.");
        }

        KeyringBackbone? backbone = null;
        if (Child(root, "Backbone") is { } b)
        {
            var multicast = IPAddress.TryParse((string?)b.Attribute("MulticastAddress"), out var ip) ? ip : Packet.Group;
            var latency = int.TryParse((string?)b.Attribute("Latency"), CultureInfo.InvariantCulture, out var l) ? l : 2000;
            if ((string?)b.Attribute("Key") is { Length: > 0 } bk)
                backbone = new(multicast, DecryptKey(bk, key, iv), latency);
        }

        var interfaces = new List<KeyringInterface>();
        foreach (var e in Children(root, "Interface"))
        {
            var groups = new Dictionary<ushort, IReadOnlyList<ushort>>();
            foreach (var g in Children(e, "Group"))
            {
                if (!KnxAddress.TryGroup((string?)g.Attribute("Address") ?? "", out var ga)) continue;
                var senders = ((string?)g.Attribute("Senders") ?? "")
                    .Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => KnxAddress.TryIndividual(s, out var a) ? (ushort?)a : null)
                    .OfType<ushort>()
                    .ToArray();
                groups[ga] = senders;
            }
            interfaces.Add(new(
                (string?)e.Attribute("Type") ?? "Tunneling",
                ParseIndividual((string?)e.Attribute("Host")),
                ParseIndividual((string?)e.Attribute("IndividualAddress")),
                byte.TryParse((string?)e.Attribute("User"), CultureInfo.InvariantCulture, out var u) ? u : (byte)2,
                DecryptOptionalString((string?)e.Attribute("Password"), key, iv),
                DecryptOptionalString((string?)e.Attribute("Authentication"), key, iv),
                groups));
        }

        var groupAddresses = new Dictionary<ushort, byte[]>();
        if (Child(root, "GroupAddresses") is { } gas)
            foreach (var g in Children(gas, "Group"))
                if (KnxAddress.TryGroup((string?)g.Attribute("Address") ?? "", out var ga) && (string?)g.Attribute("Key") is { Length: > 0 } gk)
                    groupAddresses[ga] = DecryptKey(gk, key, iv);

        var devices = new List<KeyringDevice>();
        if (Child(root, "Devices") is { } devs)
            foreach (var d in Children(devs, "Device"))
                if (KnxAddress.TryIndividual((string?)d.Attribute("IndividualAddress") ?? "", out var addr))
                    devices.Add(new(
                        addr,
                        (string?)d.Attribute("ToolKey") is { Length: > 0 } tk ? DecryptKey(tk, key, iv) : null,
                        (string?)d.Attribute("FDSK") is { Length: > 0 } fdsk ? DecryptKey(fdsk, key, iv) : null,
                        DecryptOptionalString((string?)d.Attribute("ManagementPassword"), key, iv),
                        DecryptOptionalString((string?)d.Attribute("Authentication"), key, iv),
                        ulong.TryParse((string?)d.Attribute("SequenceNumber"), CultureInfo.InvariantCulture, out var seq) ? seq : 0));

        return new Keyring
        {
            Project = (string?)root.Attribute("Project") ?? "",
            Created = created,
            CreatedBy = (string?)root.Attribute("CreatedBy") ?? "",
            Backbone = backbone,
            Interfaces = interfaces,
            GroupAddresses = groupAddresses,
            Devices = devices,
        };
    }

    /// <summary>Encrypts and writes this keyring to a .knxkeys file.</summary>
    public void Save(string path, string password)
    {
        var temp = path + ".new";
        using (var s = File.Create(temp)) Save(s, password);
        File.Move(temp, path, true);
    }

    /// <summary>Encrypts and writes this keyring as .knxkeys XML.</summary>
    public void Save(Stream stream, string password)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(password);
        XNamespace ns = DefaultNamespace;
        var key = DeriveKey(password);
        var iv = DeriveIv(Created);

        var root = new XElement(ns + "Keyring",
            new XAttribute("Project", Project),
            new XAttribute("CreatedBy", CreatedBy),
            new XAttribute("Created", Created));

        if (Backbone is { } b)
            root.Add(new XElement(ns + "Backbone",
                new XAttribute("MulticastAddress", b.Multicast.ToString()),
                new XAttribute("Key", EncryptKey(b.Key, key, iv)),
                new XAttribute("Latency", b.Latency.ToString(CultureInfo.InvariantCulture))));

        foreach (var i in Interfaces)
        {
            var el = new XElement(ns + "Interface", new XAttribute("Type", i.Type));
            if (i.Host != 0) el.Add(new XAttribute("Host", KnxAddress.Individual(i.Host)));
            if (i.Address != 0) el.Add(new XAttribute("IndividualAddress", KnxAddress.Individual(i.Address)));
            if (i.User > 0) el.Add(new XAttribute("User", i.User.ToString(CultureInfo.InvariantCulture)));
            if (i.Password != null) el.Add(new XAttribute("Password", EncryptString(i.Password, key, iv)));
            if (i.Authentication != null) el.Add(new XAttribute("Authentication", EncryptString(i.Authentication, key, iv)));
            foreach (var (ga, senders) in i.Groups.OrderBy(p => p.Key))
            {
                var g = new XElement(ns + "Group", new XAttribute("Address", KnxAddress.Group(ga)));
                if (senders.Count > 0) g.Add(new XAttribute("Senders", string.Join(' ', senders.Select(KnxAddress.Individual))));
                el.Add(g);
            }
            root.Add(el);
        }

        if (GroupAddresses.Count > 0)
            root.Add(new XElement(ns + "GroupAddresses",
                GroupAddresses.OrderBy(p => p.Key).Select(p =>
                    new XElement(ns + "Group",
                        new XAttribute("Address", KnxAddress.Group(p.Key)),
                        new XAttribute("Key", EncryptKey(p.Value, key, iv))))));

        if (Devices.Count > 0)
            root.Add(new XElement(ns + "Devices",
                Devices.OrderBy(d => d.Address).Select(d =>
                {
                    var el = new XElement(ns + "Device", new XAttribute("IndividualAddress", KnxAddress.Individual(d.Address)));
                    if (d.ToolKey != null) el.Add(new XAttribute("ToolKey", EncryptKey(d.ToolKey, key, iv)));
                    if (d.Fdsk != null) el.Add(new XAttribute("FDSK", EncryptKey(d.Fdsk, key, iv)));
                    if (d.ManagementPassword != null) el.Add(new XAttribute("ManagementPassword", EncryptString(d.ManagementPassword, key, iv)));
                    if (d.Authentication != null) el.Add(new XAttribute("Authentication", EncryptString(d.Authentication, key, iv)));
                    if (d.SequenceNumber > 0) el.Add(new XAttribute("SequenceNumber", d.SequenceNumber.ToString(CultureInfo.InvariantCulture)));
                    return el;
                })));

        root.Add(new XAttribute("Signature", Convert.ToBase64String(ComputeSignature(root, key))));
        var doc = new XDocument(new XDeclaration("1.0", "utf-8", null), root);
        using var w = XmlWriter.Create(stream, new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) });
        doc.Save(w);
    }

    /// <summary>Builds a live security ring from the keys in this keyring.</summary>
    public SecurityRing ToSecurityRing()
    {
        var ring = new SecurityRing();
        ring.Add(this);
        return ring;
    }

    // ------------------------------------------------------------ cryptography

    internal static byte[] DeriveKey(string password) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), Encoding.ASCII.GetBytes(Salt), 65536, HashAlgorithmName.SHA256, 16);

    internal static byte[] DeriveIv(string created) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(created))[..16];

    private static string EncryptKey(byte[] rawKey, byte[] aesKey, byte[] iv)
    {
        if (rawKey.Length != 16) throw new ArgumentException("A KNX AES key must be 16 bytes.", nameof(rawKey));
        using var aes = Aes.Create();
        aes.Key = aesKey;
        return Convert.ToBase64String(aes.EncryptCbc(rawKey, iv, PaddingMode.None));
    }

    private static byte[] DecryptKey(string base64, byte[] aesKey, byte[] iv)
    {
        byte[] cipher;
        try { cipher = Convert.FromBase64String(base64); }
        catch (FormatException e) { throw new KeyringException("An encrypted key in the keyring is not valid Base64.", e); }
        if (cipher.Length == 0 || cipher.Length % 16 != 0) throw new KeyringException("An encrypted key in the keyring has an invalid length.");
        using var aes = Aes.Create();
        aes.Key = aesKey;
        if (cipher.Length == 16) return aes.DecryptCbc(cipher, iv, PaddingMode.None);
        try
        {
            var plain = aes.DecryptCbc(cipher, iv, PaddingMode.PKCS7);
            return plain.Length == 16 ? plain : throw new KeyringException("A decrypted key in the keyring is not 16 bytes.");
        }
        catch (CryptographicException e) { throw new KeyringException("The keyring password is wrong.", e); }
    }

    private static string EncryptString(string text, byte[] aesKey, byte[] iv)
    {
        var utf8 = Encoding.UTF8.GetBytes(text);
        var plain = new byte[8 + utf8.Length];
        RandomNumberGenerator.Fill(plain.AsSpan(0, 8));
        utf8.CopyTo(plain, 8);
        using var aes = Aes.Create();
        aes.Key = aesKey;
        return Convert.ToBase64String(aes.EncryptCbc(plain, iv, PaddingMode.PKCS7));
    }

    private static string? DecryptOptionalString(string? base64, byte[] aesKey, byte[] iv) =>
        string.IsNullOrEmpty(base64) ? null : DecryptString(base64, aesKey, iv);

    private static string DecryptString(string base64, byte[] aesKey, byte[] iv)
    {
        byte[] cipher;
        try { cipher = Convert.FromBase64String(base64); }
        catch (FormatException e) { throw new KeyringException("An encrypted password in the keyring is not valid Base64.", e); }
        if (cipher.Length == 0 || cipher.Length % 16 != 0) throw new KeyringException("An encrypted password in the keyring has an invalid length.");
        using var aes = Aes.Create();
        aes.Key = aesKey;
        try
        {
            var plain = aes.DecryptCbc(cipher, iv, PaddingMode.PKCS7);
            if (plain.Length < 8) throw new KeyringException("The keyring password is wrong.");
            return Encoding.UTF8.GetString(plain, 8, plain.Length - 8);
        }
        catch (CryptographicException e) { throw new KeyringException("The keyring password is wrong.", e); }
    }

    /// <summary>Computes the 128-bit SHA-256 signature of the keyring XML tree.</summary>
    internal static byte[] ComputeSignature(XElement root, byte[] derivedKey, bool passwordHashFirst = true, byte[]? passwordHashBytes = null)
    {
        var stream = new MemoryStream();
        using (var w = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            var hashText = Convert.ToBase64String(passwordHashBytes ?? SHA256.HashData(Encoding.UTF8.GetBytes(Convert.ToBase64String(derivedKey))));
            if (passwordHashFirst) w.Write(hashText);
            WriteElement(w, root, isRoot: true);
            if (!passwordHashFirst) w.Write(hashText);
        }
        return SHA256.HashData(stream.ToArray())[..16];
    }

    private static bool VerifySignature(XElement root, string password, byte[] derivedKey, byte[] given)
    {
        if (given.Length != 16) return false;
        // ETS encodes the password hash with PBKDF2-HMAC-SHA256; check both canonical placements and raw/hashed forms.
        byte[][] candidates =
        [
            ComputeSignature(root, derivedKey, true),
            ComputeSignature(root, derivedKey, true, derivedKey),
            ComputeSignature(root, derivedKey, false, derivedKey),
            ComputeSignature(root, derivedKey, false),
            ComputeSignature(root, derivedKey, true, SHA256.HashData(Encoding.UTF8.GetBytes(password))),
        ];
        return candidates.Any(c => CryptographicOperations.FixedTimeEquals(c, given));
    }

    private static void WriteElement(BinaryWriter w, XElement e, bool isRoot)
    {
        w.Write((byte)1);
        w.Write(e.Name.LocalName);
        foreach (var a in e.Attributes()
            .Where(a => !a.IsNamespaceDeclaration && !(isRoot && a.Name.LocalName == "Signature"))
            .OrderBy(a => a.Name.LocalName, StringComparer.Ordinal))
        {
            w.Write(a.Name.LocalName);
            w.Write(a.Value);
        }
        foreach (var child in e.Elements()) WriteElement(w, child, false);
        w.Write((byte)2);
    }

    private static XElement? Child(XElement parent, string name) => parent.Elements().FirstOrDefault(e => e.Name.LocalName == name);
    private static IEnumerable<XElement> Children(XElement parent, string name) => parent.Elements().Where(e => e.Name.LocalName == name);
    private static ushort ParseIndividual(string? s) => s != null && KnxAddress.TryIndividual(s, out var a) ? a : (ushort)0;
}
