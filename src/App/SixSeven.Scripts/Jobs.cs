using System.Collections.Concurrent;
using SixSeven.Bus;
using SixSeven.Core;
using SixSeven.Scripting.Binding;

namespace SixSeven.Scripts;

internal enum JobState { Waiting, Running, Done, Failed, Stopped }

/// <summary>What a job does with one device.</summary>
internal sealed class JobPart(string address, string name)
{
    public string Address => address;
    public string Name => name;
    public string State { get; set; } = "not begun";
    public string? Result { get; set; }
}

/// <summary>Something that can take long, or that a person has to allow first. The agent may do something else meanwhile.</summary>
/// <param name="title">What is done, in a few words.</param>
/// <param name="project">The project that it is done for. Its news go with the answer.</param>
internal sealed class Job(int id, string title, OpenProject project, IReadOnlyList<JobPart> parts, Func<Job, Task<string>> work)
{
    private readonly Lock _lock = new();
    private readonly CancellationTokenSource _soon = new(), _now = new();
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public int Id => id;
    public string Title => title;
    public OpenProject Project => project;
    public IReadOnlyList<JobPart> Parts => parts;
    public Task<string> Do() => work(this);

    /// <summary>It should come to its end where nothing is left half done: before the next device, or while somebody is asked.</summary>
    public CancellationToken Soon => _soon.Token;
    /// <summary>It should come to its end at once, whatever that leaves behind.</summary>
    public CancellationToken Now => _now.Token;

    public JobState State { get; private set; }
    public int Percent { get; private set; }
    public string Step { get; private set; } = "";
    /// <summary>The device whose programming button somebody has to press now.</summary>
    public string? WaitsForButton { get; private set; }
    /// <summary>A person is asked whether it may be done, and has not answered yet.</summary>
    public bool WaitsForAnswer { get; private set; }
    /// <summary>What they are asked for. Null when that is whether it may be done.</summary>
    public string? AskedFor { get; private set; }
    public string Result { get; private set; } = "";
    public bool IsOver => State >= JobState.Done;
    /// <summary>The agent knows already that somebody has to press the button.</summary>
    public bool IsButtonTold { get; set; }

    /// <summary>Is over with the next change.</summary>
    public Task Next { get { lock (_lock) return _changed.Task; } }

    private void Change(Action what)
    {
        TaskCompletionSource before;
        lock (_lock)
        {
            what();
            (before, _changed) = (_changed, new(TaskCreationOptions.RunContinuationsAsynchronously));
        }
        before.TrySetResult();
    }

    public void Begin() => Change(() => { if (!IsOver) State = JobState.Running; });
    /// <summary>Tells how far one of the parts is.</summary>
    public void Tell(int part, LoadProgress p) => Tell((part * 100 + p.Percent) / Math.Max(1, parts.Count), parts.Count > 1 ? $"{parts[part].Address}: {p.Text}" : p.Text);
    public void Tell(int percent, string step) => Change(() => { if (!IsOver) (Percent, Step) = (Math.Clamp(percent, 0, 99), step); });
    /// <summary>Somebody has to press the programming button of a device, or not any more.</summary>
    public void WaitForButton(string? device) => Change(() => (WaitsForButton, IsButtonTold) = (IsOver ? null : device, false));
    /// <summary>A person is asked, or has answered.</summary>
    public void WaitForAnswer(bool isSo) => Change(() => (WaitsForAnswer, AskedFor) = (isSo && !IsOver, null));
    /// <summary>A person is asked to do something, and it goes on when they have.</summary>
    public void AskFor(string what) => Change(() => (WaitsForAnswer, AskedFor) = (!IsOver, what));
    public void Set(int part, string state, string? result = null) => Change(() => (parts[part].State, parts[part].Result) = (state, result));

    public void End(JobState state, string result) => Change(() =>
    {
        if (IsOver) return;
        (State, Result, WaitsForButton, WaitsForAnswer, Step, Percent) = (state, result, null, false, "", state == JobState.Done ? 100 : Percent);
    });

