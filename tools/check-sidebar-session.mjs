import assert from 'node:assert/strict';
import {setTimeout as delay} from 'node:timers/promises';
import {sidebarHost} from './sidebar-check-host.mjs';
const host=await sidebarHost(process.argv[2]??'src/Browser.App/bin/x64/Release/net10.0-windows10.0.19041.0/win-x64/Sol.exe');let ui;
try{
 ui=await host.launch(650);
 for(const index of [0,1,2]){
  await ui.evaluate(`chrome.webview.postMessage(JSON.stringify({type:'settings.set',id:'uiScale',index:${index}}))`);await delay(150);
  for(const width of [300,220,180]){
   await ui.call('Emulation.setDeviceMetricsOverride',{width:width+400,height:650,deviceScaleFactor:1,mobile:false});
   const bounds=await ui.evaluate(`(()=>{
    const bar=document.querySelector('.sidebar-window-bar').getBoundingClientRect();
    const pin=document.querySelector('.pinned-pill').getBoundingClientRect();
    return {gap:pin.top-bar.bottom,hidden:!document.querySelector('[data-action="session.menu"]')};
   })()`);
   assert.ok(bounds.hidden && bounds.gap>=0 && bounds.gap<=12,JSON.stringify(bounds));
  }
 }
 await ui.call('Emulation.clearDeviceMetricsOverride');
 assert.ok(await ui.evaluate(`!!document.querySelector('.sidebar-quick-actions [data-action="window.private"] [data-icon=private]')&&!document.querySelector('.sidebar-quick-actions [data-action="profile.menu"]')`),'footer has the animated private action');
 assert.equal(await ui.evaluate(`(()=>{const channel=chrome.webview,post=channel.postMessage.bind(channel);let command;channel.postMessage=s=>{const c=JSON.parse(s);if(c.type==='window.private')command=c.type;else post(s)};try{document.querySelector('.private-action').click()}finally{channel.postMessage=post}return command})()`),'window.private','private action sends the existing native command');
 await ui.evaluate(`chrome.webview.postMessage(JSON.stringify({type:'session.menu',id:window.__sidebarState.activeId,x:180,y:80}))`);const popup=await host.connect('#popup');
 await host.wait(()=>popup.evaluate('!!document.querySelector(".sessions-popup")').catch(()=>false),'session menu opens');
 assert.equal(await popup.evaluate('document.querySelector(".sessions-popup").getAttribute("role")'),'dialog');
 assert.equal(await popup.evaluate('document.querySelectorAll(".session-entry.current").length'),1);
 assert.ok(await popup.evaluate('!!document.querySelector(".session-entry.current [data-icon=check]")'),'selected session is marked clearly');
 await delay(350);
 const point=await popup.evaluate('(()=>{const r=document.querySelector(".session-create").getBoundingClientRect();return {x:r.x+r.width/2,y:r.y+r.height/2}})()');
 await popup.call('Input.dispatchMouseEvent',{type:'mouseMoved',...point});await delay(200);
 assert.ok(await popup.evaluate('(()=>{const s=getComputedStyle(document.querySelector(".session-create"));return parseFloat(s.borderTopLeftRadius)>=10&&s.borderTopLeftRadius===s.borderBottomLeftRadius&&s.borderTopLeftRadius===s.borderTopRightRadius&&s.borderTopStyle===s.borderBottomStyle})()'),'new session keeps a regular rounded border while hovered');
 console.log(JSON.stringify({passed:'hidden selector and compact spacing at three widths and UI scales; original session panel and animated icons; selected session clearly marked',evidence:host.base}));
}finally{if(ui)await host.close(ui).catch(()=>{});await host.dispose()}
