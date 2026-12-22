CREATE TABLE device_group(
  name TEXT NOT NULL,device_id TEXT NOT NULL REFERENCES device(device_id),
  PRIMARY KEY(name,device_id)
);
-- Configuration belongs to the exact reviewed package. Never cross a version boundary implicitly.
CREATE TABLE package_template(
  digest TEXT NOT NULL REFERENCES installed(digest),name TEXT NOT NULL,
  params_json TEXT NOT NULL CHECK(json_valid(params_json)),PRIMARY KEY(digest,name)
);
CREATE TABLE device_override(
  digest TEXT NOT NULL REFERENCES installed(digest),device_id TEXT NOT NULL REFERENCES device(device_id),
  params_json TEXT NOT NULL CHECK(json_valid(params_json)),PRIMARY KEY(digest,device_id)
);
CREATE TABLE binding_origin(
  binding_id TEXT PRIMARY KEY REFERENCES binding(binding_id),batch_id TEXT NOT NULL,
  created_utc TEXT NOT NULL,group_name TEXT,template_name TEXT,
  config_hash TEXT NOT NULL,source_json TEXT NOT NULL CHECK(json_valid(source_json))
);
CREATE INDEX binding_batch ON binding_origin(batch_id);
PRAGMA user_version=3;
