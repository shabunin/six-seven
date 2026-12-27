using System.Security.Cryptography;

namespace SixSeven.Bus;

/// <summary>
/// The time in milliseconds that all have in common who route with one backbone key. Each telegram tells it, and one that is too old
/// does not count: else whoever has recorded it could say it again. It never goes back, so the highest that was heard is the right one.
/// Whoever comes new does not know it, and asks. Until it is known nothing is sent, and no telegram is believed.
/// </summary>
/// <param name="serial">What this end is known by, 6 bytes.</param>
/// <param name="latency">How old a telegram may be, in milliseconds.</param>
/// <param name="clock">Milliseconds since some time.</param>
internal sealed class GroupTimer(byte[] serial, int latency, Func<long>? clock = null)
{
    private const ulong Most = 0xFFFF_FFFF_FFFF;
    private readonly Func<long> _clock = clock ?? (() => Environment.TickCount64);
    /// <summary>A tenth of the latency: two times that are no further apart are the same.</summary>
    private readonly int _step = latency / 10;
    private readonly Lock _lock = new();
    private readonly TaskCompletionSource<bool> _known = new(TaskCreationOptions.RunContinuationsAsynchronously);
    /// <summary>What is to be told next may be due earlier than it was.</summary>
    private readonly SemaphoreSlim _changed = new(0, 1);
    private readonly Queue<(ulong Time, string Serial, ushort Tag, long Heard)> _recent = new();
    // It begins with 1. With the time of day it would push that of the devices forward for good.
    private long _offset = 1 - (clock?.Invoke() ?? Environment.TickCount64);
    private ushort _question, _tag = NewTag();
    /// <summary>Whoever has told the time last is the first to do so again. The others only do when that one is gone.</summary>
    private bool _isFirst;
    /// <summary>Whose time is behind, and is to be told the right one.</summary>
    private IpSecure.Nonce? _late;
    private long _due;

    private static ushort NewTag() => BitConverter.ToUInt16(RandomNumberGenerator.GetBytes(2));

    /// <summary>How long an answer may take.</summary>
    public TimeSpan Patience => TimeSpan.FromMilliseconds(100 + 12 * _step + 2 * latency);

    /// <summary>Is over when the time is known. False when it will not be any more.</summary>
    public Task<bool> Known => _known.Task;

    private ulong Time => (ulong)Math.Max(1, _clock() + _offset) & Most;

    /// <summary>Asks for the time. When nobody answers there is nobody, and the own one counts.</summary>
    public async Task Join(Func<IpSecure.Nonce, Task> tell, CancellationToken cancel)
    {
        IpSecure.Nonce question;
        lock (_lock) question = new(Time, serial, _question = NewTag());
        await tell(question);
        try { await _known.Task.WaitAsync(Patience, cancel); }
        catch (TimeoutException) { lock (_lock) if (_known.TrySetResult(true)) Plan(true); }
    }

    /// <summary>Nobody has to wait for the time any more.</summary>
    public void Stop() => _known.TrySetResult(false);

    /// <summary>What a telegram is sent with. It has to go out at once.</summary>
    public IpSecure.Nonce Stamp()
    {
        lock (_lock)
        {
            // The others hear the time from it.
            if (_late == null) Plan(_isFirst);
            return new(Time, serial, ++_tag);
        }
    }

    /// <summary>Somebody tells the time, alone or with a telegram.</summary>
    /// <returns>Whether the telegram counts.</returns>
    public bool Hear(IpSecure.Nonce n, bool isAlone)
    {
        lock (_lock)
        {
            // Only the tag of the question shows that this is no old answer to somebody else.
            var isAnswer = isAlone && !_known.Task.IsCompleted && n.Tag == _question && n.Serial.AsSpan().SequenceEqual(serial);
            var behind = (long)Time - (long)n.Number;
            if (behind < 0 || isAnswer) _offset = (long)n.Number - _clock();
            if (isAnswer) { Plan(false); _known.TrySetResult(true); }
            if (isAnswer || !_known.Task.IsCompleted) return false;
            if (behind >= latency)
            {
                if (_late != null) return false;
                _late = n;
                // One is enough to tell it. Whoever does so last time is the first here too.
                Due(100 + (_isFirst ? 0 : 2 * _step), _isFirst ? _step : 10 * _step);
                return false;
            }
            if (behind < _step && (isAlone || _late == null)) { _late = null; Plan(_isFirst && !isAlone); }
            return !isAlone && IsNew(n);
        }
    }

    /// <summary>Waits until this end has to tell the time to the others.</summary>
    public async Task<IpSecure.Nonce> Next(CancellationToken cancel)
    {
        while (true)
        {
            long wait;
            lock (_lock)
                if ((wait = _due - _clock()) <= 0)
                {
                    // Whoever is behind sees from the tag that this is for them.
                    var n = _late is { } late ? late with { Number = Time } : new(Time, serial, NewTag());
                    _late = null;
                    Plan(true);
                    return n;
                }
            await _changed.WaitAsync((int)Math.Min(wait, int.MaxValue), cancel);
        }
    }

    /// <summary>When this end tells the time again if it hears nothing.</summary>
    private void Plan(bool isFirst) => Due(10_000 + (isFirst ? 0 : 4 * _step), ((_isFirst = isFirst) ? 3 : 10) * _step);

    private void Due(int least, int spread)
    {
        var before = _due;
        _due = _clock() + least + RandomNumberGenerator.GetInt32(spread + 1);
        // When it is due later than before, that shows when it is looked at the next time.
        if (_due < before && _changed.CurrentCount == 0) _changed.Release();
    }

    /// <summary>The same telegram may come over two ways, or somebody says it again at once.</summary>
    private bool IsNew(IpSecure.Nonce n)
    {
        var now = _clock();
        while (_recent.TryPeek(out var oldest) && oldest.Heard < now - Math.Max(latency * 2, 5000)) _recent.Dequeue();
        var from = Convert.ToHexString(n.Serial);
        foreach (var r in _recent) if ((r.Time, r.Tag, r.Serial) == (n.Number, n.Tag, from)) return false;
        _recent.Enqueue((n.Number, from, n.Tag, now));
        return true;
    }
}
