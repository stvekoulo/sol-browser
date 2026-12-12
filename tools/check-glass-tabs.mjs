import assert from 'node:assert/strict';
import {writeFile,readFile} from 'node:fs/promises';
import {setTimeout as delay} from 'node:timers/promises';
import {sidebarHost} from './sidebar-check-host.mjs';

const host=await sidebarHost(process.argv[2],{commandTimeout:60000});
let ui,pop;
try {
  const start=Date.now();
  ui=await host.launch(900,1360);
  const interactive=Date.now()-start;
  await host.wait(async()=>/startup.ready coordinated/.test(await readFile(host.profile+'/debug.log','utf8')),'shell painted');
  const shown=Date.now();
 await ui.evaluate('document.querySelector("[data-action=\'settings.open\']").click()');
  pop=await host.connect('#popup');
  await host.wait(()=>pop.evaluate('document.querySelectorAll(".settings-nav [role=radio]").length===5'),'settings');
  const opened=Date.now();
  let maxFramePair=0;
  for(let i=0;i<12;i++){
    const before=Date.now();
    await pop.evaluate('new Promise(resolve=>requestAnimationFrame(()=>requestAnimationFrame(()=>resolve(true))))');
    maxFramePair=Math.max(maxFramePair,Date.now()-before);
    await delay(50);
  }
  console.log({interactive,shown:shown-start,settings:opened-shown,maxFramePair});
  assert.ok(maxFramePair<1500,'visible frame stall');
  const selected=i=>host.wait(()=>pop.evaluate('document.querySelectorAll(".settings-nav [role=radio]")['+i+'].getAttribute("aria-checked")==="true"'),'selected '+i);
  async function drag(from,to){
    const centers=await pop.evaluate('Array.from(document.querySelectorAll(".settings-nav [role=radio]"),el=>{const r=el.getBoundingClientRect();return {x:r.left+r.width/2,y:r.top+r.height/2}})');
    const send=(type,pos)=>pop.call('Input.dispatchMouseEvent',{type,...pos,button:'left',buttons:type==='mouseReleased'?0:1,clickCount:1});
    await send('mousePressed',centers[from]);
    for(let i=1;i<=6;i++)
      await send('mouseMoved',{x:centers[from].x+(centers[to].x-centers[from].x)*i/6,y:centers[to].y});
    await send('mouseReleased',centers[to]);
    await selected(to);
    await delay(300);
    assert.ok(await pop.evaluate(`(()=>{
      const track=document.querySelector('.settings-nav .sol-glass-track');
      const b=track.querySelector('[aria-checked=true]');
      const s=getComputedStyle(track,'::before');
      return Math.abs(new DOMMatrix(s.transform).m41-b.offsetLeft)<1 && Math.abs(parseFloat(s.width)-b.offsetWidth)<1;
    })()`),'indicator aligned');
  }
  await drag(0,4);
  if(process.argv[3]){
    const shot=await pop.call('Page.captureScreenshot',{format:'png'});
    await writeFile(process.argv[3],Buffer.from(shot.data,'base64'));
  }
  await drag(4,0);
  await pop.evaluate("document.body.style.zoom='0.736'; document.documentElement.style.setProperty('--ui-scale','0.736')");
  await delay(350);
  await drag(0,4);
  await drag(4,0);
  await pop.evaluate("document.body.style.zoom='0.92'; document.documentElement.style.setProperty('--ui-scale','0.92')");
  await delay(350);
  await pop.evaluate('document.querySelector(".settings-nav [role=radio]").focus()');
  for(const type of ['keyDown','keyUp'])
    await pop.call('Input.dispatchKeyEvent',{type,key:'ArrowRight',code:'ArrowRight',windowsVirtualKeyCode:39});
  await selected(1);
  for(const i of [2,3,4,0]){
    await pop.evaluate('document.querySelectorAll(".settings-nav [role=radio]")['+i+'].click()');
    await selected(i);
    assert.ok(await pop.evaluate('document.querySelector(".settings-nav").scrollWidth<=document.querySelector(".settings-nav").clientWidth+1'));
  }
  console.log('All five settings sections passed');
} finally {
  try { if(pop) await pop.disconnect(); if(ui) await host.close(ui); } finally { await host.dispose(); }
}

