import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { setTimeout as delay } from 'node:timers/promises';
import { sidebarHost } from './sidebar-check-host.mjs';

const host = await sidebarHost(process.argv[2] ?? 'src/Browser.App/bin/x64/Release/net10.0-windows10.0.19041.0/win-x64/Sol.exe', {
  commandTimeout: 45000,
  serve(req, res) {
    if (req.url !== '/2') return false;
    res.writeHead(200, {'Content-Type':'text/html; charset=utf-8'});
    res.end('<title>Projet Alpha</title><body style="height:3000px;font:24px system-ui"><h1 style="position:sticky;top:12px">Projet Alpha</h1>');
    return true;
  },
});
let ui;
try {
  ui = await host.launch(760, 1360);
  const page = await host.connect(host.origin + '/2');
  await page.evaluate('scrollTo(0,320)');
  await delay(400);
  const metrics = async () => ({
    bounds: await ui.evaluate('document.querySelector(".workspace-page").getBoundingClientRect().toJSON()'),
    viewport: await page.evaluate('[innerHeight,innerWidth,scrollY]'),
  });
  const before = await metrics();
  assert.equal(before.viewport[2], 320);
  assert.equal(await ui.evaluate('document.querySelector(".address-pill").offsetHeight'), 32);
  if (await ui.evaluate('!!document.querySelector(".address-pill[data-glass-host]")')) {
    await host.wait(() => ui.evaluate('document.querySelectorAll(".topbar [data-glass-ready]").length === 3'), 'three glass pills');
    if (process.argv[3]) execFileSync('pwsh', ['-NoProfile','-File','tools/capture-store-window.ps1','-ProcessId',String(host.pid),'-Output','bin/pills.png']);
  }
  await ui.call('Emulation.setFocusEmulationEnabled',{enabled:true});
  const point=await ui.evaluate('(()=>{const r=document.querySelector(".address-form input").getBoundingClientRect();return {x:r.x+r.width/2,y:r.y+r.height/2}})()');
  for (const type of ['mousePressed','mouseReleased']) await ui.call('Input.dispatchMouseEvent',{type,...point,button:'left',clickCount:1});
  await delay(400);
  console.log(await ui.evaluate('[document.activeElement.tagName,document.querySelector(".address-form input").value]'));
  await host.wait(() => ui.evaluate('document.querySelector(".address-form input").value.startsWith("http")'), 'full address');
  await ui.evaluate('document.querySelector(".address-form input").select()');
  await ui.call('Input.insertText', {text:'yout'});
  const popup = await host.connect('#popup');
  await host.wait(() => popup.evaluate('document.querySelector(".suggestions-popup")?.textContent.includes("YouTube")'), 'classic suggestions');
  await delay(600);
  assert.equal(await ui.evaluate('document.querySelector(".address-form input").value'), 'yout');
  assert.deepEqual(await metrics(), before);
  if (process.argv[3]) execFileSync('pwsh', ['-NoProfile','-File','tools/capture-store-window.ps1','-ProcessId',String(host.pid),'-Output',process.argv[3]]);
  await ui.call('Input.dispatchKeyEvent',{type:'keyDown',key:'ArrowDown',code:'ArrowDown',windowsVirtualKeyCode:40});
  await host.wait(() => popup.evaluate('!!document.querySelector(".row.selected")'), 'selection');
  console.log('PASS', before);
} finally {
  try { if (ui) await host.close(ui); } finally { await host.dispose(); }
}
