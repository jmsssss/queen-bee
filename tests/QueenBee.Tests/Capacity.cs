using QueenBee.Agent;
using QueenBee.Contracts;
using QueenBee.Domain;
using QueenBee.Drivers;
using QueenBee.Storage;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace QueenBee.Tests;

public partial class Suite
{
    sealed class SimulatedWaiter(TaskCompletionSource all, Action started) : IRuntimeSupervisor
    {
        public Task Start(string source, CancellationToken ct) { started(); return Task.CompletedTask; }
        public async Task<Step> Next(object evt, JsonNode? state, JsonObject parameters, CancellationToken ct)
        {
            await all.Task.WaitAsync(ct);
            return new Step(null, [], "completed");
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
    [Fact]
    public async Task SimulatedHundredQueuesNoHardware()
    {
        const int n = 100;
        var inventory = new SimulatedUsb { Rows = Enumerable.Range(1, n).Select(Phone).ToArray() };
        using var db = new Store(":memory:");
        using var router = new SimulatedW3C();
        var win = new WindowsHost();
        var wait = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int count = 0;
        var agent = new Coordinator(db, inventory, new AppiumDriver(win, router), win,
            () => new SimulatedWaiter(wait, () => { if (Interlocked.Increment(ref count) == n) started.TrySetResult(); }), true, true);
        Task<Reply> Call(params string[] args) => agent.Handle(args, default);
        var package = await Call("script", "install", FileAt("samples/DeviceInfo"));
        var ids = new List<string>();
        var latencies = new List<double>();
        var begin = DateTimeOffset.UtcNow;
        foreach (var d in inventory.Rows)
        {
            var binding = await Call("bind", "--device", d.Id, "--digest", package.Data!["digest"]!.ToString());
            var b = binding.Data!["bindingId"]!.ToString();
            var running = await Call("run", "--binding", b);
            ids.Add(running.Data!["runId"]!.ToString());
            for (int j = 0; j < 2; j++)
            {
                var clock = Stopwatch.StartNew();
                var queued = await Call("run", "--binding", b, "--enqueue");
                latencies.Add(clock.Elapsed.TotalMilliseconds);
                ids.Add(queued.Data!["runId"]!.ToString());
            }
        }
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(n * 3, ids.Distinct().Count());
        Assert.Equal(n * 3, db.Report().Count);
        Assert.Equal(n * 2, db.Queue(null).Count);
        var halt = Stopwatch.StartNew();
        var r = await Call("halt");
        var elapsed = halt.Elapsed.TotalMilliseconds;
        Assert.Equal(2 * n, r.Data!["withdrawn"]!.GetValue<int>());
        await agent.Drain();
        Assert.Equal(n, count);
        foreach (var d in inventory.Rows)
        {
            var report = db.Report(d.Id);
            Assert.Equal(3, report.Count);
            Assert.All(report, x => Assert.Equal("CANCELLED", x!["stage"]!.ToString()));
        }
        Assert.Empty(router.Sessions);
        Assert.Empty(router.Clicks);
        latencies.Sort();
        double P(double q) => latencies[(int)Math.Ceiling(q * latencies.Count) - 1];
        var record = new
        {
            source = "SIMULATED_SCHEDULER_ONLY",
            storage = "SQLite in memory",
            realPhones = 0,
            realWorkers = 0,
            startUtc = begin,
            endUtc = DateTimeOffset.UtcNow,
            contexts = n,
            running = n,
            queued = n * 2,
            totalCancelled = n * 3,
            enqueueSamples = latencies.Count,
            p50Ms = P(.50),
            p95Ms = P(.95),
            p99Ms = P(.99),
            haltAckMs = elapsed,
            haltSamples = 1,
            startedAfterHalt = count - n
        };
        if (Environment.GetEnvironmentVariable("QB_BENCH_DIR") is { Length: > 0 } dir)
            File.WriteAllText(Path.Combine(dir, "scheduler.json"), JsonSerializer.Serialize(record, Wire.Json));
    }
    [Fact]
    public void ReadOnlyInspectLeavesQueueIntact()
    {
        var path = Path.Combine(tmp, "sample.db");
        var p = P;
        using var db = new Store(path);
        db.Register("d");
        db.Install(p.Manifest, p.Digest, p.Publisher, p.Parameters, Flow);
        var binding = db.Find(db.Bind("d", p.Manifest, p.Digest, p.Freeze()));
        db.Start(binding, true);
        db.Reserve(binding, 20);
        var result = JsonSerializer.SerializeToNode(Store.InspectReadOnly(path))!;
        Assert.True(result["readOnly"]!.GetValue<bool>());
        Assert.Equal(3, result["version"]!.GetValue<long>());
        Assert.Single(db.Queue(null));
        Assert.ThrowsAny<Exception>(() => Store.InspectReadOnly(path + "missing"));
        Assert.False(File.Exists(path + "missing"));
    }
    [Fact]
    public async Task FiveJintWorkersWithSimulatedSessionsStopOnlyOne()
    {
        using var sim = new Offline();
        sim.Usb.Rows = Enumerable.Range(1, 5).Select(Phone).ToArray();
        sim.W3C.Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var ids = await Task.WhenAll(Enumerable.Range(1, 5).Select(i => sim.Run(i)));
        using var until = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (sim.W3C.Clicks.Count < 5) await Task.Delay(30, until.Token);
        var queued = await WaitBehind(sim, await QueueBinding(sim, 2));
        await sim.Call("stop", "--run", ids[0]);
        Assert.Equal("AWAITING_REVIEW", (await sim.Done(ids[0]))["stage"]!.ToString());
        sim.W3C.Release.SetResult();
        foreach (var id in ids.Skip(1))
        {
            var row = await sim.Done(id);
            Assert.Equal("CONFIRMED", row["action"]!.ToString());
            Assert.Equal("COMPLETED", row["stage"]!.ToString());
        }
        Assert.Equal("COMPLETED", (await sim.Done(queued))["stage"]!.ToString());
        Assert.Equal(5, sim.W3C.Closed.Distinct().Count());
        Assert.Equal(5, sim.W3C.Clicks.Count);
        foreach (var p in sim.Usb.Rows) Assert.Single(sim.W3C.Clicks, x => x.StartsWith(p.Udid + "-", StringComparison.Ordinal));
    }
    [Fact]
    public void SimulatedDeviceFilterWithoutRendering()
    {
        var devices = Enumerable.Range(0, 500).Select(i => new DeviceView($"id{i:D3}", "iPhoneMock", "18.1", true, true, true, "TEST", null)).ToArray();
        Assert.Single(DeviceView.Filter(devices, "ID009"));
        Assert.Equal(500, DeviceView.Filter(devices, "iphone").Length);
        var values = new List<double>();
        var begin = DateTimeOffset.UtcNow;
        foreach (var i in Enumerable.Range(0, 500))
        {
            var key = $"ID{i:D3}";
            var clock = Stopwatch.StartNew();
            var result = DeviceView.Filter(devices, key);
            values.Add(clock.Elapsed.TotalMilliseconds);
            Assert.Equal(devices[i], Assert.Single(result));
        }
        values.Sort();
        if (Environment.GetEnvironmentVariable("QB_BENCH_DIR") is { Length: > 0 } dir)
            File.WriteAllText(Path.Combine(dir, "filter.json"), JsonSerializer.Serialize(new
            {
                source = "SIMULATED_FILTER_ONLY",
                rows = devices.Length,
                samples = values.Count,
                startUtc = begin,
                endUtc = DateTimeOffset.UtcNow,
                p50Ms = values[249],
                p95Ms = values[474],
                p99Ms = values[494],
                rendering = false,
                realDevices = 0
            }));
    }
}
