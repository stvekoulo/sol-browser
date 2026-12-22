import assert from 'node:assert/strict';
import {readFile,writeFile,mkdir,copyFile} from 'node:fs/promises';
import {resolve} from 'node:path';
import {sidebarHost} from './sidebar-check-host.mjs';

const output=resolve('bin/brand-review');
await mkdir(output,{recursive:true});
const host=await sidebarHost(process.argv[2] ?? 'src/Browser.App/bin/x64/Release/net10.0-windows10.0.19041.0/win-x64/Sol.exe');
const settingsFile=resolve(host.profile,'settings.json');
const saved=async()=>{try{return JSON.parse(await readFile(settingsFile,'utf8'));}catch(error){if(error.code==='ENOENT')return {};throw error;}};
const settings=JSON.parse(await readFile(settingsFile,'utf8'));
await writeFile(settingsFile,JSON.stringify({...settings,Onboarded:false,ProfileName:'',Language:'fr',StartWallpaper:true,HomePage:'https://start.sol/index.html#start',Shortcuts:[],AutoPip:true}));
const sessionFile=resolve(host.profile,'session.json');
const session=JSON.parse(await readFile(sessionFile,'utf8'));
session.Groups=session.Groups.map((group,i)=>({...group,Color:i?'#b0b0b0':'#777777'}));
await writeFile(sessionFile,JSON.stringify(session));
const save=async(page,name)=>{
  await host.wait(()=>page.evaluate('[...document.querySelectorAll(".welcome-step > *")].every(e=>Number(getComputedStyle(e).opacity)>.99)'),'visible staged content');
  await writeFile(resolve(output,name),Buffer.from((await page.call('Page.captureScreenshot',{format:'png'})).data,'base64'));
};
try {
  const ui=await host.launch(820,1320);
  const command=c=>ui.evaluate(`chrome.webview.postMessage(${JSON.stringify(JSON.stringify(c))})`);
  const welcome=await host.connect('#welcome');
  // Vraie souris : contrairement à « element.click() », elle échoue si autre chose recouvre le bouton.
  const press=async element=>{
    const {x,y,over}=await welcome.evaluate(`(()=>{const e=${element};e.scrollIntoView({block:'nearest'});const r=e.getBoundingClientRect(),x=r.x+r.width/2,y=r.y+r.height/2,top=document.elementFromPoint(x,y);
      return {x,y,over:e.contains(top)?null:top?.outerHTML.slice(0,80)??'rien'}})()`);
    assert.equal(over,null,`${element} is covered by ${over}`);
    for(const type of ['mouseMoved','mousePressed','mouseReleased'])await welcome.call('Input.dispatchMouseEvent',{type,x,y,button:type==='mouseMoved'?'none':'left',clickCount:type==='mouseMoved'?0:1});
  };
  // Écran d'ouverture d'abord : une seule flèche mène aux étapes.
  // La scène posée sur le bureau s'ouvre, puis logo, phrase et flèche jouent dans la fenêtre.
  await host.wait(()=>welcome.evaluate('!!document.querySelector(".opening:not(.held)")'),'opening scene played');
  await host.wait(()=>welcome.evaluate('document.getAnimations().every(a=>a.playState==="finished")'),'opening settled');
  const journal=await readFile(resolve(host.profile,'debug.log'),'utf8');
  assert.match(journal,/opening\.open shown=True drawn=True/);
  assert.doesNotMatch(journal,/opening\.failed/);
  await host.wait(()=>welcome.evaluate('[...document.images].every(i=>i.complete&&i.naturalWidth>0)'),'opening logo loaded');
  await writeFile(resolve(output,'00-ouverture.png'),Buffer.from((await welcome.call('Page.captureScreenshot',{format:'png'})).data,'base64'));
  assert.equal(await welcome.evaluate('document.activeElement.className.includes("opening-go")'),true,'Enter starts setup too');
  await press('document.querySelector(".opening-go")');
  await host.wait(()=>welcome.evaluate('!!document.querySelector(".welcome-next")'),'native first setup');
  await host.wait(()=>welcome.evaluate('[...document.images].every(i=>i.complete&&i.naturalWidth>0)'),'new logo loaded');
  assert.equal(await welcome.evaluate('document.querySelectorAll(".preview-shot").length'),0);
  await save(welcome,'01-configuration.png');
  await welcome.evaluate('document.querySelector("input").focus()');
  await welcome.call('Input.insertText',{text:'Camille'});
  const next=()=>press('document.querySelector(".welcome-next")');
  await next();
  await host.wait(async()=>(await saved()).ProfileName==='Camille','name persisted');
  await host.wait(()=>welcome.evaluate('!!document.querySelector(".welcome-cloud")'),'account step');
  await save(welcome,'02-compte.png');
  await next();
  await save(welcome,'02-import.png');
  await next();
  await host.wait(()=>welcome.evaluate('!!document.querySelector("[aria-label=Thème]")'),'appearance');
  await press('document.querySelector("[role=radio][aria-label=Sombre]")');
  await host.wait(async()=>(await saved()).Theme==='dark','theme persisted');
  assert.equal(await welcome.evaluate('getComputedStyle(document.querySelector(".welcome")).backgroundColor'),'rgb(247, 247, 244)');
  await save(welcome,'03-apparence.png');
  await press('document.querySelector(".welcome-font-more")');
  assert.equal(await welcome.evaluate('document.querySelectorAll(".welcome-font-options [role=radio]").length'),14);
  await welcome.evaluate('[...document.querySelectorAll(".welcome-font-options [role=radio]")].at(-1).click()');
  await host.wait(async()=>(await saved()).Font==='lora','font choice persisted');
  await save(welcome,'10-polices.png');
  await welcome.evaluate('[...document.querySelectorAll(".welcome-font-options [role=radio]")].at(-1).focus()');
  await welcome.call('Input.dispatchKeyEvent',{type:'keyDown',key:'Home',code:'Home'});
  await host.wait(async()=>(await saved()).Font==='default','keyboard font choice');
  await welcome.call('Emulation.setDeviceMetricsOverride',{width:420,height:760,deviceScaleFactor:1,mobile:false});
  assert(await welcome.evaluate('document.documentElement.scrollWidth<=innerWidth+1'),'font cards fit 420px');
  await save(welcome,'11-polices-etroit.png');
  await welcome.call('Emulation.clearDeviceMetricsOverride');
  await next();
  await host.wait(()=>welcome.evaluate('!!document.querySelector(".welcome-toggle")'),'settings');
  await press('document.querySelector(".welcome-toggle [role=switch]")');
  await host.wait(async()=>(await saved()).AutoPip===false,'player preference persisted');
  await save(welcome,'04-reglages.png');
  await next();
  await host.wait(()=>welcome.evaluate('!!document.querySelector(".welcome-ready-mark")'),'ready');
  await save(welcome,'05-termine.png');
  await next();
  await host.wait(async()=>(await saved()).Onboarded,'setup completion persisted');
  await command({type:'welcome.open'});
  await host.wait(()=>welcome.evaluate('document.querySelector(".welcome-step-count")?.textContent.includes("Importation")'),'reopen import without first-run');
  await welcome.call('Emulation.setDeviceMetricsOverride',{width:420,height:760,deviceScaleFactor:1,mobile:false});
  assert(await welcome.evaluate('document.documentElement.scrollWidth<=innerWidth+1'),'narrow setup fits');
  await save(welcome,'06-import-etroit.png');
  await next();
  await command({type:'tab.open',url:'https://start.sol/index.html#start'});
  const start=await host.connect('https://start.sol/index.html#start');
  await host.wait(()=>start.evaluate('document.querySelector(".start-brand")&&document.documentElement.dataset.wallpaper==="true"'),'new default wallpaper');
  await host.wait(()=>start.evaluate('[...document.images].every(i=>i.complete)'),'start image loaded');
  for (const [theme, index, name] of [['light', 1, 'start.png'], ['dark', 2, 'start-dark.png']]) {
    await command({ type:'settings.set', id:'theme', index });
    const wallpaper = theme === 'dark' ? 'start-background-dark-' : 'start-background-';
    const expression = `(() => {
      const value = getComputedStyle(document.body).backgroundImage;
      const image = value.match(/https:[^"]+\\.jpg/)?.[0];
      return document.documentElement.dataset.theme === ${JSON.stringify(theme)} &&
        image?.split('/').at(-1).startsWith(${JSON.stringify(wallpaper)}) && image;
    })()`;
    const image = await host.wait(() => start.evaluate(expression), `${theme} default wallpaper`);
    await start.evaluate(`Promise.all([Object.assign(new Image(), {src:${JSON.stringify(image)}}).decode(),
      ...document.body.getAnimations().map(animation => animation.finished)])`);
    await save(start, name);
  }
  await copyFile(resolve(output,'01-configuration.png'),resolve('docs/images/setup.png'));
  for (const name of ['start.png', 'start-dark.png']) await copyFile(resolve(output,name),resolve('docs/images',name));
  await writeFile(resolve(output,'verification.json'),JSON.stringify({nativeWebView2:true,steps:5,nameSaved:true,themeSaved:true,fontSaved:true,fontKeyboard:true,fontChoices:14,playerSaved:true,completionSaved:true,reopenImport:true,narrowWidth:420,screenshotsRemoved:true,newWallpaper:true,realImportExecuted:false},null,2));
  await host.close(ui);
  console.log(`PASS branding + first-run, native preferences and completion, import reopening, 420px layout. Captures: ${output}`);
} finally {await host.dispose();}
