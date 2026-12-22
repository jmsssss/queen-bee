CREATE TABLE installed(
 digest TEXT PRIMARY KEY, publisher TEXT NOT NULL, manifest TEXT NOT NULL, schema_json TEXT NOT NULL,
 payload BLOB, installed_utc TEXT NOT NULL);
CREATE TABLE template(name TEXT PRIMARY KEY, params_json TEXT NOT NULL CHECK(json_valid(params_json)));
CREATE TABLE run_log(id INTEGER PRIMARY KEY,run_id TEXT REFERENCES run, observed_utc TEXT NOT NULL,stage TEXT NOT NULL,reason TEXT);
CREATE INDEX log_run ON run_log(run_id,id);
CREATE TABLE outbox(cursor INTEGER PRIMARY KEY,event_id TEXT UNIQUE NOT NULL REFERENCES audit_event,acked INTEGER NOT NULL DEFAULT 0);
CREATE TRIGGER publish_event AFTER INSERT ON audit_event BEGIN
 INSERT INTO outbox(event_id) VALUES(new.event_id);
END;
CREATE TRIGGER action_audit AFTER UPDATE OF stage ON action BEGIN
 INSERT INTO audit_event VALUES(lower(hex(randomblob(16))),new.action_id,strftime('%Y-%m-%dT%H:%M:%fZ','now'),new.stage,new.evidence_ref);
END;
CREATE TABLE settings(name TEXT PRIMARY KEY,value TEXT NOT NULL);
PRAGMA user_version=1;
