import {test} from 'node:test';
import assert from 'node:assert/strict';
import {wiredRows,tunnelProof,lookupApps} from '../tools/ios/wired.mjs';
const usb={DeviceID:123,Properties:{SerialNumber:'unit-test-device',ConnectionType:'USB'}};
const wifi={DeviceID:234,Properties:{...usb.Properties,ConnectionType:'Network'}};
const tunnel={deviceId:usb.DeviceID,udid:usb.Properties.SerialNumber,connectionType:'USB',address:'::1',rsdPort:1001,services:{example:1},createdAt:123};
test('USB enumeration never selects network rows',()=>{
  assert.equal(wiredRows([wifi]).length,0);
  assert.equal(wiredRows([usb])[0].ambiguous,false);
  for(const rows of [[wifi,usb],[usb,wifi]])assert.equal(wiredRows(rows)[0].ambiguous,true);
});
test('tunnel belongs to the same USB attachment',()=>{
  assert.equal(tunnelProof(usb,tunnel).tunnel,true);
  for(const changes of [{udid:'other'},{deviceId:999},{connectionType:'Network'},{services:{}},{rsdPort:0},{createdAt:undefined}]){
    assert.ok(tunnelProof(usb,{...tunnel,...changes}).issue);
  }
  assert.notEqual(tunnelProof(usb,tunnel).tunnelKey,tunnelProof(usb,{...tunnel,createdAt:321}).tunnelKey);
});
test('targeted lookup never requests all apps and closes on failure',async()=>{
  let closes=0;
  const services={startInstallationProxyService:async(_id,{transport})=>{
    assert.equal(transport,'usbmux');
    return {lookup(ids){
      assert.deepEqual(ids,['io.navax.fixture','sample.xctrunner']);
      if(closes)throw Error('disconnected');
      return {'sample.xctrunner':{CFBundleVersion:'42'}};
    },close(){closes++;}};
  }};
  assert.deepEqual(await lookupApps(services,'d','sample.xctrunner'),{fixtureInstalled:false,wdaInstalled:true,wdaBuild:'42'});
  await assert.rejects(lookupApps(services,'d','sample.xctrunner'));
  assert.equal(closes,2);
});
