using System.IO;
using System.Net.Sockets;
using System.Text.Json;
using SixSeven.Bus;
using SixSeven.Core;

namespace SixSeven.Host;

/// <summary>
/// The connections that are known: those that the user has set up, and the last ones that were only used. They are in a file of
/// ours, without their passwords. The system keeps these, when the user wants to type them only once.
/// </summary>
internal sealed class Connections(string file, IPasswordVault vault)
{
    /// <summary>So many are remembered of those that nobody has set up.</summary>
    private const int MostUsed = 5;
    private sealed record Secrets(string? Password, string? Code, string? BackboneKey);

    public string Path => file;
    public IPasswordVault Vault => vault;

    /// <summary>The one that was used last is the first. They are read each time: other windows have the same ones.</summary>
    public IReadOnlyList<BusWay> All
    {
        get
        {
            // Whether raw frames are wanted is asked each time, and is no matter of the interface.
            try { return File.Exists(file) ? [.. (JsonSerializer.Deserialize<BusWay[]>(File.ReadAllText(file)) ?? []).Select(w => w with { IsBusMonitor = false })] : []; }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return []; }
        }
    }

    /// <summary>
    /// Whether two are the same entry. Each that the user has set up has a name of its own. The others are told apart by where they
    /// lead. A USB interface is still the same one at another port.
    /// </summary>
    public static bool AreSame(BusWay a, BusWay b) => a.IsKept == b.IsKept && (a.IsKept ? HaveOneName(a, b) : a.IsLike(b) || a.Kind == BusKind.Usb && b.Kind == BusKind.Usb && a.Model == b.Model);
    private static bool HaveOneName(BusWay a, BusWay b) => string.Equals(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);

    /// <summary>The one that is meant when somebody only tells where an interface is: the one that is set up for it, or was used.</summary>
    public BusWay Meant(BusWay way) => All.Where(way.IsLike).OrderByDescending(w => w.IsKept).FirstOrDefault() ?? way;

    /// <summary>It is used now, so it is the first one the next time.</summary>
    public void Use(BusWay way)
    {
        var all = All.ToList();
        foreach (var w in all.Where(w => AreSame(w, way)).ToList())
        {
            all.Remove(w);
            if (w.Secret != way.Secret) Forget(w);
        }
        Write(all.Prepend(way));
    }

    /// <summary>Keeps a connection as the user has set it up.</summary>
    /// <param name="before">The one whose place it takes. Null for a new one.</param>
    /// <param name="withSecrets">Its password and its keys are kept too.</param>
    /// <exception cref="ValueException">Another one has this name.</exception>
    /// <exception cref="IOException">The system does not want to keep the password.</exception>
    public BusWay Keep(BusWay way, BusWay? before, bool withSecrets)
    {
        var all = All.ToList();
        var at = before == null ? -1 : all.FindIndex(w => AreSame(w, before));
        if (all.FindIndex(w => w.IsKept && HaveOneName(w, way)) is >= 0 and var other && other != at) throw new ValueException($"There is a connection with the name {all[other].Name} already.");
        way = Hide(way with { IsKept = true, Secret = at < 0 ? null : all[at].Secret }, withSecrets);
        if (at >= 0) all[at] = way; else all.Insert(0, way);
        // It is in the list now, and need not be there a second time because it was used before.
        foreach (var w in all.Where(w => AreSame(w, way with { IsKept = false })).ToList()) { all.Remove(w); Forget(w); }
        Write(all);
        return way;
    }

    /// <summary>What answers all the same can be chosen again. Only what the user has set up, or was used, is forgotten.</summary>
    public void Remove(BusWay way)
    {
        var all = All.ToList();
        foreach (var w in all.Where(w => AreSame(w, way)).ToList()) { all.Remove(w); Forget(w); }
        Write(all);
    }

    // ------------------------------------------------------------ the passwords

    /// <summary>Gives its password and its keys to the system, or takes them away from there.</summary>
    /// <exception cref="IOException">The system does not want to keep them.</exception>
    public BusWay Hide(BusWay way, bool isKept)
    {
        // The system has them and does not give them now. So they cannot be shown to the user, and nobody wants them to go.
        if (isKept && way is { Secret: not null, IsSecure: false } && !Whole(way).IsSecure) return way;
        if (!isKept || !way.IsSecure) { Forget(way); return way with { Secret = null, WasSecure = way.IsSecure }; }
        var key = way.Secret ?? $"{Guid.NewGuid():N}";
        vault.Write(key, $"Password of the KNX interface {way.Name}", JsonSerializer.Serialize(new Secrets(way.Password, way.Code, way.BackboneKey)));
        return way with { Secret = key };
    }

    /// <summary>The same with its password, when the system has that and gives it.</summary>
    public BusWay Whole(BusWay way)
    {
        if (way.Secret == null) return way;
        try { return vault.Read(way.Secret) is { } text && JsonSerializer.Deserialize<Secrets>(text) is { } s ? way with { Password = s.Password, Code = s.Code, BackboneKey = s.BackboneKey } : way; }
        catch (Exception e) when (e is IOException or JsonException) { Log.Write("Bus", "WARN", $"The password of {way.Name} cannot be read: {e.Message}"); return way; }
    }

    private void Forget(BusWay way)
    {
        if (way.Secret is not { } key) return;
        try { vault.Delete(key); }
        catch (IOException e) { Log.Write("Bus", "WARN", $"The password of {way.Name} stays where it is: {e.Message}"); }
    }

    private void Write(IEnumerable<BusWay> all)
    {
        var some = new List<BusWay>();
        foreach (var w in all) if (w.IsKept || some.Count(s => !s.IsKept) < MostUsed) some.Add(w.WithoutSecrets()); else Forget(w);
        try { Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!); File.WriteAllText(file, JsonSerializer.Serialize(some)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("Bus", "ERROR", e.Message); }
    }
}

