// Hardware validation client. No fake inventory or synthetic driver responses.
import {execFile} from 'node:child_process';
import {promisify} from 'node:util';
import {join,resolve} from 'node:path';
import {setTimeout as sleep} from 'node:timers/promises';
import {existsSync} from 'node:fs';
const win=process.platform==='win32';
const beside=resolve(import.meta.dirname,'..');
const bin=process.env.QB_BIN??(existsSync(join(beside,win?'nx.exe':'nx'))?beside:resolve(import.meta.dirname,'..','artifacts','0.4.0',win?'win-x64':'osx-arm64/Queen Bee.app/Contents/MacOS'));
const cli=join(bin,win?'nx.exe':'nx');
const [action,...ids]=process.argv.slice(2);
async function call(...args){
  const out=await promisify(execFile)(cli,args,{timeout:115000,windowsHide:true,maxBuffer:4194304})
    .catch(e=>{if(e.stdout)return e;throw e});
  const reply=JSON.parse(out.stdout);
  if(reply.code!==0){console.log(JSON.stringify(reply));throw Error(reply.message);}
  return reply.data;
}
const print=x=>console.log(JSON.stringify({observedAt:new Date(),...x}));
async function start(device,script,params){
  const file=resolve(import.meta.dirname,'../artifacts/scripts/'+script+'.nxscript');
  const pkg=await call('script','install',existsSync(file)?file:resolve(import.meta.dirname,'../samples/'+script));
  const binding=await call('bind','--device',device,'--digest',pkg.digest,'--params',JSON.stringify(params));
  const run=await call('run','--binding',binding.bindingId);
  print({device,script,params,...run});
  return run.runId;
}
async function waitForRun(id){
  const end=performance.now()+140000;
  while(performance.now()<end){
    const row=(await call('report')).find(x=>x.runId===id);
    if(row&&!['RUNNING','PAUSED','PAUSING'].includes(row.stage)){
      print(row);
      if(row.stage!=='COMPLETED')throw Error(row.stage);
      return row;
    }
    await sleep(350);
  }
  throw Error('REVIEW_REPORT');
}
try{
  if(!['doctor','session','pageflow','isolation'].includes(action))throw Error('doctor | session ID | pageflow ID | isolation ID1 ID2 ID3');
  if(action==='doctor')print(await call('doctor','--json'));
  else{
    if(ids.length!==(action==='isolation'?3:1)||new Set(ids).size!==ids.length)throw Error('EXPLICIT_UNIQUE_IDS_REQUIRED');
    const {devices}=await call('devices');
    for(const id of ids)if(!devices.some(d=>d.id===id&&d.status==='DISCOVERED'))throw Error('NOT_READY '+id);
    if(action==='session')print(await call('session','--device',ids[0]));
    else {
      const runs=[];
      for(const [index,id] of ids.entries()){
        runs.push(await start(id,index===2?'DeviceInfo':'PageFlow',index===2?{}:{maxPages:index===0?4:2}));
      }
      const results=await Promise.all(runs.map(waitForRun));
      if(results[0].action!=='CONFIRMED')throw Error('NO_OBSERVED_PAGE_INCREMENT');
      if(results.slice(1).some(x=>x.action))throw Error('UNEXPECTED_WRITE_VERIFY_INITIAL_PAGE');
    }
  }
}catch(e){console.error(e.message);process.exitCode=1;}
