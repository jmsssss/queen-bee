// Stage a locked, platform-specific runtime. No Apple certificates or device data.
import {copyFileSync,cpSync,existsSync,mkdirSync,mkdtempSync,readFileSync,rmSync,writeFileSync} from 'node:fs';
import {join,resolve} from 'node:path';
import {tmpdir} from 'node:os';
import {execFileSync} from 'node:child_process';
import {createHash} from 'node:crypto';

const [rid,output]=process.argv.slice(2);
if(!['win-x64','osx-arm64'].includes(rid)||!output)throw Error('stage-runtime RID OUTPUT');
const windows=rid==='win-x64';
const os=windows?'win32':'darwin', cpu=windows?'x64':'arm64';
const root=resolve(import.meta.dirname,'..');
const ios=resolve(output,'tools/ios');
const scratch=mkdtempSync(join(tmpdir(),'queenbee-'));
const node=windows?'node.exe':'node';
function restore(from,to){
  mkdirSync(to,{recursive:true});
  for(const file of ['package.json','package-lock.json']) copyFileSync(join(from,file),join(to,file));
  const options=['ci','--ignore-scripts','--no-audit','--no-fund','--no-bin-links','--os='+os,'--cpu='+cpu];
  if(process.platform==='win32'){
    execFileSync('cmd.exe',['/d','/s','/c','npm '+options.join(' ')],{cwd:to,stdio:'inherit'});
  }else execFileSync('npm',options,{cwd:to,stdio:'inherit'});
}
try{
  restore(join(import.meta.dirname,'node-runtime'),scratch);
  restore(join(root,'tools/ios'),ios);
  const bin=join(scratch,'node_modules',windows?'node-win-x64':'node-bin-darwin-arm64');
  copyFileSync(join(bin,'bin',node),join(ios,node));
  const macLicense=join(bin,'LICENSE');
  copyFileSync(existsSync(macLicense)?macLicense:join(import.meta.dirname,'NODE-LICENSE.txt'),join(ios,'NODE-LICENSE.txt'));
  for(const file of ['usb.mjs','wired.mjs'])copyFileSync(join(root,'tools/ios',file),join(ios,file));
  for(const sample of ['PageFlow','DeviceInfo','Replays'])cpSync(join(root,'samples',sample),join(output,'samples',sample),{recursive:true});
  copyFileSync(join(root,'tools/verify.mjs'),join(output,'tools/verify.mjs'));
  const required=[node,'node_modules/appium/index.js','node_modules/appium-xcuitest-driver/scripts/tunnel-creation.mjs',
    'node_modules/appium-xcuitest-driver/node_modules/appium-webdriveragent/package.json',
    'node_modules/@img/sharp-'+os+'-'+cpu+'/package.json'];
  for(const prefix of ['node_modules','node_modules/appium-xcuitest-driver/node_modules']){
    required.push(prefix+'/appium-ios-tuntap/prebuilds/'+os+'-'+cpu+'/appium-ios-tuntap.node');
    if(windows)required.push(prefix+'/appium-ios-tuntap/vendor/wintun/bin/amd64/wintun.dll');
  }
  const hashes={};
  for(const f of required){
    const bytes=readFileSync(join(ios,f));
    if(windows&&/\.(dll|exe|node)$/.test(f)){
      const pe=bytes.readUInt32LE(60);
      if(bytes.readUInt32LE(pe)!==0x4550||bytes.readUInt16LE(pe+4)!==0x8664)throw Error('Not Windows x64: '+f);
    }
    hashes[f]=createHash('sha256').update(bytes).digest('hex');
  }
  writeFileSync(join(ios,'runtime.json'),JSON.stringify({rid,hashes},null,2)+'\n');
  console.log('Runtime staged',rid,Object.keys(hashes).length,'files verified');
}finally{rmSync(scratch,{recursive:true,force:true});}
