function step(event,state,parameters) {
  if(event.type==='start') return {state:{waiting:true},effects:[{op:'device.info',id:'info'}],status:'running'};
  if(event.type==='result' && event.effectId==='info' && event.ok)
    return {state:{ios:event.value.ios,model:event.value.model},effects:[],status:'completed'};
  return {state:{},effects:[],status:'failed'};
}
