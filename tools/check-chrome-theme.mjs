import assert from 'node:assert/strict';
import {setTimeout as delay} from 'node:timers/promises';
import {sidebarHost} from './sidebar-check-host.mjs';

const host=await sidebarHost(process.argv[2]??'src/Browser.App/bin/x64/Release/net10.0-windows10.0.19041.0/win-x64/Sol.exe');let ui;
const samples=[
 {name:'yellow',bg:'#e7b222',accent:'#f5c518',dark:false},
 {name:'red',bg:'#db1919',accent:'#e33131',dark:false},
 {name:'blue',bg:'#2563d2',accent:'#3975ee',dark:false},
 {name:'neutral',bg:'#f3f3f6',accent:null,dark:false,expected:'#eef0e2'},
 {name:'white',bg:'rgb(255, 255, 255)',accent:null,dark:false,expected:'#eef0e2'},
 {name:'near-white',bg:'rgb(245, 245, 247)',accent:'#3975ee',dark:false,expected:'#eef0e2'},
 {name:'notes',bg:'rgb(238, 240, 226)',accent:null,dark:false},
 {name:'gray',bg:'rgb(220, 220, 220)',accent:null,dark:false},
 {name:'dark',bg:'#101424',accent:'#315adf',dark:true},
 {name:'forced-light',bg:'#080a15',accent:'#315adf',dark:true,mode:'light',expected:'#eef0e2'},
 {name:'system-light',bg:'#080a15',accent:'#315adf',dark:true,mode:'system',systemDark:false},
 {name:'system-dark',bg:'#e7b222',accent:'#f5c518',dark:false,mode:'system',systemDark:true},
 {name:'forced-dark',bg:'#e7b222',accent:'#f5c518',dark:false,mode:'dark',expected:'rgb(9, 9, 11)'},
 {name:'private',bg:'#e7b222',accent:'#f5c518',dark:false,privateMode:true,expected:'#eee7f7'},
 {name:'no-tint',bg:'#e7b222',accent:'#f5c518',dark:false,tint:{sidebar:false,background:false,topbar:false,menus:false}},
];
try{
 ui=await host.launch(720);
 await host.wait(()=>ui.evaluate('window.__sidebarState.tabs.every(t=>!t.loading)'),'initial local tabs loaded');await delay(800);
 const observed = new Map();let worst=21;
 for(const {name,expected,...theme} of samples){
  // Measure in the same task: periodic native theme messages can replace a fixture between CDP calls.
  const colors=await ui.evaluate(`(()=>{chrome.webview.dispatchEvent(new MessageEvent('message',{data:${JSON.stringify({event:'theme',mode:'page',...theme})}}));const canvas=document.createElement('canvas');canvas.width=canvas.height=1;const c=canvas.getContext('2d'),paint=(...layers)=>{c.clearRect(0,0,1,1);for(const color of layers){c.fillStyle='#f0f';c.fillStyle=color;c.fillRect(0,0,1,1)}return [...c.getImageData(0,0,1,1).data]},shell=getComputedStyle(document.querySelector('.workspace')),side=getComputedStyle(document.querySelector('.workspace-sidebar')),v=(style,name)=>style.getPropertyValue(name),top=shell.backgroundColor,veil=side.backgroundColor;const surfaces={top:paint(top),side:paint(top,veil),halo:paint(top,v(shell,'--chrome-glow'),veil),haloFar:paint(top,v(shell,'--chrome-glow-far'),veil),active:paint(top,veil,v(side,'--bg-active-tab'))};const texts={};for(const [key,layers] of Object.entries({side:[top,veil],halo:[top,v(shell,'--chrome-glow'),veil],haloFar:[top,v(shell,'--chrome-glow-far'),veil],active:[top,veil,v(side,'--bg-active-tab')]}))texts[key]=[paint(...layers,side.color),paint(...layers,v(side,'--text-dim'))];return {applied:document.documentElement.style.getPropertyValue('--page-bg'),accent:v(shell,'--site-chrome-accent')&&paint(v(shell,'--site-chrome-accent')),surfaces,texts}})()`);
  const dark = theme.mode === 'dark' || (theme.mode === 'system' ? theme.systemDark : theme.mode === 'light' ? false : theme.dark);
  assert.equal(colors.applied,expected??(dark?'rgb(9, 9, 11)':'#eef0e2'),`${name}: the requested theme was applied`);
  observed.set(name, colors);
  const {surfaces,texts}=colors;
  assert.equal(surfaces.top[3],255,`${name}: chrome stays opaque`);
  const gap=Math.max(...[0,1,2].map(i=>Math.abs(surfaces.top[i]-surfaces.side[i])));
  assert.ok(gap<=6,`${name}: sidebar and top read as one surface (${gap})`);
  const luminance=rgb=>rgb.slice(0,3).map(v=>v/255).map(v=>v<=.04045?v/12.92:((v+.055)/1.055)**2.4).reduce((sum,v,i)=>sum+v*[.2126,.7152,.0722][i],0);
  for(const [key,pair] of Object.entries(texts))for(const [n,text] of pair.entries()){
   const a=luminance(surfaces[key]),b=luminance(text),ratio=(Math.max(a,b)+.05)/(Math.min(a,b)+.05);
   worst=Math.min(worst,ratio);
   assert.ok(ratio>=4.5,`${name}: ${n?'dim ':''}text on ${key} stays readable (${ratio.toFixed(2)})`);
  }
  // The site's hue survives the softening: a blue site must not turn the chrome mauve.
  if(colors.accent){
   const hue=([r,g,b])=>{const max=Math.max(r,g,b),d=max-Math.min(r,g,b);return d<4?null:60*(max===r?((g-b)/d+6)%6:max===g?(b-r)/d+2:(r-g)/d+4);};
   const from=hue(colors.accent),to=hue(surfaces.halo),drift=Math.abs((to-from+540)%360-180);
   assert.ok(to!==null&&drift<=30,`${name}: chrome keeps the site's hue (${drift.toFixed(0)}°)`);
  }
 }
 assert.deepEqual(observed.get('forced-light'),observed.get('system-light'));
 assert.deepEqual(observed.get('forced-dark'),observed.get('system-dark'));
 assert.notDeepEqual(observed.get('blue').surfaces, observed.get('red').surfaces, 'site tint remains dynamic');
 console.log(JSON.stringify({passed:'one surface for sidebar and top; site hue kept; yellow/red/blue/neutral/dark; forced themes; private mode; tint disabled; opaque surfaces and text contrast',worstContrast:+worst.toFixed(2),evidence:host.base}));
}finally{if(ui)await host.close(ui).catch(()=>{});await host.dispose()}
