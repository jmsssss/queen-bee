-- A reservation has no device lease. Only promotion creates its run.
CREATE TABLE reservation(
 seq INTEGER PRIMARY KEY,
 run_id TEXT UNIQUE NOT NULL, device_id TEXT NOT NULL, binding_id TEXT NOT NULL,
 enqueued_utc TEXT NOT NULL, expires_utc TEXT NOT NULL, deadline_ms INTEGER NOT NULL,
 status TEXT NOT NULL CHECK(status IN ('QUEUED','STARTED','CANCELLED','EXPIRED')),
 changed_utc TEXT NOT NULL, reason TEXT,
 FOREIGN KEY(binding_id,device_id) REFERENCES binding(binding_id,device_id)
);
CREATE INDEX by_device_pending ON reservation(device_id,seq) WHERE status='QUEUED';
CREATE INDEX by_binding_pending ON reservation(binding_id) WHERE status='QUEUED';
CREATE INDEX run_by_stage ON run(stage,device_id);
PRAGMA user_version=2;
