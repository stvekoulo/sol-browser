import assert from 'node:assert/strict';
import { mkdir, readFile, writeFile } from 'node:fs/promises';
import { resolve } from 'node:path';
import { DatabaseSync } from 'node:sqlite';
import { sidebarHost } from './sidebar-check-host.mjs';

const svg = '<svg xmlns="http://www.w3.org/2000/svg" width="96" height="96" viewBox="0 0 32 32"><rect width="32" height="32" rx="6" fill="#286a4f"/><path d="M9 17l5 5 10-12" fill="none" stroke="white" stroke-width="3"/></svg>';
const startUrl = 'https://start.sol/index.html#start';
let online = true;
let pinIconRequests = 0;
const host = await sidebarHost(process.argv[2], {
  serve(req, res) {
    if (!online) { res.writeHead(503).end(); return true; }
    if (req.url === '/brand.svg') {
      if (req.headers.host.startsWith('127.0.0.1:')) pinIconRequests++;
      res.writeHead(200, { 'Content-Type': 'image/svg+xml' }).end(svg);
    } else if (req.url === '/pin' || req.url === '/shortcut') {
      res.writeHead(200, { 'Content-Type': 'text/html' });
      res.end('<!doctype html><title>Sol Test</title><link rel="icon" href="/brand.svg" sizes="any">');
    } else res.writeHead(404).end();
    return true;
  },
});

const pinUrl = host.origin + '/pin';
const shortcutUrl = host.origin.replace('127.0.0.1', 'localhost') + '/shortcut';
const sessionPath = resolve(host.profile, 'session.json');
const settingsPath = resolve(host.profile, 'settings.json');
const dbPath = resolve(host.profile, 'browser.db');
let ui;
const faviconWidth = selector => ui.evaluate(`document.querySelector(${JSON.stringify(selector)})?.naturalWidth`);
const renders = selector => faviconWidth(selector).then(width => width === 96);
const pinned = () => renders('.pinned-tabs-zone img.favicon');
const shortcut = () => renders('.shortcuts-row img.favicon');

try {
  const settings = JSON.parse(await readFile(settingsPath, 'utf8'));
  await writeFile(settingsPath, JSON.stringify({ ...settings, Shortcuts: [{ Url: shortcutUrl, Name: 'Accès rapide', NameLocked: true, Icon: '' }] }));
  await writeFile(sessionPath, JSON.stringify({ Urls: [pinUrl, startUrl], Titles: ['Test épinglé', 'Nouvel onglet'], PinnedCount: 1, ActiveIndex: 1 }));
  const legacyDb = new DatabaseSync(dbPath);
  try {
    legacyDb.exec('CREATE TABLE site_icons(domain TEXT PRIMARY KEY,icon TEXT,checked INTEGER NOT NULL)');
    const miss = legacyDb.prepare('INSERT INTO site_icons VALUES (?, NULL, ?)');
    miss.run('127.0.0.1', Date.now());
    miss.run('localhost', Date.now());
  } finally { legacyDb.close(); }

  ui = await host.launch(720, 1060);
  await host.wait(pinned, 'an existing sleeping pin without a saved icon is repaired', 10000);
  await host.wait(shortcut, 'an existing shortcut without an icon is repaired');
  assert.equal(pinIconRequests, 1, 'the missing pin icon is fetched once');
  assert(!(await host.targets()).some(target => target.url === pinUrl || target.url === shortcutUrl), 'only icons are loaded');
  await ui.evaluate(`chrome.webview.postMessage(JSON.stringify({type:'bookmark.add',url:${JSON.stringify(shortcutUrl)},title:'Favori restauré'}))`);
  const start = await host.connect(startUrl);
  await host.wait(() => start.evaluate('document.querySelector(".start-favorites img")?.naturalWidth === 96'), 'the favorite reuses the shortcut icon');

  await host.close(ui); ui = null;
  const session = JSON.parse(await readFile(sessionPath, 'utf8'));
  assert(session.Icons[session.Urls.indexOf(pinUrl)].startsWith('data:image/svg+xml;'), 'the real close writes the pinned favicon');
  const db = new DatabaseSync(dbPath, { readOnly: true });
  try {
    assert(db.prepare("SELECT icon FROM site_icons WHERE domain='localhost'").get()?.icon?.startsWith('data:image/svg+xml;'), 'the shortcut favicon is shared with the on-disk site cache');
  } finally { db.close(); }

  online = false;
  ui = await host.launch(720, 1060);
  const restoredStart = await host.connect(startUrl);
  await host.wait(pinned, 'the pin keeps its full-quality icon after a real restart offline');
  await host.wait(shortcut, 'the shortcut keeps its full-quality icon after restart offline');
  await host.wait(() => restoredStart.evaluate('document.querySelector(".start-favorites img")?.naturalWidth === 96'), 'the favorite restores offline');
  const tab = await ui.evaluate(`window.__sidebarState.tabs.find(t=>t.url===${JSON.stringify(pinUrl)})`);
  assert(tab?.asleep, 'reopening preserves the suspended tab');
  const evidence = resolve('bin', 'restored-favicons');
  await mkdir(evidence, { recursive: true });
  const shot = await ui.call('Page.captureScreenshot', { format: 'png' });
  await writeFile(resolve(evidence, 'sidebar.png'), Buffer.from(shot.data, 'base64'));
  console.log('PASS missing icons in existing profiles and full-size pin, shortcut and favorite after a real offline restart');
} finally {
  try { if (ui) await host.close(ui); }
  finally { await host.dispose(); }
}
