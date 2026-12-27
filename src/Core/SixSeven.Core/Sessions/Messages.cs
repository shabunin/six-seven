using System.Diagnostics;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading.Channels;
using SixSeven.Bus;

namespace SixSeven.Core.Sessions;

/// <summary>Someone who works in a session.</summary>
/// <param name="Ui">What the project is shown with: "window" or "terminal"; or "agent" for an AI agent, and "script" for a script from the command line.</param>
/// <param name="Name">What the others know them by. The session makes that of an agent, with its owner in it: "Claude Code (Anna)".</param>
/// <param name="At">The identifier of what is selected there, and in words.</param>
public sealed record Person(int Number, string Name, string Ui, string At = "", string Where = "")
{
    /// <summary>What they call themselves. When there are more of that name, the other one has a number after it.</summary>
    public string Own { get; init; } = Name;
    /// <summary>All that is selected there, as far as it is not too much. It begins with <see cref="At"/>.</summary>
    public IReadOnlyList<string> Selected { get; init; } = [];
    /// <summary>The line to them is broken since then. They go on working, and what they do comes when they are back.</summary>
    public DateTime? Away { get; init; }
    /// <summary>What they may do with the project now. An agent may never do more than its owner.</summary>
    public Right Right { get; init; } = Right.Work;
    /// <summary>Who has said so. Null when nobody has.</summary>
    public string? RightBy { get; init; }
    /// <summary>A program and not a person: an AI agent, or a script from the command line.</summary>
    public bool IsAgent => IsAgentAt(Ui);
    internal static bool IsAgentAt(string ui) => ui is "agent" or "script";

    /// <summary>What stands in the name of an agent that nobody has invited.</summary>
    public const string NoOwner = "no owner";
    /// <summary>For an agent: the person who has invited it, or has taken it over. Null when it has no owner.</summary>
    public string? Owner { get; init; }
    /// <summary>For an agent: what it may do on the bus now.</summary>
    public BusRight Bus { get; init; } = BusRight.Free;
    /// <summary>For an agent: what was set for it. It may do less when its owner may do less.</summary>
    public AgentLevel Level { get; init; } = AgentLevel.Full;
    /// <summary>For an agent: what it may do now.</summary>
    public AgentLevel May => new(Right, Bus);
    /// <summary>An agent that may load devices without asking each time.</summary>
    public bool LoadsFreely { get; init; }
}

/// <summary>What is known of a session from outside.</summary>
/// <param name="IsRunning">False when its process has gone without an end, as when the computer was switched off. It can go on.</param>
public sealed record SessionInfo(string Name, string Project, string? Path, bool IsChanged, DateTime Started, IReadOnlyList<Person> People, bool IsRunning)
{
    /// <summary>An agent has begun it. It ends by itself when everybody has left and nothing in it waits for a person.</summary>
    public bool IsBackground { get; init; }
    /// <summary>So many proposals and drafts in it wait for a person to decide on them.</summary>
    public int Waiting { get; init; }
}

/// <summary>What goes over the line, each with a kind and a length.</summary>
internal enum Say : byte
{
    // The numbers of these stay, and so does how Ask, Info and No are written. With them two versions of the program can tell each other that they do not fit.
    // To the session.
    Ask, Begin, Attach, Submit, Save, Look, End,
    // From it.
    Info, Welcome, Done, Late, Came, People, Saved, Ended, No,

