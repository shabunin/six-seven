using SixSeven.Bus;
using SixSeven.Bus.Tests;
using SixSeven.Core.Sessions;

namespace SixSeven.Scripts.Tests;

/// <summary>What an agent sees of the traffic on the bus.</summary>
public sealed class MonitorTests : IDisposable
{
    private readonly House _house = new();
    private readonly VirtualBus _bus = new();
    private readonly VirtualInterface _way;
    public MonitorTests() => _way = new(_bus);
    public void Dispose() { _house.Dispose(); _way.Dispose(); }

    private Task Say(ushort from, ushort group, byte value, bool isRepeated = false) => _way.Tell(new Telegram
    {
        Source = from, Destination = group, IsGroup = true, IsRepeated = isRepeated, Content = Telegram.ToGroup(Service.GroupValueWrite, group, [value], true).Content,
    }.ToFrame(Telegram.Indication));

    /// <summary>Who only listens may do that at the lowest level that has to do with the bus.</summary>
    private async Task<Agent> Start()
    {
        await _house.Connect(_way);
        return await _house.Invite(AgentLevel.ProjectAndBus);
    }

    private static Task<string> Heard(Agent a, long number) => a.Hear($"Last number: {number}", () => a.Do("telegrams", new { limit = 1 }));
    /// <summary>The lines without the time, which is another one each time.</summary>
    private static string[] Lines(string said) => [.. said.Split('\n').Where(l => l.Length > 6 && char.IsDigit(l[0]) && l[2] == '.').Select(l => l[7..])];

    [Fact]
    public async Task Goes_on_from_a_number()
    {
        await using var a = await Start();
        Assert.Equal("Nothing that fits was heard. Last number: 0", await a.Do("telegrams"));
        for (var i = 0; i < 6; i++) await Say((ushort)(i % 2 == 0 ? 0x1101 : 0x1163), (ushort)(i < 4 ? 1 : 0x0999), (byte)(i & 1), i == 3);
        await Heard(a, 6);

        // A name is only told where its address comes for the first time.
        var all = await a.Do("telegrams");
        Assert.Matches(@"^\d{4}-\d\d-\d\d \d\d:\d\d, from number 1, by seconds:\n", all);
        Assert.Equal(["1.1.1 Switch 2-fold → 0/0/1 Kitchen write Off", "1.1.99 → 0/0/1 write On", "1.1.1 → 0/0/1 write Off", "1.1.99 → 0/0/1 write On [repeated]", "1.1.1 → 1/1/153 write 0", "1.1.99 → 1/1/153 write 1"], Lines(all));
        Assert.EndsWith("\nLast number: 6", all);

        var some = await a.Do("telegrams", new { after = 1, limit = 2 });
        Assert.Contains("from number 2,", some);
        Assert.Equal(2, Lines(some).Length);
        Assert.EndsWith("… and 3 more. Go on with after 3.\nLast number: 3", some);
        Assert.Equal(3, Lines(await a.Do("telegrams", new { after = 3 })).Length);
        Assert.Equal("Nothing new was heard. Last number: 6", await a.Do("telegrams", new { after = 6 }));
        // Without a number: the newest ones.
        some = await a.Do("telegrams", new { limit = 2 });
        Assert.StartsWith("… 4 older ones fit too.\n", some);
        Assert.Contains("from number 5,", some);
        Assert.Equal(3, Lines(await a.Do("telegrams", new { device = "1.1.1" })).Length);
        Assert.Equal(4, Lines(await a.Do("telegrams", new { address = "0/0/1", kind = "write" })).Length);
        Assert.StartsWith("Nothing that fits was heard.", await a.Do("telegrams", new { kind = "read" }));
        Assert.Contains("There is no kind", await a.Fail("telegrams", new { kind = "loud" }));
        Assert.Contains("is no group address", await a.Fail("telegrams", new { address = "one" }));
        // From before the session was started anew.
        Assert.Contains("have begun again", await a.Do("telegrams", new { after = 5000 }));

        var sum = await a.Do("telegrams", new { summary = true });
        Assert.StartsWith("6 telegrams in ", sum);
        Assert.Contains("1 repeated, 0 not acknowledged. Numbers 1 to 6.", sum);
        Assert.Contains("By sender: 1.1.1 Switch 2-fold 3; 1.1.99 3 (1 repeated)", sum);
        Assert.Contains("By group address: 0/0/1 Kitchen 4 (1 repeated); 1/1/153 2", sum);
        Assert.Contains("Not in the project: 1.1.99, 1/1/153", sum);
        Assert.StartsWith("2 telegrams", await a.Do("telegrams", new { summary = true, after = 2, to = 4 }));
        // Listening is not sending.
        Assert.Empty(_bus.Said);
    }

    [Fact]
    public async Task Says_what_was_lost()
    {
        // Over TCP, which loses none on the way here.
        await _house.Connect(_way, isTcp: true);
        await using var a = await _house.Invite(AgentLevel.ProjectAndBus);
        await a.Do("connection");
        const int all = BusMemory.Most + 25;
        for (var i = 0; i < all; i++) await Say(0x1101, 1, (byte)(i & 1));
        await Heard(a, all);
        var some = await a.Do("telegrams", new { after = 5, limit = 1 });
        Assert.StartsWith("Some were lost: only the last 10000 are kept, and the ones after 5 up to 25 are gone.\n", some);
        Assert.Contains("from number 26,", some);
        Assert.DoesNotContain("lost", await a.Do("telegrams", new { after = 25, limit = 1 }));
    }

    [Fact]
    public async Task Without_a_connection_it_says_so()
    {
        await using var a = await _house.Invite(AgentLevel.Full);
        Assert.Equal("Nothing was heard, as there is no connection to the bus. See connection. Last number: 0", await a.Do("telegrams"));
    }
}
