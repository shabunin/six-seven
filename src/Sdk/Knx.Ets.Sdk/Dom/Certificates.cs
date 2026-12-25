using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace Knx.Ets.Sdk.Project
{
    public sealed partial class Certificate
    {
        // The file has only what is in the code, and nobody could scan it again from there.
        private static readonly ConditionalWeakTable<XElement, string> Codes = [];
        internal void Came(string code) => Codes.AddOrUpdate(Xml, code);
        internal override string? Key(string name) => name == "serialNumber" ? Read("SerialNumber") : base.Key(name);

        /// <summary>The code as it was read from the device, for as long as the project stays open; then it is not known any more.</summary>
        public string? RawData => Codes.TryGetValue(Xml, out var code) ? code : null;
        public string? Password => Read("Password");
        public Device? Device => Parent.Installations.Of<Installation>().SelectMany(i => i.AllDevices.Of<Device>()).FirstOrDefault(d => Read("SerialNumber") is { Length: > 0 } s && d.Read("SerialNumber") == s);
        public override string ToString() => Convert.ToHexString(SerialNumber ?? []);
    }

    public sealed partial class CertificateCollection
    {
        /// <param name="key">The code of the device as it is printed on it: the serial number and the key in 36 letters and digits, in groups or without.</param>
        public Certificate Add(string key)
        {
            ArgumentNullException.ThrowIfNull(key);
            var (serial, secret) = Parse(key);
            return Edit("CertificateCollection.Add", () =>
            {
                var (number, value) = (Convert.ToBase64String(serial), Convert.ToBase64String(secret));
                var certificate = this.Of<Certificate>().FirstOrDefault(c => c.Read("SerialNumber") == number)
                    ?? Append<Certificate>(new XElement(Xml.Name.Namespace + "DeviceCertificate", new XAttribute("SerialNumber", number), new XAttribute("FDSK", value)));
                // The same device with another key: the last one counts.
                if (certificate.Read("FDSK") != value) certificate.Xml.SetAttributeValue("FDSK", value);
                certificate.Came(key);
                return certificate;
            });
        }

        /// <summary>Six bytes of the serial number, sixteen of the key and four bits to check them, in base 32. What the four bits are made with is not known here, so they are not looked at.</summary>
        internal static (byte[] Serial, byte[] Key) Parse(string code)
        {
            const string Digits = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
            var letters = code.Where(c => !char.IsWhiteSpace(c) && c is not '-').Select(char.ToUpperInvariant).ToList();
            if (letters.Count != 36 || letters.Exists(c => !Digits.Contains(c))) throw new FormatException("This is no certificate of a KNX device: it has 36 letters and digits from 2 to 7.");
            var bytes = new byte[22];
            for (var bit = 0; bit < bytes.Length * 8; bit++)
                if ((Digits.IndexOf(letters[bit / 5]) >> 4 - bit % 5 & 1) != 0) bytes[bit / 8] |= (byte)(0x80 >> bit % 8);
            return (bytes[..6], bytes[6..]);
        }
    }
}
