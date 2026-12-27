using System.Text.Json;
using System.Text.Json.Serialization;

namespace SixSeven.Host;

/// <summary>What the user has set for the workplace itself. It is kept in one file beside the settings of the apps.</summary>
internal sealed class Preferences
{
    /// <summary>The settings of the window that was opened last.</summary>
    public static Preferences Current { get; private set; } = new();

    /// <summary>Ask before several things are deleted at once.</summary>
    public bool WarnOnDelete { get; set; } = true;
    /// <summary>Show the names of the main and the middle group in the column of what an object is linked with.</summary>
    public bool ShowGroupsOfLinks { get; set; }
    /// <summary>Open the project again that was open last.</summary>
    public bool ReopenLast { get; set; } = true;
    /// <summary>Find a device by its serial number first, when the project has it, and ask for the button only if that does not work.</summary>
    public bool UseSerialNumbers { get; set; }
    /// <summary>Keep a copy of changes that are not saved, every so many minutes.</summary>
    public bool KeepUnsaved { get; set; } = true;
    public int KeepEvery { get; set; } = 2;
    /// <summary>Ask before the signature of ETS is lost with saving.</summary>
    public bool WarnOnSignature { get; set; } = true;
    /// <summary>Keep what a project file was before it is saved.</summary>
    public bool KeepRestorePoints { get; set; } = true;
    public int RestorePoints { get; set; } = 8;
    /// <summary>The folder of the archive; empty for the usual one.</summary>
    public string ArchiveFolder { get; set; } = "";
    /// <summary>Put a project into the archive again each time it is closed, when it is there already.</summary>
    public bool ArchiveOnClose { get; set; } = true;
    public int ArchiveVersions { get; set; } = 10;
    /// <summary>The columns that the user wants to see, for each table by its title. A table that is not here has the usual ones.</summary>
    public Dictionary<string, string[]> Columns { get; set; } = [];
    /// <summary>How the projects in the overview are sorted: by "Name", when they were "Modified", or as they were used last.</summary>
    public string ProjectOrder { get; set; } = "";
    /// <summary>Show the projects as a list, and not as cards.</summary>
    public bool ProjectRows { get; set; }

    /// <summary>The theme, by its name in the program. Empty for the usual one.</summary>
    public string Theme { get; set; } = "";
    /// <summary>Empty for light, "dark", or "system" for what the system has.</summary>
    public string Shade { get; set; } = "";
    /// <summary>The colour that stands out, as #RRGGBB. Empty for that of the theme.</summary>
    public string Accent { get; set; } = "";
    /// <summary>The fonts for the interface and for code. Empty for the usual ones.</summary>
    public string Font { get; set; } = "";
    public string CodeFont { get; set; } = "";
    /// <summary>How large the text is: "small", empty for normal, or "large".</summary>
    public string TextSize { get; set; } = "";
    /// <summary>The apps that stay light when the program is dark.</summary>
    public List<string> LightApps { get; set; } = [];

    /// <summary>The computers with sessions that the user has gone to, the last one first.</summary>
    public List<string> Computers { get; set; } = [];

    /// <summary>The files of the apps that the user has installed. They are loaded when the program starts.</summary>
    public List<string> Apps { get; set; } = [];

    /// <summary>Only listen to the bus, and send nothing.</summary>
    public bool ListenOnly { get; set; }
    /// <summary>What the monitor writes for the time of a telegram: "Time", "Date", or how long it is since the "First" one or the one "Before".</summary>
    public string MonitorTime { get; set; } = "Time";
    /// <summary>Show what each byte of the chosen telegram means. Null for wherever there is room for it.</summary>
    public bool? MonitorDetails { get; set; }
    /// <summary>Ask before the monitor is emptied.</summary>
    public bool WarnOnClear { get; set; } = true;
    /// <summary>The folder where all that is heard is written down as it comes; empty for nothing.</summary>
    public string RecordFolder { get; set; } = "";
    /// <summary>The colours that the user has chosen for telegrams of a kind, empty for none. A kind that is not here has its usual one.</summary>
    public Dictionary<string, string> MonitorColours { get; set; } = [];

    [JsonIgnore] internal static bool ShowsGroups => Current.ShowGroupsOfLinks;

    private string? _file;
    private static readonly JsonSerializerOptions Look = new() { WriteIndented = true };

    /// <summary>Reads the settings in a folder. What cannot be read is as if it was never set.</summary>
    internal static Preferences Load(string folder)
    {
        var file = Path.Combine(folder, "workbench.json");
        if (Current._file == file) return Current;
        Preferences? read = null;
        try { if (File.Exists(file)) read = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(file)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Write("Settings", "WARN", $"{file} cannot be read: {e.Message}");
        }
        Current = read ?? new();
        Current._file = file;
        Current.Columns ??= [];
        Current.Apps ??= [];
        Current.Computers ??= [];
        Current.MonitorColours ??= [];
        Current.LightApps ??= [];
        (Current.Theme, Current.Shade, Current.Accent) = (Current.Theme ?? "", Current.Shade ?? "", Current.Accent ?? "");
        // Three themes were one in three colours. Now it is one, and its accent makes the difference.
        if (Current.Theme is "harbour-blue" or "harbour-olive" or "harbour-silver")
            (Current.Theme, Current.Accent) = ("harbour", Current.Theme switch { "harbour-olive" => "#66753F", "harbour-silver" => "#5F6080", _ => "" });
        (Current.Font, Current.CodeFont, Current.TextSize) = (Current.Font ?? "", Current.CodeFont ?? "", Current.TextSize ?? "");
        Current.KeepEvery = Math.Clamp(Current.KeepEvery, 1, 60);
        Current.RestorePoints = Math.Clamp(Current.RestorePoints, 1, 100);
        Current.ArchiveVersions = Math.Clamp(Current.ArchiveVersions, 1, 100);
        return Current;
    }

    /// <summary>Told after the settings were changed.</summary>
    internal event Action? Changed;

    internal void Save()
    {
        if (_file != null)
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
                File.WriteAllText(_file, JsonSerializer.Serialize(this, Look));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Write("Settings", "WARN", $"{_file} cannot be written: {e.Message}");
            }
        Changed?.Invoke();
    }

    /// <summary>The columns of a table that are seen now.</summary>
    internal Column[] Shown(ColumnSet table)
    {
        if (!Columns.TryGetValue(table.Title, out var wanted)) return Usual(table);
        Column[] some = [.. table.Columns.Where(c => wanted.Contains(c.Property))];
        return some.Length > 0 ? some : Usual(table);
    }

    private static Column[] Usual(ColumnSet table) => [.. table.Columns.Where(c => !c.IsExtra)];

    /// <summary>Shows a column or hides it. The last one stays.</summary>
    internal void Show(ColumnSet table, Column column, bool isShown)
    {
        var now = Shown(table).Select(c => c.Property).ToHashSet();
        if (isShown) now.Add(column.Property); else now.Remove(column.Property);
        if (now.Count == 0) return;
        Columns[table.Title] = [.. table.Columns.Select(c => c.Property).Where(now.Contains)];
        Save();
    }

    /// <summary>Gives a table its usual columns again.</summary>
    internal void Reset(ColumnSet table) { if (Columns.Remove(table.Title)) Save(); }
}
