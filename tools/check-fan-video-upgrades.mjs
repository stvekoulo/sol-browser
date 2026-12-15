// Vérification E2E dans Sol : téléchargement de vidéos via l'éventail (overlay + carte <a>, Shadow DOM, iframe, multi-vidéo, en-têtes UA/Origin).
import assert from 'node:assert/strict';
import { readFile, readdir } from 'node:fs/promises';
import { resolve } from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';
import { sidebarHost } from './sidebar-check-host.mjs';

const sampleMp4 = await readFile(resolve('tests/Browser.Core.Tests/Fixtures/compatible-video.mp4'));
const seenHeaders = new Map();
const host = await sidebarHost(process.argv[2] ?? 'src/Browser.App/bin/x64/Release/net10.0-windows10.0.19041.0/win-x64/Sol.exe', {
  downloads: true,
  serve(req, res) {
    const path = new URL(req.url, 'http://fixture').pathname;
    if (path === '/v1.mp4' || path === '/v2.mp4' || path === '/shadow.mp4' || path === '/frame-clip.mp4') {
      if (!(req.headers.cookie ?? '').includes('fan_vid=ok')) { res.writeHead(403); res.end(); return true; }
      seenHeaders.set(path, { ua: req.headers['user-agent'] ?? '', origin: req.headers.origin ?? '', referer: req.headers.referer ?? '' });
      res.writeHead(200, { 'Content-Type': 'video/mp4', 'Content-Length': sampleMp4.length, 'Accept-Ranges': 'bytes' });
      res.end(sampleMp4);
      return true;
    }
    if (path === '/multi-overlay') {
      res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8', 'Set-Cookie': 'fan_vid=ok; HttpOnly; Path=/' });
      res.end(`<!doctype html><html><head><title>Overlay Multi</title><style>
        .wrap{position:relative;display:block;width:320px;height:180px;margin:24px}
        video{width:320px;height:180px;background:#111}
        .overlay{position:absolute;inset:0;z-index:2;background:rgba(0,0,0,.05)}
      </style></head><body>
        <video id="first" controls preload="none" src="/v1.mp4"></video>
        <a class="wrap" href="/should-not-win"><video id="second" preload="none"><source src="/v2.mp4" type="video/mp4"></video><div id="cover" class="overlay"></div></a>
      </body></html>`);
      return true;
    }
    if (path === '/shadow') {
      res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8', 'Set-Cookie': 'fan_vid=ok; HttpOnly; Path=/' });
      res.end(`<!doctype html><html><head><title>Shadow Video</title></head><body>
        <div id="host" style="width:320px;height:180px;margin:24px"></div>
        <script>
          const root = document.getElementById('host').attachShadow({ mode: 'open' });
          root.innerHTML = '<div style="position:relative;width:320px;height:180px"><video preload="none" src="/shadow.mp4" style="width:320px;height:180px;background:#222"></video><div style="position:absolute;inset:0"></div></div>';
        </script>
      </body></html>`);
      return true;
    }
    if (path === '/embed-host') {
      res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8', 'Set-Cookie': 'fan_vid=ok; HttpOnly; Path=/' });
      res.end(`<!doctype html><html><head><title>Iframe Host</title></head><body>
        <iframe id="player" src="/embed-inner" allowfullscreen style="width:360px;height:220px;border:0;margin:24px"></iframe>
      </body></html>`);
      return true;
    }
    if (path === '/embed-inner') {
      res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8', 'Set-Cookie': 'fan_vid=ok; HttpOnly; Path=/' });
      res.end(`<!doctype html><html><head><title>Embedded Clip</title><style>html,body{margin:0;overflow:hidden}</style></head><body>
        <video id="inner" preload="none" src="/frame-clip.mp4" style="width:360px;height:220px;background:#333"></video>
      </body></html>`);
      return true;
    }
    return false;
  },
});

const downloads = resolve(host.base, 'downloads');
const cmd = (ui, obj) => ui.evaluate(`chrome.webview.postMessage(${JSON.stringify(JSON.stringify(obj))})`);
let ui, popup, dock, page;

async function navigate(path) {
  const id = (await ui.evaluate('window.__sidebarState')).activeId;
  const url = host.origin + path;
  await cmd(ui, { type: 'nav.go', id, input: url });
  page = await host.connect(url);
  await host.wait(() => page.evaluate(`document.URL===${JSON.stringify(url)}&&document.readyState==="complete"`), `page ${path}`);
  await host.wait(() => page.evaluate('!!window.__solFan'), `fan injected ${path}`);
  return id;
}

