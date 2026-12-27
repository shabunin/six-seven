using System.Globalization;
using System.Xml.Linq;
using Knx.Ets.Sdk;
using Knx.Ets.Sdk.Project;
using SixSeven.Bus;
using SixSeven.Core;

namespace SixSeven.Scripting;

/// <summary>What the public types of the SDK do not have. It is all in one place, and the rest works without it.</summary>
internal static class Inside
{
    /// <summary>The connection to the bus of the program that has opened the project. It has the keys of the project as they are now, also when a script has just changed them and its step is not over yet.</summary>
    public static IBusStation? Bus(Project p)
    {
        p.Model.File.Keys.Update();
        return p.Root.Host?.Bus;
    }
    /// <summary>The file that the project was opened from.</summary>
    public static string? PathOf(Project p) => p.Model.File.Path;
    /// <summary>The key that the devices of the project ask for, when it has one.</summary>
    public static uint? Key(Installation i) => uint.TryParse(i.Read("BCUKey"), NumberStyles.None, CultureInfo.InvariantCulture, out var k) && k != uint.MaxValue ? k : null;
    public static BusValues Values(Project p) => new(p.Model.File.Master);
    public static async Task<DeviceReport> Report(Project p, BusDevice device, bool isWithGroups, CancellationToken cancel) => await DeviceReader.Report(p.Model.File, device, isWithGroups, null, cancel);
    public static DeviceReader Reader(Project p, BusDevice device, ushort mask) => new(p.Model.File.Master, device, mask);
    public static DeviceJob Compare(Device d) => Job(d, DeviceTask.Compare);
    /// <exception cref="DownloadException">This cannot be done with the device, with the reason.</exception>
    public static DeviceJob Job(Device d, DeviceTask task, ushort? from = null) => new(d.Model.File, d.Xml, task, from);
    public static bool IsCoupler(Device d) => FilterTable.IsCoupler(d.Model.File, d.Xml);
    /// <summary>One of the marks that tell what of a device was loaded.</summary>
    public static bool Has(Device d, string mark) => (string?)d.Xml.Attribute(mark) is "true" or "1";
    /// <summary>Who it is for the project, to compare that with who answers at its address.</summary>
    public static DeviceIdentity Identity(Device d) => DeviceIdentity.Of(d.Model.File, d.Xml);
    /// <summary>Notes that nothing is loaded in it any more: it was reset.</summary>
    public static void NoteReset(Device d) => DeviceJob.NoteReset(d.Model.File, d.Xml);
    /// <summary>The project wants it to be secured.</summary>
    public static bool IsSecure(Device d) => SecurityPlan.Of(d.Model.File, d.Xml).IsSecure;
    public static byte[]? ToolKey(Device d) => SecurityPlan.Of(d.Model.File, d.Xml).ToolKey;
    public static bool HasCertificate(Device d) => SecurityPlan.Of(d.Model.File, d.Xml).Fdsk != null;
    /// <summary>A product that a project has. The lists of the project know a new one only after the step that brings it.</summary>
    public static Knx.Ets.Sdk.Product.CatalogItem? Product(Project p, string id) => p.Model.Find(id) as Knx.Ets.Sdk.Product.CatalogItem;
    public static void Import(Project p, CatalogEntry entry)
    {
        using var db = ProductDatabase.Open(entry.File);
        p.Model.File.Import(db.Archive, entry.Id);
    }
    public static bool IsThere(Device d) => d.Xml.Document != null;
    /// <summary>It gets its settings for IP from the project.</summary>
    public static bool HasIp(Device d) => IpSettings.IsFor(d.Model.File, d.Xml);

    // ------------------------------------------------------------ scripts in the project

    public static IReadOnlyList<ProjectScript> Scripts(Project p) => ProjectScripts.In(p.Model.File);
    /// <param name="was">What the script was called until now, when that is another name.</param>
    public static void Keep(Project p, string step, ProjectScript script, string? was = null) => p.Model.Edit(step, () => ProjectScripts.Put(p.Model.File, script, was));
    public static void Drop(Project p, string step, string name) => p.Model.Edit(step, () => ProjectScripts.Remove(p.Model.File, name));
    public static IDisposable WatchScripts(Project p, Action changed) => new Watch(p.Model.File.History, changed);

    private sealed class Watch : IDisposable
    {
        private readonly History _history;
        private readonly Action _changed;
        public Watch(History history, Action changed) { (_history, _changed) = (history, changed); history.Edited += Edited; }
        private void Edited(XObject x, XElement? around, XObjectChange change) { if (ProjectScripts.IsTouched(x, around)) _changed(); }
        public void Dispose() => _history.Edited -= Edited;
    }

    public static string MaskName(Project p, ushort mask) => DeviceReader.NameOf(p.Model.File.Master, mask);
}
