// Exercise the actual published executables. Never use an existing Agent or device.
import assert from 'node:assert/strict';
import {spawn,execFileSync} from 'node:child_process';
import {randomUUID} from 'node:crypto';
import {mkdtempSync,cpSync,rmSync,writeFileSync,readFileSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {join,resolve} from 'node:path';
import {setTimeout as sleep} from 'node:timers/promises';
import {once} from 'node:events';

const win=process.platform==='win32';
const root=resolve(import.meta.dirname,'../artifacts/0.4.0',win?'win-x64':'osx-arm64/Queen Bee.app/Contents/MacOS');
const exe=name=>join(root,name+(win?'.exe':''));
const dir=mkdtempSync(join(tmpdir(),'Queen Bee 动态加载 '));
const env={...process.env,QB_HOME:dir,QB_DESKTOP_OWNER:randomUUID().replaceAll('-','')};
delete env.QB_WORKER;
delete env.QB_IOS;
const agent=spawn(exe('QueenBee.Agent'),['--dev'],{env,cwd:root,stdio:['ignore','ignore','inherit']});
const stopped=once(agent,'exit');
function call(...args) {
  const reply=JSON.parse(execFileSync(exe('nx'),args,{env,cwd:root,timeout:15000,encoding:'utf8'}));
  assert.equal(reply.code,0);
  return reply.data;
}
let ready=false;
try {
  for(let n=0;n<15&&!ready;n++){
    try {ready=call('ping').pid===agent.pid;} catch {await sleep(160);}
  }
  assert(ready);
  assert.deepEqual(call('script','list'),[]);
  const install=path=>call('script','install',path).digest;
  const list=()=>call('script','list').map(x=>x.id+'@'+x.version).sort();
  const flow=install('samples/PageFlow');
  const info=install('samples/DeviceInfo');
  assert.notEqual(flow,info);
  const preset="程序测试 04";
  const paramsFile=join(dir,'表单 参数.json');
  writeFileSync(paramsFile,JSON.stringify({maxPages:6}));
  call('template','save','--name',preset,'--digest',flow,'--params-file',paramsFile);
  const templates=call('template','list','--digest',flow);
  assert.deepEqual(templates,[{name:preset,parameters:{maxPages:6}}]);
  assert.deepEqual(call('template','list','--digest',info),[]);
  call('template','delete','--name',preset,'--digest',flow);
  assert.deepEqual(call('template','list','--digest',flow),[]);
  assert.deepEqual(call('group','list'),[]);
  assert.deepEqual(call('bindings'),[]);
  const original=list();
  assert.deepEqual(original,['io.navax.pageflow@1.0.0','io.queenbee.info@1.0.0']);
  const next=join(dir,'脚本 v2');
  cpSync(join(root,'samples/DeviceInfo'),next,{recursive:true});
  const path=join(next,'manifest.json');
  const manifest=JSON.parse(readFileSync(path));
  manifest.version='1.1.0';
  writeFileSync(path,JSON.stringify(manifest));
  const packed=join(dir,'版本 1.1.0.nxscript');
  const {digest}=call('script','pack',next,'--out',packed);
  assert.notEqual(info,digest);
  assert.equal(install(packed),digest);
  const upgraded=list();
  assert.deepEqual(upgraded,[...original,'io.queenbee.info@1.1.0']);
  const replay=call('script','replay',packed,'--dev','--scenario','samples/Replays/info.json');
  assert.equal(replay.digest,digest);
  assert.equal(replay.source,'OFFLINE_REPLAY');
  assert.equal(replay.deviceActions,0);
  assert.equal(replay.matches,true);
  call('script','uninstall','--digest',digest);
  assert.deepEqual(list(),original);
  assert.equal(call('ping').pid,agent.pid);
  console.log(JSON.stringify({platform:process.platform,agentPid:agent.pid,original,upgraded,afterUninstall:list(),replay,agentRestarted:false,templateReadback:templates,templateDeleted:true}));
} finally {
  try { if(ready)call('desktop-exit',env.QB_DESKTOP_OWNER); }
  finally {
    const timeout=setTimeout(()=>agent.kill(),8000);
    const [code]=await stopped;
    clearTimeout(timeout);
    rmSync(dir,{recursive:true,force:true});
    assert.equal(code,0);
  }
}
