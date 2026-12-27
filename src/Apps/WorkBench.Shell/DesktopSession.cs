using System.Text.Json;
using System.Windows;
using WorkPage = SixSeven.Host.ProjectView.WorkPage;

namespace SixSeven.Host;

// The desktop session is local UI state. It contains paths and the names of sessions, never project content or bus settings.
public sealed partial class MainWindow
{
    /// <param name="Files">What the projects are known by, see <see cref="ProjectView.Known"/>.</param>
    /// <param name="Windows">Only when there were several. The first one was used last.</param>
    /// <param name="Sessions">The sessions that some of the projects were in.</param>
    private sealed record DesktopSession(string[] Files, string? Active, DesktopWindow[]? Windows = null, Dictionary<string, SessionThen>? Sessions = null);
    /// <param name="Active">The tab that was seen, by its place among them.</param>
    private sealed record DesktopWindow(WindowPlacement? Place, DesktopTab[] Tabs, int Active);
    /// <param name="View">Which view of the project it is, in the order in which they are written down.</param>
    private sealed record DesktopTab(string File, int View);
    private string SessionFile => Path.Combine(Path.GetDirectoryName(_windowFile)!, "desktop-session.json");

    internal void RestorePrevious()
    {
        Desk.KeepsSession = true;
        if (!Preferences.Current.ReopenLast || Current.Model != null || !File.Exists(SessionFile)) return;
        try
        {
            var state = JsonSerializer.Deserialize<DesktopSession>(File.ReadAllText(SessionFile));
            if (state?.Files == null) return;
            int missing = 0;
            foreach (var file in state.Files) if (string.IsNullOrWhiteSpace(file) || !Reopen(file, state.Sessions?.GetValueOrDefault(file))) missing++;
            if (state.Active != null && _tabs.FirstOrDefault(t => t.Known is { } known && ProjectView.IsSamePath(known, state.Active)) is { } tab) Switch(tab);
            if (state.Windows is { Length: > 1 } windows) Spread(windows);
            // This window may have gone, when nothing of what it had is there any more.
            if (missing > 0) Desk.Windows[0].Current.Word.Text = missing == 1 ? "1 project could not be restored." : $"{missing} projects could not be restored.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            Current.Word.Text = "The previous session could not be read.";
        }
    }

    /// <summary>Opens a project again. What was in a session goes back there, for the file may be older.</summary>
    private bool Reopen(string file, SessionThen? session)
    {
        if (session != null)
            try
            {
                // Nobody wants to wait for another computer now. It may be off.
                if (Core.Sessions.SessionStore.ComputerOf(session.Name) != null) { Current.OfferToGoBack(session.Name); return true; }
                if (Current.Sessions.Find(session.Name) is { } now && session.IsThis(now, file)) return Current.Attach(session.Name);
            }
            // There is the file. When it is opened, one hears of the session too.
            catch (Exception e) when (ValueLine.IsRefusal(e) || e is IOException or UnauthorizedAccessException or InvalidDataException) { Log.Write("Session", "WARN", $"{session.Name}: {e.Message}"); }
        return Path.IsPathFullyQualified(file) && file.EndsWith(".knxproj", StringComparison.OrdinalIgnoreCase) && File.Exists(file) && Open(file);
    }

    /// <summary>Puts the tabs into the windows that they were in. All projects are open in this window already.</summary>
    private void Spread(DesktopWindow[] windows)
    {
        // The views are counted before any of them moves.
        var views = _tabs.Where(t => t.Known != null).SelectMany(t => t.Work.Select((page, i) => ((t.Known!, i), page))).ToDictionary(p => p.Item1, p => p.page);
        WorkPage? Take(DesktopTab? t) => t is { File: { } file } && views.Remove((file, t.View), out var page) ? page : null;
        var there = new List<MainWindow>();
        for (var i = 0; i < windows.Length; i++)
        {
            var (place, tabs, active) = (windows[i]?.Place, windows[i]?.Tabs ?? [], windows[i]?.Active ?? 0);
            var pages = tabs.Select(t => (Page: Take(t), IsActive: t == tabs.ElementAtOrDefault(active))).Where(t => t.Page != null).ToList();
            if (pages.Count == 0) continue;
            var window = this;
            if (i > 0)
            {
                window = new(Desk, _windowFile);
                place?.Apply(window);
                window.Show();
            }
            var at = 0;
            foreach (var (page, _) in pages) if (Move(page!, window, at)) at++;
            // A project that is in two windows has got new views in the second one.
            if (pages.FindIndex(p => p.IsActive) is >= 0 and var seen && window.Strip.ElementAtOrDefault(seen) is { } chosen) window.Choose(chosen);
            there.Add(window);
        }
        // The one that was used last comes to the front.
        for (var i = there.Count - 1; i >= 0; i--) if (there[i].IsVisible) there[i].Activate();
    }

    /// <summary>The folder with the apps that come with the program.</summary>
    internal static string OwnApps { get; } = Path.Combine(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), "apps");

    /// <summary>Loads the apps that come with the program, and those that the user has installed. One that cannot be loaded is told in the messages.</summary>
    /// <param name="hasInstalled">Without it there are only those that come with the program.</param>
    internal void LoadApps(bool hasInstalled = true)
    {
        if (Directory.Exists(OwnApps)) foreach (var path in Directory.GetFiles(OwnApps, "*.etsapp").Order(StringComparer.Ordinal)) Current.Add(path);
        if (!hasInstalled) return;
        foreach (var path in Preferences.Current.Apps.ToArray())
            if (File.Exists(path) || Directory.Exists(path)) Current.Add(path);
            else Log.Write("Apps", "WARN", $"{path} no longer exists");
    }

    private static DesktopWindow Noted(WindowsLeft left, WindowsLeft.One window)
    {
        var tabs = window.Tabs.Select(t => (Tab: t, Where: left.Where(t))).Where(t => t.Where != null).ToArray();
        return new(window.Place, [.. tabs.Select(t => new DesktopTab(t.Where!.Value.File, t.Where.Value.View))], Math.Max(0, Array.FindIndex(tabs, t => t.Tab == window.Active)));
    }

    private void SaveSession(ProjectView[] order, ProjectView active)
    {
        if (!Desk.KeepsSession) return;
        try
        {
            // The windows are closed one after the other, and all of their projects are opened again.
            var files = order.Select(t => t.ClosedFile).OfType<string>().ToArray();
            var all = Desk.Left.Concat(files).ToArray();
            if (Desk.Leaving != null) Desk.Left.AddRange(files);
            Desk.LeftActive ??= active.ClosedFile;
            var sessions = Desk.InSessions.Where(s => all.Contains(s.Key)).ToDictionary();
            var state = new DesktopSession(all, Desk.LeftActive ?? all.FirstOrDefault(), Desk.Leaving is { Windows.Length: > 1 } left ? [.. left.Windows.Select(w => Noted(left, w)).Where(w => w.Tabs.Length > 0)] : null, sessions.Count > 0 ? sessions : null);
            if (Desk.Leaving == null) Desk.LeftActive = null;
            Directory.CreateDirectory(Path.GetDirectoryName(SessionFile)!);
            var temp = SessionFile + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(state));
            File.Move(temp, SessionFile, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Write("Workbench", "WARN", e.Message);
        }
    }
}
