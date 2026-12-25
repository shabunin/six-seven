using System.Diagnostics;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace SixSeven.Core.Sessions;

/// <summary>
/// Sessions for agents, which come to a file and not to a session. When somebody has the file open they come there, and else a
/// session is begun in the background. One file never gets two sessions.
/// </summary>
public sealed partial class SessionStore
{
    /// <summary>So long a session may take to open a file, and a window to begin a session.</summary>
    private static readonly TimeSpan MostOpening = TimeSpan.FromMinutes(2);

    private static bool IsSame(string a, string b) => string.Equals(a, b, OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

    /// <summary>The file itself, when there are links on the way to it. So a file has one name here, and not several.</summary>
    public static string RealPath(string path)
    {
        path = Path.GetFullPath(path);
        for (var n = 0; n < 20; n++)
        {
            string? to = null;
            var link = path;
            // Up to the root, which is never a link: Windows says of C:\ that there is no such file.
            for (; Path.GetDirectoryName(link) is { } above; link = above) if ((to = TargetOf(link)) != null) break;
            if (to == null) return path;
            path = Path.GetFullPath(to + path[link.Length..]);
        }
        return path;
    }

    /// <summary>Where a link leads in the end. Null for what is no link, and for what the system does not tell about.</summary>
    private static string? TargetOf(string path)
    {
        try { return File.Exists(path) || Directory.Exists(path) ? File.ResolveLinkTarget(path, true)?.FullName : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The session that has a project file, also when it was interrupted. Null when there is none.</summary>
    public SessionInfo? WithFile(string path)
    {
        path = RealPath(path);
        return All().FirstOrDefault(i => i.Path != null && IsSame(RealPath(i.Path), path));
    }

    /// <summary>Those that agents have begun, and that have something in them that waits for a person: changes that are not saved, or proposals and drafts. No person is in them.</summary>
    public IReadOnlyList<SessionInfo> Left() => [.. All().Where(i => i.IsBackground && (i.IsChanged || i.Waiting > 0) && i.People.All(p => p.IsAgent))];

    /// <summary>
    /// A session for a file: the one that has it, or the one that a window makes of it that has it open, or a new one in the
    /// background. That opens the file itself.
    /// </summary>
    /// <returns>Its name.</returns>
    /// <exception cref="PasswordException">The file needs a password, or another one.</exception>
    /// <exception cref="IOException">The file cannot be opened.</exception>
    public string SessionFor(string path, string? password = null, CancellationToken cancel = default)
    {
        path = RealPath(path);
        using var alone = Alone(cancel);
        if (WithFile(path) is { } there) return there.Name;
        if (AskWindow(path, cancel) is { } name) return name;
        if (!File.Exists(path)) throw new FileNotFoundException($"There is no file {path}.");
        return BeginAlone(Path.GetFileNameWithoutExtension(path), password != null, Message.Of(Say.Open, w => { w.Write(Message.Version); w.Write(path); w.WriteOptional(password); }), cancel);
    }

    /// <summary>A session in the background with a new project. It has no file before somebody saves it. What is given here is as in <see cref="KnxProject.Create"/>.</summary>
    /// <returns>Its name.</returns>
    public string SessionForNew(string project, byte[] master, string style, string backbone, string? line, CancellationToken cancel = default)
    {
        using var alone = Alone(cancel);
        return BeginAlone(project, false, Message.Of(Say.Make, w => { w.Write(Message.Version); w.Write(project); w.Write(style); w.Write(backbone); w.WriteOptional(line); w.WriteData(master); }), cancel);
    }

    private string BeginAlone(string project, bool hasPassword, Message what, CancellationToken cancel)
    {
        var name = NameFor(project);
        using var line = Begin(name, cancel);
        using var stop = cancel.Register(line.Dispose);
        line.Send(what);
        var answer = line.Answer(MostOpening);
        cancel.ThrowIfCancellationRequested();
        switch (answer?.Kind)
        {
            case Say.Opened: return name;
            case Say.Key: throw new PasswordException(hasPassword);
            case Say.No: throw new IOException(answer.Open().ReadString());
            default: throw new IOException($"The session {name} does not answer.");
        }
    }

    /// <summary>While this is held nobody else begins a session for a file here.</summary>
    private FileStream Alone(CancellationToken cancel)
    {
        Prepare();
        for (var time = Stopwatch.StartNew(); ; Thread.Sleep(50))
            try { return new(Path.Combine(Folder, "opening"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (time.Elapsed < MostOpening) { cancel.ThrowIfCancellationRequested(); }
    }

    // ------------------------------------------------------------ files that are open in a window without a session

    private string WindowOf(string path) => PlaceOf("file-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(OperatingSystem.IsLinux() ? path : path.ToLowerInvariant())))[..16], "window");

    /// <summary>
    /// A window has a project file open that is in no session. As long as this is there, somebody who wants to work on the same
    /// file gets a session of it from there, with all that is not saved yet.
    /// </summary>
    /// <param name="begin">Begins the session and gives its name. It is called on any thread, once for each who asks.</param>
    /// <returns>Null when another window has the same file open. That one is asked then.</returns>
    public IDisposable? Offer(string path, Func<Task<string>> begin)
    {
        Prepare();
        var place = WindowOf(RealPath(path));
        if (To(place) is { } other) { other.Dispose(); return null; }
        File.Delete(place);
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try { socket.Bind(new UnixDomainSocketEndPoint(place)); socket.Listen(); }
        catch { socket.Dispose(); throw; }
        return new Offered(socket, place, begin);
    }

    private sealed class Offered : IDisposable
    {
        private readonly Socket _socket;
        private readonly string _place;
        private int _isOver;

        public Offered(Socket socket, string place, Func<Task<string>> begin)
        {
            (_socket, _place) = (socket, place);
            _ = Task.Run(async () =>
            {
                try { while (true) _ = Answer(Line.Of(await socket.AcceptAsync()), begin); }
                catch (Exception e) when (e is SocketException or ObjectDisposedException or OperationCanceledException) { }
            });
        }

        private static async Task Answer(Line line, Func<Task<string>> begin)
        {
            if (await line.Read() is { Kind: Say.Open } m)
                try
                {
                    int version;
                    using (var r = m.Open()) version = r.ReadInt32();
                    if (version != Message.Version) throw new IOException("The project is open in another version of the program. Close it there first.");
                    var name = await begin();
                    line.Send(Message.Of(Say.Opened, w => w.Write(name)));
                }
                catch (Exception e) { line.Send(Message.Of(Say.No, w => w.Write(e.Message))); }
            line.Finish();
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _isOver, 1) != 0) return;
            _socket.Dispose();
            try { File.Delete(_place); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Asks the window that has a file open for a session of it. Null when none has.</summary>
    private string? AskWindow(string path, CancellationToken cancel)
    {
        if (To(WindowOf(path)) is not { } socket) return null;
        using var line = Line.Of(socket);
        using var stop = cancel.Register(line.Dispose);
        line.Send(Message.Of(Say.Open, w => { w.Write(Message.Version); w.Write(path); w.WriteOptional(null); }));
        var answer = line.Answer(MostOpening);
        cancel.ThrowIfCancellationRequested();
        using var r = answer?.Open();
        return answer?.Kind switch
        {
            Say.Opened => r!.ReadString(),
            Say.No => throw new IOException($"{Path.GetFileName(path)} is open in a window of the program, and no session could be made of it: {r!.ReadString()}"),
            // It may have been closed just then. Whoever comes again finds out.
            _ => throw new IOException($"{Path.GetFileName(path)} is open in a window of the program, and that does not answer."),
        };
    }
}
