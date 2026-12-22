-- Local Agent only. Migrate once, enable FK on every connection.
PRAGMA foreign_keys = ON;
CREATE TABLE device(
  device_id TEXT PRIMARY KEY NOT NULL, agent_id TEXT NOT NULL,
  epoch INTEGER NOT NULL DEFAULT 0 CHECK(epoch>=0), alias TEXT NOT NULL
);
CREATE TABLE package(
  script_id TEXT NOT NULL, version TEXT NOT NULL, digest TEXT NOT NULL,
  PRIMARY KEY(script_id,version), UNIQUE(script_id,version,digest)
);
CREATE TABLE binding(
  binding_id TEXT PRIMARY KEY NOT NULL,
  device_id TEXT NOT NULL REFERENCES device(device_id),
  script_id TEXT NOT NULL, version TEXT NOT NULL, digest TEXT NOT NULL,
  params_json TEXT NOT NULL CHECK(json_valid(params_json)),
  UNIQUE(binding_id,device_id),
  FOREIGN KEY(script_id,version,digest) REFERENCES package(script_id,version,digest)
);
CREATE TABLE run(
  run_id TEXT PRIMARY KEY NOT NULL, device_id TEXT NOT NULL, binding_id TEXT NOT NULL,
  epoch INTEGER NOT NULL CHECK(epoch>0), is_writer INTEGER NOT NULL CHECK(is_writer IN (0,1)),
  stage TEXT NOT NULL CHECK(stage IN ('CREATED','RUNNING','PAUSING','PAUSED','COMPLETED','CANCELLED','FAILED','AWAITING_REVIEW')),
  UNIQUE(run_id,device_id,epoch),
  FOREIGN KEY(binding_id,device_id) REFERENCES binding(binding_id,device_id)
);
CREATE UNIQUE INDEX writer_once ON run(device_id)
  WHERE is_writer=1 AND stage IN ('RUNNING','PAUSING');
CREATE TABLE command_receipt(
  command_id TEXT PRIMARY KEY NOT NULL, digest TEXT NOT NULL,
  device_id TEXT NOT NULL REFERENCES device(device_id), epoch INTEGER NOT NULL, seq INTEGER NOT NULL,
  UNIQUE(device_id,epoch,seq)
);
CREATE TABLE action(
  action_id TEXT PRIMARY KEY NOT NULL, run_id TEXT NOT NULL, device_id TEXT NOT NULL,
  epoch INTEGER NOT NULL, effect_id TEXT NOT NULL,
  stage TEXT NOT NULL CHECK(stage IN ('QUEUED','PRECHECKED','DISPATCHING','UI_COMPLETED','CONFIRMED','NOT_SENT','REJECTED','UNKNOWN','EXPIRED','CANCELLED')),
  evidence_ref TEXT, UNIQUE(run_id,effect_id),
  FOREIGN KEY(run_id,device_id,epoch) REFERENCES run(run_id,device_id,epoch),
  CHECK(stage NOT IN ('CONFIRMED','REJECTED') OR length(trim(coalesce(evidence_ref,'')))>0)
);
CREATE UNIQUE INDEX one_inflight ON action(device_id)
  WHERE stage IN ('DISPATCHING','UI_COMPLETED','UNKNOWN');
CREATE TRIGGER guard_dispatch BEFORE UPDATE OF stage ON action
WHEN NEW.stage='DISPATCHING' AND (OLD.stage!='PRECHECKED' OR NOT EXISTS (
  SELECT 1 FROM run r JOIN device d ON d.device_id=r.device_id
  WHERE r.run_id=NEW.run_id AND r.device_id=NEW.device_id AND d.epoch=NEW.epoch
  AND r.epoch=d.epoch AND r.stage='RUNNING' AND r.is_writer=1))
BEGIN SELECT RAISE(ABORT,'stale lease or invalid phase'); END;
CREATE TRIGGER guard_new_action BEFORE INSERT ON action WHEN NEW.stage!='QUEUED'
BEGIN SELECT RAISE(ABORT,'queue first'); END;
CREATE TRIGGER guard_action_graph BEFORE UPDATE OF stage ON action
WHEN NOT (
  (OLD.stage='QUEUED' AND NEW.stage IN ('PRECHECKED','CANCELLED','EXPIRED','NOT_SENT')) OR
  (OLD.stage='PRECHECKED' AND NEW.stage IN ('DISPATCHING','CANCELLED','EXPIRED','NOT_SENT')) OR
  (OLD.stage='DISPATCHING' AND NEW.stage IN ('UI_COMPLETED','CONFIRMED','REJECTED','UNKNOWN')) OR
  (OLD.stage='UI_COMPLETED' AND NEW.stage IN ('CONFIRMED','REJECTED','UNKNOWN')) OR
  (OLD.stage='UNKNOWN' AND NEW.stage IN ('CONFIRMED','REJECTED')))
BEGIN SELECT RAISE(ABORT,'invalid action transition'); END;
CREATE TABLE audit_event(
  event_id TEXT PRIMARY KEY NOT NULL, action_id TEXT REFERENCES action(action_id),
  observed_utc TEXT NOT NULL, kind TEXT NOT NULL, reason_code TEXT
);
CREATE TRIGGER audit_no_update BEFORE UPDATE ON audit_event
BEGIN SELECT RAISE(ABORT,'append only'); END;
CREATE TRIGGER audit_no_delete BEFORE DELETE ON audit_event
BEGIN SELECT RAISE(ABORT,'append only'); END;
