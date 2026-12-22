using System.Text;
using System.Text.Json.Nodes;
using QueenBee.Contracts;

namespace QueenBee.Storage;

public sealed partial class Store
{
    public bool Known(string id) => Scalar("SELECT 1 FROM device WHERE device_id=$p0", id) != null;
    public string[] Members(string group) => Rows("SELECT device_id FROM device_group WHERE name=$p0 ORDER BY device_id", group)
        .Select(row => row!["device_id"]!.ToString()).ToArray();
    public object[] Groups() => Rows("SELECT name,device_id FROM device_group ORDER BY name,device_id")
        .GroupBy(r => r!["name"]!.ToString()).Select(group => (object)new { name = group.Key, devices = group.Select(row => row!["device_id"]!.ToString()).ToArray() }).ToArray();

    public void SetMembers(string group, string[]? members, bool replace) => Atomic(() =>
    {
        var previous = Members(group);
        if (members == null && previous.Length == 0) throw new InvalidOperationException("NO_GROUP");
        if (members != null && previous.Length > 0 && !replace) throw new InvalidOperationException("GROUP_EXISTS");
        Execute("DELETE FROM device_group WHERE name=$p0", group);
        foreach (var id in members ?? [])
        {
            if (!Known(id)) throw new InvalidOperationException("UNREGISTERED_DEVICE");
            Execute("INSERT INTO device_group VALUES($p0,$p1)", group, id);
        }
    });

    public JsonArray Templates(string digest) => Rows("SELECT name,params_json AS parameters FROM package_template WHERE digest=$p0 ORDER BY name", digest);
    public JsonArray Overrides(string digest) => Rows("SELECT device_id AS deviceId,params_json AS parameters FROM device_override WHERE digest=$p0 ORDER BY device_id", digest);
    public JsonObject? Configuration(string digest, string key, bool device)
    {
        var value = Scalar(device ?
            "SELECT params_json FROM device_override WHERE digest=$p0 AND device_id=$p1" :
            "SELECT params_json FROM package_template WHERE digest=$p0 AND name=$p1", digest, key) as string;
        return value == null ? null : JsonNode.Parse(value)!.AsObject();
    }
    public void Configure(string digest, string key, bool device, JsonObject? values, bool replace) => Atomic(() =>
    {
        if (device && !Known(key)) throw new InvalidOperationException("UNREGISTERED_DEVICE");
        var old = Configuration(digest, key, device);
        if (values != null && old != null && !replace) throw new InvalidOperationException("CONFIG_EXISTS");
        if (values == null)
        {
            if (old == null) throw new InvalidOperationException("NO_CONFIG");
            Execute(device ? "DELETE FROM device_override WHERE digest=$p0 AND device_id=$p1" :
                "DELETE FROM package_template WHERE digest=$p0 AND name=$p1", digest, key);
            return;
        }
        Execute(device ? "INSERT OR REPLACE INTO device_override VALUES($p0,$p1,$p2)" :
            "INSERT OR REPLACE INTO package_template VALUES($p0,$p1,$p2)", digest, key, values.ToJsonString());
    });

    public record Prepared(string DeviceId, JsonObject Parameters, JsonObject Sources);
    public record Saved(string DeviceId, string BindingId, string ConfigHash);
    public List<Saved> BindMany(string batch, Manifest manifest, string digest, string? group, string? template, IEnumerable<Prepared> requests)
    {
        var saved = new List<Saved>();
        Atomic(() =>
        {
            if (Halted || Scalar("SELECT 1 FROM installed WHERE digest=$p0 AND payload IS NOT NULL", digest) == null)
                throw new InvalidOperationException("BLOCKED");
            foreach (var request in requests)
            {
                if (Unknown(request.DeviceId)) throw new InvalidOperationException("UNKNOWN");
                var id = Id();
                var json = request.Parameters.ToJsonString();
                var hash = Wire.Hash(Encoding.UTF8.GetBytes(json));
                Execute("INSERT INTO binding VALUES($p0,$p1,$p2,$p3,$p4,$p5)", id, request.DeviceId, manifest.Id, manifest.Version, digest, json);
                Execute("INSERT INTO binding_origin VALUES($p0,$p1,$p2,$p3,$p4,$p5,$p6)", id, batch, Now, group, template, hash, request.Sources.ToJsonString());
                saved.Add(new(request.DeviceId, id, hash));
            }
        });
        return saved;
    }
    public JsonArray Bindings(string? device, string? batch) => Rows("""
        SELECT b.binding_id AS bindingId,b.device_id AS deviceId,b.script_id AS script,b.version,b.digest,
          o.batch_id AS batchId,o.created_utc AS utc,o.group_name AS groupName,o.template_name AS templateName,o.config_hash AS configHash
        FROM binding b LEFT JOIN binding_origin o USING(binding_id)
        WHERE ($p0 IS NULL OR b.device_id=$p0) AND ($p1 IS NULL OR o.batch_id=$p1)
        ORDER BY b.rowid DESC LIMIT 500
        """, device, batch);
}