    // To the session: who has lost the line is back, somebody goes for good, the project has another password.
    Return = 32, Leave, Lock,
    // What somebody may do from now on, that this one has heard of that, and the answer to the question of an agent.
    Allow, Known, Answer,
    // Somebody wants to make a draft. And to a draft: it can be looked at, or not yet; its session says that it is over, and that nothing
    // more is to be done in it for a moment. Whoever decides on a draft wants the last one from the session.
    NewDraft, Ready, Over, Hold,
    // An agent stands at the door of a session whose project has a password, and does not know it.
    Knock,
    // The session is to write the project into its file. An agent has no other way, and nobody on another computer.
    Write,
    // A person wants an invitation for an agent, takes over an agent that has no owner, or says what becomes of a draft.
    Invite, TakeOver, Decide,
    // A draft asks its session who has come to it, and what they may do.
    Who,
    // An agent wants a session for a file that nobody has open, or for a new project.
    Open, Make,
    // An agent wants something of an app. The window that has the app says how it stands with it, and whether something was done; and a person ends it.
    App, AppIs, AppDone, AppEnd,
    // Somebody wants to know when all is there that was done before that.
    Sync,
    // From it: the one who was away goes on, and what is to be sent has to wait.
    Back = 64, Wait,
    // An agent asks something, and nobody has to answer that any more.
    Question, Answered,
    // What a new draft is to be, or why there can be none; all drafts of the session; and from a draft that it is held.
    MayDraft, Drafts, Held,
    // What a draft is now. It says that to those who work in it, and to its session.
    DraftIs,
    // Somebody was asked whether the agent at the door may come in, or it may: this is the password.
    Key,
    // The project is in its file, or why it is not.
    Written, NotWritten,
    // The log of the session could not be read to its end, and what was done after some time is missing.
    Missing,
    // The steps are not taken, for this one may not change the project.
    Refused,
    // Whether something was done that somebody has asked for, or why not, and what has come of it.
    Result,
    // Who somebody is; the project is open.
    IsWho, Opened,
    // The apps that agents work in; and to the window that has them, or will: what is to be done there.
    Apps, AppDo,

    // To the program on another computer that passes sessions on: it is to do that with this one; which ones there are.
    Pass = 96, List = 97,
    // From it: it does so, and all that follows is of the session; it cannot be done; those that there are.
    Passed = 99, NotPassed, Listed,

    // The same for the bus: what is wanted of it, and what it tells.
    BusOpen = 128, BusClose, BusSend,
    BusState, BusHeard, BusSent,
    // Working with devices is for one at a time: asked for and given back; and whether it was given, and who has it.
    BusTake, BusRest,
    BusTaken, BusWork,
    // Whether anything may be sent at all.
    BusListen,
    // An agent asks whether it may do something, and hears that somebody was asked, or the answer.
    BusAsk, BusMay,
    // Which interfaces can be reached from the computer of the session.
    BusFind, BusFound,
}

internal sealed record Message(Say Kind, byte[] Data)
{
    /// <summary>Those of other versions may not understand each other.</summary>
    public const int Version = 10;

    public static Message Of(Say kind, Action<BinaryWriter>? write = null)
    {
        var m = new MemoryStream();
        using (var w = new BinaryWriter(m)) write?.Invoke(w);
        return new(kind, m.ToArray());
    }

    public BinaryReader Open() => new MessageReader(Data);

    private const int Most = 1 << 30;
    /// <summary>What stands before the data: the kind and the length.</summary>
    internal byte[] Head { get { var head = new byte[HeadSize]; head[0] = (byte)Kind; BitConverter.TryWriteBytes(head.AsSpan(1), Data.Length); return head; } }
    internal const int HeadSize = 5;
    /// <summary>What a head says. Null when it is none.</summary>
    internal static (Say Kind, int Length)? Of(byte[] head) => BitConverter.ToInt32(head, 1) is >= 0 and <= Most and var length && Enum.IsDefined((Say)head[0]) ? ((Say)head[0], length) : null;

    /// <summary>The next message out of a stream; null when there is none any more.</summary>
    internal static Message? Read(Stream from)
    {
        try
        {
            var head = new byte[HeadSize];
            from.ReadExactly(head);
            if (Of(head) is not var (kind, length)) return null;
            var data = new byte[length];
            from.ReadExactly(data);
            return new(kind, data);
        }
        catch (IOException) { return null; }
    }

    internal void Write(Stream to) { to.Write([.. Head, .. Data]); to.Flush(); }
}

/// <summary>Somebody has said something that cannot be read. That is a mistake of theirs, and not one of those who listen.</summary>
internal sealed class UnreadableException(Exception? why = null) : IOException("What was said cannot be read.", why);

/// <summary>Reads a message. Anything can be in there, so what goes wrong with that is told apart from what goes wrong with doing it.</summary>
internal sealed class MessageReader(byte[] data) : BinaryReader(new MemoryStream(data, false))
{
    /// <summary>There may be less than is said. Then no room is made for it either.</summary>
    private void Need(int count) { if (count > BaseStream.Length - BaseStream.Position) throw new UnreadableException(); }

