using System.Text.Json.Nodes;
using QueenBee.Domain;

namespace QueenBee.Storage;

public sealed partial class Store
{
    public const int QueueCapacity = 8;

    // Absolute UTC covers sleep, monotonic time covers wall-clock rollback.
    // Monotonic timestamps are never reused by a later Agent.
    public int Expire() => Execute("""
        UPDATE reservation SET status='EXPIRED',changed_utc=$p0,reason='WAIT_TIMEOUT'
        WHERE status='QUEUED' AND (deadline_ms <= $p1 OR expires_utc <= $p0)
        """, Now, Environment.TickCount64);

    public int CancelQueue(string? device, string reason) => Execute("""
        UPDATE reservation SET status='CANCELLED',changed_utc=$p0,reason=$p1
        WHERE status='QUEUED' AND ($p2 IS NULL OR device_id=$p2)
        """, Now, reason, device);
    public bool Withdraw(string id) => Execute("""
        UPDATE reservation SET status='CANCELLED',changed_utc=$p0,reason='WITHDRAWN'
        WHERE run_id=$p1 AND status='QUEUED'
        """, Now, id) == 1;

    public (string Id, int Position, string Expires) Reserve(Binding binding, int seconds)
    {
        if (seconds is < 1 or > 600) throw new ArgumentException("WAIT_RANGE");
        var id = Id();
        var position = 0;
        var expires = "";
        Atomic(() =>
        {
            Expire();
            if (Halted || Unknown(binding.DeviceId)) throw new InvalidOperationException("BLOCKED");
            if (Scalar("SELECT 1 FROM installed WHERE digest=$p0 AND payload IS NOT NULL", binding.Digest) == null)
                throw new InvalidOperationException("NOT_INSTALLED");
            position = 1 + Convert.ToInt32(Scalar("SELECT count(*) FROM reservation WHERE device_id=$p0 AND status='QUEUED'", binding.DeviceId));
            if (position > QueueCapacity) throw new InvalidOperationException("BUSY");
            var now = DateTimeOffset.UtcNow;
            expires = now.AddSeconds(seconds).ToString("O");
            Execute("""
                INSERT INTO reservation(run_id,device_id,binding_id,enqueued_utc,expires_utc,deadline_ms,status,changed_utc)
                VALUES ($p0,$p1,$p2,$p3,$p4,$p5,'QUEUED',$p3)
                """, id, binding.DeviceId, binding.Id, now.ToString("O"), expires, Environment.TickCount64 + seconds * 1000L);
        });
        return (id, position, expires);
    }
    public (string Id, Binding Binding)? Head(string device)
    {
        lock (gate)
        {
            Expire();
            var row = Rows("""
                SELECT run_id,binding_id FROM reservation WHERE device_id=$p0 AND status='QUEUED' ORDER BY seq LIMIT 1
                """, device).FirstOrDefault();
            if (row == null) return null;
            return (row["run_id"]!.ToString(), Find(row["binding_id"]!.ToString()));
        }
    }
    public JsonArray Queue(string? device) => Rows("""
        SELECT q.run_id AS runId,q.device_id AS deviceId,q.binding_id AS bindingId,b.script_id AS script,b.version,b.digest,
        q.enqueued_utc AS enqueuedUtc,q.expires_utc AS expiresUtc,
        row_number() OVER (PARTITION BY q.device_id ORDER BY q.seq) AS position
        FROM reservation q JOIN binding b USING(binding_id)
        WHERE q.status='QUEUED' AND ($p0 IS NULL OR q.device_id=$p0) ORDER BY q.device_id,q.seq
        """, device);

    // Show every live request. Limit only the completed history.
    public JsonArray Report(string? device = null) => Rows("""
        WITH entries AS (
          SELECT r.run_id AS runId,r.device_id AS deviceId,b.script_id AS script,b.version,r.epoch,r.stage,
             l.observed_utc AS utc,l.reason,a.stage AS action,a.evidence_ref AS evidence,q.expires_utc AS expiresUtc,
             r.stage IN ('RUNNING','PAUSED','PAUSING','AWAITING_REVIEW') AS live
          FROM run r JOIN binding b USING(binding_id)
          LEFT JOIN run_log l ON l.id=(SELECT max(id) FROM run_log WHERE run_id=r.run_id)
          LEFT JOIN action a ON a.action_id=(SELECT action_id FROM action WHERE run_id=r.run_id ORDER BY rowid DESC LIMIT 1)
          LEFT JOIN reservation q ON q.run_id=r.run_id
          WHERE ($p0 IS NULL OR r.device_id=$p0)
          UNION ALL
          SELECT q.run_id,q.device_id,b.script_id,b.version,NULL,q.status,q.changed_utc,q.reason,NULL,NULL,
             q.expires_utc,q.status='QUEUED'
          FROM reservation q JOIN binding b USING(binding_id)
          WHERE q.status!='STARTED' AND ($p0 IS NULL OR q.device_id=$p0)
        )
        SELECT * FROM entries ORDER BY live DESC,utc DESC,runId
        LIMIT 200+(SELECT count(*) FROM entries WHERE live=1)
        """, device);
}
