using QueenBee.Scripting;
// Offline only. Neither this simulated inventory nor the W3C server are linked into the product.
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using QueenBee.Agent;
using QueenBee.Contracts;
using QueenBee.Domain;
using QueenBee.Drivers;
using QueenBee.Storage;
using Xunit;

namespace QueenBee.Tests;

public partial class Suite
{
    sealed class SimulatedUsb : IDeviceDiscovery
    {
        public Phone[] Rows = [Phone(1), Phone(2), Phone(3)];
        public Task<Inventory> Scan(CancellationToken ct) => Task.FromResult(new Inventory("test", "test", "test", "test", "test", Rows));
        public async IAsyncEnumerable<Inventory> WatchAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            while (!ct.IsCancellationRequested) { yield return await Scan(ct); await Task.Delay(30, ct); }
        }
    }
    sealed class SimulatedW3C : HttpMessageHandler
    {
        public readonly ConcurrentDictionary<string, int> Pages = new();
        public readonly ConcurrentBag<string> Clicks = [];
        public readonly ConcurrentBag<string> Closed = [];
        public readonly ConcurrentBag<string> Sessions = [];
        public bool LoseAck, Block, Alert;
        public TaskCompletionSource? Release;
        public string? Echo = "match";
        public TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            Assert.Equal("127.0.0.1", request.RequestUri.Host);
            var segments = path.Split('/');
            var sid = segments.ElementAtOrDefault(2) ?? "";
            var body = request.Content == null ? null : await request.Content.ReadFromJsonAsync<JsonObject>(ct);
            object? value = null;
            if (path == "/status") value = new { ready = true, build = new { version = "4.1.0" } };
            else if (path == "/session")
            {
                var caps = body!["capabilities"]!["alwaysMatch"]!;
                var udid = caps["appium:udid"]!.ToString();
                var id = udid + "-" + Guid.NewGuid().ToString("N");
                Pages[id] = 2; Sessions.Add(id);
                value = new { sessionId = id, capabilities = new { udid = Echo == "match" ? udid : Echo } };
            }
            else if (request.Method == HttpMethod.Delete) Closed.Add(sid);
            else if (path.EndsWith("/sync")) value = new { bundleId = Policy.App };
            else if (path.EndsWith("/orientation")) value = "PORTRAIT";
            else if (path.EndsWith("/elements"))
            {
                var key = body!["value"]!.ToString();
                value = key == "XCUIElementTypeAlert" && !Alert ? Array.Empty<object>() :
                    new[] { new Dictionary<string, string> { { "element-6066-11e4-a52e-4f735466cecf", key } } };
            }
            else if (path.EndsWith("/label")) value = Pages[sid].ToString();
            else if (path.EndsWith("/click"))
            {
                Assert.EndsWith("nextPage/click", path);
                Clicks.Add(sid); Pages[sid]++;
                Started.TrySetResult();
                if (Release != null) await Release.Task.WaitAsync(ct);
                if (Block) await Task.Delay(Timeout.Infinite, ct);
                if (LoseAck) throw new HttpRequestException();
            }
            else if (path.EndsWith("/displayed") || path.EndsWith("/enabled") || path.EndsWith("/hittable")) value = true;
            else throw new Exception("Unexpected W3C route");
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { value }) };
        }
    }
    sealed class Offline : IDisposable
    {
        public Store Db = new(":memory:");
        public SimulatedW3C W3C = new();
        public SimulatedUsb Usb = new();
        public Coordinator Agent;
        public Offline()
        {
            var win = new WindowsHost();
            Agent = new(Db, Usb, new AppiumDriver(win, W3C), win, () => new Worker(Exe), true, true);
        }
        public async Task<Reply> Call(params string[] args) => await Agent.Handle(args, default);
        public async Task<string> Run(int i, int max = 3, string script = "PageFlow")
        {
            var install = await Call("script", "install", FileAt("samples/" + script));
            var bind = await Call("bind", "--device", Phone(i).Id, "--digest", install.Data!["digest"]!.ToString(),
                "--params", script == "PageFlow" ? "{\"maxPages\":" + max + "}" : "{}");
            var run = await Call("run", "--binding", bind.Data!["bindingId"]!.ToString());
            return run.Data!["runId"]!.ToString();
        }
        public async Task<JsonNode> Done(string run)
        {
            using var timeout = new CancellationTokenSource(15000);
            while (true)
            {
                var row = Db.Report().First(x => x!["runId"]!.ToString() == run)!;
                if (row["stage"]!.ToString() is not ("RUNNING" or "PAUSED" or "QUEUED")) return row;
                await Task.Delay(30, timeout.Token);
            }
        }
        public void Dispose() { W3C.Dispose(); Db.Dispose(); }
    }
    [Fact]
    public async Task SimulatedThreeDevicesTwoScripts()
    {
        using var sim = new Offline();
        var a = await sim.Run(1, 4); var b = await sim.Run(2, 2); var c = await sim.Run(3, 3, "DeviceInfo");
        foreach (var id in new[] { a, b, c }) Assert.Equal("COMPLETED", (await sim.Done(id))["stage"]!.ToString());
        Assert.Equal("CONFIRMED", (await sim.Done(a))["action"]!.ToString());
        Assert.StartsWith("test1-", Assert.Single(sim.W3C.Clicks));
        Assert.Equal(2, sim.W3C.Closed.Distinct().Count());
        var info = sim.Db.List().First(x => x!["id"]!.ToString() == "io.queenbee.info")!;
        await sim.Call("script", "uninstall", "--digest", info["digest"]!.ToString());
        Assert.Single(sim.Db.List());
    }
    [Fact]
    public async Task SimulatedStopOneInFlight()
    {
        using var sim = new Offline();
        sim.W3C.Block = true;
        var a = await sim.Run(1); var b = await sim.Run(2, 2);
        await sim.W3C.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Assert.ThrowsAsync<InvalidOperationException>(() => sim.Run(1));
        await sim.Call("stop", "--run", a);
        Assert.Equal("AWAITING_REVIEW", (await sim.Done(a))["stage"]!.ToString());
        Assert.Equal("COMPLETED", (await sim.Done(b))["stage"]!.ToString());
        Assert.Single(sim.W3C.Clicks);
    }
    [Fact]
    public async Task SimulatedNoRetryOnLostReceipt()
    {
        using var sim = new Offline(); sim.W3C.LoseAck = true;
        var r = await sim.Done(await sim.Run(1));
        Assert.Equal("UNKNOWN", r["action"]!.ToString());
        await Assert.ThrowsAsync<InvalidOperationException>(() => sim.Run(1));
        Assert.Single(sim.W3C.Clicks);
    }
    [Fact]
    public async Task SimulatedAlertBlocksTap()
    {
        using var sim = new Offline(); sim.W3C.Alert = true;
        Assert.Equal("FAILED", (await sim.Done(await sim.Run(1)))["stage"]!.ToString()); Assert.Empty(sim.W3C.Clicks);
    }
    [Fact]
    public async Task SimulatedReplugAndReboot()
    {
        using var sim = new Offline();
        var id = Phone(1).Id;
        await sim.Call("session", "--device", id);
        sim.Usb.Rows = [Phone(2)];
        await Assert.ThrowsAsync<InvalidOperationException>(() => sim.Call("session", "--device", id));
        sim.Usb.Rows = [Phone(1) with { UsbId = 40, Paired = false }];
        await Assert.ThrowsAsync<InvalidOperationException>(() => sim.Call("session", "--device", id));
        sim.Usb.Rows = [Phone(1) with { UsbId = 40, TunnelKey = "new" }];
        await sim.Call("session", "--device", id);
        Assert.Equal(2, sim.W3C.Closed.Distinct().Count());
        Assert.All(sim.W3C.Closed, s => Assert.StartsWith("test1-", s));
        Assert.Empty(sim.W3C.Clicks);
    }
}
