using QueenBee.Contracts;
using QueenBee.Drivers;
using QueenBee.Scripting;
using QueenBee.Storage;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace QueenBee.Agent;

public sealed partial class Coordinator
{
    sealed class Options
    {
        readonly Dictionary<string, string> options = [];
        public Options(string[] args, params string[] allowed)
        {
            for (int i = 0; i < args.Length; i++)
            {
                var key = args[i];
                if (!allowed.Contains(key) || options.ContainsKey(key)) throw new ArgumentException("OPTION");
                if (key is "--enqueue" or "--replace") { options.Add(key, "1"); continue; }
                if (++i == args.Length || string.IsNullOrWhiteSpace(args[i]) || args[i].StartsWith("--"))
                    throw new ArgumentException("OPTION_VALUE");
                options.Add(key, args[i]);
            }
        }
        public string? Get(string key) => options.GetValueOrDefault(key);
        public string Need(string key) => Get(key) ?? throw new ArgumentException("OPTION_REQUIRED");
        public string Name(string key)
        {
            var text = Need(key).Trim().Normalize();
            if (!Regex.IsMatch(text, @"\A[\p{L}\p{N}][\p{L}\p{N}\p{M} ._-]{0,47}\z")) throw new ArgumentException("INVALID_NAME");
            return text;
        }
        public string[] Ids()
        {
            var ids = Need("--devices").Split(',', StringSplitOptions.TrimEntries);
            if (ids.Length > 100 || ids.Any(x => !Regex.IsMatch(x, @"\A[0-9a-f]{16}\z")) || ids.Distinct().Count() != ids.Length)
                throw new ArgumentException("UNIQUE_DEVICE_IDS_REQUIRED");
            return ids.Order(StringComparer.Ordinal).ToArray();
        }
        public JsonObject Parameters()
        {
            var json = Need("--params");
            if (json.Length > 16384) throw new ArgumentException("PARAMETER_LIMIT");
            var result = JsonSerializer.Deserialize<JsonObject>(json, Wire.Json) ?? throw new ArgumentException("PARAMETERS");
            if (result.Any(k => k.Value is JsonArray or JsonObject)) throw new ArgumentException("SCALAR_PARAMETERS_ONLY");
            return result;
        }
    }

    Reply Configure(string[] args)
    {
        if (args is ["bindings", ..])
        {
            var filters = new Options(args[1..], "--device", "--batch");
            return Reply.Ok(store.Bindings(filters.Get("--device"), filters.Get("--batch")));
        }
        if (args.Length < 2 || args[1] is not ("list" or "save" or "delete")) return new(2, "USAGE");
        var op = args[1];
        if (args[0] == "group")
        {
            var options = new Options(args[2..], op switch
            {
                "list" => [],
                "save" => ["--name", "--devices", "--replace"],
                _ => ["--name"]
            });
            if (op == "list") return Reply.Ok(store.Groups());
            var group = options.Name("--name");
            var members = op == "save" ? options.Ids() : null;
            lock (gate) store.SetMembers(group, members, options.Get("--replace") != null);
            return Reply.Ok(new { name = group, count = members?.Length ?? 0 });
        }
        bool device = args[0] == "override";
        var flag = device ? "--device" : "--name";
        var opts = new Options(args[2..], op switch
        {
            "list" => ["--digest"],
            "save" => ["--digest", flag, "--params", "--replace"],
            _ => ["--digest", flag]
        });
        var digest = opts.Need("--digest");
        var pkg = Load(digest);
        if (op == "list")
        {
            var rows = device ? store.Overrides(digest) : store.Templates(digest);
            foreach (var row in rows) row!["parameters"] = JsonNode.Parse(row["parameters"]!.ToString());
            return Reply.Ok(rows);
        }
        var key = device ? opts.Need(flag) : opts.Name(flag);
        JsonObject? values = null;
        if (op == "save")
        {
            values = opts.Parameters();
            if (device) pkg.ValidateLayer(values);
            else pkg.Freeze(values);
        }
        lock (gate) store.Configure(digest, key, device, values, opts.Get("--replace") != null);
        return Reply.Ok(new { key, digest, saved = values != null });
    }

    sealed record Plan(string Digest, string? Group, string[]? Devices, string? Template, JsonObject Parameters, bool Partial, bool Enqueue);
    sealed record Snapshot(Plan Plan, long Deadline, long Generation, string Hash);
    sealed record Target(string DeviceId, string? Connection, JsonObject Parameters, JsonObject Sources, string? Issue);
    readonly Dictionary<string, Snapshot> previews = [];

