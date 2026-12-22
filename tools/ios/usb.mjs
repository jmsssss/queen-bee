// Local native USB only. Keep identifiers inside this helper and the Agent.
import {createUsbmux,createLockdownServiceByUDID,Services,TUNNEL_CONTAINER_NAME} from 'appium-ios-remotexpc';
import {BaseItem,strongbox} from '@appium/strongbox';
import {readFileSync} from 'node:fs';
import {key,wiredRows,tunnelProof,lookupApps} from './wired.mjs';
delete process.env.USBMUXD_SOCKET_ADDRESS;
const version = name => JSON.parse(readFileSync(new URL('./node_modules/'+name+'/package.json', import.meta.url))).version;
const portItem = new BaseItem('tunnelRegistryPort',strongbox(TUNNEL_CONTAINER_NAME));
const wdaId = (process.env.QB_WDA_ID || 'com.facebook.WebDriverAgentRunner')+'.xctrunner';

async function registryPort() {
  const value = Number(await portItem.read().catch(()=>0));
  return Number.isInteger(value) && value>0 && value<=65535 ? value : null;
}
async function inspect(d,port) {
  const udid = d.Properties.SerialNumber;
  const row = {udid,usbId:d.DeviceID,paired:false,tunnel:false,developerMode:null,model:'?',ios:'?'};
  if (d.ambiguous) return {...row,issue:'AMBIGUOUS_TRANSPORT'};
  let service;
  try {
    const result = await createLockdownServiceByUDID(udid);
    service = result.lockdownService;
    if (result.device.DeviceID !== d.DeviceID || result.device.Properties.ConnectionType !== 'USB')
      return {...row,issue:'USB_CHANGED'};
    const info = await service.getDeviceInfo(3500);
    row.model = info.ProductType ?? '?';
    row.ios = info.ProductVersion ?? '?';
    row.paired = true;
  } catch { return {...row,issue:'PAIR_OR_UNLOCK'}; }
  finally { service?.close(); }
  try { Object.assign(row,await lookupApps(Services,udid,wdaId)); } catch { row.wdaInstalled=null;row.fixtureInstalled=null; }
  if(!port) return {...row,issue:'START_REMOTEXPC'};
  try {
    const url='http://127.0.0.1:'+port+'/remotexpc/tunnels/'+encodeURIComponent(udid);
    const response=await fetch(url,{signal:AbortSignal.timeout(1200),redirect:'error'});
    Object.assign(row,tunnelProof(d,response.ok ? await response.json() : null));
  } catch { return {...row,issue:'TUNNEL_UNREACHABLE'}; }
  if(row.tunnel) {
    let amfi;
    try {
      amfi=await Services.startAmfiService(udid);
      row.developerMode=await amfi.isDeveloperModeEnabled();
    } catch { row.developerMode=null; }
    finally { amfi?.close?.(); }
  }
  return row;
}
const mux = await createUsbmux();
let devices;
try { devices=wiredRows(await mux.listDevices()); } finally { await mux.close(); }
if(process.argv[2]==='--tunnel'){
  const ids = process.argv.slice(3);
  if(!ids.length || new Set(ids).size!==ids.length ||
     ids.some(id=>!devices.some(d=>!d.ambiguous && key(d.Properties.SerialNumber)===id))) {
    console.error('EXPLICIT_UNIQUE_WIRED_IDS_REQUIRED');
    process.exitCode=2;
  } else {
    process.argv=[process.execPath,'tunnel-creation','--tunnel-registry-port','42314',
      '--disconnect-retry-max-attempts','5','--disconnect-retry-strategy','exponential',
      ...ids.flatMap(id=>['--udid',devices.find(d=>key(d.Properties.SerialNumber)===id).Properties.SerialNumber])];
    await import('./node_modules/appium-xcuitest-driver/scripts/tunnel-creation.mjs');
  }
} else {
  // A privileged helper may have a separate home. Explicitly link only the fixed
  // loopback registry after validating a connected USB row in the caller's account.
  if(process.argv[2]==='--link-registry'){
    const d=devices.find(d=>!d.ambiguous && key(d.Properties.SerialNumber)===process.argv[3]);
    if(!d || !(await inspect(d,42314)).tunnel)throw Error('USB_TUNNEL_NOT_VERIFIED');
    await portItem.write('42314');
  }
  const port=await registryPort();
  const rows=await Promise.all(devices.map(d=>inspect(d,port)));
  if(process.argv[2]!=='--agent') for(const row of rows){row.id=key(row.udid);delete row.udid;}
  const meta={wda:version('appium-xcuitest-driver/node_modules/appium-webdriveragent'),
    node:process.versions.node,appium:version('appium'),xcuitest:version('appium-xcuitest-driver'),
    remoteXpc:version('appium-ios-remotexpc'),registryPort:port,rows};
  process.stdout.write('QB:'+JSON.stringify(meta)+'\n');
}
