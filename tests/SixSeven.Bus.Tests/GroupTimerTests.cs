namespace SixSeven.Bus.Tests;

/// <summary>The time that all with one backbone key have in common, with a clock that only the test moves.</summary>
public sealed class GroupTimerTests
{
    private const int Latency = 2000, Step = 200;
    private static readonly byte[] Own = [1, 1, 1, 1, 1, 1], Other = [2, 2, 2, 2, 2, 2];
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private long _now = 1000;
    private readonly GroupTimer _timer;

    public GroupTimerTests() => _timer = new(Own, Latency, () => _now);

    /// <summary>Somebody answers to the question for the time.</summary>
    private async Task<IpSecure.Nonce> Join(ulong time)
    {
        IpSecure.Nonce asked = default;
        await _timer.Join(n => { asked = n; _timer.Hear(n with { Number = time }, true); return Task.CompletedTask; }, Cancel);
        return asked;
    }

    /// <summary>What it tells next, and after how long.</summary>
    private async Task<(IpSecure.Nonce Told, long After)> Next(long most = 60_000)
    {
        for (var since = _now; _now - since <= most; _now += 10)
        {
            using var over = new CancellationTokenSource();
            var next = _timer.Next(over.Token);
            if (next.IsCompleted) return (await next, _now - since);
            await over.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => next);
        }
        throw new TimeoutException("It tells nothing.");
    }

    [Fact]
    public async Task Only_the_answer_to_the_own_question_makes_the_time_known()
    {
        var joining = _timer.Join(_ => Task.CompletedTask, Cancel);
        // Something recorded, and what is told to somebody else. It may bring the time forward, but there may be a later one.
        Assert.False(_timer.Hear(new(700_000, Own, 1), true));
        Assert.False(_timer.Hear(new(800_000, Other, 2), false));
        Assert.False(_timer.Known.IsCompleted);
        _timer.Stop();
        await joining;
        Assert.False(await _timer.Known);
    }

    [Fact]
    public async Task What_is_too_old_does_not_count_and_whoever_said_it_is_told_the_time()
    {
        var asked = await Join(5_000_000);
        Assert.Equal((1UL, 5_000_000UL), (asked.Number, _timer.Stamp().Number));
        Assert.True(_timer.Hear(new(5_000_000, Other, 1), false));
        // The same once more, one that is a little late, and one from the future.
        Assert.False(_timer.Hear(new(5_000_000, Other, 1), false));
        Assert.True(_timer.Hear(new(5_000_000 - Latency + 1, Other, 2), false));
        Assert.True(_timer.Hear(new(5_100_000, Other, 3), false));
        Assert.Equal(5_100_000UL, _timer.Stamp().Number);

        Assert.False(_timer.Hear(new(5_100_000 - Latency, Other, 4), false));
        var (told, after) = await Next();
        Assert.Equal((5_100_000UL + (ulong)after, (ushort)4), (told.Number, told.Tag));
        Assert.Equal(Other, told.Serial);
        // Others who have told the time before do so first.
        Assert.InRange(after, 100 + 2 * Step, 100 + 12 * Step + 10);
        Assert.False(_timer.Hear(new(5_100_000 - Latency, Other, 5), true));
        (told, after) = await Next();
        Assert.Equal(5, told.Tag);
        Assert.InRange(after, 100, 100 + Step + 10);
    }

    [Fact]
    public async Task It_is_quiet_as_long_as_another_tells_the_time()
    {
        await Join(5_000_000);
        // Somebody is behind, but another one has told them already.
        Assert.False(_timer.Hear(new(1, Other, 4), true));
        _now += 100;
        Assert.False(_timer.Hear(new(5_000_100, Other, 4), true));
        var (told, after) = await Next();
        Assert.Equal(Own, told.Serial);
        Assert.InRange(after, 10_000 + 4 * Step, 10_000 + 14 * Step + 10);
        // From then on it is this one that does it.
        (_, after) = await Next();
        Assert.InRange(after, 10_000, 10_000 + 3 * Step + 10);
        // A telegram tells the time too.
        _now += 9000;
        _timer.Stamp();
        (_, after) = await Next();
        Assert.InRange(after, 10_000, 10_000 + 3 * Step + 10);
    }
}