async function rightClickAndDownload(client, point, label) {
  await popup.evaluate('window.__video = null');
  for (const type of ['mouseMoved', 'mousePressed', 'mouseReleased'])
    await client.call('Input.dispatchMouseEvent', { type, ...point, ...(type === 'mouseMoved' ? {} : { button: 'right', clickCount: 1 }) });
  const btn = await host.wait(async () => {
    const tree = (await client.call('DOM.getDocument', { depth: -1, pierce: true })).root;
    const find = n => n.localName === 'button' && n.attributes?.some((v, i) => v === 'data-action' && n.attributes[i + 1] === 'download')
      ? n : [...(n.children ?? []), ...(n.shadowRoots ?? []), ...(n.contentDocument ? [n.contentDocument] : [])].map(find).find(Boolean);
    return find(tree);
  }, `fan download button (${label})`, 10000);
  await delay(500);
  const box = (await client.call('DOM.getBoxModel', { nodeId: btn.nodeId })).model.border;
  const click = { x: (box[0] + box[4]) / 2, y: (box[1] + box[5]) / 2 };
  for (const type of ['mouseMoved', 'mousePressed', 'mouseReleased'])
    await client.call('Input.dispatchMouseEvent', { type, ...click, ...(type === 'mouseMoved' ? {} : { button: 'left', clickCount: 1 }) });
  const view = await host.wait(() => popup.evaluate('window.__video?.phase === "ready" ? window.__video : null'), `instant ready picker (${label})`, 15000);
  const before = new Set(await readdir(downloads));
  await cmd(ui, { type: 'video.download', id: view.id, query: view.sourceId, index: view.selected, output: 'video' });
  const created = await host.wait(async () => (await readdir(downloads)).find(n => n.endsWith('.mp4') && !before.has(n)), `mp4 downloaded (${label})`, 20000);
  assert.equal(Buffer.compare(await readFile(resolve(downloads, created)), sampleMp4), 0, `exact bytes (${label})`);
  return created;
}

try {
  ui = await host.launch(820, 1100);
  await cmd(ui, { type: 'settings.open', x: 900, y: 60 });
  popup = await host.connect('#popup');
  await cmd(ui, { type: 'popup.close' });
  await popup.evaluate(`chrome.webview.addEventListener('message', e => { if (e.data.popup === 'videos') window.__video = e.data; })`);
  await cmd(ui, { type: 'settings.set', id: 'fanEnabled', index: 1 });
  await cmd(ui, { type: 'settings.set', id: 'fanTrigger', index: 2 });

  // 1. Overlay <div> inside <a> card over second <video> (<source src="/v2.mp4">).
  await navigate('/multi-overlay');
  const coverPoint = await page.evaluate(`(()=>{const r=document.getElementById('cover').getBoundingClientRect();return {x:r.x+r.width/2,y:r.y+r.height/2}})()`);
  await rightClickAndDownload(page, coverPoint, 'overlay+link+second-video');
  assert(seenHeaders.has('/v2.mp4'), 'second video downloaded specifically');
  assert(!seenHeaders.has('/v1.mp4'), 'first video was NOT downloaded');
  assert(seenHeaders.get('/v2.mp4').ua.length > 10, 'User-Agent forwarded');
  assert.equal(seenHeaders.get('/v2.mp4').origin, host.origin, 'Origin forwarded');
  console.log('ok - overlay + <a> wrapper + multi-video targeting + UA/Origin');

  // 2. Open Shadow DOM video with overlay.
  await navigate('/shadow');
  const shadowPoint = await page.evaluate(`(()=>{const r=document.getElementById('host').getBoundingClientRect();return {x:r.x+r.width/2,y:r.y+r.height/2}})()`);
  await rightClickAndDownload(page, shadowPoint, 'shadow-dom');
  assert(seenHeaders.has('/shadow.mp4'), 'shadow DOM video downloaded');
  console.log('ok - Shadow DOM video fan download');

  // 3. Video inside an <iframe> embed.
  await navigate('/embed-host');
  await delay(500);
  const framePoint = await page.evaluate(`(()=>{const r=document.getElementById('player').getBoundingClientRect();return {x:r.x+r.width/2,y:r.y+r.height/2}})()`);
  await rightClickAndDownload(page, framePoint, 'iframe-embed');
  assert(seenHeaders.has('/frame-clip.mp4'), 'embedded iframe video downloaded');
  console.log('ok - iframe embedded video fan download');

  console.log('PASS action-fan video upgrades (overlay/link priority, multi-video, Shadow DOM, iframe, UA/Origin headers)');
  await host.close(ui);
  ui = null;
} finally {
  if (ui) await host.close(ui).catch(() => {});
  await host.dispose();
}
