using System.Configuration;
using System.Runtime.Loader;
using System.Xml.Linq;

namespace SixSeven.Host;

public static partial class Instead
{
    // Framework settings classes initialize their Default instance with Synchronized.
    // .NET's file provider otherwise reads and writes the configuration of the host.
    [InsteadOf(typeof(SettingsBase))]
    public static SettingsBase Synchronized(SettingsBase settings)
    {
        if (settings is ApplicationSettingsBase app && AssemblyLoadContext.GetLoadContext(app.GetType().Assembly)
            is AppLoadContext { SettingsFolder: { } folder })
            AppSettings.Attach(app, folder);
        return SettingsBase.Synchronized(settings);
    }
}

/// <summary>Defaults from the declaring library and saved values from the user's app folder.</summary>
internal sealed class AppSettings(string folder, string config) : SettingsProvider, IApplicationSettingsProvider
{
    public override string ApplicationName { get; set; } = Path.GetFileNameWithoutExtension(config);

    internal static void Attach(ApplicationSettingsBase settings, string folder)
    {
        var properties = settings.Properties.Cast<SettingsProperty>()
            .Where(p => p.Provider?.GetType() == typeof(LocalFileSettingsProvider)).ToList();
        if (properties.Count == 0) return;
        var provider = new AppSettings(folder, settings.GetType().Assembly.Location + ".config");
        provider.Initialize(nameof(AppSettings), null);
        foreach (var existing in properties.Select(p => p.Provider!.Name).Distinct())
            settings.Providers.Remove(existing);
        settings.Providers.Add(provider);
        foreach (var p in properties) p.Provider = provider;
    }

    private static bool User(SettingsProperty p) => p.Attributes[typeof(UserScopedSettingAttribute)] != null;

    private string FileOf(SettingsContext context)
    {
        var key = $"{context["GroupName"]}\n{context["SettingsKey"]}";
        var id = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key));
        return Path.Combine(folder, Convert.ToHexString(id) + ".xml");
    }

    private static XElement? Read(string file)
    {
        if (!File.Exists(file)) return null;
        try { return XElement.Load(file); }
        catch (System.Xml.XmlException e) { Log.Write("Settings", "WARN", $"Cannot read {file}: {e.Message}"); return null; }
    }

    private static XElement? Value(XElement? group, string name) =>
        group?.Elements("setting").FirstOrDefault(e => (string?)e.Attribute("name") == name)?.Element("value");

    public override SettingsPropertyValueCollection GetPropertyValues(SettingsContext context, SettingsPropertyCollection properties)
    {
        var saved = Read(FileOf(context));
        var defaults = Read(config);
        var result = new SettingsPropertyValueCollection();
        foreach (SettingsProperty p in properties)
        {
            var group = defaults?.Element(User(p) ? "userSettings" : "applicationSettings")?.Elements()
                .FirstOrDefault(e => e.Name.LocalName == (string?)context["GroupName"]);
            var value = (User(p) ? Value(saved, p.Name) : null) ?? Value(group, p.Name);
            var item = new SettingsPropertyValue(p);
            if (value != null)
                item.SerializedValue = p.SerializeAs == SettingsSerializeAs.Xml && value.HasElements
                    ? string.Concat(value.Nodes().Select(n => n.ToString(SaveOptions.DisableFormatting))) : value.Value;
            item.IsDirty = false;
            result.Add(item);
        }
        return result;
    }

    public override void SetPropertyValues(SettingsContext context, SettingsPropertyValueCollection values)
    {
        var changed = values.Cast<SettingsPropertyValue>().Where(v => User(v.Property) && v.IsDirty).ToList();
        if (changed.Count == 0) return;
        var path = FileOf(context);
        Directory.CreateDirectory(folder);
        var root = Read(path) ?? new XElement("settings");
        foreach (var item in changed)
        {
            Value(root, item.Name)?.Parent?.Remove();
            if (item.SerializedValue is { } data)
                root.Add(new XElement("setting", new XAttribute("name", item.Name),
                    new XElement("value", data is byte[] bytes ? Convert.ToBase64String(bytes) : data)));
        }
        var temp = path + "." + Guid.NewGuid().ToString("N");
        try { root.Save(temp); File.Move(temp, path, true); }
        finally { File.Delete(temp); }
        foreach (var item in changed) item.IsDirty = false;
    }

    public void Reset(SettingsContext context)
    {
        if (Directory.Exists(folder)) File.Delete(FileOf(context));
    }
    // This profile is shared across upgrades. There is no separate previous version.
    public void Upgrade(SettingsContext context, SettingsPropertyCollection properties) { }
    public SettingsPropertyValue GetPreviousVersion(SettingsContext context, SettingsProperty property) => new(property);
}
