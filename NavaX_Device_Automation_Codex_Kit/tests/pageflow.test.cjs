const {readFileSync} = require('node:fs');
const assert = require('node:assert/strict');
const {join} = require('node:path');
const vm = require('node:vm');
// Only the reviewed local example is executed. Node vm is not a security boundary.
const source = readFileSync(join(__dirname,'../samples/PageFlow/main.js'),'utf8');
function instance(maxPages) {
  const env = vm.createContext({parameters:{maxPages}, state:null});
  vm.runInContext(source,env,{timeout:1000});
  return event => {
    env.event=event;
    const out=vm.runInContext('step(event,state,parameters)',env,{timeout:1000});
    env.state=out.state;
    assert.ok(out.effects.length<=1);
    return out;
  };
}
const start={type:'start'};
const result=(effectId,value,ok=true)=>({type:'result',effectId,value,ok});
const a=instance(4), b=instance(2);
assert.equal(a(start).effects[0].op,'ui.read');
b(start);
assert.equal(a(result('read',2)).effects[0].target,'nextPage');
assert.equal(b(result('read',2)).state.reason,'atLimit');
assert.equal(a(start).effects.length,0);
assert.equal(a(result('read',2)).effects.length,0);
assert.equal(a(result('tap')).effects[0].equals,3);
assert.equal(a(result('tap')).effects.length,0);
assert.equal(a(result('verify',3)).status,'completed');
assert.equal(a(start).effects.length,0);
for(const bad of [{type:'deviceLost'},{type:'stop'},result('tap',null,false)]){
  const x=instance(3); x(start);x(result('read',1));
  assert.equal(x(bad).status,'unknown');
  assert.equal(x(result('tap')).effects.length,0);
}
const c=instance(5);c(start);c(result('read',1));c(result('tap'));
assert.equal(c(result('verify',4)).status,'unknown');
const d=instance(3); d(start);assert.equal(d(result('read','?')).status,'failed');
console.log('PASS PageFlow: independent parameters, single tap, verification, page limit, duplicate events, disconnect, stop, late replies, bad input, mismatched page');
