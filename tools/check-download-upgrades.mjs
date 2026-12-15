// Vérification E2E dans le vrai Sol : limite de vitesse (réglages), ETA dans l'encart et reprise après redémarrage.
import assert from 'node:assert/strict';
import { randomBytes } from 'node:crypto';
import { mkdir, readFile, readdir, stat, writeFile } from 'node:fs/promises';
import { resolve } from 'node:path';
import { sidebarHost } from './sidebar-check-host.mjs';

const payload = randomBytes(32 << 20);
const host = await sidebarHost(process.argv[2] ?? 'src/Browser.App/bin/x64/Release/net10.0-windows10.0.19041.0/win-x64/Sol.exe', {
  downloads: true,
  serve(req, res) {
    if (req.url !== '/files/resumable.bin') return false;
    const match = /^bytes=(\d+)-(\d*)$/.exec(req.headers.range ?? '');
    const from = match ? Number(match[1]) : 0;
    const to = match?.[2] ? Math.min(Number(match[2]), payload.length - 1) : payload.length - 1;
    res.writeHead(match ? 206 : 200, {
      'Content-Type': 'application/octet-stream',
      'Content-Length': to - from + 1,
      'Accept-Ranges': 'bytes',
      ...(match ? { 'Content-Range': `bytes ${from}-${to}/${payload.length}` } : {}),
      'Content-Disposition': 'attachment; filename="resumable.bin"',
    });
    const chunk = 64 << 10;
    let offset = from;
    const timer = setInterval(() => {
      if (offset > to) { clearInterval(timer); res.end(); return; }
      const end = Math.min(to + 1, offset + chunk);
      res.write(payload.subarray(offset, end));
      offset = end;
    }, 120);
    res.on('close', () => clearInterval(timer));
    return true;
  },
});

const downloads = resolve(host.base, 'downloads');
const evidence = resolve('bin/download-upgrade-evidence');
await mkdir(evidence, { recursive: true });
const cmd = (ui, obj) => ui.evaluate(`chrome.webview.postMessage(${JSON.stringify(JSON.stringify(obj))})`);
let ui;
try {
  ui = await host.launch(380);
  await cmd(ui, { type: 'settings.open', x: 900, y: 60 });
  const popup = await host.connect('#popup');
  await host.wait(() => popup.evaluate('!!document.querySelector("[data-sol-select=download-speed-limit]")'), 'speed limit control in settings');
  await popup.evaluate('document.querySelector("[data-sol-select=download-speed-limit]").scrollIntoView({ block: "center" })');
  const settingsShot = await popup.call('Page.captureScreenshot', { format: 'png' });
  await writeFile(resolve(evidence, 'settings-download-speed.png'), Buffer.from(settingsShot.data, 'base64'));
  await cmd(ui, { type: 'settings.set', id: 'downloadSpeedLimit', index: 5120 });
  await host.wait(async () => JSON.parse(await readFile(resolve(host.profile, 'settings.json'), 'utf8')).DownloadSpeedLimitKbps === 5120, 'speed limit persisted');
  await cmd(ui, { type: 'settings.set', id: 'downloadSpeedLimit', index: 0 });
  await cmd(ui, { type: 'popup.close' });

  const source = (await ui.evaluate('window.__sidebarState')).tabs.find(t => t.url === host.origin + '/2');
  const page = await host.connect(source.url);
  await page.evaluate(`void window.open(${JSON.stringify(host.origin + '/files/resumable.bin')})`);

  let dock = null, shown = '';
  await host.wait(async () => {
    try { dock ??= await host.connect('#dock', null, 3000); shown = await dock.evaluate('document.body.innerText'); }
    catch { dock = null; return false; }
    return /\/s/.test(shown) && /\d+\s*(s|min)\b/.test(shown);
  }, 'dock shows speed and ETA', 30000);
  assert(!/connexions|connections/.test(shown), 'dock must not mention connections');
  const dockShot = await dock.call('Page.captureScreenshot', { format: 'png' });
  await writeFile(resolve(evidence, 'dock-download-eta.png'), Buffer.from(dockShot.data, 'base64'));
  console.log('ok - dock ETA:', shown.split('\n').find(l => /\/s/.test(l)));

  await dock.evaluate(`chrome.webview.addEventListener('message', e => { if (e.data.popup === 'downloads') window.__dl = e.data; }); chrome.webview.postMessage('{"type":"dock.ready"}');`);
  const active = await host.wait(() => dock.evaluate('window.__dl?.items?.find(d => d.name === "resumable.bin" && d.received > 0)'), 'active parallel item');
  await cmd(ui, { type: 'download.pause', id: active.id });
  await host.wait(() => dock.evaluate(`window.__dl?.items?.find(d => d.id === ${JSON.stringify(active.id)})?.paused === true`), 'paused before restart');
  await host.close(ui);
  ui = null;

  // Redémarrage complet de Sol : le téléchargement en pause sans ETag doit revenir reprenable.
  ui = await host.launch(380);
  const dock2 = await host.connect('#dock');
  await dock2.evaluate(`chrome.webview.addEventListener('message', e => { if (e.data.popup === 'downloads') window.__dl = e.data; }); chrome.webview.postMessage('{"type":"dock.ready"}');`);
  const restored = await host.wait(() => dock2.evaluate('window.__dl?.items?.find(d => d.name === "resumable.bin" && d.paused && d.canResume && d.received > 0)'), 'restored paused download after restart', 15000);
  console.log(`ok - restauré après redémarrage : ${restored.received} / ${restored.total} octets`);
  await cmd(ui, { type: 'download.resume', id: restored.id });
  await host.wait(async () => {
    const names = await readdir(downloads);
    return names.includes('resumable.bin') && (await stat(resolve(downloads, 'resumable.bin'))).size === payload.length;
  }, 'resumed download completed after restart', 60000);
  assert.equal(Buffer.compare(await readFile(resolve(downloads, 'resumable.bin')), payload), 0, 'resumed file is byte-for-byte identical');
  assert(!(await readdir(downloads)).some(n => n.endsWith('.part') || n.endsWith('.sol-plan')), 'no leftover partial files');
  console.log('PASS download upgrades (speed limit UI, ETA, cross-restart overlap resume)');
  await host.close(ui);
  ui = null;
} finally {
  if (ui) await host.close(ui).catch(() => {});
  await host.dispose();
}
