import assert from 'node:assert/strict';
import {readFile} from 'node:fs/promises';
import vm from 'node:vm';

const script=await readFile('src/Browser.App/inject/page-wheel.js','utf8');
const listeners={},messages=[],pending=[];let clock=0;
const context=vm.createContext({
  addEventListener:(type,handler)=>(listeners[type]??=[]).push(handler),
  chrome:{webview:{postMessage:message=>messages.push(message.split(':').pop())}},
  performance:{now:()=>clock},
  setTimeout:handler=>pending.push(handler),
});
vm.runInContext(script.replaceAll('__SOL_WHEEL_KEY__','test-key'),context);
// Un cran de souris : 120 ; « after » est le temps écoulé depuis l'événement précédent.
const wheel=(overrides={},{consume=false,after=1000}={})=>{
  clock+=after;
  const event={isTrusted:true,ctrlKey:true,deltaY:-100,deltaX:0,wheelDeltaY:120,defaultPrevented:false,timeStamp:clock,...overrides};
  for(const handler of listeners.wheel)handler(event);
  if(consume)event.defaultPrevented=true;
  while(pending.length)pending.shift()();
};
const sent=()=>messages.splice(0).join(' ');
wheel({},{consume:true});assert.equal(sent(),'','editor owns cancelled zoom');
wheel();assert.equal(sent(),'in','normal page zooms in');
wheel({deltaY:100,wheelDeltaY:-120});assert.equal(sent(),'out');
wheel({deltaY:-50,wheelDeltaY:60});wheel({deltaY:-50,wheelDeltaY:60},{after:60});assert.equal(sent(),'in in','one step per notch at 200 % too');
wheel({ctrlKey:false});wheel({isTrusted:false});wheel({deltaY:0,deltaX:120});
assert.equal(sent(),'','ordinary scrolling, synthetic and horizontal gestures ignored');

// Le zoom ne change jamais sans un geste de zoom.
const coast=(count,ctrlKey)=>{for(let i=0;i<count;i++)wheel({ctrlKey},{after:30});};
clock+=1000;coast(6,false);coast(20,true);assert.equal(sent(),'','Ctrl pressed while a scroll coasts (Ctrl+R) is not a zoom');
wheel({},{after:400});assert.equal(sent(),'in','after a pause, Ctrl+wheel zooms again');
clock+=1000;for(const handler of listeners.visibilitychange??[])handler();
coast(20,true);assert.equal(sent(),'','a scroll carried into another tab (Ctrl+Tab) is not a zoom');
clock+=1000;for(let i=0;i<20;i++)wheel({deltaY:-3,wheelDeltaY:120},{after:15});assert.equal(sent(),'','touchpad pinch keeps the saved zoom');
clock+=1000;for(let i=0;i<8;i++)wheel({deltaY:-8,wheelDeltaY:10},{after:15});assert.equal(sent(),'in','touchpad Ctrl+scroll moves by steps, not once per event');

const fresh=[],later=[];
vm.runInContext(script,vm.createContext({addEventListener:(type,handler)=>type==='wheel'&&fresh.push(handler),chrome:{webview:{postMessage:message=>later.push(message)}},performance:{now:()=>200},setTimeout:handler=>handler()}));
for(let at=210;at<1500;at+=30)fresh[0]({isTrusted:true,ctrlKey:true,deltaY:-100,deltaX:0,wheelDeltaY:120,timeStamp:at});
assert.equal(later.length,0,'a scroll carried into the refreshed page is not a zoom');
console.log('PASS editor priority, Ctrl+wheel routing, and no zoom without a zoom gesture');
