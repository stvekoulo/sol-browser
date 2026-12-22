// Une page ne change jamais de taille toute seule : elle naît au zoom choisi, même actualisée pendant que l'ordinateur travaille.
import assert from 'node:assert/strict';
import {readFile,writeFile} from 'node:fs/promises';
import {resolve} from 'node:path';
import {setTimeout as delay} from 'node:timers/promises';
import {Worker} from 'node:worker_threads';
import {sidebarHost} from './sidebar-check-host.mjs';
import {extensionFixture} from './extension-check-fixtures.mjs';

// Relevé, depuis le tout premier script de la page, de la taille affichée et de la largeur que la page croit avoir.
const watch=`window.sizes=[];(()=>{let last='';const look=()=>{const root=document.documentElement;if(!root)return;const size=(devicePixelRatio*root.currentCSSZoom).toFixed(2)+'x'+innerWidth;if(size!==last)sizes.push([Math.round(performance.now()),last=size]);};look();setInterval(look,4);})();`;
const host=await sidebarHost(process.argv[2]??'src/Browser.App/bin/x64/Release/net10.0-windows10.0.19041.0/win-x64/Sol.exe',{serve(req,res){
  if(req.url.startsWith('/document')){res.writeHead(200,{'Content-Type':'application/pdf'});res.end('%PDF-1.4\n1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj 2 0 obj<</Type/Pages/Kids[3 0 R]/Count 1>>endobj 3 0 obj<</Type/Page/Parent 2 0 R/MediaBox[0 0 595 842]>>endobj\ntrailer<</Root 1 0 R>>\n%%EOF');return true;}
  if(!req.url.startsWith('/zoom'))return false;
  res.writeHead(200,{'Content-Type':'text/html; charset=utf-8'});
  res.end(`<!doctype html><title>${req.url}</title><script>${watch}</script><h1>${req.url}</h1>${'<p>Texte de la page.</p>'.repeat(40)}`);return true;
}});
const settings=resolve(host.profile,'settings.json');
await writeFile(settings,JSON.stringify({...JSON.parse(await readFile(settings,'utf8')),PageZoom:1.25}));
const extension=await extensionFixture(host,{name:'Zoom fixture',popup:true});
await writeFile(resolve(extension.folder,'view.js'),watch);
await writeFile(resolve(host.profile,'extension-state.json'),JSON.stringify({[extension.id]:true}));
const busy=[];
try{
  const ui=await host.launch(700,1000);
  const command=c=>ui.evaluate(`chrome.webview.postMessage(${JSON.stringify(JSON.stringify(c))})`);
  const failures=[];
  // « exact » : le moteur lui-même est à la bonne taille dès le départ ; sinon la page est compensée le temps qu'il y vienne.
  const steady=async(page,label,ratio,{settle=1800,exact=true}={})=>{
    await delay(settle);
    const sizes=await page.evaluate('sizes');
    const right=sizes.length>0&&(!exact||sizes.length===1)&&sizes.every(([,size])=>size.startsWith(ratio.toFixed(2)+'x'));
    console.log(right?'  ok  ':'  NON ',label,JSON.stringify(sizes));if(!right)failures.push(label);
  };
  const go=(page,script)=>page.evaluate(`setTimeout(()=>{${script}},0)`);
  const home='https://start.sol/index.html#start',arrived=`location.host==='start.sol'&&document.readyState==='complete'`; // elle s'ouvre d'abord vide
  const first=host.origin+'/zoom1',other=host.origin.replace('127.0.0.1','localhost')+'/zoom3';
  await command({type:'tab.open',url:first});
  let page=await host.connect(first);
  await steady(page,'première ouverture',1.25,{settle:2500});
  for(let i=0;i<4;i++)busy.push(new Worker('const end=Date.now()+15000;while(Date.now()<end);',{eval:true}));
  for(let i=1;i<=3;i++){await go(page,'location.reload()');await steady(page,`actualisation ${i}, ordinateur chargé`,1.25);}
  await go(page,`location.href='/zoom2'`);await steady(page,'autre page du site, ordinateur chargé',1.25);
  await go(page,`location.href=${JSON.stringify(other)}`);page=await host.connect(other);await steady(page,'nouveau site, ordinateur chargé',1.25);
  for(const worker of busy.splice(0))await worker.terminate();

  // Le lecteur de PDF et la fenêtre d'une extension ne sont pas agrandis.
  for(const path of ['/document.pdf','/document']){
    const url=host.origin+path;await command({type:'tab.open',url});
    const top=await host.wait(async()=>(await host.targets()).find(t=>t.url===url&&t.type==='page'),'PDF ouvert'); // la visionneuse porte la même adresse
    const reader=await host.connect(url,top.id);await delay(1200);
    const shown=await reader.evaluate('devicePixelRatio*document.documentElement.currentCSSZoom');
    console.log(Math.abs(shown-1)<.001?'  ok  ':'  NON ','PDF',path,shown);if(Math.abs(shown-1)>=.001)failures.push('PDF '+path);
  }
  await command({type:'extension.show',id:extension.id,x:600,y:100});
  const popup=await host.connect(`chrome-extension://${extension.id}/view.html`);
  await steady(popup,'fenêtre d’extension',1,{exact:false});
  assert.equal(await popup.evaluate('devicePixelRatio'),1,'la fenêtre d’extension est réellement à 100 %');

  await command({type:'window.private'});
  const hidden=await host.connect(home);await host.wait(()=>hidden.evaluate(arrived),'accueil privé arrivé');
  await go(hidden,`location.href=${JSON.stringify(host.origin+'/zoom-prive')}`);await steady(hidden,'onglet privé',1.25);
  await go(hidden,'location.reload()');await steady(hidden,'onglet privé actualisé',1.25);

  await command({type:'tab.open',url:first+'?retour'});page=await host.connect(first+'?retour');await delay(800);
  await command({type:'zoom.set',index:150});
  await host.wait(()=>page.evaluate('devicePixelRatio===1.5'),'réglage appliqué à la page ouverte');
  for(let i=1;i<=2;i++){await go(page,'location.reload()');await steady(page,`actualisation ${i} après un nouveau réglage`,1.5,{exact:false});}

  // La page de démarrage de Sol garde sa taille.
  await command({type:'tab.open',url:home});
  const start=await host.connect(home);await host.wait(()=>start.evaluate(arrived),'page de démarrage arrivée');
  await start.call('Page.enable');await start.call('Page.addScriptToEvaluateOnNewDocument',{source:watch});
  await go(start,'location.reload()');await steady(start,'page de démarrage',1,{exact:false});
  assert.deepEqual(failures,[],'pages qui changent de taille');
  console.log('PASS page zoom');
}finally{for(const worker of busy)await worker.terminate();await host.dispose();}
