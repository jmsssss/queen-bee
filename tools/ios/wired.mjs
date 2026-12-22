import {createHash} from 'node:crypto';

export const key = text => createHash('sha256').update(text).digest('hex').slice(0,16);

// Never silently fall through to the network row returned by a UDID-only lookup.
export function wiredRows(all) {
  const counts = new Map();
  for (const d of all) {
    const id = d.Properties.SerialNumber.toLowerCase();
    counts.set(id, (counts.get(id) ?? 0) + 1);
  }
  return all.filter(d => d.Properties.ConnectionType === 'USB')
    .map(d => ({...d, ambiguous: counts.get(d.Properties.SerialNumber.toLowerCase()) > 1}));
}

export function tunnelProof(device, entry) {
  if (!entry) return {issue:'START_REMOTEXPC'};
  if (entry.connectionType !== 'USB' || entry.deviceId !== device.DeviceID ||
      entry.udid !== device.Properties.SerialNumber) return {issue:'STALE_OR_WIRELESS_TUNNEL'};
  if (!entry.address || !(entry.rsdPort>0 && entry.rsdPort<=65535) ||
      !Number.isFinite(entry.createdAt) || !Object.keys(entry.services??{}).length)
    return {issue:'TUNNEL_NOT_READY'};
  return {tunnel:true, tunnelKey:key(JSON.stringify([entry.address,entry.rsdPort,entry.deviceId,entry.createdAt]))};
}

export async function lookupApps(services, udid, wda) {
  const fixture = 'io.navax.fixture';
  const proxy = await services.startInstallationProxyService(udid,{transport:'usbmux'});
  try {
    const apps = await proxy.lookup([fixture,wda],{ReturnAttributes:['CFBundleIdentifier','CFBundleVersion']});
    return {
      fixtureInstalled:Object.hasOwn(apps,fixture),
      wdaInstalled:Object.hasOwn(apps,wda),
      wdaBuild:apps[wda]?.CFBundleVersion?.toString() ?? null
    };
  } finally { proxy.close(); }
}
