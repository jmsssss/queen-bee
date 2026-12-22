using System.Diagnostics;
using System.Text.Json;
using QueenBee.Contracts;
using QueenBee.Drivers;

namespace QueenBee.Agent;

public sealed partial class Coordinator
{
    // Retain the real session until the specified transport loss. No click is
    // dispatched, and no old session can be used as the replacement.
    public async Task<Reply> Recover(string[] args, CancellationToken ct, Func<Reply, Task> progress)
    {
        string Arg(string name, string fallback)
        {
            var index = Array.IndexOf(args, name);
            return index < 0 ? fallback : index + 1 < args.Length ? args[index + 1] : "";
        }
        var device = Arg("--device", "");
        var scenario = Arg("--case", "usb");
        if (device.Length == 0 || scenario is not ("usb" or "reboot" or "tunnel") ||
            !int.TryParse(Arg("--seconds", "240"), out var seconds) || seconds is < 1 or > 900)
            return new(2, "RECOVERY_OPTIONS");

        var previous = await RequirePhone(device, ct);
        using var slot = new Slot(previous, ct) { Recovery = true };
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        slot.Work = done.Task;
        lock (gate)
        {
            if (halted || store.Unknown(device) || !active.TryAdd(device, slot)) throw new InvalidOperationException("BLOCKED");
        }
        var watch = Stopwatch.StartNew();
        var token = slot.Cancel.Token;
        var checks = 0;
        var stage = "OPENING";
        async Task Emit(string value, object? detail = null)
        {
            stage = value;
            await progress(new(100, stage, JsonSerializer.SerializeToNode(new
            {
                device,
                scenario,
                observedAt = DateTimeOffset.UtcNow,
                elapsedMs = watch.ElapsedMilliseconds,
                detail
            }, Wire.Json)));
        }
        IDeviceSession? original = null;
        try
        {
            var epoch = store.NextEpoch(device);
            original = await driver.OpenSessionAsync(Spec(previous), token);
            var oldKey = original.SessionKey;
            var page = await original.Read("page", token);
            slot.Cancel.CancelAfter(TimeSpan.FromSeconds(seconds));
            await Emit("LIVE_SESSION", new { session = oldKey, page, epoch });
            long? lostAt = null;
            bool oldClosed = false;
            var lastRead = watch.Elapsed;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                var snapshot = await usb.Scan(token);
                var current = snapshot.Rows.SingleOrDefault(p => p.Id == device);
                checks++;
                if (lostAt == null)
                {
                    bool gone = scenario == "tunnel"
                        ? current is { Paired: true, Tunnel: false } && current.UsbId == previous.UsbId &&
                          current.Issue is null or "START_REMOTEXPC" or "TUNNEL_UNREACHABLE" or "TUNNEL_NOT_READY"
                        : current == null;
                    if (!gone)
                    {
                        if (current == null || !previous.SameConnection(current))
                            return new(3, "ATTACHMENT_CHANGED_WITHOUT_OBSERVED_LOSS");
                        if (watch.Elapsed - lastRead > TimeSpan.FromSeconds(20))
                        {
                            await original!.Read("page", token);
                            lastRead = watch.Elapsed;
                        }
                    }
                    else
                    {
                        lostAt = watch.ElapsedMilliseconds;
                        await Emit(scenario == "tunnel" ? "TUNNEL_LOST" : "OFFLINE");
                        try { await original!.DisposeAsync(); oldClosed = true; }
                        catch (Exception ex) { await Emit("OLD_CLOSE_UNCONFIRMED", new { reason = Errors.Safe(ex) }); }
                        finally { original = null; }
                    }
                }
                else if (current != null)
                {
                    if (current.Udid != previous.Udid || (current.Paired && (current.Ios != previous.Ios || current.Model != previous.Model)))
                        return new(3, "DEVICE_OR_OS_CHANGED");
                    if (scenario == "tunnel" && current.UsbId != previous.UsbId) return new(3, "USB_ALSO_CHANGED");
                    var reason = (await driver.ProbeAsync(current, token)).Issue ?? Spec(current).MissingApp;
                    if (reason == null && current.TunnelKey == previous.TunnelKey) reason = "WAIT_NEW_TUNNEL";
                    if (reason == null)
                    {
                        var nextEpoch = store.NextEpoch(device);
                        await Emit("OPENING_REPLACEMENT", new { epoch = nextEpoch });
                        string key; int newPage;
                        await using (var fresh = await driver.OpenSessionAsync(Spec(current), token))
                        {
                            key = fresh.SessionKey;
                            if (key == oldKey) return new(4, "SESSION_REUSED");
                            newPage = await fresh.Read("page", token);
                            if (!(await usb.Scan(token)).Rows.Any(current.SameConnection)) return new(3, "LOST_DURING_VERIFY");
                        }
                        token.ThrowIfCancellationRequested();
                        return Reply.Ok(new
                        {
                            device,
                            scenario,
                            stage = "NEW_SESSION",
                            oldSession = oldKey,
                            session = key,
                            oldEpoch = epoch,
                            epoch = nextEpoch,
                            oldClosed,
                            closed = true,
                            pageBefore = page,
                            pageAfter = newPage,
                            readOnly = true,
                            checks,
                            recoveryMs = watch.ElapsedMilliseconds - lostAt.Value,
                            elapsedMs = watch.ElapsedMilliseconds
                        });
                    }
                    if (reason != stage) await Emit(reason);
                }
                await Task.Delay(400, token);
            }
        }
        catch (OperationCanceledException)
        {
            return new(3, "NEEDS_ATTENTION", JsonSerializer.SerializeToNode(new { device, scenario, stage, checks, elapsedMs = watch.ElapsedMilliseconds }));
        }
        finally
        {
            try { if (original != null) await original.DisposeAsync(); }
            finally { lock (gate) active.Remove(device); done.TrySetResult(); }
        }
    }
}