/// <summary>Looks for interfaces.</summary>
/// <param name="soFar">Is told on any thread all that have answered by now, each time there is one more.</param>
internal delegate Task<IReadOnlyList<BusChoice>> InterfaceSearch(Action<IReadOnlyList<BusChoice>> soFar, CancellationToken cancel);

/// <summary>
/// The interfaces that one can choose from: the connections that are known, and what is plugged in or answers in the network.
/// What has answered the last time is there until it is known whether it still does.
/// </summary>
/// <param name="search">Gives the search that fits now: a session on another computer looks for them there.</param>
internal sealed class Interfaces(Connections known, Func<InterfaceSearch> search)
{
    public const string None = "None has answered";
    private IReadOnlyList<BusChoice> _found = [];
    private Task _search = Task.CompletedTask;

    public Connections Known => known;
    public bool IsSearching { get; private set; }
    /// <summary>How many have answered.</summary>
    public int Count => _found.Count;
    /// <summary>That it is still looked for them, that none has answered, or why nobody can look. Null when the list tells enough.</summary>
    public string? State { get; private set; }
    /// <summary>Comes on the thread of the window that has begun to search.</summary>
    public event Action? Changed;

    /// <summary>The connections that are known, with what they have told now.</summary>
    public IReadOnlyList<BusChoice> Before => known.All is var all ? [.. all.Select(w => Join(w, Answer(w, all)))] : [];
    /// <summary>Those that have only answered.</summary>
    public IReadOnlyList<BusChoice> Others => known.All is var all && all.Select(w => Answer(w, all)).ToList() is var told ? [.. _found.Where(c => !told.Contains(c) && !all.Any(c.Way.IsLike))] : [];
    public IReadOnlyList<BusChoice> All => [.. Before, .. Others];

    /// <summary>What has answered of one that is known. A USB interface may be at another port now.</summary>
    private BusChoice? Answer(BusWay w, IReadOnlyList<BusWay> all) => _found.FirstOrDefault(c => c.Way.IsLike(w))
        ?? (w.Kind == BusKind.Usb ? _found.FirstOrDefault(c => c.Way.Kind == BusKind.Usb && c.Way.Model == w.Model && !all.Any(c.Way.IsLike)) : null);

    // What the user has set up stays so. The rest is newer than what is remembered.
    private static BusChoice Join(BusWay w, BusChoice? now) => now == null ? BusChoice.Before(w)
        : w.IsKept ? now with { Name = w.Name, About = $"Configured. {now.About}", Way = w with { MaxApdu = now.Way.MaxApdu, Local = now.Way.Local, Path = now.Way.Path } }
        : now with { Way = now.Way with { IsTcp = w.IsTcp || now.Way.IsTcp, User = w.User, Address = w.Address, WasSecure = w.WasSecure, Secret = w.Secret } };

    /// <summary>Whether two are the same line of a list, whatever it tells of itself by now.</summary>
    public static bool AreSame(BusChoice a, BusChoice b) => a.Way.IsKept == b.Way.IsKept && (a.Way.IsKept ? a.Name == b.Name : a.IsLike(b));

    /// <summary>The one that a connection goes through, of a list like <see cref="All"/>.</summary>
    public static BusChoice? Of(IReadOnlyList<BusChoice> all, BusWay way) => all.FirstOrDefault(c => c.Way.IsLike(way) && c.Name == way.Name) ?? all.FirstOrDefault(c => c.Way.IsLike(way));

    /// <summary>Looks for them, unless that is done already. It ends when all had the time to answer.</summary>
    public Task Search() => IsSearching ? _search : _search = Look();

    private async Task Look()
    {
        var (before, isOver) = (_found, false);
        (IsSearching, State) = (true, "Looking for interfaces…");
        Changed?.Invoke();
        // It comes back to the thread of the window with that.
        IProgress<IReadOnlyList<BusChoice>> soFar = new Progress<IReadOnlyList<BusChoice>>(now =>
        {
            if (isOver) return;
            _found = [.. now, .. before.Where(b => !now.Any(b.IsLike))];
            Changed?.Invoke();
        });
        string? why = null;
        try { _found = await Task.Run(() => search()(soFar.Report, CancellationToken.None)); }
        catch (Exception e) when (e is BusException or SocketException) { (_found, why) = ([], e.Message); }
        finally
        {
            (isOver, IsSearching) = (true, false);
            State = why ?? (All.Count == 0 ? None : null);
            Changed?.Invoke();
        }
    }
}
