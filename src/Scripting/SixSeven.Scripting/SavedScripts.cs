using Knx.Ets.Sdk.Project;
using SixSeven.Core;
using SixSeven.Scripting.Binding;

namespace SixSeven.Scripting;

/// <summary>Where a script is kept.</summary>
public enum ScriptPlace
{
    /// <summary>In a folder of the user, for all projects.</summary>
    Global,
    /// <summary>In the project. It goes with its file, and all who work on the project have it.</summary>
    Project,
    /// <summary>It comes with the program.</summary>
    Sample,
}

/// <summary>
/// All scripts that can be used in a project: those that are kept in it, those of the user, and the samples. A name may say
/// itself where the script is: "project:rooms", or "global:rooms" for the other two.
/// </summary>
/// <param name="project">Without it there are only those of the user, and the samples.</param>
/// <param name="library">The scripts of the user, and the samples. Without it there are only those of the project.</param>
public sealed class SavedScripts(Project? project, ScriptLibrary? library)
{
    public const string InProject = "project:", InGlobal = "global:";

    /// <summary>Where a script has to be by its name, null when that does not tell; and the name without that.</summary>
    public static (ScriptPlace? Place, string Name) Read(string name)
    {
        name = ScriptLibrary.Bare(name.Trim());
        foreach (var (word, place) in new[] { (InProject, ScriptPlace.Project), (InGlobal, ScriptPlace.Global) })
            if (name.StartsWith(word, StringComparison.OrdinalIgnoreCase)) return (place, ScriptLibrary.Bare(name[word.Length..].Trim()));
        return (null, name);
    }

    /// <summary>Those of the project, those of the user, and the samples.</summary>
    public IReadOnlyList<SavedScript> All() => [.. OfProject(), .. library?.All() ?? []];

    private IEnumerable<SavedScript> OfProject() => (project == null ? [] : Inside.Scripts(project)).Select(s => new SavedScript(s.Name, s.Code, ScriptPlace.Project, null, s.Changed) { Thing = s.Data });

    /// <summary>The one that is kept at a place under a name. Samples are with those of the user, who may put their own in the place of one.</summary>
    public SavedScript? At(ScriptPlace place, string name) => place == ScriptPlace.Project ? OfProject().FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) : library?.Find(name);

    /// <summary>The one with a <see cref="SavedScript.Key"/>.</summary>
    public SavedScript? At(string key) => Read(key) is var (place, name) ? At(place ?? ScriptPlace.Global, name) : null;

    /// <summary>The script that is meant with a name.</summary>
    /// <param name="asker">
    /// Where the script is kept that asks for it. One of the project looks there first. One of the user never gets one of the
    /// project unless it names the place: a project may come from anybody. Null for who is at neither place.
    /// </param>
    /// <exception cref="ScriptMistake">There is one at each place, and nothing tells which is meant.</exception>
    public SavedScript? Find(string name, ScriptPlace? asker = null)
    {
        (var place, name) = Read(name);
        place ??= asker is ScriptPlace.Global or ScriptPlace.Sample ? ScriptPlace.Global : null;
        if (place is { } there) return At(there, name);
        var (own, global) = (At(ScriptPlace.Project, name), At(ScriptPlace.Global, name));
        if (own == null) return global;
        return asker == ScriptPlace.Project || global is null or { IsSample: true } ? own
            : throw new ScriptMistake($"There are two scripts \"{own.Name}\", one in the project and a global one. Say which one is meant: \"{InProject}{own.Name}\" or \"{InGlobal}{global.Name}\".");
    }

    /// <summary>Keeps a script under a name. In a project that is a step that can be undone.</summary>
    /// <param name="replace">Whether another one with this name at that place may be written over.</param>
    /// <param name="was">The one of that place that gets this name and this code. Null for a new one.</param>
    public SavedScript Save(ScriptPlace place, string name, string code, bool replace, SavedScript? was = null)
    {
        if (place != ScriptPlace.Project)
        {
            if (was != null && was.Name != name) name = Library.Rename(was.Name, name).Name;
            return Library.Save(name, code, replace || was != null);
        }
        name = ScriptLibrary.Checked(name);
        var there = At(place, name);
        var before = was == null ? there : Known(was);
        if (there != null && (was == null ? !replace && there.Code != code : !there.Is(before!))) throw new ScriptMistake($"There is a script \"{there.Name}\" already in the project.");
        // Capital letters make no other script.
        if (was == null && before != null) name = before.Name;
        if (before?.Code == code && before.Name == name) return before;
        Inside.Keep(Its, before == null ? $"Add script “{name}”" : before.Name == name ? $"Change script “{name}”" : $"Rename script “{before.Name}” to “{name}”", new(name, code, DateTime.UtcNow), before?.Name);
        return At(place, name)!;
    }

    public void Delete(SavedScript script)
    {
        if (script.Place != ScriptPlace.Project) { Library.Delete(script.Name); return; }
        var s = Known(script);
        Inside.Drop(Its, $"Delete script “{s.Name}”", s.Name);
    }

    /// <summary>Gives a script another name, and the same one in its header when that has a name.</summary>
    public SavedScript Rename(SavedScript script, string to)
    {
        var s = Known(script);
        to = to.Trim();
        return ScriptHeader.NameIn(s.Code) is not var (at, length) ? Save(s.Place, to, s.Code, false, s)
            : to.Length == 0 ? throw new ScriptMistake("A script needs a name.") : Save(s.Place, ScriptLibrary.NameFor(to), $"{s.Code[..at]}{to}{s.Code[(at + length)..]}", false, s);
    }

    /// <summary>Tells when the scripts of the project may be others than before, whoever has changed them: also with undo, or somebody else in a session.</summary>
    /// <param name="changed">It is called in the middle of the change, so the scripts can only be looked at after that.</param>
    /// <returns>Ends it.</returns>
    public IDisposable Watch(Action changed) => Inside.WatchScripts(Its, changed);

    private Project Its => project ?? throw new ScriptMistake("There is no project here that could keep scripts.");
    private ScriptLibrary Library => library ?? throw new ScriptMistake("There is no place for global scripts here.");
    /// <summary>A script as it is now.</summary>
    private SavedScript Known(SavedScript s) => All().FirstOrDefault(o => o.Is(s)) ?? throw new ScriptMistake($"There is no script \"{s.Name}\" {(s.Place == ScriptPlace.Project ? "in the project " : "")}any more.");
}
