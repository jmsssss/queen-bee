type HostEvent = {type:"start"|"pause"|"resume"|"stop"|"deviceLost"|"timer"} |
  {type:"result",effectId:string,ok:boolean,value?:unknown};
type Effect = {id:string,op:"device.info"|"ui.read"|"ui.wait"|"ui.tap"|"timer",
 target?:string,equals?:number,timeoutMs?:number};
declare function step(event:HostEvent,state:unknown,parameters:Readonly<Record<string,unknown>>):
 {state:unknown,effects:Effect[],status:"running"|"completed"|"failed"|"cancelled"|"unknown"};
