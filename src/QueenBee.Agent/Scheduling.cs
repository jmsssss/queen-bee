using QueenBee.Contracts;
using QueenBee.Domain;
using QueenBee.Drivers;
using QueenBee.Scripting;
using QueenBee.Storage;

namespace QueenBee.Agent;

public sealed partial class Coordinator
{
    long stopGeneration;
    bool closing;

    void ValidateTarget(Package pkg, Phone phone)
    {
        if (!pkg.Manifest.Targets.Contains(Policy.App)) throw new InvalidOperationException("UNSUPPORTED_TARGET");
        if (pkg.Manifest.Permissions.Any(x => x.StartsWith("ui.")) && Spec(phone).MissingApp is { } missing)
            throw new InvalidOperationException(missing);
        if (!fixture && pkg.Manifest.Permissions.Contains("ui.tap")) throw new InvalidOperationException("OBSERVE_ONLY");
    }

    async Task<Reply> Submit(string binding, bool enqueue, int seconds, CancellationToken ct)
    {
        var b = store.Find(binding);
        long generation;
        Slot? observed;
        lock (gate)
        {
            if (halted) throw new InvalidOperationException("BUSY_OR_HALTED");
            generation = stopGeneration;
            active.TryGetValue(b.DeviceId, out observed);
            if (observed != null && (!enqueue || !observed.Script || observed.Cancel.IsCancellationRequested))
                throw new InvalidOperationException("BUSY_OR_HALTED");
        }
        var package = Load(b.Digest);
        var phone = await RequirePhone(b.DeviceId, ct);
        ValidateTarget(package, phone);
        lock (gate)
        {
            ct.ThrowIfCancellationRequested();
            if (halted || generation != stopGeneration) throw new InvalidOperationException("BUSY_OR_HALTED");
            active.TryGetValue(phone.Id, out var current);
            if (observed != null && observed != current) throw new InvalidOperationException("QUEUE_CHANGED");
            if (current != null)
            {
                if (!enqueue || !current.Script || current.Cancel.IsCancellationRequested)
                    throw new InvalidOperationException("BUSY_OR_HALTED");
                if (!current.Phone.SameConnection(phone)) throw new InvalidOperationException("STALE_DEVICE");
                var item = store.Reserve(b, seconds);
                return Reply.Ok(new { runId = item.Id, stage = "QUEUED", item.Position, expiresUtc = item.Expires });
            }
            var run = store.Start(b, package.Manifest.MultiInstance);
            var slot = new Slot(phone, ct) { RunId = run.Id, Script = true };
            active.Add(phone.Id, slot);
            slot.Work = Task.Run(() => Execute(run, slot, package));
            return Reply.Ok(new { runId = run.Id, run.Epoch, stage = "RUNNING" });
        }
    }

    // Called under gate only after the previous session and Worker have been disposed.
    // Keep exclusive ownership of this device through asynchronous preflight.
    void Advance(Slot previous, string? failure)
    {
        var id = previous.Phone.Id;
        active.Remove(id);
        previous.Dispose();
        if (halted || failure != null || store.Unknown(id))
        {
            store.CancelQueue(id, halted ? "HALTED" : failure ?? "UNKNOWN");
            return;
        }
        if (store.Head(id) is not { } next) return;
        var slot = new Slot(previous.Phone, previous.Host) { Script = true };
        active.Add(id, slot);
        slot.Work = Task.Run(() => Promote(slot, next.Id, next.Binding));
    }
    async Task Promote(Slot slot, string ticket, Binding binding)
    {
        Run run;
        Package package;
        try
        {
            var ct = slot.Cancel.Token;
            ct.ThrowIfCancellationRequested();
            package = Load(binding.Digest);
            var current = await RequirePhone(binding.DeviceId, ct);
            if (!slot.Phone.SameConnection(current)) throw new InvalidOperationException("STALE_DEVICE");
            ValidateTarget(package, current);
            lock (gate)
            {
                ct.ThrowIfCancellationRequested();
                if (halted) throw new InvalidOperationException("HALTED");
                store.Expire();
                run = store.Start(binding, package.Manifest.MultiInstance, ticket);
                slot.RunId = run.Id;
            }
        }
        catch (Exception ex)
        {
            lock (gate)
            {
                var reason = Errors.Safe(ex);
                // A withdrawal or deadline applies only to that ticket.
                if (reason is "QUEUE_CHANGED" or "WAIT_TIMEOUT")
                {
                    store.Expire();
                    Advance(slot, null);
                }
                else Advance(slot, reason);
            }
            return;
        }
        await Execute(run, slot, package);
    }
}