    public override bool ReadBoolean() { Need(sizeof(bool)); return base.ReadBoolean(); }
    public override byte ReadByte() { Need(sizeof(byte)); return base.ReadByte(); }
    public override ushort ReadUInt16() { Need(sizeof(ushort)); return base.ReadUInt16(); }
    public override int ReadInt32() { Need(sizeof(int)); return base.ReadInt32(); }
    public override long ReadInt64() { Need(sizeof(long)); return base.ReadInt64(); }
    public override byte[] ReadBytes(int count) { Need(count); return base.ReadBytes(count); }
    public override string ReadString()
    {
        try { return base.ReadString(); }
        catch (Exception e) when (e is IOException and not UnreadableException or FormatException) { throw new UnreadableException(e); }
    }
}

/// <summary>One end of the line between a session and someone in it.</summary>
internal sealed class Line : IDisposable
{
    /// <summary>So much is written at once. In between it is noted that it goes on.</summary>
    private const int Part = 1 << 16;

    private readonly Stream _from, _to;
    private readonly Action _finish, _close;
    private readonly Channel<Message> _out = Channel.CreateUnbounded<Message>(new() { SingleReader = true });
    private readonly Task _writing;
    private long _last = Stopwatch.GetTimestamp();

    /// <param name="finish">Tells the other end that nothing more comes.</param>
    public Line(Stream from, Stream to, Action finish, Action close)
    {
        (_from, _to, _finish, _close) = (from, to, finish, close);
        _writing = Task.Run(Write);
    }

    public static Line Of(Socket socket)
    {
        var stream = new NetworkStream(socket);
        return new(stream, stream, () => socket.Shutdown(SocketShutdown.Send), () => { stream.Dispose(); socket.Dispose(); });
    }

    private static bool IsBroken(Exception e) => e is IOException or SocketException or ObjectDisposedException or InvalidOperationException;

    /// <summary>Nobody waits for the other end: what is said goes out by itself, in order.</summary>
    public void Send(Message m) => _out.Writer.TryWrite(m);

    /// <summary>So long nothing has gone over the line, neither there nor here.</summary>
    internal TimeSpan Quiet => Stopwatch.GetElapsedTime(Volatile.Read(ref _last));
    private void Note() => Volatile.Write(ref _last, Stopwatch.GetTimestamp());

    private async Task Write()
    {
        try
        {
            while (await _out.Reader.WaitToReadAsync())
            {
                while (_out.Reader.TryRead(out var m))
                {
                    await _to.WriteAsync(m.Head);
                    for (var at = 0; at < m.Data.Length; at += Part)
                    {
                        await _to.WriteAsync(m.Data.AsMemory(at, Math.Min(Part, m.Data.Length - at)));
                        Note();
                    }
                }
                await _to.FlushAsync();
                Note();
            }
            _finish();
        }
        catch (Exception e) when (IsBroken(e)) { _out.Writer.TryComplete(); }
    }

    private async Task<byte[]> Read(int length)
    {
        var data = new byte[length];
        for (var at = 0; at < length; Note()) at += await _from.ReadAsync(data.AsMemory(at)) is > 0 and var n ? n : throw new EndOfStreamException();
        return data;
    }

    /// <summary>The next message, null when the other end has gone.</summary>
    public async Task<Message?> Read()
    {
        try { if (Message.Of(await Read(Message.HeadSize)) is var (kind, length)) return new(kind, await Read(length)); }
        catch (Exception e) when (IsBroken(e)) { }
        IsOver = true;
        return null;
    }
    /// <summary>The other end has gone, or has said something that nobody understands.</summary>
    public bool IsOver { get; private set; }

    /// <summary>
    /// The answer to what was said last. A large project takes its time over a slow line, so it is waited for as long as
    /// anything goes there or comes, and for some time after that.
    /// </summary>
    /// <returns>Null when there is none.</returns>
    public Message? Answer(TimeSpan patience)
    {
        Note();
        var answer = Task.Run(Read);
        while (!answer.Wait(Quiet is var quiet && quiet < patience ? patience - quiet : TimeSpan.Zero)) if (Quiet >= patience) return null;
        return answer.Result;
    }

    /// <summary>Goes when all that was said is out.</summary>
    public void Finish() { _out.Writer.TryComplete(); _writing.Wait(TimeSpan.FromSeconds(5)); Dispose(); }
    public void Dispose() { _out.Writer.TryComplete(); _close(); }
}

