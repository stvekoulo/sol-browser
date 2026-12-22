import assert from 'node:assert/strict';
import {readFile,writeFile} from 'node:fs/promises';
import {resolve} from 'node:path';
import {setTimeout as delay} from 'node:timers/promises';
import {sidebarHost} from './sidebar-check-host.mjs';

const host=await sidebarHost(process.argv[2]??'src/Browser.App/bin/x64/Release/net10.0-windows10.0.19041.0/win-x64/Sol.exe');
const settingsFile=resolve(host.profile,'settings.json'),settings=JSON.parse(await readFile(settingsFile,'utf8'));
settings.HomePage='https://start.sol/index.html#start';await writeFile(settingsFile,JSON.stringify(settings));
let sidebar,page,top;
const cmd=(ui,c)=>ui.evaluate(`chrome.webview.postMessage(${JSON.stringify(JSON.stringify(c))})`);
const press=async(ui,key,virtual,modifiers=0)=>{
  await ui.call('Input.dispatchKeyEvent',{type:'keyDown',key,code:key,windowsVirtualKeyCode:virtual,modifiers,...(key==='Enter'?{text:'\r',unmodifiedText:'\r'}:{})});
  await ui.call('Input.dispatchKeyEvent',{type:'keyUp',key,code:key,windowsVirtualKeyCode:virtual,modifiers});
};
const click=async(ui,selector)=>{
  const point=await ui.evaluate(`(()=>{const r=document.querySelector(${JSON.stringify(selector)}).getBoundingClientRect();return {x:r.x+r.width/2,y:r.y+r.height/2}})()`);
  for(const type of ['mousePressed','mouseReleased'])await ui.call('Input.dispatchMouseEvent',{type,...point,button:'left',buttons:type==='mousePressed'?1:0,clickCount:1});
};
try{
  sidebar=await host.launch();top=await host.connect('');let popup; // créée à sa première ouverture
  await top.evaluate('window.__topState=null;window.__topErrors=[];chrome.webview.addEventListener("message",e=>{if(e.data.tabs)window.__topState=e.data});window.addEventListener("error",e=>window.__topErrors.push(e.message))');
  for(const [where,value,pick] of [['top','/notes','enter'],['top',':notes','enter'],['top','/notes','keyboard'],['top','/notes','click']]){
    const before=await sidebar.evaluate('window.__sidebarState.tabs.map(t=>t.id)');const known=new Set((await host.targets()).map(t=>t.id));await cmd(sidebar,{type:'tab.open'});
    const id=await host.wait(()=>sidebar.evaluate(`!${JSON.stringify(before)}.includes(window.__sidebarState.activeId)&&window.__sidebarState.activeId`),'fresh tab');
    await host.wait(()=>top.evaluate(`document.querySelector('.address-pill')?.dataset.tabId==='${id}'`),'address ready');
    const fresh=await host.wait(async()=>(await host.targets()).find(t=>t.url===settings.HomePage&&!known.has(t.id)),'page du nouvel onglet'),home=await host.connect(settings.HomePage,fresh.id);await host.wait(()=>home.evaluate('!!document.querySelector(".start-page")').catch(()=>false),'real Sol home');
    page=home;
    await home.evaluate('document.body.style.backgroundImage="linear-gradient(red,blue)";localStorage.setItem("sol.notes.editor","source");window.__notes=null;chrome.webview.addEventListener("message",e=>{if(e.data.popup==="notes")window.__notes=e.data})');
    const ui=top,selector='.address-form input';
    await click(ui,selector);await press(ui,'a',65,2);await ui.call('Input.insertText',{text:value});
    popup??=await host.connect('#popup');await host.wait(()=>popup.evaluate('document.querySelector("[role=option]")?.textContent.includes("Notes")').catch(()=>false),'Notes suggestion');
    if(pick==='keyboard'){
      await host.wait(()=>ui.evaluate(`document.querySelector(${JSON.stringify(selector)}).getAttribute('aria-expanded')==='true'`),'address suggestions ready');
      await ui.evaluate(`document.querySelector(${JSON.stringify(selector)}).focus()`);
      await press(ui,'ArrowDown',40);
      await host.wait(()=>ui.evaluate(`document.querySelector(${JSON.stringify(selector)}).value==='sol://notes'`),'Notes suggestion has a clean address');
    }
    if(pick==='click')await click(popup,'[role=option]');else await press(ui,'Enter',13);
    await host.wait(()=>sidebar.evaluate(`window.__sidebarState.tabs.find(t=>t.id==='${id}')?.url==='https://start.sol/index.html#notes'`),'Notes URL');
    await host.wait(()=>home.evaluate('!!document.querySelector(".notes-workspace")&&!document.querySelector(".start-page")'),'Notes replaces home in same document',5000);
    assert(await home.evaluate('document.body.classList.contains("notes-body")&&!document.body.classList.contains("start-body")'),'Notes page styling');
    assert.equal(await home.evaluate('document.body.style.backgroundImage'),'','Notes does not keep home wallpaper');
    if(pick==='enter'&&value==='/notes'){
      await click(home,'.notes-welcome button');await host.wait(()=>home.evaluate('!!document.querySelector(".notes-writing")'),'source editor');
      await click(home,'.notes-writing');await home.call('Input.insertText',{text:'Un texte conservé dans le même onglet.'});
      await host.wait(()=>home.evaluate('window.__notes?.items.some(n=>n.text==="Un texte conservé dans le même onglet.")'),'note autosaved');
      await home.call('Emulation.setDeviceMetricsOverride',{width:1280,height:800,deviceScaleFactor:1,mobile:false});
      await host.wait(()=>home.evaluate('document.querySelector(".notes-preview").getBoundingClientRect().width>0'),'desktop note card visible beside editor');
      const point=await home.evaluate('(()=>{const r=document.querySelector(".note-card .notes-preview").getBoundingClientRect();return {x:r.x+r.width/2,y:r.y+r.height/2}})()');
      await home.call('Input.dispatchMouseEvent',{type:'mouseMoved',...point});await delay(320);
      assert(await home.evaluate('(()=>{const card=document.querySelector(".note-card.selected"),s=getComputedStyle(card.querySelector(".notes-preview"));return getComputedStyle(card).backgroundColor!=="rgba(0, 0, 0, 0)"&&s.backgroundColor==="rgba(0, 0, 0, 0)"&&s.boxShadow==="none"})()'),'selected note has one card surface while hovered');
      await home.evaluate('document.querySelector(".notes-preview").focus()');await press(home,'Tab',9,8);await press(home,'Tab',9);
      const focus=await home.evaluate('({target:document.activeElement.className,visible:document.activeElement.matches(".notes-preview:focus-visible"),inner:getComputedStyle(document.activeElement).outlineStyle,outer:getComputedStyle(document.querySelector(".note-card")).outlineStyle})');
      assert(focus.visible&&focus.inner!=='none'&&focus.outer==='none',`note keyboard focus remains visible without a second outline on its card: ${JSON.stringify(focus)}`);
      const cardShot=await home.call('Page.captureScreenshot',{format:'png'});await writeFile(resolve(host.base,'notes-card-focus.png'),Buffer.from(cardShot.data,'base64'));
      await home.call('Emulation.clearDeviceMetricsOverride');
    }
    const shot=await home.call('Page.captureScreenshot',{format:'png'});await writeFile(resolve(host.base,`notes-${where}-${pick}.png`),Buffer.from(shot.data,'base64'));
    await cmd(sidebar,{type:'nav.back',id});await host.wait(()=>home.evaluate('!!document.querySelector(".start-page")&&!document.querySelector(".notes-workspace")'),'Back restores home');
    await host.wait(()=>sidebar.evaluate(`window.__sidebarState.tabs.find(t=>t.id==='${id}')?.canGoForward`),'Forward becomes available');
    assert(await home.evaluate('document.body.classList.contains("start-body")&&!document.body.classList.contains("notes-body")'),'home page styling restored');
    await host.wait(()=>home.evaluate('document.body.style.zoom===""'),'home has its original page scale');
    await cmd(sidebar,{type:'nav.forward',id});await host.wait(()=>home.evaluate('!!document.querySelector(".notes-workspace")'),'Forward restores notes');
    await host.wait(()=>home.evaluate('document.querySelector(".notes-writing")?.value==="Un texte conservé dans le même onglet."'),'note content survives history navigation');
    await cmd(sidebar,{type:'tab.close',id});
    await host.wait(()=>sidebar.evaluate(`window.__sidebarState.tabs.every(t=>t.id!=='${id}')`),'tab fully closed');
    // Le dernier onglet libre fermé, Sol en rouvre un vierge : l’attendre évite de le confondre avec le suivant.
    await host.wait(async()=>(await host.targets()).some(t=>t.url===settings.HomePage&&t.id!==fresh.id),'onglet vierge');
  }
  const remoteTab=await sidebar.evaluate('window.__sidebarState.tabs.find(t=>t.url.endsWith("/2"))');
  const remote=await host.connect(remoteTab.url);
  await remote.evaluate('window.__internalReplies=[];chrome.webview.addEventListener("message",e=>{if(e.data.popup==="notes"||e.data.event==="start")window.__internalReplies.push(e.data)});chrome.webview.postMessage(JSON.stringify({type:"notes.ready"}));chrome.webview.postMessage(JSON.stringify({type:"start.ready"}))');
  await delay(250);assert.equal(await remote.evaluate('window.__internalReplies.length'),0,'remote sites cannot request internal page data');
  console.log(JSON.stringify({passed:'native Notes aliases from Sol home, toolbar, Enter/keyboard/click suggestions, Back/Forward, saved content, page styles and remote-origin isolation',evidence:host.base}));
}catch(error){console.error('NAVIGATION',await sidebar?.evaluate('window.__sidebarState.tabs.find(t=>t.id===window.__sidebarState.activeId)').catch(()=>null));console.error('TOP',await top?.evaluate('({address:[...document.querySelectorAll(".address-pill")].map(el=>el.dataset.tabId),state:window.__topState?.activeId,errors:window.__topErrors,root:document.querySelector("#root").innerHTML.slice(0,80)})').catch(()=>null));console.error('PAGE',await page?.evaluate('({url:location.href,body:document.body.className,root:document.querySelector("#root").innerHTML.slice(0,180)})').catch(()=>null));throw error;}
finally{if(sidebar)await host.close(sidebar).catch(()=>{});await host.dispose();}