    async Task<Reply> Batch(string[] args, CancellationToken ct)
    {
        Plan plan;
        Snapshot? previous = null;
        string token;
        if (args is ["batch", "preview", ..])
        {
            var o = new Options(args[2..], "--digest", "--group", "--devices", "--template", "--params", "--policy", "--enqueue");
            if ((o.Get("--group") == null) == (o.Get("--devices") == null)) throw new ArgumentException("ONE_TARGET_REQUIRED");
            var policy = o.Get("--policy") ?? "all";
            if (policy is not ("all" or "ready")) throw new ArgumentException("POLICY");
            plan = new(o.Need("--digest"), o.Get("--group") == null ? null : o.Name("--group"),
                o.Get("--devices") == null ? null : o.Ids(), o.Get("--template") == null ? null : o.Name("--template"),
                o.Get("--params") == null ? new() : o.Parameters(), policy == "ready", o.Get("--enqueue") != null);
            token = Guid.NewGuid().ToString("N");
        }
        else if (args is ["batch", "bind", "--preview", var key])
        {
            token = key;
            lock (gate)
            {
                if (!previews.Remove(token, out previous) || previous.Deadline <= Environment.TickCount64 || previous.Generation != stopGeneration)
                    throw new InvalidOperationException("PREVIEW_EXPIRED");
                plan = previous.Plan;
            }
        }
        else return new(2, "USAGE");

        var package = Load(plan.Digest);
        var inv = await usb.Scan(ct);
        var phones = inv.Rows.ToDictionary(x => x.Id);
        bool missingServer = package.Manifest.Permissions.Any(x => x.StartsWith("ui.")) && await driver.Status(ct) != "4.1.0";
        var views = new Dictionary<string, DeviceView>();
        foreach (var phone in inv.Rows) views.Add(phone.Id, await driver.ProbeAsync(phone, ct));
        lock (gate)
        {
            ct.ThrowIfCancellationRequested();
            store.Expire();
            foreach (var phone in inv.Rows) store.Register(phone.Id);
            var ids = plan.Devices ?? store.Members(plan.Group!);
            if (ids.Length == 0) throw new InvalidOperationException("NO_GROUP");
            JsonObject template = plan.Template == null ? new() : store.Configuration(plan.Digest, plan.Template, false)
                ?? throw new InvalidOperationException("NO_TEMPLATE");
            var queue = store.Queue(null).GroupBy(x => x!["deviceId"]!.ToString()).ToDictionary(g => g.Key, g => g.Count());
            var rows = new List<Target>();
            foreach (var id in ids)
            {
                var device = store.Configuration(plan.Digest, id, true) ?? new();
                var frozen = package.Freeze(template, device, plan.Parameters);
                var sources = new JsonObject();
                foreach (var field in frozen.Select(x => x.Key))
                    sources[field] = plan.Parameters.ContainsKey(field) ? "request" : device.ContainsKey(field) ? "device" : template.ContainsKey(field) ? "template" : "default";
                var view = views.GetValueOrDefault(id);
                string? issue = halted ? "HALTED" : !store.Known(id) ? "UNREGISTERED_DEVICE" : store.Unknown(id) ? "UNKNOWN" :
                    view == null ? "OFFLINE" : view.Issue ?? (missingServer ? "APPIUM_OFFLINE" : null);
                if (issue == null)
                {
                    try
                    {
                        var phone = phones[id];
                        ValidateTarget(package, phone);
                        if (active.TryGetValue(id, out var current) && (!plan.Enqueue || !current.Script ||
                            current.Cancel.IsCancellationRequested || !current.Phone.SameConnection(phone) || queue.GetValueOrDefault(id) >= Store.QueueCapacity))
                            issue = "BUSY";
                    }
                    catch (InvalidOperationException ex) { issue = Errors.Safe(ex); }
                }
                rows.Add(new(id, view?.Generation, frozen, sources, issue));
            }
            var ready = rows.Where(x => x.Issue == null).ToArray();
            var allowed = ready.Length > 0 && (plan.Partial || ready.Length == rows.Count);
            var hash = Wire.Hash(JsonSerializer.SerializeToUtf8Bytes(rows, Wire.Json));
            if (previous != null)
            {
                if (previous.Deadline <= Environment.TickCount64 || previous.Generation != stopGeneration || previous.Hash != hash)
                    throw new InvalidOperationException("PREVIEW_CHANGED");
                if (!allowed) throw new InvalidOperationException("BATCH_BLOCKED");
                var bindings = store.BindMany(token, package.Manifest, plan.Digest, plan.Group, plan.Template,
                    ready.Select(x => new Store.Prepared(x.DeviceId, x.Parameters, x.Sources)));
                return Reply.Ok(new { batchId = token, bindings, skipped = rows.Count - ready.Length, started = 0 });
            }
            foreach (var stale in previews.Where(x => x.Value.Deadline <= Environment.TickCount64).Select(x => x.Key).ToArray())
                previews.Remove(stale);
            if (allowed)
            {
                if (previews.Count >= 128) throw new InvalidOperationException("PREVIEW_LIMIT");
                previews.Add(token, new(plan, Environment.TickCount64 + 60000, stopGeneration, hash));
            }
            return Reply.Ok(new { previewId = allowed ? token : null, validSeconds = 60, allowed, policy = plan.Partial ? "ready" : "all", ready = ready.Length, rows });
        }
    }
}
