// Captures directes de la fenêtre native pour la fiche du Store : aucune composition ni retouche des images.
// node tools/check-store-screenshots.mjs <dossier> [Sol.exe] [langue] [scène]
import assert from 'node:assert/strict';
import {execFile} from 'node:child_process';
import {mkdir,readFile,writeFile} from 'node:fs/promises';
import {resolve} from 'node:path';
import {setTimeout as delay} from 'node:timers/promises';
import {promisify} from 'node:util';
import {sidebarHost} from './sidebar-check-host.mjs';
import {captions,notes,showcases} from './store-scenes.mjs';

const output=resolve(process.argv[2]??'bin/store-screenshots');
const executable=process.argv[3]??'src/Browser.App/bin/x64/Release/net10.0-windows10.0.19041.0/win-x64/Sol.exe';
await mkdir(output,{recursive:true});

const groupOf={groups:[null,null,0,0,1,1],home:[null,0,0,1,1]};
const session=(scene,sites,groupNames)=>({
  Urls:sites.map(([,url])=>url),Titles:sites.map(([name])=>name),ActiveIndex:{groups:2,home:1}[scene]??0,
  ...(groupOf[scene]?{PinnedCount:scene==='groups'?2:0,GroupOf:groupOf[scene],Groups:groupNames.map((Name,i)=>({Name,Color:['#80a7fc','#8cc8ac'][i],Collapsed:false}))}:{}),
});

async function shoot(language,scene) {
  const {[scene]:sites,groupNames}=showcases[language],host=await sidebarHost(executable);
  try {
    const path=resolve(host.profile,'settings.json');
    // Réglages d'origine de Sol : couleurs de la page et effet verre, que le banc de test désactive.
    await writeFile(path,JSON.stringify({...JSON.parse(await readFile(path,'utf8')),Language:language,Theme:'page',LiveColor:true,StartWallpaper:true,SidebarWidth:250,Shortcuts:[],HomePage:'https://start.sol/index.html#start'}));
    await writeFile(resolve(host.profile,'session.json'),JSON.stringify(session(scene,sites,groupNames)));
    if(scene==='notes')await writeFile(resolve(host.profile,'notes.json'),JSON.stringify(notes[language]));
    const ui=await host.launch(900,1500);
    const command=value=>ui.evaluate(`chrome.webview.postMessage(${JSON.stringify(JSON.stringify(value))})`);
    const state=()=>ui.evaluate('window.__sidebarState');
    // La fenêtre reste hors écran : sans cela ses boutons seraient dessinés comme ceux d'une fenêtre en arrière-plan.
    await ui.call('Emulation.setFocusEmulationEnabled',{enabled:true});
    await ui.evaluate(`window.dispatchEvent(new Event('focus'))`);
    const page=async url=>{
      const {hostname}=new URL(url);
      const target=await host.wait(async()=>(await host.targets()).find(t=>t.type==='page'&&URL.canParse(t.url)&&new URL(t.url).hostname===hostname&&!t.url.endsWith('#chat')),`page ${hostname}`);
      const view=await host.connect(target.url,target.id);
      await host.wait(()=>view.evaluate(`document.readyState==='complete'&&document.body.innerText.length>60&&[...document.images].filter(i=>{const r=i.getBoundingClientRect();return r.width&&r.top<innerHeight}).every(i=>i.complete)`).catch(()=>false),`rendu ${hostname}`);
      return view;
    };
    const popup=async(open,ready)=>{
      const view=await host.warmPopup(ui); // un panneau se referme dès qu'il perd le focus, que la fenêtre hors écran n'a jamais
      await view.call('Emulation.setFocusEmulationEnabled',{enabled:true});
      await delay(400);await command(open);
      await host.wait(()=>view.evaluate(ready).catch(()=>false),`panneau ${open.type}`);
      return view;
    };
    if(scene==='notes') {
      await command({type:'notes.manage'});
      const view=await page('https://start.sol/');
      await host.wait(()=>view.evaluate('!!document.querySelector(".notes-workspace")'),'page des notes');
      await host.wait(()=>view.evaluate(`document.body.innerText.includes(${JSON.stringify(notes[language][0].Title)})`),'notes affichées');
    } else await page(sites[{groups:2,home:1}[scene]??0][1]);
    if(scene==='home') {
      // Quelques visites réelles et quatre favoris : l'accueil se présente comme après quelques minutes d'usage.
      for(const [title,url] of showcases[language].favorites)await command({type:'bookmark.add',url,title});
      const own=(await state()).tabs.map(t=>t.id);
      for(const [title,url] of showcases[language].visits) {
        await command({type:'tab.open',url});
        await host.wait(async()=>(await state()).tabs.some(t=>!own.includes(t.id)&&t.title.includes(title)&&!t.title.includes('/')),`visite ${title}`); // l'adresse sert de titre pendant le chargement
        await delay(1200);
      }
      await command({type:'tab.activate',id:own[0]});
      for(const {id} of (await state()).tabs)if(!own.includes(id))await command({type:'tab.close',id});
      await host.wait(async()=>(await state()).tabs.length===own.length,'onglets de visite fermés');
      const view=await page('https://start.sol/');
      await host.wait(()=>view.evaluate('document.querySelectorAll(".start-groups button").length===2&&document.querySelectorAll(".start-section").length>=3&&!document.querySelector(".start-empty")'),'accueil garni');
    }
    if(scene==='bookmarks') {
      for(const [title,url] of sites)await command({type:'bookmark.add',url,title});
      await popup({type:'library.open',x:760,y:55},`document.querySelectorAll('.library-popup .library-entry').length===${sites.length}`);
    }
    if(scene==='search')await popup({type:'palette.open'},`!!document.querySelector('.palette-search input')`);
    if(scene==='split') {
      const other=(await state()).tabs[1].id;
      await command({type:'split.open',id:other});
      await host.wait(async()=>{const s=(await state()).split;return s?.visible&&s.secondaryId===other;},'vue scindée');
      await page(sites[1][1]);await command({type:'split.resize',ratio:.5});
    }
    if(scene==='ai') {
      await command({type:'chat.toggle'});const panel=await host.connect('#chat');
      await host.wait(()=>panel.evaluate('!!document.querySelector(".sol-chat-connect button")'),'panneau Sol AI');
    }
    await delay(3500); // couleurs de la page, icônes et animations d'ouverture
    const file=resolve(output,`${language}-${scene}.png`);
    const {stdout}=await promisify(execFile)('pwsh',['-NoProfile','-File',resolve('tools/capture-store-window.ps1'),'-ProcessId',String(host.pid),'-Output',file]);
    const [width,height]=stdout.trim().split('x').map(Number);
    assert(width>=1366&&height>=768,`${file} : ${width}x${height}, le Store demande au moins 1366x768`);
    console.log(`OK ${language} ${scene} ${width}x${height}`);
    await host.close(ui);
  } finally {await host.dispose();}
}

const jobs=Object.keys(captions).filter(l=>!process.argv[4]||l===process.argv[4]).flatMap(l=>Object.keys(captions[l]).filter(s=>!process.argv[5]||s===process.argv[5]).map(s=>[l,s]));
let failed=0;
await Promise.all([0,1].map(async lane=>{
  await delay(lane*1500);
  for(let job;(job=jobs.shift());)await shoot(...job).catch(error=>{failed++;console.error(`ÉCHEC ${job.join(' ')} : ${error.message}`);});
}));
if(failed)process.exitCode=1;
