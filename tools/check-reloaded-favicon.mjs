import assert from 'node:assert/strict';
import { mkdir, readFile, writeFile } from 'node:fs/promises';
import { resolve } from 'node:path';
import { DatabaseSync } from 'node:sqlite';
import { sidebarHost } from './sidebar-check-host.mjs';

const iconHosts = new Set();
let iconRequests = 0, pageLoads = 0;
const svg = '<svg xmlns="http://www.w3.org/2000/svg" width="96" height="96" viewBox="0 0 32 32"><rect width="32" height="32" rx="6" fill="#286a4f"/><path d="M9 17l5 5 10-12" fill="none" stroke="white" stroke-width="3"/></svg>';
const host = await sidebarHost(process.argv[2], { serve(req, res) {
  if (req.url === '/grouped' || req.url === '/dormant') {
    if (req.url === '/grouped') pageLoads++;
    res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8', 'Cache-Control': 'no-store' });
    res.end(`<!doctype html><title>${req.url === '/grouped' ? 'Mon réseau social' : 'Onglet en veille'}</title><h1>Réseau social</h1>`);
  } else if (req.url === '/apple-touch-icon.png' && iconHosts.has(req.headers.host.split(':')[0])) {
    iconRequests++;
    res.writeHead(200, { 'Content-Type': 'image/svg+xml', 'Cache-Control': 'no-store' }).end(svg);
  } else res.writeHead(404).end();
  return true;
}});

const session = resolve(host.profile, 'session.json');
const url = host.origin + '/grouped';
const dormantUrl = host.origin.replace('127.0.0.1', 'localhost') + '/dormant';
const savedIcon = (domain = '127.0.0.1') => {
  const db = new DatabaseSync(resolve(host.profile, 'browser.db'), { readOnly: true });
  try { return db.prepare('SELECT icon FROM site_icons WHERE domain=?').get(domain); }
  finally { db.close(); }
};
let ui;
const state = () => ui.evaluate('window.__sidebarState');
const send = command => ui.evaluate(`chrome.webview.postMessage(${JSON.stringify(JSON.stringify(command))})`);
const selector = id => `[data-kind="tab"][data-id="${id}"]`;
const iconWidth = id => ui.evaluate(`document.querySelector(${JSON.stringify(selector(id) + ' img.favicon')})?.naturalWidth ?? 0`);

try {
  const restored = { Urls: [url, dormantUrl], Titles: ['Mon réseau social', 'Onglet en veille'], ActiveIndex: 0,
    Groups: [{ Name: 'Réseaux sociaux', Color: '#e1a28a', Collapsed: false }], GroupOf: [0, 0] };
  await writeFile(session, JSON.stringify(restored));
  ui = await host.launch(720, 1040);
  const tab = (await state()).tabs.find(tab => tab.url === url);
  assert(tab?.groupId, 'the restored tab is inside its original group');
  await host.wait(() => savedIcon()?.icon === null, 'initial miss is recorded');
  assert.equal(await iconWidth(tab.id), 0);

  iconHosts.add('127.0.0.1');
  const before = pageLoads;
  await send({ type: 'nav.reload', id: tab.id });
  await host.wait(() => pageLoads > before, 'the existing tab reloads its page');
  await host.wait(() => iconWidth(tab.id).then(width => width === 96), 'reloading the existing grouped tab recovers the missing icon', 12000);
  assert.equal(iconRequests, 1, 'only one recovery fetch for the site');
  assert.equal((await state()).tabs.find(current => current.id === tab.id)?.groupId, tab.groupId, 'the original grouped tab stays in place');

  const dormant = (await state()).tabs.find(current => current.url === dormantUrl);
  assert(dormant?.asleep, 'the second restored tab has no live renderer');
  await host.wait(() => savedIcon('localhost')?.icon === null, 'the dormant site also has a cached miss');
  iconHosts.add('localhost');
  await send({ type: 'nav.reload', id: dormant.id });
  await host.wait(() => iconWidth(dormant.id).then(width => width === 96), 'reloading a discarded tab recovers its favicon');
  assert.equal(iconRequests, 2, 'each site needs only one recovery fetch');
  const evidence = resolve('bin', 'reloaded-favicon');
  await mkdir(evidence, { recursive: true });
  const shot = await ui.call('Page.captureScreenshot', { format: 'png' });
  await writeFile(resolve(evidence, 'sidebar.png'), Buffer.from(shot.data, 'base64'));

  iconHosts.clear();
  const secondReload = pageLoads;
  await send({ type: 'nav.reload', id: tab.id });
  await host.wait(async () => pageLoads > secondReload && (await state()).tabs.find(t => t.id === tab.id)?.loading === false, 'reload without icon finishes');
  assert.equal(await iconWidth(tab.id), 96, 'a missing icon response preserves the recovered favicon');
  await host.close(ui); ui = null;
  const saved = JSON.parse(await readFile(session, 'utf8'));
  assert(saved.Icons[saved.Urls.indexOf(url)].startsWith('data:image/svg+xml;'), 'the recovered icon is persisted in the session');
  ui = await host.launch(720, 1040);
  const restoredTab = (await state()).tabs.find(current => current.url === url);
  await host.wait(() => iconWidth(restoredTab.id).then(width => width === 96), 'icon is visible after restart with the icon offline');
  console.log('PASS grouped tab finds its favicon on reload, survives a failed refresh and restores after restart');
} finally {
  try { if (ui) await host.close(ui); }
  finally { await host.dispose(); }
}
