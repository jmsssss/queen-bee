
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using QueenBee.Contracts;
using QueenBee.Domain;
using QueenBee.Drivers;
using QueenBee.Scripting;
using QueenBee.Storage;

namespace QueenBee.Agent;

public sealed partial class Coordinator(Store store, IDeviceDiscovery usb, IDeviceDriver driver, IHostPlatform platform,
    Func<IRuntimeSupervisor> workerFactory, bool development, bool fixture)
{
    sealed class Slot(Phone phone, CancellationToken ct) : IDisposable
    {
        public readonly Phone Phone = phone;
        public readonly CancellationTokenSource Cancel = CancellationTokenSource.CreateLinkedTokenSource(ct);
        public readonly Queue<JsonObject> Queue = new(8);
        public volatile bool Pause;
        public bool Recovery, Script;
        public readonly CancellationToken Host = ct;
        public Task Work = Task.CompletedTask;
        public string RunId = "";
        public void Dispose() => Cancel.Dispose();
    }
    readonly Dictionary<string, Slot> active = [];
    readonly Lock gate = new();
    bool halted = store.Halted;
    string Trust => Path.Combine(Wire.Home, "trust");
    Package Load(string digest)
    {
        var pkg = Package.Verify(store.Blob(digest), development, Trust);
        if (pkg.Digest != digest) throw new InvalidDataException("DIGEST");
        return pkg;
    }
    SessionSpec Spec(Phone p) => new(p, Policy.App, Environment.GetEnvironmentVariable("QB_WDA_ID"),
        Environment.GetEnvironmentVariable("QB_WDA_BUILD") == "1");
    public async Task Monitor(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await foreach (var snapshot in usb.WatchAsync(ct))
                {
                    lock (gate)
                    {
                        store.Expire();
                        foreach (var slot in active.Values.ToArray())
                            if (!slot.Recovery && !snapshot.Rows.Any(slot.Phone.SameConnection)) slot.Cancel.Cancel();
                    }
                }
            }
            catch when (!ct.IsCancellationRequested)
            {
                lock (gate) foreach (var slot in active.Values.ToArray()) slot.Cancel.Cancel();
                await Task.Delay(4000, ct);
            }
        }
    }
    public async Task Drain()
    {
        Task[] tasks;
        lock (gate)
        {
            closing = true; halted = true; stopGeneration++;
            var slots = active.Values.ToArray();
            tasks = slots.Select(s => s.Work).ToArray();
            try { store.CancelQueue(null, "SHUTDOWN"); }
            finally { foreach (var slot in slots) slot.Cancel.Cancel(); }
        }
        await Task.WhenAll(tasks);
    }
    async Task<Reply> Inspect(bool doctor, CancellationToken ct)
    {
        var issues = new List<string>();
        Inventory? inv = null;
        try { inv = await usb.Scan(ct); } catch { issues.Add("USB_PROBE_FAILED · 检查 Node、npm ci 和 Apple USB 服务"); }
        var devices = new List<DeviceView>();
        foreach (var phone in inv?.Rows ?? [])
        {
            store.Register(phone.Id);
            var view = await driver.ProbeAsync(phone, ct);
            if (view.Issue == null && Spec(phone).MissingApp is { } missing)
                view = view with { Status = "NEEDS_ATTENTION", Issue = missing };
            if (view.Issue != null) issues.Add(phone.Id + " " + view.Issue);
            lock (gate)
            {
                if (active.ContainsKey(phone.Id)) view = view with { Status = "BUSY" };
                if (store.Unknown(phone.Id)) { view = view with { Status = "QUARANTINED", Issue = "UNKNOWN" }; issues.Add(phone.Id + " UNKNOWN"); }

            }
            devices.Add(view);
        }
        lock (gate) if (halted) issues.Add("LOCAL_HALT");
        if (!doctor) return new(inv == null ? 3 : 0, inv == null ? issues[0] : "OK", JsonSerializer.SerializeToNode(new { source = "usbmux/USB", devices }, Wire.Json));
        var server = await driver.Status(ct);
        var host = await platform.Inspect(ct);
        if (inv != null && (inv.Appium != "4.1.0" || inv.Xcuitest != "13.11.2" || inv.Wda != "17.6.0" || inv.Node != "24.24.0" || inv.RemoteXpc != "6.2.12"))
            issues.Add("DEPENDENCY_MISMATCH · 请恢复锁定版本");
        if (server != "4.1.0") issues.Add("APPIUM_OFFLINE_OR_VERSION · 在 tools/ios 启动锁定版本");
        if (inv != null && devices.Count == 0) issues.Add("NO_USB · 使用数据线连接并解锁、信任本机");
        if (platform.Windows && host.GetValueOrDefault("appleMobileDeviceService") != "Running") issues.Add("APPLE_MOBILE_DEVICE_SERVICE");
        if (!platform.Windows && SpecBuild() && (host.GetValueOrDefault("xcode") == "UNAVAILABLE" || host.GetValueOrDefault("appleDevelopmentIdentities") is "0" or "UNAVAILABLE")) issues.Add("CHECK_XCODE_SIGNING");
        if (platform.Windows && SpecBuild()) issues.Add("WINDOWS_NO_XCODE");
        var data = new
        {
            agent = store.AgentId,
            os = RuntimeInformation.OSDescription,
            arch = RuntimeInformation.ProcessArchitecture.ToString(),
            dotnet = Environment.Version.ToString(),
            host,
            node = inv?.Node,
            appium = inv?.Appium,
            server,
            xcuitest = inv?.Xcuitest,
            remoteXpc = inv?.RemoteXpc,
            registryPort = inv?.RegistryPort,
            runtime = LocalNode.Bundled ? "BUNDLED" : "PATH",
            wdaSource = inv?.Wda,
            wdaMode = SpecBuild() ? "xcodebuild" : "preinstalled",
            wdaSession = "UNVERIFIED",
            mode = fixture ? "FIXTURE" : "OBSERVE",
            development,
            source = "usbmux/USB",
            count = devices.Count,
            devices,
            issues
        };
        return new(issues.Count > 0 ? 3 : 0, issues.Count > 0 ? "NEEDS_ATTENTION" : "PROBE_OK", JsonSerializer.SerializeToNode(data, Wire.Json));
    }
    static bool SpecBuild() => Environment.GetEnvironmentVariable("QB_WDA_BUILD") == "1";
    async Task<Phone> RequirePhone(string id, CancellationToken ct)
    {
        var phone = (await usb.Scan(ct)).Rows.SingleOrDefault(x => x.Id == id) ?? throw new InvalidOperationException("OFFLINE");
        if ((await driver.ProbeAsync(phone, ct)).Issue is { } issue) throw new InvalidOperationException(issue);
        store.Register(id);
        return phone;
    }
    public async Task<Reply> Handle(string[] args, CancellationToken ct)
    {
        string Opt(string name, string? fallback = null)
        {
            var i = Array.IndexOf(args, "--" + name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback ?? throw new ArgumentException("MISSING_" + name);
        }
        switch (args.FirstOrDefault())
        {
            case "group": case "template": case "override": case "bindings": return Configure(args);
            case "batch": return await Batch(args, ct);
            case "doctor": case "devices": return await Inspect(args[0] == "doctor", ct);
            case "script" when args.Length >= 2:
                switch (args[1])
                {
                    case "list": return Reply.Ok(store.List());
                    case "replay":
                        {
                            var pkg = Load(Opt("digest"));
                            var scenario = Replay.Load(Opt("scenario"));
                            await using var worker = workerFactory();
                            return await Replay.Run(pkg, scenario, worker, ct);
                        }
                    case "install" when args.Length >= 3:
                        {
                            var blob = Package.Read(args[2]); var pkg = Package.Verify(blob, development, Trust);
                            store.Install(pkg.Manifest, pkg.Digest, pkg.Publisher, pkg.Parameters, blob, args.Contains("--approve-permissions"));
                            return Reply.Ok(new { pkg.Digest, pkg.Manifest, pkg.Publisher, pkg.Parameters });
                        }
                    case "uninstall": store.Expire(); store.Uninstall(Opt("digest")); return Reply.Ok(new { unloaded = true });
                }
                break;
            case "bind":
                {
                    var p = await RequirePhone(Opt("device"), ct);
                    var pkg = Load(Opt("digest"));
                    if (!pkg.Manifest.Targets.Contains(Policy.App)) throw new InvalidOperationException("UNSUPPORTED_TARGET");
                    JsonObject Layer(string key) => JsonSerializer.Deserialize<JsonObject>(Opt(key, "{}"), Wire.Json)!;
                    var saved = store.Configuration(pkg.Digest, p.Id, true) ?? new();
                    var frozen = pkg.Freeze(Layer("group"), saved, Layer("device-params"), Layer("params"));
                    return Reply.Ok(new { bindingId = store.Bind(p.Id, pkg.Manifest, pkg.Digest, frozen), p.Id, pkg.Digest, app = Policy.App });
                }
            case "recover": return await Recover(args, ct, _ => Task.CompletedTask);
            case "session":
                {
                    var p = await RequirePhone(Opt("device"), ct);
                    var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    using var slot = new Slot(p, ct) { Work = done.Task };
                    lock (gate)
                    {
                        if (halted || store.Unknown(p.Id) || !active.TryAdd(p.Id, slot)) throw new InvalidOperationException("BLOCKED");
                    }
                    try
                    {
                        string key; int page;
                        await using (var s = await driver.OpenSessionAsync(Spec(p), slot.Cancel.Token))
                        {
                            key = s.SessionKey; page = await s.Read("page", slot.Cancel.Token);
                        }
                        return Reply.Ok(new { p.Id, session = key, page, closed = true });
                    }
                    finally { lock (gate) active.Remove(p.Id); done.TrySetResult(); }
                }
            case "run":
                {
                    var enqueue = args.Contains("--enqueue");
                    if ((!enqueue && args.Contains("--wait-seconds")) ||
                       !int.TryParse(Opt("wait-seconds", "120"), out var seconds) || seconds is < 1 or > 600)
                        return new(2, "WAIT_RANGE");
                    return await Submit(Opt("binding"), enqueue, seconds, ct);
                }
            case "queue":
                lock (gate)
                {
                    store.Expire();
                    return Reply.Ok(new { capacity = Store.QueueCapacity, items = store.Queue(args.Contains("--device") ? Opt("device") : null) });
                }
            case "dequeue":
                lock (gate)
                {
                    store.Expire();
                    var id = Opt("run");
                    if (!store.Withdraw(id)) throw new InvalidOperationException("NOT_QUEUED");
                    return Reply.Ok(new { runId = id, stage = "CANCELLED" });
                }
            case "stop":
            case "pause":
            case "resume":
                {
                    var id = Opt("run");
                    lock (gate)
                    {
                        var slot = active.Values.SingleOrDefault(x => x.RunId == id && id.Length != 0) ?? throw new InvalidOperationException("STALE_RUN");
                        if (args[0] == "stop")
                        {
                            // Cancellation may inline Execute's finally and advance this device.
                            try { store.CancelQueue(slot.Phone.Id, "DEVICE_STOP"); }
                            finally { slot.Cancel.Cancel(); }
                        }
                        else slot.Pause = args[0] == "pause";
                        return Reply.Ok(new { requested = args[0], runId = id });
                    }
                }
            case "halt":
                lock (gate)
                {
                    halted = true; stopGeneration++;
                    var slots = active.Values.ToArray();
                    int withdrawn;
                    try
                    {
                        store.Halted = true;
                        withdrawn = store.CancelQueue(null, "HALTED");
                    }
                    finally { foreach (var slot in slots) slot.Cancel.Cancel(); }
                    return Reply.Ok(new { halted, pending = active.Count, withdrawn, devices = active.Keys.ToArray() });
                }
            case "reset": lock (gate) { if (closing || active.Count != 0) throw new InvalidOperationException("BUSY"); store.Halted = false; halted = false; return Reply.Ok(new { halted }); }
            case "review" when fixture:
                lock (gate)
                {
                    store.Review(Opt("run"), Opt("outcome"), Opt("evidence"));
                    return Reply.Ok(new { reviewed = true });
                }
            case "report": store.Expire(); return Reply.Ok(store.Report(args.Contains("--device") ? Opt("device") : null));
        }
        return new(2, "USAGE");
    }
    async Task Execute(Run run, Slot slot, Package pkg)
    {
        var stage = "FAILED";
        string? reason = null;
        slot.Cancel.CancelAfter(TimeSpan.FromMinutes(2));
        var ct = slot.Cancel.Token;
        try
        {
            await using var worker = workerFactory();
            await worker.Start(pkg.Source, ct);
            var parameters = JsonNode.Parse(run.Binding.Parameters)!.AsObject();
            await using var session = pkg.Manifest.Permissions.Any(x => x.StartsWith("ui.")) ?
                await driver.OpenSessionAsync(Spec(slot.Phone), ct) : null;
            object evt = new { type = "start" };
            JsonNode? state = null;
            string? action = null;
            int? lastPage = null, expected = null;
            var seen = new HashSet<string>();
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                if (slot.Pause)
                {
                    store.SetPaused(run, true);
                    while (slot.Pause) await Task.Delay(50, ct);
                    store.SetPaused(run, false);
                }
                var step = await worker.Next(evt, state, parameters, ct);
                state = step.State;
                if (step.Status != "running")
                {
                    if (step.Effects.Length + slot.Queue.Count != 0) throw new InvalidDataException("TERMINAL_EFFECTS");
                    stage = step.Status switch { "completed" => "COMPLETED", "cancelled" => "CANCELLED", "unknown" => "AWAITING_REVIEW", _ => "FAILED" };
                    break;
                }
                if (step.Effects.Length + slot.Queue.Count > 8) throw new InvalidOperationException("BUSY");
                foreach (var e in step.Effects)
                {
                    Policy.Check(pkg.Manifest, e, fixture);
                    slot.Queue.Enqueue(e);
                }
                if (!slot.Queue.TryDequeue(out var effect)) throw new InvalidDataException("EMPTY_STEP");
                var id = effect["id"]!.GetValue<string>();
                if (id.Length is 0 or > 64 || !seen.Add(id)) throw new InvalidDataException("DUPLICATE_EFFECT");
                object? value = null;
                int Timeout() => Math.Clamp(effect["timeoutMs"]?.GetValue<int>() ?? 3000, 1, 15000);
                switch (effect["op"]!.ToString())
                {
                    case "device.info": value = new { slot.Phone.Model, slot.Phone.Ios }; break;
                    case "timer": await Task.Delay(Timeout(), ct); break;
                    case "ui.read": value = lastPage = await session!.Read("page", ct); break;
                    case "ui.tap":
                        {
                            if (action != null || lastPage == null) throw new InvalidOperationException("PAGE_REQUIRED");
                            var current = await RequirePhone(slot.Phone.Id, ct);
                            if (!slot.Phone.SameConnection(current) || Spec(current).MissingApp != null) throw new InvalidOperationException("STALE_DEVICE");
                            await session!.PrepareTap("nextPage", ct);
                            lock (gate)
                            {
                                ct.ThrowIfCancellationRequested();
                                if (slot.Pause || halted) throw new InvalidOperationException("STOP_BEFORE_DISPATCH");
                                action = store.Dispatch(run, id);
                                expected = lastPage + 1;
                            }
                            await session.Tap(ct);
                            store.Mark(action, "UI_COMPLETED"); break;
                        }
                    case "ui.wait":
                        {
                            var n = effect["equals"]!.GetValue<int>();
                            value = await session!.Wait("page", n, Timeout(), ct);
                            if (action != null && n == expected && (int)value == n)
                            {
                                store.Mark(action, "CONFIRMED", "fixture:" + session.SessionKey + ":page=" + n);
                                action = null;
                            }
                            break;
                        }
                }
                evt = new { type = "result", effectId = id, ok = true, value };
            }
        }
        catch (OperationCanceledException) { stage = "CANCELLED"; reason = "STOP_TIMEOUT_OR_DISCONNECT"; }
        catch (Exception ex) { stage = "FAILED"; reason = Errors.Safe(ex); }
        finally
        {
            lock (gate)
            {
                if (stage == "COMPLETED" && ct.IsCancellationRequested) { stage = "CANCELLED"; reason = "STOP_TIMEOUT_OR_DISCONNECT"; }
                store.Finish(run, stage, reason);
                Advance(slot, stage == "COMPLETED" && !ct.IsCancellationRequested ? null : "PREDECESSOR_STOPPED");
            }
        }
    }
}
public static class Errors
{
    public static string Safe(Exception ex) => System.Text.RegularExpressions.Regex.IsMatch(ex.Message, @"\A[A-Z_0-9]{1,72}\z") ? ex.Message : ex.GetType().Name;
}
