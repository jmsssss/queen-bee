from pathlib import Path
import json
import sqlite3
from jsonschema import Draft202012Validator, FormatChecker

root=Path(__file__).resolve().parents[1]
def read(name):
    return json.loads((root/name).read_text(encoding="utf-8"))
def validator(path):
    spec=read(path)
    Draft202012Validator.check_schema(spec)
    return Draft202012Validator(spec, format_checker=FormatChecker())
def reject(v,value):
    if v.is_valid(value):
        raise AssertionError("unexpected valid object")
pkg="samples/PageFlow/"
m=read(pkg+"manifest.json")
v=validator("contracts/manifest.schema.json")
v.validate(m)
for key in ["entry","parameters"]:
    assert (root/pkg/m[key]).is_file()
for key,val in [("entry","../main.js"),("permissions",["system.exec"]),("sdkMajor",8),("version","latest")]:
    reject(v,dict(m,**{key:val}))
p=validator(pkg+"parameters.schema.json")
p.validate({"maxPages":3})
for invalid in [{},{"maxPages":1},{"maxPages":11},{"maxPages":"3"}]:
    reject(p,invalid)
c=validator("contracts/run-control.schema.json")
sample=read("contracts/run-start.example.json")
c.validate(sample)
reject(c,{k:v for k,v in sample.items() if k!='runId'})
for kind in ['run.stop','run.pause','run.resume']:
    c.validate(dict(sample,kind=kind))
for key,val in [("epoch",0),("kind","shell"),("payload",{"bindingId":"bind_a","raw":"bad"}),("issuedAt","today")]:
    reject(c,dict(sample,**{key:val}))
print("PASS JSON Schema: package, parameters, run envelope and negative cases")

db=sqlite3.connect(":memory:",isolation_level=None)
db.executescript((root/"storage/baseline.sql").read_text(encoding="utf-8"))
def blocked(sql):
    try:
        db.execute(sql)
    except sqlite3.IntegrityError:
        return
    raise AssertionError(sql)
def run(sql):
    db.execute(sql)
run("INSERT INTO device VALUES('d','a',1,'Demo')")
run("INSERT INTO package VALUES('p','1.0.0','hash')")
run("INSERT INTO binding VALUES('b','d','p','1.0.0','hash','{}')")
run("INSERT INTO run VALUES('r','d','b',1,1,'RUNNING')")
blocked("INSERT INTO run VALUES('r2','d','b',1,1,'RUNNING')")
run("INSERT INTO command_receipt VALUES('c','hash','d',1,1)")
blocked("INSERT INTO command_receipt VALUES('c','hash','d',1,2)")
blocked("INSERT INTO command_receipt VALUES('c2','hash','d',1,1)")
run("INSERT INTO action VALUES('x','r','d',1,'tap','QUEUED',NULL)")
blocked("INSERT INTO action VALUES('x2','r','d',1,'tap','QUEUED',NULL)")
blocked("UPDATE action SET stage='DISPATCHING' WHERE action_id='x'")
run("UPDATE action SET stage='PRECHECKED' WHERE action_id='x'")
run("UPDATE action SET stage='DISPATCHING' WHERE action_id='x'")
run("UPDATE action SET stage='UNKNOWN' WHERE action_id='x'")
blocked("UPDATE action SET stage='EXPIRED' WHERE action_id='x'")
blocked("UPDATE action SET stage='DISPATCHING' WHERE action_id='x'")
blocked("UPDATE action SET stage='CONFIRMED' WHERE action_id='x'")
run("INSERT INTO action VALUES('y','r','d',1,'tap2','QUEUED',NULL)")
run("UPDATE action SET stage='PRECHECKED' WHERE action_id='y'")
blocked("UPDATE action SET stage='DISPATCHING' WHERE action_id='y'")
run("UPDATE action SET stage='CONFIRMED',evidence_ref='ev1' WHERE action_id='x'")
run("UPDATE device SET epoch=2 WHERE device_id='d'")
blocked("UPDATE action SET stage='DISPATCHING' WHERE action_id='y'")
run("INSERT INTO audit_event VALUES('e','x','2026-12-22T00:00:00Z','confirmed',NULL)")
blocked("DELETE FROM audit_event")
assert db.execute('PRAGMA integrity_check').fetchone()==('ok',)
assert not db.execute('PRAGMA foreign_key_check').fetchall()
print("PASS SQLite: writer conflict, command deduplication, unknown result quarantine, evidence, stale lease, audit and integrity")
main=(root/'NavaX_Device_Automation_Codex.md').read_text(encoding='utf-8')
assert all(f'| T{i:02d} |' in main for i in range(1,17))
assert all(f'| P{i} ' in main for i in range(7))
print("PASS plan: 7 project phases and 16 acceptance scenarios present (not executed)")
