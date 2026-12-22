using System.Text.Json.Nodes;
using QueenBee.Storage;
using Xunit;
namespace QueenBee.Tests;

public partial class Suite
{
    static async Task<string> PrepareGroup(Offline sim)
    {
        await sim.Call("devices");
        var digest = (await sim.Call("script", "install", FileAt("samples/PageFlow"))).Data!["digest"]!.ToString();
        await sim.Call("group", "save", "--name", "测试 A", "--devices", Phone(1).Id + "," + Phone(2).Id);
        await sim.Call("template", "save", "--digest", digest, "--name", "两页", "--params", "{\"maxPages\":2}");
        await sim.Call("override", "save", "--digest", digest, "--device", Phone(1).Id, "--params", "{\"maxPages\":5}");
        return digest;
    }
    static async Task<JsonNode> Preview(Offline sim, string digest, params string[] options)
        => (await sim.Call(["batch", "preview", "--digest", digest, "--group", "测试 A", "--template", "两页", .. options])).Data!;
    static async Task<JsonNode> CommitPlan(Offline sim, JsonNode preview)
        => (await sim.Call("batch", "bind", "--preview", preview["previewId"]!.ToString())).Data!;
    [Fact]
    public async Task ConfigurationPrecedenceIsolationAndOneUse()
    {
        using var sim = new Offline();
        var digest = await PrepareGroup(sim);
        var initial = await Preview(sim, digest);
        Assert.Equal(2, initial["ready"]!.GetValue<int>());
        foreach (var row in initial["rows"]!.AsArray())
        {
            var one = row!["deviceId"]!.ToString() == Phone(1).Id;
            Assert.Equal(one ? 5 : 2, row["parameters"]!["maxPages"]!.GetValue<int>());
            Assert.Equal(one ? "device" : "template", row["sources"]!["maxPages"]!.ToString());
        }
        var top = await Preview(sim, digest, "--params", "{\"maxPages\":6}");
        Assert.All(top["rows"]!.AsArray(), x => Assert.Equal("request", x!["sources"]!["maxPages"]!.ToString()));
        var saved = await CommitPlan(sim, initial);
        Assert.Equal(0, saved["started"]!.GetValue<int>());
        Assert.Empty(sim.Db.Report()); Assert.Empty(sim.W3C.Sessions);
        await Assert.ThrowsAsync<InvalidOperationException>(() => CommitPlan(sim, initial));
        await sim.Call("template", "save", "--digest", digest, "--name", "两页", "--replace", "--params", "{\"maxPages\":8}");
        await sim.Call("override", "delete", "--digest", digest, "--device", Phone(1).Id);
        await sim.Call("group", "delete", "--name", "测试 A");
        var list = await sim.Call("bindings", "--batch", saved["batchId"]!.ToString());
        Assert.Equal(2, list.Data!.AsArray().Count);
        foreach (var item in list.Data.AsArray())
        {
            var id = item!["bindingId"]!.ToString();
            var snapshot = sim.Db.Find(id);
            var first = snapshot.DeviceId == Phone(1).Id;
            Assert.Equal(first ? 5 : 2, J(snapshot.Parameters)["maxPages"]!.GetValue<int>());
            var submitted = await sim.Call("run", "--binding", id);
            var row = await sim.Done(submitted.Data!["runId"]!.ToString());
            Assert.Equal("COMPLETED", row["stage"]!.ToString());
        }
        Assert.StartsWith("test1-", Assert.Single(sim.W3C.Clicks));
    }
    [Fact]
    public async Task ConfigurationReadyOnlyAndAllOrNone()
    {
        using var sim = new Offline();
        var digest = await PrepareGroup(sim);
        sim.Usb.Rows = [Phone(1)];
        var all = await Preview(sim, digest);
        Assert.False(all["allowed"]!.GetValue<bool>());
        Assert.Null(all["previewId"]);
        Assert.Contains(all["rows"]!.AsArray(), x => x!["issue"]?.ToString() == "OFFLINE");
        var subset = await Preview(sim, digest, "--policy", "ready");
        var bound = await CommitPlan(sim, subset);
        Assert.Equal(1, bound["skipped"]!.GetValue<int>());
        Assert.Equal(Phone(1).Id, Assert.Single(bound["bindings"]!.AsArray())!["deviceId"]!.ToString());
        Assert.Empty(sim.W3C.Sessions);
    }
    [Theory]
    [InlineData("usb")]
    [InlineData("override")]
    [InlineData("group")]
    [InlineData("halt")]
    public async Task ConfigurationStalePreviewCannotBind(string action)
    {
        using var sim = new Offline();
        var digest = await PrepareGroup(sim);
        var plan = await Preview(sim, digest);
        switch (action)
        {
            case "usb": sim.Usb.Rows = [Phone(1) with { UsbId = 199 }, Phone(2)]; break;
            case "override": await sim.Call("override", "delete", "--digest", digest, "--device", Phone(1).Id); break;
            case "group": await sim.Call("group", "save", "--name", "测试 A", "--devices", Phone(2).Id, "--replace"); break;
            case "halt": await sim.Call("halt"); await sim.Call("reset"); break;
        }
        await Assert.ThrowsAsync<InvalidOperationException>(() => CommitPlan(sim, plan));
        Assert.Empty(sim.Db.Bindings(null, null));
    }
    [Fact]
    public async Task ConfigurationUnknownDevicesAndInvalidFieldsRollback()
    {
        using var sim = new Offline();
        var digest = await PrepareGroup(sim);
        await Assert.ThrowsAsync<InvalidOperationException>(() => sim.Call("group", "save", "--name", "测试 A", "--devices", Phone(2).Id + "," + Phone(74).Id, "--replace"));
        Assert.Equal(2, sim.Db.Members("测试 A").Length);
        await Assert.ThrowsAsync<ArgumentException>(() => sim.Call("group", "save", "--name", "重复", "--devices", Phone(1).Id + "," + Phone(1).Id));
        foreach (var text in new[] { "{\"maxPages\":99}", "{\"token\":1}", "{\"maxPages\":\"x\"}" })
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => sim.Call("template", "save", "--name", "错误", "--params", text, "--digest", digest));
        }
        var info = (await sim.Call("script", "install", FileAt("samples/DeviceInfo"))).Data!["digest"]!.ToString();
        Assert.Empty((await sim.Call("template", "list", "--digest", info)).Data!.AsArray());
        await Assert.ThrowsAsync<InvalidOperationException>(() => Preview(sim, info));
        Assert.Single((await sim.Call("template", "list", "--digest", digest)).Data!.AsArray());
    }
    [Fact]
    public async Task ConfigurationChangesCannotReplaceQueuedSnapshot()
    {
        using var sim = new Offline();
        var digest = await PrepareGroup(sim);
        var first = await BeginBlocked(sim);
        var plan = await Preview(sim, digest, "--enqueue");
        var batch = await CommitPlan(sim, plan);
        var binding = batch["bindings"]!.AsArray().Single(x => x!["deviceId"]!.ToString() == Phone(1).Id)!["bindingId"]!.ToString();
        var queued = await WaitBehind(sim, binding);
        await sim.Call("override", "save", "--digest", digest, "--device", Phone(1).Id, "--params", "{\"maxPages\":2}", "--replace");
        sim.W3C.Release!.SetResult();
        Assert.Equal("CONFIRMED", (await sim.Done(first))["action"]!.ToString());
        Assert.Equal("CONFIRMED", (await sim.Done(queued))["action"]!.ToString());
        Assert.Equal(2, sim.W3C.Clicks.Count);
    }
    [Fact]
    public void ConfigurationStorePersistsWithoutUpdatingOldBindings()
    {
        var path = Path.Combine(tmp, "分组.db");
        var pkg = P;
        using (var db = new Store(path))
        {
            db.Register("d");
            db.Install(pkg.Manifest, pkg.Digest, pkg.Publisher, pkg.Parameters, Flow);
            db.SetMembers("组", ["d"], false);
            db.Configure(pkg.Digest, "T", false, J("{\"maxPages\":4}"), false);
        }
        using var saved = new Store(path);
        Assert.Equal("d", Assert.Single(saved.Members("组")));
        Assert.Equal("4", saved.Configuration(pkg.Digest, "T", false)!["maxPages"]!.ToString());
    }
}
