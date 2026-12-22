using Microsoft.Data.Sqlite;
using System.Text.Json.Nodes;
using QueenBee.Contracts;
using QueenBee.Storage;
using Xunit;

namespace QueenBee.Tests;

public partial class Suite
{
    static async Task<string> BeginBlocked(Offline sim)
    {
        sim.W3C.Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = await sim.Run(1);
        await sim.W3C.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        return first;
    }
    static async Task<string> QueueBinding(Offline sim, int i = 1, string sample = "DeviceInfo")
    {
        var installation = await sim.Call("script", "install", FileAt("samples/" + sample));
        var reply = await sim.Call("bind", "--device", Phone(i).Id, "--digest", installation.Data!["digest"]!.ToString(),
            "--params", sample == "PageFlow" ? "{\"maxPages\":2}" : "{}");
        return reply.Data!["bindingId"]!.ToString();
    }
    static async Task<string> WaitBehind(Offline sim, string binding, int ttl = 120)
    {
        var r = await sim.Call("run", "--binding", binding, "--enqueue", "--wait-seconds", ttl.ToString());
        Assert.Equal("QUEUED", r.Data!["stage"]!.ToString());
        return r.Data["runId"]!.ToString();
    }
    [Fact]
    public async Task QueuePromotesInOrderWithFreshLeasesAndVersionPins()
    {
        using var sim = new Offline();
        var first = await BeginBlocked(sim);
        var info = await QueueBinding(sim);
        var second = await WaitBehind(sim, info);
        var third = await WaitBehind(sim, await QueueBinding(sim, 1, "PageFlow"));
        Assert.Throws<InvalidOperationException>(() => sim.Db.Uninstall(sim.Db.Find(info).Digest));
        var wait = (await sim.Call("queue", "--device", Phone(1).Id)).Data!["items"]!.AsArray();
        Assert.Equal(new[] { second, third }, wait.Select(x => x!["runId"]!.ToString()));
        Assert.Equal("COMPLETED", (await sim.Done(await sim.Run(2, 2)))["stage"]!.ToString());
        sim.W3C.Release!.SetResult();
        var epoch = 0;
        foreach (var id in new[] { first, second, third })
        {
            var r = await sim.Done(id);
            Assert.Equal("COMPLETED", r["stage"]!.ToString());
            Assert.Equal((++epoch).ToString(), r["epoch"]!.ToString());
        }
        Assert.Empty(sim.Db.Queue(null));
        Assert.Single(sim.W3C.Clicks);
        Assert.Equal(3, sim.W3C.Closed.Count);
        await Assert.ThrowsAsync<InvalidOperationException>(() => sim.Call("dequeue", "--run", second));
    }
    [Fact]
    public async Task QueueExpiryWithdrawalAndStopDoNotReplay()
    {
        using var sim = new Offline();
        var first = await BeginBlocked(sim);
        var b = await QueueBinding(sim);
        var expire = await WaitBehind(sim, b, 1);
        var withdraw = await WaitBehind(sim, b);
        var last = await WaitBehind(sim, b);
        await sim.Call("dequeue", "--run", withdraw);
        await Task.Delay(1050);
        Assert.Single((await sim.Call("queue")).Data!["items"]!.AsArray());
        await sim.Call("stop", "--run", first);
        Assert.Equal("AWAITING_REVIEW", (await sim.Done(first))["stage"]!.ToString());
        Assert.Equal("EXPIRED", (await sim.Done(expire))["stage"]!.ToString());
        Assert.Equal("WITHDRAWN", (await sim.Done(withdraw))["reason"]!.ToString());
        Assert.Equal("DEVICE_STOP", (await sim.Done(last))["reason"]!.ToString());
        Assert.Single(sim.W3C.Clicks);
    }
    [Fact]
    public async Task QueueOverflowAndHalt()
    {
        using var sim = new Offline();
        var first = await BeginBlocked(sim);
        var b = await QueueBinding(sim);
        foreach (var wait in new[] { "0", "601", "a" })
            Assert.Equal(2, (await sim.Call("run", "--binding", b, "--enqueue", "--wait-seconds", wait)).Code);
        var requests = Enumerable.Range(0, 16).Select(_ => Task.Run(async () =>
        {
            try { return await WaitBehind(sim, b); }
            catch (InvalidOperationException ex) when (ex.Message == "BUSY") { return ""; }
        }));
        var entries = await Task.WhenAll(requests);
        Assert.Equal(Store.QueueCapacity, entries.Count(x => x != ""));
        var halted = await sim.Call("halt");
        Assert.Equal(Store.QueueCapacity, halted.Data!["withdrawn"]!.GetValue<int>());
        await sim.Agent.Drain();
        Assert.Equal("UNKNOWN", (await sim.Done(first))["action"]!.ToString());
        Assert.Empty(sim.Db.Queue(null));
        Assert.Equal(Store.QueueCapacity, sim.Db.Report().Count(x => x!["reason"]?.ToString() == "HALTED"));
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task QueueRejectsChangedConnectionOrUncertainPredecessor(bool changed)
    {
        using var sim = new Offline();
        var first = await BeginBlocked(sim);
        var next = await WaitBehind(sim, await QueueBinding(sim));
        if (changed) sim.Usb.Rows = [Phone(1) with { UsbId = 91, TunnelKey = "other" }];
        else sim.W3C.LoseAck = true;
        sim.W3C.Release!.SetResult();
        Assert.Equal(changed ? "COMPLETED" : "AWAITING_REVIEW", (await sim.Done(first))["stage"]!.ToString());
        var row = await sim.Done(next);
        Assert.Equal("CANCELLED", row["stage"]!.ToString());
        Assert.Equal(changed ? "STALE_DEVICE" : "PREDECESSOR_STOPPED", row["reason"]!.ToString());
        Assert.Null(row["epoch"]);
        Assert.Single(sim.W3C.Clicks);
    }
    [Fact]
    public void QueueRestartCancelsBeforePromotion()
    {
        var path = Path.Combine(tmp, "设备.db");
        var p = P;
        string queued;
        using (var db = new Store(path))
        {
            db.Register("d");
            db.Install(p.Manifest, p.Digest, p.Publisher, p.Parameters, Flow);
            var binding = db.Find(db.Bind("d", p.Manifest, p.Digest, p.Freeze()));
            db.Start(binding, true);
            queued = db.Reserve(binding, 120).Id;
        }
        using var reopened = new Store(path);
        Assert.Empty(reopened.Queue(null));
        Assert.Equal("AGENT_RESTART", reopened.Report().Single(x => x!["runId"]!.ToString() == queued)!["reason"]!.ToString());
        Assert.All(reopened.Report(), x => Assert.Equal("CANCELLED", x!["stage"]!.ToString()));
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void QueueMigrationBacksUpAndRollsBack(bool fail)
    {
        var path = Path.Combine(tmp, "v1.db");
        using (var db = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = File.ReadAllText(FileAt("storage/baseline.sql")) + File.ReadAllText(FileAt("storage/001.sql")) +
                  "INSERT INTO settings VALUES('agent','original');" + (fail ? "CREATE TABLE reservation(dummy);" : "");
            cmd.ExecuteNonQuery();
        }
        if (fail) Assert.Throws<SqliteException>(() => new Store(path));
        else { using var db = new Store(path); Assert.Equal("original", db.AgentId); }
        var backup = Assert.Single(Directory.GetFiles(tmp, "*.bak"));
        foreach (var file in new[] { backup, path })
        {
            using var db = new SqliteConnection($"Data Source={file};Mode=ReadOnly;Pooling=False");
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "PRAGMA user_version";
            Assert.Equal(file == backup || fail ? 1L : 3L, cmd.ExecuteScalar());
            cmd.CommandText = "SELECT value FROM settings WHERE name='agent'";
            Assert.Equal("original", cmd.ExecuteScalar());
        }
    }
}
