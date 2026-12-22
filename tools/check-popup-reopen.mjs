// Un panneau ouvert juste après un autre reste ouvert. À la perte du focus, l'ancien demande sa fermeture 150 ms plus tard :
// arrivée entre l'ouverture du suivant et la réception de son contenu, cette demande refermait le nouveau panneau.
import assert from 'node:assert/strict';
import {setTimeout as delay} from 'node:timers/promises';
import {sidebarHost} from './sidebar-check-host.mjs';

const host=await sidebarHost(process.argv[2]??'src/Browser.App/bin/x64/Release/net10.0-windows10.0.19041.0/win-x64/Sol.exe',{performance:true});
let ui;
try{
  ui=await host.launch();
  const send=command=>ui.evaluate(`chrome.webview.postMessage(${JSON.stringify(JSON.stringify(command))})`);
  const popup=await host.warmPopup(ui);await delay(1000);
  const late=[];
  for(let turn=0;turn<16;turn++){
    const pause=90+turn*5;
    await send({type:'settings.open',x:900,y:60});await delay(350);
    await send({type:'popup.close'});await delay(pause);
    // Une page occupée reçoit son nouveau contenu en retard, comme au premier affichage d'un panneau lourd.
    const busy=popup.evaluate('{const end=performance.now()+90;while(performance.now()<end);}');
    await send({type:'library.open',x:900,y:60});await busy;await delay(450);
    if(!await popup.evaluate('!document.hidden&&!!document.querySelector(".library-popup")'))late.push(pause);
    await send({type:'popup.close'});await delay(700);
  }
  assert.deepEqual(late,[],'panneaux refermés tout seuls après une pause de (ms)');
  console.log('PASS seize panneaux ouverts à la suite d’un autre restent ouverts');
}finally{if(ui)await host.close(ui).catch(()=>{});await host.dispose();}
