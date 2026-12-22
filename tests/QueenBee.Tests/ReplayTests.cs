using QueenBee.Scripting;
using QueenBee.Drivers;
using Xunit;
namespace QueenBee.Tests;

public partial class Suite
{
    [Theory]
    [InlineData("advance", "completed")]
    [InlineData("at-limit", "completed")]
    [InlineData("lost", "unknown")]
    public async Task ReplayTraceIsSeparate(string fixture, string expected)
    {
        using var sim = new Offline();
        var pkg = await sim.Call("script", "install", FileAt("samples/PageFlow"));
        var result = await sim.Call("script", "replay", "--digest", pkg.Data!["digest"]!.ToString(), "--scenario", FileAt($"samples/Replays/{fixture}.json"));
        Assert.Equal(0, result.Code);
        Assert.Equal("OFFLINE_REPLAY", result.Data!["source"]!.ToString());
        Assert.Equal(expected, result.Data["status"]!.ToString());
        Assert.Empty(sim.Db.Report()); Assert.Empty(sim.W3C.Sessions); Assert.Empty(sim.W3C.Clicks);
    }
    [Fact]
    public async Task ReplayRejectsWrongResultAndIncorrectAssertion()
    {
        var scenario = Replay.Load(FileAt("samples/Replays/advance.json"));
        scenario["expectedStatus"] = "unknown";
        await using var worker = new Worker(Exe);
        Assert.Equal(4, (await Replay.Run(P, scenario, worker, default)).Code);
        scenario["events"]![1]!["effectId"] = "wrong";
        await using var second = new Worker(Exe);
        await Assert.ThrowsAsync<InvalidDataException>(() => Replay.Run(P, scenario, second, default));
    }
    [Fact]
    public async Task MissingOrMismatchedEchoCannotControlDevice()
    {
        foreach (var echo in new string?[] { null, "different" })
        {
            using var sim = new Offline();
            sim.W3C.Echo = echo;
            await Assert.ThrowsAsync<IOException>(() => sim.Call("session", "--device", Phone(1).Id));
            Assert.Single(sim.W3C.Closed); Assert.Empty(sim.W3C.Clicks);
        }
    }
}
