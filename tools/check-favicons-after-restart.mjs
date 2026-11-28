// Icônes après réouverture, comme chez l'utilisateur : le banc n'envoie pas son « ui.ready » supplémentaire
// (nativeStartup), qui faisait tout renvoyer et masquait des icônes perdues. Épinglés, groupe et onglets normaux
// doivent garder leur icône après un vrai redémarrage hors ligne, et après avoir masqué puis réaffiché la barre.
import assert from 'node:assert/strict';
import {readFile,writeFile} from 'node:fs/promises';
import {resolve} from 'node:path';
import {setTimeout as delay} from 'node:timers/promises';
import {sidebarHost} from './sidebar-check-host.mjs';

const svg=color=>`<svg xmlns="http://www.w3.org/2000/svg" width="96" height="96"><rect width="96" height="96" fill="${color}"/></svg>`;
let online=true;
const host=await sidebarHost(process.argv[2]??'src/Browser.App/bin/x64/Release/net10.0-windows10.0.19041.0/win-x64/Sol.exe',{nativeStartup:true,serve(req,res){
  if(!online){res.writeHead(503).end();return true;}
  const icon=/^\/icon-(\w+)\.svg$/.exec(req.url);
  if(icon){res.writeHead(200,{'Content-Type':'image/svg+xml'}).end(svg(icon[1]==='late'?'#b4235a':'#286a4f'));return true;}
  res.writeHead(200,{'Content-Type':'text/html; charset=utf-8'});
  res.end(`<!doctype html><title>Page ${req.url}</title><link rel="icon" href="/icon-${req.url==='/late'?'late':'base'}.svg" sizes="any"><p>${req.url}`);
  return true;
}});
// Chaque onglet sur son propre domaine, pour que chacun ait sa propre icône à garder.
const at=(n,path)=>host.origin.replace('127.0.0.1',`site${n}.localhost`)+path;
const urls=Array.from({length:6},(_,i)=>at(i,`/t${i}`));
const sessionPath=resolve(host.profile,'session.json');
// Une icône par onglet (identifiants « tN » ; les en-têtes de groupe et les favoris n'en sont pas).
const rows=ui=>ui.evaluate(`(()=>{const c=document.querySelector('.sidebar-card');
  const icons=[...c.querySelectorAll('.favicon')].filter(f=>/^t[0-9]+$/.test(f.closest('[data-id]')?.dataset.id??'')&&!f.closest('.shortcuts-row'));
  return {tabs:icons.length,letters:icons.filter(f=>f.classList.contains('letter')).length,
    broken:icons.filter(f=>f.tagName==='IMG'&&!(f.complete&&f.naturalWidth>0)).length,
    pinned:c.querySelectorAll('.pinned-tabs-zone img.favicon').length}})()`);
const tabIds=ui=>ui.evaluate(`[...new Set([...document.querySelectorAll('.sidebar-card [data-id]')].filter(e=>!e.closest('.shortcuts-row')&&/^t[0-9]+$/.test(e.dataset.id)).map(e=>e.dataset.id))]`);
const allIcons=async(ui,label)=>{
  let last;
  await host.wait(async()=>{last=await rows(ui);return last.tabs>=6&&last.letters===0&&last.broken===0&&last.pinned===2;},label,20000)
    .catch(error=>{throw new Error(`${error.message} ${JSON.stringify(last)}`);});
  console.log(`ok - ${label} : ${last.tabs} onglets, aucune lettre`);
};
const command=(ui,c)=>ui.evaluate(`chrome.webview.postMessage(${JSON.stringify(JSON.stringify(c))})`);
let ui;
try{
  // Profil sans icônes enregistrées : Sol les récupère, puis les écrit en se fermant.
  await writeFile(sessionPath,JSON.stringify({Urls:urls,Titles:urls.map((_,i)=>`Onglet ${i}`),PinnedCount:2,ActiveIndex:5,
    Groups:[{Name:'Streaming',Color:'#8fa8e8',Icon:'',Collapsed:false}],GroupOf:[null,null,0,0,null,null]}));
  ui=await host.launch(800,1000,60000);
  // Les onglets en veille n'ont pas de page : on les visite une fois pour que chacun connaisse son icône.
  const ids=await host.wait(async()=>{const list=await tabIds(ui);return list.length===6&&list;},'six tab rows');
  for(const id of ids){await command(ui,{type:'tab.activate',id});await delay(1200);}
  await allIcons(ui,'première visite');
  await host.close(ui);ui=null;
  const saved=JSON.parse(await readFile(sessionPath,'utf8'));
  assert.equal(saved.Icons.filter(i=>i.startsWith('data:image/')).length,6,'every tab icon is written on close');

  // Réouverture hors ligne : seules les icônes enregistrées peuvent s'afficher.
  online=false;
  ui=await host.launch(800,1000,60000);
  await allIcons(ui,'réouverture hors ligne');

  // Barre masquée : React la débranche ; une icône qui change pendant ce temps ne doit pas se perdre.
  online=true;
  const active=(await tabIds(ui)).at(-1);
  await command(ui,{type:'tab.activate',id:active});await delay(1500);
  await command(ui,{type:'sidebar.toggle'});await delay(1500);
  await command(ui,{type:'nav.go',id:active,input:at(9,'/late')});await delay(3000);
  await command(ui,{type:'sidebar.toggle'});
  await allIcons(ui,'barre masquée puis réaffichée');
  // La couleur affichée, quel que soit le format reçu (le moteur peut la donner en PNG).
  const colour=await ui.evaluate(`(async()=>{const img=document.querySelector('.sidebar-card [data-id="${active}"] img.favicon');await img.decode();
    const c=document.createElement('canvas');c.width=c.height=16;const g=c.getContext('2d');g.drawImage(img,0,0,16,16);return [...g.getImageData(8,8,1,1).data].slice(0,3)})()`);
  assert(Math.abs(colour[0]-0xb4)<12&&Math.abs(colour[1]-0x23)<12&&Math.abs(colour[2]-0x5a)<12,`the icon changed while the sidebar was hidden is shown (got ${colour})`);
  console.log('ok - icône changée pendant que la barre était masquée');
  console.log('PASS favicons after restart and hidden sidebar');
}finally{
  try{if(ui)await host.close(ui);}finally{await host.dispose();}
}
