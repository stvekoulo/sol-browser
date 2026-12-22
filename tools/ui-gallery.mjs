// Affiche chaque écran de l'interface construite (ui/dist) dans un Edge invisible, sans lancer Sol ni toucher à un profil.
// En ligne de commande : node tools/ui-gallery.mjs <dossier> [filtre] [clair|sombre] enregistre les captures ; le filtre est une expression régulière.
import {spawn} from 'node:child_process';
import {once} from 'node:events';
import {existsSync} from 'node:fs';
import {mkdir,mkdtemp,readFile,rm,writeFile} from 'node:fs/promises';
import {createServer} from 'node:http';
import {tmpdir} from 'node:os';
import {extname,join,resolve,sep} from 'node:path';
import {setTimeout as delay} from 'node:timers/promises';
import {pathToFileURL} from 'node:url';
import {views} from './ui-gallery-views.mjs';

const types={'.html':'text/html','.js':'text/javascript','.css':'text/css','.svg':'image/svg+xml','.png':'image/png','.jpg':'image/jpeg','.woff2':'font/woff2','.json':'application/json','.wasm':'application/wasm'};
const themes={
  clair:{event:'theme',bg:'#2f6fed',dark:false,startDark:false,mode:'page',lang:'fr',uiScale:.92},
  sombre:{event:'theme',bg:'#7c4dff',dark:true,startDark:true,mode:'page',lang:'fr',uiScale:.92},
};
// L'hôte C# est remplacé par un canal muet : les écrans reçoivent leurs données comme dans Sol.
const bridge=`{const channel=new EventTarget();window.__ready=false;window.__errors=[];addEventListener('error',event=>__errors.push(event.message));channel.postMessage=message=>{if(message.includes('.ready'))window.__ready=true;};(window.chrome??={}).webview=channel;window.__host=data=>channel.dispatchEvent(new MessageEvent('message',{data}));}`;

async function serve(root){
  const server=createServer(async(req,res)=>{
    const file=resolve(root,'.'+decodeURIComponent(new URL(req.url,'http://x').pathname));
    const body=file.startsWith(root+sep)?await readFile(file).catch(()=>null):null;
    res.writeHead(body?200:404,{'Content-Type':types[extname(file)]??'application/octet-stream'});res.end(body??'');
  }).listen(0,'127.0.0.1');
  await once(server,'listening');
  return server;
}

async function browser(port){
  const edge=['C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe','C:/Program Files/Microsoft/Edge/Application/msedge.exe'].find(existsSync);
  if(!edge)throw new Error('Microsoft Edge est introuvable');
  const data=await mkdtemp(join(tmpdir(),'sol-gallery-'));
  const child=spawn(edge,['--headless=new','--remote-debugging-port=0',`--user-data-dir=${data}`,'--no-first-run','--disable-extensions','--force-device-scale-factor=1',
    `--host-resolver-rules=MAP ui.navigateur 127.0.0.1:${port},MAP start.sol 127.0.0.1:${port},MAP * ~NOTFOUND,EXCLUDE 127.0.0.1`,
    '--unsafely-treat-insecure-origin-as-secure=http://ui.navigateur,http://start.sol','about:blank'],{stdio:'ignore',windowsHide:true});
  let address;
  for(let i=0;i<100&&!address;i++){await delay(100);address=await readFile(join(data,'DevToolsActivePort'),'utf8').catch(()=>null);}
  if(!address)throw new Error('Edge ne répond pas');
  const [debug,path]=address.trim().split('\n');
  const ws=new WebSocket(`ws://127.0.0.1:${debug}${path}`);await once(ws,'open');
  let seq=0;const pending=new Map();
  ws.addEventListener('message',event=>{const message=JSON.parse(event.data),wait=pending.get(message.id);if(!wait)return;pending.delete(message.id);message.error?wait.reject(new Error(message.error.message)):wait.resolve(message.result);});
  const call=(method,params={},sessionId)=>new Promise((resolve,reject)=>{const id=++seq;pending.set(id,{resolve,reject});ws.send(JSON.stringify({id,method,params,sessionId}));});
  // Le processus lancé rend la main à un autre : la fin de la liaison dit seule qu’Edge est fermé.
  const close=async()=>{const closed=once(ws,'close');call('Browser.close').catch(()=>{});await Promise.race([closed,delay(5000)]);child.kill();await rm(data,{recursive:true,force:true,maxRetries:20,retryDelay:200});};
  return {call,close};
}

