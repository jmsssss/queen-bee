using System.Text.Json;
using System.Text.Json.Nodes;
using QueenBee.Domain;
using QueenBee.Contracts;

namespace QueenBee.Scripting;

// Replay has no driver, device, Agent, or storage dependency. Only the caller's
// explicit synthetic events advance the script. Trace excludes user state/values.
public static class Replay
{
    public static JsonObject Load(string path)
    {
        if (new FileInfo(path).Length > 256 * 1024) throw new InvalidDataException("REPLAY_LIMIT");
        return JsonSerializer.Deserialize<JsonObject>(File.ReadAllBytes(path), Wire.Json)
            ?? throw new InvalidDataException("REPLAY_INPUT");
    }
    public static async Task<Reply> Run(Package package, JsonObject scenario, IRuntimeSupervisor worker, CancellationToken ct)
    {
        if (scenario["events"] is not JsonArray { Count: > 0 and <= 256 } events ||
            scenario["expectedStatus"] is not JsonValue || events[0]?["type"]?.ToString() != "start")
            throw new InvalidDataException("REPLAY_INPUT");
        var frozen = package.Freeze(scenario["parameters"]?.AsObject() ?? new());
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        await worker.Start(package.Source, timeout.Token);
        var pending = new Queue<JsonObject>();
        var seen = new HashSet<string>();
        var trace = new JsonArray();
        JsonNode? state = null;
        var status = "running";
        foreach (var ev in events)
        {
            if (status != "running") throw new InvalidDataException("REPLAY_AFTER_TERMINAL");
            var kind = ev?["type"]?.GetValue<string>();
            if (kind == "result")
            {
                if (!pending.TryDequeue(out var due) || due["id"]!.ToString() != ev!["effectId"]?.ToString() ||
                    ev["ok"] is not JsonValue flag || !flag.TryGetValue<bool>(out _))
                    throw new InvalidDataException("REPLAY_UNEXPECTED_RESULT");
            }
            else if (!(kind == "start" && trace.Count == 0) && kind is not ("pause" or "resume" or "stop" or "deviceLost" or "timer"))
                throw new InvalidDataException("REPLAY_EVENT");
            var step = await worker.Next(ev!, state, frozen, timeout.Token);
            state = step.State; status = step.Status;
            if (step.Effects.Length + pending.Count > 8) throw new InvalidDataException("BUSY");
            if (status != "running" && step.Effects.Length > 0) throw new InvalidDataException("TERMINAL_EFFECTS");
            if (status is not ("running" or "completed" or "cancelled" or "failed" or "unknown"))
                throw new InvalidDataException("REPLAY_STATUS");
            var ops = new JsonArray();
            foreach (var effect in step.Effects)
            {
                Policy.Check(package.Manifest, effect, true);
                var id = effect["id"]?.GetValue<string>() ?? "";
                if (id.Length is 0 or > 64 || !seen.Add(id)) throw new InvalidDataException("DUPLICATE_EFFECT");
                pending.Enqueue(effect);
                ops.Add(effect["op"]!.ToString());
            }
            trace.Add(new JsonObject { { "event", kind }, { "status", status }, { "operations", ops } });
        }
        var actual = trace.SelectMany(x => x!["operations"]!.AsArray()).Select(x => x!.ToString()).ToArray();
        var expected = scenario["expectedOperations"]?.AsArray().Select(x => x!.ToString()).ToArray();
        var matches = status == scenario["expectedStatus"]!.ToString() && status != "running" &&
            (expected == null || actual.SequenceEqual(expected)) && (status != "completed" || pending.Count == 0);
        var result = new { source = "OFFLINE_REPLAY", deviceActions = 0, package.Manifest.Id, package.Manifest.Version, package.Digest, status, matches, trace };
        return new(matches ? 0 : 4, matches ? "REPLAY_MATCH" : "REPLAY_MISMATCH", JsonSerializer.SerializeToNode(result, Wire.Json));
    }
}