internal static class Binary
{
    public static void WriteOptional(this BinaryWriter w, string? s) { w.Write(s != null); if (s != null) w.Write(s); }
    public static string? ReadOptional(this BinaryReader r) => r.ReadBoolean() ? r.ReadString() : null;
    public static void WriteData(this BinaryWriter w, byte[]? d) { w.Write(d?.Length ?? -1); if (d != null) w.Write(d); }
    public static byte[]? ReadData(this BinaryReader r) => r.ReadInt32() is >= 0 and var n ? r.ReadBytes(n) : null;

    public static void WriteHeard(this BinaryWriter w, Heard h)
    {
        w.Write(h.Number);
        w.Write(h.Time.Ticks);
        w.WriteOptional(h.Telegram.Who);
        w.WriteData(h.Frame);
    }

    public static Heard ReadHeard(this BinaryReader r)
    {
        var (number, time, who) = (r.ReadInt64(), new DateTime(r.ReadInt64()), r.ReadOptional());
        var data = r.ReadData();
        if (data is [BusmonFrame.Code, ..] && BusmonFrame.TryRead(data, out var bm))
            return Heard.FromMonitor(number, time, bm);
        return new(number, time, Telegram.TryRead(data, out var t) ? t.By(who) : throw new InvalidDataException("This is no telegram."));
    }

    public static void WriteWork(this BinaryWriter w, BusWork? work) { w.WriteOptional(work?.Who); w.Write(work?.What ?? ""); }
    public static BusWork? ReadWork(this BinaryReader r) => (r.ReadOptional(), r.ReadString()) is ({ } who, var what) ? new(who, what) : null;

    /// <summary>Why a telegram has not gone out, so that whoever has sent it can tell apart what that means.</summary>
    public static void WriteError(this BinaryWriter w, BusException? e)
    {
        w.Write((byte)(e switch { { IsNoBus: true } => 1, NotSentException { IsBusy: true } => 3, NotSentException => 2, _ => 0 }));
        w.WriteOptional(e?.Message);
    }

    public static BusException? ReadError(this BinaryReader r) => (r.ReadByte(), r.ReadOptional()) switch
    {
        (_, null) => null,
        (1, var why) => new(why) { IsNoBus = true },
        (2, var why) => new NotSentException(why),
        (3, var why) => new NotSentException(why) { IsBusy = true },
        (_, var why) => new(why),
    };

    // In this way every version writes them.
    private static void WritePerson(this BinaryWriter w, Person p) { w.Write(p.Number); w.Write(p.Name); w.Write(p.Ui); w.Write(p.At); w.Write(p.Where); }
    private static Person ReadPerson(this BinaryReader r) => new(r.ReadInt32(), r.ReadString(), r.ReadString(), r.ReadString(), r.ReadString());

    public static void WritePeople(this BinaryWriter w, IReadOnlyList<Person> all)
    {
        w.Write(all.Count);
        foreach (var p in all)
        {
            w.WritePerson(p);
            w.Write(p.Away?.Ticks ?? 0);
            w.Write((byte)p.Right);
            w.WriteOptional(p.RightBy);
            w.Write(p.Own);
            w.WriteNames(p.Selected);
            if (!p.IsAgent) continue;
            w.WriteOptional(p.Owner);
            w.Write((byte)p.Bus);
            w.WriteLevel(p.Level);
            w.Write(p.LoadsFreely);
        }
    }

    public static List<Person> ReadPeople(this BinaryReader r)
    {
        var all = new List<Person>();
        for (var n = r.ReadInt32(); n > 0; n--)
        {
            var p = r.ReadPerson() with { Away = r.ReadInt64() is > 0 and var away ? new DateTime(away, DateTimeKind.Utc).ToLocalTime() : null, Right = (Right)r.ReadByte(), RightBy = r.ReadOptional(), Own = r.ReadString(), Selected = r.ReadNames() };
            all.Add(!p.IsAgent ? p : p with { Owner = r.ReadOptional(), Bus = (BusRight)r.ReadByte(), Level = r.ReadLevel(), LoadsFreely = r.ReadBoolean() });
        }
        return all;
    }

    public static void WriteNames(this BinaryWriter w, IReadOnlyList<string> all) { w.Write(all.Count); foreach (var one in all) w.Write(one); }
    public static List<string> ReadNames(this BinaryReader r)
    {
        var all = new List<string>();
        for (var n = r.ReadInt32(); n > 0; n--) all.Add(r.ReadString());
        return all;
    }

