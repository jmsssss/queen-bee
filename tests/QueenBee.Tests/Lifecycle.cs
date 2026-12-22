using QueenBee.Storage;
using Xunit;
namespace QueenBee.Tests;

public partial class Suite
{
    [Fact]
    public async Task SimulatedDetachStopsWriterAndQuarantines()
    {
        using var sim = new Offline();
        sim.W3C.Block = true;
        using var until = new CancellationTokenSource();
        var monitor = sim.Agent.Monitor(until.Token);
        try
        {
            var run = await sim.Run(1);
            await sim.W3C.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            sim.Usb.Rows = [Phone(2)];
            Assert.Equal("UNKNOWN", (await sim.Done(run))["action"]!.ToString());
            sim.Usb.Rows = [Phone(1) with { UsbId = 70 }];
            await Assert.ThrowsAsync<InvalidOperationException>(() => sim.Run(1));
            Assert.Single(sim.W3C.Clicks);
            await Assert.ThrowsAsync<InvalidDataException>(() => sim.Call("review", "--run", run, "--outcome", "CONFIRMED", "--evidence", ""));
            await sim.Call("review", "--run", run, "--outcome", "CONFIRMED", "--evidence", "fixture_check_1");
            Assert.False(sim.Db.Unknown(Phone(1).Id));
            Assert.Equal("COMPLETED", (await sim.Done(run))["stage"]!.ToString());
            await Assert.ThrowsAsync<InvalidOperationException>(() => sim.Call("review", "--run", run, "--outcome", "REJECTED", "--evidence", "fixture_check_2"));
        }
        finally { until.Cancel(); try { await monitor; } catch (OperationCanceledException) { } }
    }
    [Fact]
    public async Task SimulatedHaltAndStaleControl()
    {
        using var sim = new Offline();
        await sim.Call("halt");
        Assert.True(sim.Db.Halted);
        await Assert.ThrowsAsync<InvalidOperationException>(() => sim.Run(1));
        await sim.Call("reset");
        var r = await sim.Run(1, 2);
        await sim.Done(r);
        await Assert.ThrowsAsync<InvalidOperationException>(() => sim.Call("stop", "--run", r));
        Assert.Empty(sim.W3C.Clicks);
    }
    [Fact]
    public void HaltSurvivesRestart()
    {
        var path = Path.Combine(tmp, "db");
        using (var db = new Store(path)) db.Halted = true;
        using var reopened = new Store(path); Assert.True(reopened.Halted);
    }
    [Fact]
    public void MultipleVersionsArePinned()
    {
        using var db = new Store(":memory:");
        var p = P; db.Register("d");
        db.Install(p.Manifest, p.Digest, p.Publisher, p.Parameters, Flow);
        var binding = db.Bind("d", p.Manifest, p.Digest, p.Freeze());
        var run = db.Start(db.Find(binding), true);
        db.Install(p.Manifest with { Version = "1.1.0" }, "new", p.Publisher, p.Parameters, [1]);
        Assert.Equal(p.Digest, db.Find(binding).Digest);
        Assert.Equal(2, db.List().Count);
        Assert.Throws<InvalidOperationException>(() => db.Install(p.Manifest with { Version = "0.9.0" }, "old", p.Publisher, p.Parameters, [2]));
        Assert.Throws<InvalidOperationException>(() => db.Install(p.Manifest with { Version = "1.2.0", Permissions = ["timer"] }, "next", p.Publisher, p.Parameters, [3]));
        db.Finish(run, "COMPLETED");
        db.Uninstall("new");
        Assert.Equal(Flow, db.Blob(db.Find(binding).Digest));
    }
}