async function open(edge,view,theme){
  const {targetId}=await edge.call('Target.createTarget',{url:'about:blank',newWindow:true});
  const {sessionId}=await edge.call('Target.attachToTarget',{targetId,flatten:true});
  const call=(method,params)=>edge.call(method,params,sessionId);
  const evaluate=async expression=>{const result=await call('Runtime.evaluate',{expression,awaitPromise:true,returnByValue:true});if(result.exceptionDetails)throw new Error(`${view.name} : ${result.exceptionDetails.exception?.description}`);return result.result.value;};
  const size=(width,height)=>call('Emulation.setDeviceMetricsOverride',{width:Math.ceil(width),height:Math.ceil(height),deviceScaleFactor:1,mobile:false});
  await call('Page.enable');await call('Emulation.setFocusEmulationEnabled',{enabled:true});
  await call('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'reduce'}]});
  await call('Page.addScriptToEvaluateOnNewDocument',{source:bridge});
  await size(view.width,view.height??900);
  await call('Page.navigate',{url:`http://${view.host??'ui.navigateur'}/index.html${view.page}`});
  const until=async(expression,tries=80)=>{for(let i=0;i<tries;i++){if(await evaluate(expression).catch(()=>false))return;await delay(50);}};
  await until('window.__ready');
  for(const message of [themes[theme],...view.data])await evaluate(`__host(${JSON.stringify(message)})`);
  await delay(400);
  for(const action of [view.act].flat().filter(Boolean)){await evaluate(action);await delay(450);}
  if(view.fit){
    const height=()=>evaluate(`document.querySelector(${JSON.stringify(view.fit)})?.getBoundingClientRect().height??0`);
    let last=0;for(let i=0;i<30;i++){const now=await height();if(now>40&&now===last)break;last=now;await delay(80);}
    if(last)await size(view.width,Math.min(1600,last));
  }
  const errors=await evaluate('window.__errors');if(errors.length)console.error(`${view.name} : ${errors.join(' | ')}`);
  await evaluate('document.fonts.ready.then(()=>0)');
  const shot=async()=>Buffer.from((await call('Page.captureScreenshot',{format:'png'})).data,'base64');
  // Prêt quand deux images de suite sont identiques : un module encore en route change l’écran.
  for(let i=0,last=await shot();i<12;i++){await delay(250);const now=await shot();if(now.equals(last))break;last=now;}
  return {call,evaluate,shot,close:()=>edge.call('Target.closeTarget',{targetId})};
}

// Appelle visit(view, theme, screen) pour chaque écran, quelques-uns à la fois.
export async function gallery(visit,{filter='',only=Object.keys(themes),parallel=10}={}){
  const server=await serve(resolve(import.meta.dirname,'../ui/dist')),edge=await browser(server.address().port);
  const queue=views.filter(view=>new RegExp(filter).test(view.name)).flatMap(view=>only.map(theme=>[view,theme]));
  try{
    await Promise.all(Array.from({length:parallel},async()=>{
      for(let job;(job=queue.shift());){const screen=await open(edge,...job);try{await visit(...job,screen);}finally{await screen.close();}}
    }));
  }finally{await edge.close();server.close();}
}

if(import.meta.url===pathToFileURL(process.argv[1]).href){
  const folder=resolve(process.argv[2]??'bin/galerie');await mkdir(folder,{recursive:true});
  await gallery(async(view,theme,screen)=>writeFile(join(folder,`${view.name}-${theme}.png`),await screen.shot()),{filter:process.argv[3]??'',only:process.argv[4]?[process.argv[4]]:undefined});
}