    public static void WriteLevel(this BinaryWriter w, AgentLevel l) { w.Write((byte)l.Project); w.Write((byte)l.Bus); }
    public static AgentLevel ReadLevel(this BinaryReader r) => new((Right)r.ReadByte(), (BusRight)r.ReadByte());

    public static void WriteInfo(this BinaryWriter w, SessionInfo i)
    {
        w.Write(i.Name);
        w.Write(i.Project);
        w.WriteOptional(i.Path);
        w.Write(i.IsChanged);
        w.Write(i.Started.Ticks);
        w.Write(i.People.Count);
        foreach (var p in i.People) w.WritePerson(p);
        w.Write(i.IsRunning);
    }

    // Older versions do not read what comes after the rest.
    public static void WriteMore(this BinaryWriter w, SessionInfo i) { w.Write(i.IsBackground); w.Write(i.Waiting); }
    public static SessionInfo ReadMore(this BinaryReader r, SessionInfo i) => r.BaseStream.Position == r.BaseStream.Length ? i : i with { IsBackground = r.ReadBoolean(), Waiting = r.ReadInt32() };

    public static void WriteParts(this BinaryWriter w, IReadOnlyList<BusPart> all)
    {
        w.Write(all.Count);
        foreach (var p in all) { w.Write(p.Address); w.Write(p.IsGroup); w.Write(p.Name); w.Write(p.Text); w.WriteData(p.Value); w.Write(p.IsShort); }
    }
    public static List<BusPart> ReadParts(this BinaryReader r)
    {
        var all = new List<BusPart>();
        for (var n = r.ReadInt32(); n > 0; n--) all.Add(new(r.ReadUInt16(), r.ReadBoolean(), r.ReadString(), r.ReadString()) { Value = r.ReadData(), IsShort = r.ReadBoolean() });
        return all;
    }

    public static void WriteQuestion(this BinaryWriter w, SessionQuestion q)
    {
        w.Write(q.Id);
        w.Write(q.Person);
        w.Write(q.By);
        w.Write((byte)q.Deed);
        w.Write(q.What);
        w.WriteOptional(q.Note);
        w.Write(q.IsAtDoor);
        w.WriteOptional(q.Owner);
        w.Write(q.Time.Ticks);
        w.WriteParts(q.Parts);
        w.WriteOptional(q.App);
    }
    public static SessionQuestion ReadQuestion(this BinaryReader r) => new(r.ReadInt32(), r.ReadInt32(), r.ReadString(), (BusDeed)r.ReadByte(), r.ReadString(), r.ReadOptional())
    {
        IsAtDoor = r.ReadBoolean(), Owner = r.ReadOptional(), Time = new DateTime(r.ReadInt64(), DateTimeKind.Utc).ToLocalTime(), Parts = r.ReadParts(), App = r.ReadOptional(),
    };

    public static void WriteDraft(this BinaryWriter w, Draft d) => w.Write(JsonSerializer.Serialize(d));
    public static Draft ReadDraft(this BinaryReader r) => r.ReadJson<Draft>();
    public static T ReadJson<T>(this BinaryReader r) where T : class => JsonOf<T>(r.ReadString());
    public static T JsonOf<T>(string? text) where T : class
    {
        try { return text != null && JsonSerializer.Deserialize<T>(text, Whole) is { } all ? all : throw new UnreadableException(); }
        catch (JsonException e) { throw new UnreadableException(e); }
    }
    /// <summary>Nothing may be missing where something has to be. Otherwise that is only found when it is used, and then it looks like a mistake in here.</summary>
    private static readonly JsonSerializerOptions Whole = new() { RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true };

    /// <summary>Data that have to be there.</summary>
    public static byte[] ReadSome(this BinaryReader r) => r.ReadData() ?? throw new UnreadableException();

    public static SessionInfo ReadInfo(this BinaryReader r)
    {
        var (name, project, path, isChanged, started) = (r.ReadString(), r.ReadString(), r.ReadOptional(), r.ReadBoolean(), new DateTime(r.ReadInt64()));
        var people = new List<Person>();
        for (var n = r.ReadInt32(); n > 0; n--) people.Add(r.ReadPerson());
        return new(name, project, path, isChanged, started, people, r.ReadBoolean());
    }
}