    /// <summary>Stops it.</summary>
    /// <param name="isNow">Not only where nothing is left half done.</param>
    public void Stop(bool isNow)
    {
        // As long as the button was not pressed the device has got nothing.
        isNow |= WaitsForButton != null;
        _soon.Cancel();
        if (isNow) _now.Cancel();
    }
}

/// <summary>What was begun here and may take long. What goes over the bus of a session goes one after the other.</summary>
internal sealed class Jobs : IAsyncDisposable
{
    /// <summary>So many are remembered when they are over.</summary>
    private const int Most = 30;

    private readonly ConcurrentDictionary<int, (Job Job, Task Work)> _all = new();
    private readonly Dictionary<IBusStation, Task> _last = [];
    private readonly Lock _lock = new();
    private int _count;
    private bool _isClosing;

    /// <summary>All that are known, the last one first.</summary>
    public IReadOnlyList<Job> All => [.. _all.OrderByDescending(j => j.Key).Select(j => j.Value.Job)];
    public Job Find(int id) => _all.TryGetValue(id, out var j) ? j.Job : throw new ScriptMistake($"There is no job {id}.{(_all.IsEmpty ? "" : $" There are {string.Join(", ", All.Take(10).Select(o => o.Id))}.")}");

    /// <param name="bus">The connection that it needs for itself. It waits for all that was begun here before it on that one. Null when it needs none.</param>
    public Job Begin(string title, OpenProject project, IBusStation? bus, IReadOnlyList<JobPart> parts, Func<Job, Task<string>> work)
    {
        lock (_lock)
        {
            if (_isClosing) throw new ScriptMistake("The server is ending.");
            var job = new Job(++_count, title, project, parts, work);
            var before = bus == null ? null : _last.GetValueOrDefault(bus);
            var done = Task.Run(() => Do(job, before));
            if (bus != null) _last[bus] = done;
            _all[job.Id] = (job, done);
            foreach (var old in _all.Where(j => j.Value.Job.IsOver).OrderBy(j => j.Key).SkipLast(Most)) _all.TryRemove(old.Key, out _);
            return job;
        }
    }

    private static async Task Do(Job job, Task? before)
    {
        var (state, text) = (JobState.Failed, "");
        try
        {
            if (before != null) await before.WaitAsync(job.Soon);
            job.Soon.ThrowIfCancellationRequested();
            job.Begin();
            text = await job.Do();
            state = JobState.Done;
        }
        catch (OperationCanceledException) when (job.Soon.IsCancellationRequested) { (state, text) = (JobState.Stopped, "It was stopped."); }
        catch (Exception e) when (IsExpected(e) || e is OperationCanceledException) { text = e.Message; }
        catch (Exception e) when (e is not OutOfMemoryException) { text = Unexpected(e); }
        job.End(state, text);
    }

    /// <summary>Something that went wrong outside of this program. Its text is meant for whoever has asked for it.</summary>
    public static bool IsExpected(Exception e) => e is ScriptMistake or UsageException or IOException or UnauthorizedAccessException or InvalidDataException or BusException or DownloadException or ValueException;

    /// <summary>What to say of a mistake in this program.</summary>
    public static string Unexpected(Exception e)
    {
        Console.Error.WriteLine(e);
        return $"This is a mistake in the program and not in what you have asked for: {e.GetType().Name}: {e.Message}";
    }

    public async ValueTask DisposeAsync()
    {
        lock (_lock) { if (_isClosing) return; _isClosing = true; }
        // A device that is loaded just now is brought to its end, if that does not take too long.
        foreach (var j in All) j.Stop(false);
        var all = Task.WhenAll(_all.Values.Select(j => j.Work));
        if (await Task.WhenAny(all, Task.Delay(TimeSpan.FromSeconds(10))) == all) return;
        foreach (var j in All) j.Stop(true);
        if (await Task.WhenAny(all, Task.Delay(TimeSpan.FromSeconds(10))) != all) Console.Error.WriteLine("Something on the bus has not come to its end.");
    }
}
