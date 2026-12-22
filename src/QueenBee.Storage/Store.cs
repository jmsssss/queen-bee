using Microsoft.Data.Sqlite;
using QueenBee.Contracts;
using QueenBee.Domain;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace QueenBee.Storage;

public sealed partial class Store : IDisposable
{
    readonly SqliteConnection db;
    readonly Lock gate = new();
    static string Now => DateTimeOffset.UtcNow.ToString("O");
    static string Id() => Guid.NewGuid().ToString("N");
    public Store(string path)
    {
        db = new(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false, ForeignKeys = true }.ToString());
        try { Initialize(path); }
        catch { db.Dispose(); throw; }
    }
    void Initialize(string path)
    {
        db.Open();
        Execute("PRAGMA journal_mode=WAL; PRAGMA synchronous=FULL;");
        var version = Convert.ToInt32(Scalar("PRAGMA user_version"));
        if (version > 3) throw new InvalidOperationException("NEWER_DATABASE");
        if (version < 3)
        {
            if (path != ":memory:" && Convert.ToInt32(Scalar("SELECT COUNT(*) FROM sqlite_master WHERE type='table'")) > 0)
            {
                using var copy = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path + $".v{version}." + Id() + ".bak", Pooling = false }.ToString());
                copy.Open(); db.BackupDatabase(copy);
                using var verify = copy.CreateCommand();
                verify.CommandText = "PRAGMA quick_check";
                if (!Equals(verify.ExecuteScalar(), "ok")) throw new InvalidDataException("BACKUP_CHECK_FAILED");
            }
            Atomic(() =>
            {
                if (version == 0)
                {
                    if (Scalar("SELECT name FROM sqlite_master WHERE name='device'") == null) Script("baseline.sql");
                    Script("001.sql");
                }
                if (version < 2) Script("002.sql");
                Script("003.sql");
            });
        }
        Atomic(() =>
        {
            CancelQueue(null, "AGENT_RESTART");
            Execute("INSERT OR IGNORE INTO settings VALUES('agent',$p0)", Id());
            Execute("UPDATE action SET stage='UNKNOWN' WHERE stage IN ('DISPATCHING','UI_COMPLETED')");
            Execute("UPDATE action SET stage='CANCELLED' WHERE stage IN ('QUEUED','PRECHECKED')");
            Execute("""
              UPDATE run SET stage=CASE WHEN EXISTS(SELECT 1 FROM action WHERE action.run_id=run.run_id AND stage='UNKNOWN')
                THEN 'AWAITING_REVIEW' ELSE 'CANCELLED' END WHERE stage IN ('RUNNING','CREATED','PAUSED','PAUSING')
              """);
        });
    }
    public bool Halted
    {
        get => Equals(Scalar("SELECT value FROM settings WHERE name='halted'"), "1");
        set => Execute("INSERT OR REPLACE INTO settings VALUES('halted',$p0)", value ? "1" : "0");
    }
    public void Review(string runId, string outcome, string reference)
    {
        if (outcome is not ("CONFIRMED" or "REJECTED") ||
           !System.Text.RegularExpressions.Regex.IsMatch(reference, @"\A[A-Za-z0-9_-]{6,64}\z"))
            throw new InvalidDataException("EVIDENCE_REQUIRED");
        Atomic(() =>
        {
            var action = Scalar("SELECT a.action_id FROM action a JOIN run r USING(run_id) WHERE run_id=$p0 AND r.stage='AWAITING_REVIEW' AND a.stage='UNKNOWN'", runId) as string
                ?? throw new InvalidOperationException("NO_UNKNOWN");
            Mark(action, outcome, "manual:" + reference);
            var stage = outcome == "CONFIRMED" ? "COMPLETED" : "FAILED";
            Execute("UPDATE run SET stage=$p0 WHERE run_id=$p1", stage, runId);
            Log(runId, stage, "MANUAL_FIXTURE_REVIEW");
        });
    }
    public string AgentId => (string)Scalar("SELECT value FROM settings WHERE name='agent'")!;
    void Script(string suffix)
    {
        var asm = typeof(Store).Assembly;
        using var r = new StreamReader(asm.GetManifestResourceStream(asm.GetManifestResourceNames().Single(x => x.EndsWith(suffix)))!);
        Execute(r.ReadToEnd());
    }
    void Atomic(Action f)
    {
        lock (gate)
        {
            Execute("BEGIN IMMEDIATE");
            try { f(); Execute("COMMIT"); } catch { Execute("ROLLBACK"); throw; }
        }
    }
    SqliteCommand Command(string sql, object?[] args)
    {
        var cmd = db.CreateCommand(); cmd.CommandText = sql;
        for (var i = 0; i < args.Length; i++) cmd.Parameters.AddWithValue("$p" + i, args[i] ?? DBNull.Value);
        return cmd;
    }
    int Execute(string sql, params object?[] args) { lock (gate) { using var cmd = Command(sql, args); return cmd.ExecuteNonQuery(); } }
    object? Scalar(string sql, params object?[] args) { lock (gate) { using var cmd = Command(sql, args); return cmd.ExecuteScalar(); } }
    JsonArray Rows(string sql, params object?[] args)
    {
        lock (gate)
        {
            using var cmd = Command(sql, args);
            using var reader = cmd.ExecuteReader();
            var rows = new JsonArray();
            while (reader.Read())
            {
                var row = new JsonObject();
                for (int i = 0; i < reader.FieldCount; i++) if (!reader.IsDBNull(i)) row[reader.GetName(i)] = reader.GetValue(i).ToString();
                rows.Add(row);
            }
            return rows;
        }
    }
    public void Register(string id) => Execute("INSERT OR IGNORE INTO device VALUES($p0,$p1,0,$p0)", id, AgentId);
    public void Install(Manifest m, string digest, string publisher, JsonObject schema, byte[] blob, bool approve = false) => Atomic(() =>
    {
        var existing = Scalar("SELECT digest FROM package WHERE script_id=$p0 AND version=$p1", m.Id, m.Version);
        if (existing != null && !Equals(existing, digest)) throw new InvalidOperationException("VERSION_CONFLICT");
        if (existing == null)
        {
            var previous = Rows("SELECT i.publisher,i.manifest,p.version FROM package p JOIN installed i USING(digest) WHERE p.script_id=$p0", m.Id);
            foreach (var row in previous)
            {
                if (Version.Parse(row!["version"]!.ToString()) > Version.Parse(m.Version)) throw new InvalidOperationException("DOWNGRADE");
                var old = JsonSerializer.Deserialize<Manifest>(row["manifest"]!.ToString(), Wire.Json)!;
                if (row["publisher"]!.ToString() != publisher || (!approve && m.Permissions.Except(old.Permissions).Any())) throw new InvalidOperationException("PUBLISHER_OR_PERMISSION_CHANGE");
            }
            Execute("INSERT INTO package VALUES($p0,$p1,$p2)", m.Id, m.Version, digest);
        }
        Execute("""
          INSERT INTO installed VALUES($p0,$p1,$p2,$p3,$p4,$p5)
          ON CONFLICT(digest) DO UPDATE SET payload=excluded.payload
          """, digest, publisher, JsonSerializer.Serialize(m, Wire.Json), schema.ToJsonString(), blob, Now);
    });
    public JsonArray List() => Rows("""
       SELECT p.script_id AS id,p.version,p.digest,i.publisher,i.manifest,i.schema_json AS schema
       FROM package p JOIN installed i USING(digest) WHERE i.payload IS NOT NULL ORDER BY i.installed_utc DESC
       """);
    public void Uninstall(string digest) => Atomic(() =>
    {
        if (Scalar("""
          SELECT 1 FROM binding b JOIN reservation q USING(binding_id) WHERE digest=$p0 AND q.status='QUEUED'
          UNION ALL
          SELECT 1 FROM binding b JOIN run r USING(binding_id) WHERE digest=$p0
          AND r.stage IN ('RUNNING','PAUSED','PAUSING','AWAITING_REVIEW')
          """, digest) != null) throw new InvalidOperationException("BUSY_OR_UNKNOWN");
        if (Execute("UPDATE installed SET payload=NULL WHERE digest=$p0 AND payload IS NOT NULL", digest) != 1) throw new InvalidOperationException("NOT_INSTALLED");
    });
    public byte[] Blob(string digest) => Scalar("SELECT payload FROM installed WHERE digest=$p0", digest) as byte[] ?? throw new InvalidOperationException("NOT_INSTALLED");
    public string Bind(string device, Manifest m, string digest, JsonObject frozen)
    {
        var id = Id();
        Atomic(() =>
        {
            if (Unknown(device)) throw new InvalidOperationException("UNKNOWN");
            Execute("INSERT INTO binding VALUES($p0,$p1,$p2,$p3,$p4,$p5)", id, device, m.Id, m.Version, digest, frozen.ToJsonString());
        });
        return id;
    }
    public Binding Find(string id)
    {
        var row = Rows("SELECT * FROM binding WHERE binding_id=$p0", id).FirstOrDefault() ?? throw new InvalidOperationException("NO_BINDING");
        string F(string key) => row[key]!.ToString();
        return new(id, F("device_id"), F("script_id"), F("version"), F("digest"), F("params_json"));
    }
    public bool Unknown(string device) => Scalar("SELECT 1 FROM action WHERE device_id=$p0 AND stage='UNKNOWN'", device) != null;
    public long NextEpoch(string deviceId) => (long)Scalar("UPDATE device SET epoch=epoch+1 WHERE device_id=$p0 RETURNING epoch", deviceId)!;
    public Run Start(Binding b, bool multi, string? reservation = null)
    {
        Run? run = null;
        Atomic(() =>
        {
            if (Unknown(b.DeviceId)) throw new InvalidOperationException("UNKNOWN");
            if (Scalar("SELECT 1 FROM installed WHERE digest=$p0 AND payload IS NOT NULL", b.Digest) == null) throw new InvalidOperationException("NOT_INSTALLED");
            if (Scalar("""
                SELECT 1 FROM run r JOIN binding b USING(binding_id) WHERE r.stage IN ('RUNNING','PAUSING','PAUSED')
                AND (r.device_id=$p0 OR ($p1=0 AND b.script_id=$p2))
                """, b.DeviceId, multi, b.Script) != null) throw new InvalidOperationException("BUSY");
            if (Halted) throw new InvalidOperationException("HALTED");
            var first = Scalar("SELECT run_id FROM reservation WHERE device_id=$p0 AND status='QUEUED' ORDER BY seq LIMIT 1", b.DeviceId);
            if (!Equals(first, reservation)) throw new InvalidOperationException("QUEUE_CHANGED");
            if (reservation != null && Execute("""
                UPDATE reservation SET status='STARTED',changed_utc=$p0
                WHERE run_id=$p1 AND binding_id=$p2 AND status='QUEUED' AND deadline_ms>$p3 AND expires_utc>$p0
                """, Now, reservation, b.Id, Environment.TickCount64) != 1) throw new InvalidOperationException("WAIT_TIMEOUT");
            var epoch = NextEpoch(b.DeviceId);
            run = new(reservation ?? Id(), b, epoch);
            Execute("INSERT INTO run VALUES($p0,$p1,$p2,$p3,1,'RUNNING')", run.Id, b.DeviceId, b.Id, epoch);
            Log(run.Id, "RUNNING", null);
        });
        return run!;
    }
    void Log(string id, string stage, string? reason) => Execute("INSERT INTO run_log(run_id,observed_utc,stage,reason) VALUES($p0,$p1,$p2,$p3)", id, Now, stage, reason);
    public void SetPaused(Run r, bool paused) => Atomic(() =>
    {
        var stage = paused ? "PAUSED" : "RUNNING";
        Execute("UPDATE run SET stage=$p0 WHERE run_id=$p1", stage, r.Id);
        Log(r.Id, stage, null);
    });
    public void Finish(Run r, string stage, string? reason = null) => Atomic(() =>
    {
        Execute("UPDATE action SET stage='UNKNOWN' WHERE run_id=$p0 AND stage IN ('DISPATCHING','UI_COMPLETED')", r.Id);
        Execute("UPDATE action SET stage='NOT_SENT' WHERE run_id=$p0 AND stage IN ('QUEUED','PRECHECKED')", r.Id);
        if (Unknown(r.Binding.DeviceId)) stage = "AWAITING_REVIEW";
        Execute("UPDATE run SET stage=$p0 WHERE run_id=$p1", stage, r.Id); Log(r.Id, stage, reason);
    });
    public string Dispatch(Run r, string effect)
    {
        var id = Id();
        Atomic(() =>
        {
            Execute("INSERT INTO action VALUES($p0,$p1,$p2,$p3,$p4,'QUEUED',NULL)", id, r.Id, r.Binding.DeviceId, r.Epoch, effect);
            Mark(id, "PRECHECKED"); Mark(id, "DISPATCHING");
        });
        return id;
    }
    public void Mark(string id, string stage, string? evidence = null) => Execute("UPDATE action SET stage=$p0,evidence_ref=$p1 WHERE action_id=$p2", stage, evidence, id);
    public void Dispose() => db.Dispose();
}
