import assert from 'node:assert/strict';
import { writeFile } from 'node:fs/promises';
import { resolve } from 'node:path';
import { extensionFixture } from './extension-check-fixtures.mjs';
import { sidebarHost } from './sidebar-check-host.mjs';

const host = await sidebarHost(process.argv[2], {
  serve(req, res) {
    res.setHeader('Cache-Control', 'no-store');
    if (['/ad-fixture', '/updated-ad-fixture', '/editorial'].includes(req.url)) {
      res.writeHead(200, { 'Content-Type': 'text/plain' }).end('ok');
    } else {
      res.writeHead(200, { 'Content-Type': 'text/html' }).end(`<!doctype html><title>Ad blocking fixture</title>
        <p>Editorial content</p><script>
        async function probe(adPath = '/ad-fixture') {
          const get = url => fetch(url).then(response => response.ok, () => false);
          const [ad, editorial] = await Promise.all([get(adPath), get('/editorial')]);
          return {ad, editorial};
        }
        window.firstLoad = probe();
        </script>`);
    }
    return true;
  },
});

const mainUrl = host.origin + '/main';
const sessionUrl = host.origin + '/session';
const sessionId = 'a'.repeat(32);
let ui;
const write = (name, value) => writeFile(resolve(host.profile, name), JSON.stringify(value));
const send = command => ui.evaluate(`chrome.webview.postMessage(${JSON.stringify(JSON.stringify(command))})`);
const state = () => ui.evaluate('window.__sidebarState');
const firstLoad = async url => (await host.connect(url)).evaluate('window.firstLoad');
const allowed = { ad: true, editorial: true };
const filtered = { ad: false, editorial: true };

try {
  const extension = await extensionFixture(host, { name: 'Ad blocker fixture' });
  await writeFile(resolve(extension.folder, 'manifest.json'), JSON.stringify({
    ...extension.manifest,
    permissions: [...extension.manifest.permissions, 'declarativeNetRequest'],
    declarative_net_request: { rule_resources: [{ id: 'filter', enabled: true, path: 'rules.json' }] },
  }));
  const writeRules = path => writeFile(resolve(extension.folder, 'rules.json'), JSON.stringify([{
    id: 1, priority: 1, action: { type: 'block' },
    condition: { urlFilter: `|${host.origin}${path}|`, resourceTypes: ['xmlhttprequest'] },
  }]));
  await writeRules('/ad-fixture');
  await write('extension-state.json', { [extension.id]: false });
  await write('tab-sessions.json', [{ Id: sessionId, Name: 'Isolated fixture', Site: new URL(host.origin).host }]);
  await write('session.json', { Urls: [sessionUrl, mainUrl], SessionIds: [sessionId, ''], PinnedCount: 1, ActiveIndex: 1 });

  ui = await host.launch();
  const pin = (await state()).tabs.find(t => t.pinned);
  assert.equal(pin.sessionId, sessionId);
  const main = await host.connect(mainUrl);
  assert.deepEqual(await main.evaluate('window.firstLoad'), allowed, 'disabled blocker leaves the main page alone');
  const wakePin = async () => {
    await send({ type: 'tab.activate', id: pin.id });
    return firstLoad(sessionUrl);
  };
  const sleepPin = async () => {
    await send({ type: 'tab.close', id: pin.id });
    await host.wait(async () => (await state()).tabs.find(t => t.id === pin.id)?.asleep &&
      !(await host.targets()).some(t => t.url === sessionUrl), 'pinned session fully unloaded');
  };
  const toggle = async blocked => {
    await send({ type: 'extension.toggle', id: extension.id });
    await host.wait(async () => {
      const result = await main.evaluate('probe()');
      return result.editorial && result.ad !== blocked;
    }, `blocker ${blocked ? 'enabled' : 'disabled'} in the main session`);
  };

  assert.deepEqual(await wakePin(), allowed, 'disabled extension stays disabled in the separate session');
  await sleepPin();
  await toggle(true);
  assert.deepEqual(await wakePin(), filtered, 'the previously unloaded session blocks the ad on its first navigation');

  await sleepPin();
  await toggle(false);
  assert.deepEqual(await wakePin(), allowed, 'the previously unloaded session also honors disabling the extension');

  await toggle(true);
  await sleepPin();
  await writeRules('/updated-ad-fixture');
  await send({ type: 'extension.reload', id: extension.id });
  await host.wait(async () => (await main.evaluate('probe()')).ad, 'the new ruleset is loaded in the main session');
  assert.deepEqual(await main.evaluate('probe("/updated-ad-fixture")'), filtered);
  assert.deepEqual(await wakePin(), allowed, 'the old rule no longer blocks in the restored session');
  assert.deepEqual(await (await host.connect(sessionUrl)).evaluate('probe("/updated-ad-fixture")'), filtered,
    'a session woken after a reload uses the current ruleset');
  console.log('PASS native ad filtering for active and restored sessions, with editorial content unaffected');
} finally {
  try { if (ui) await host.close(ui); }
  finally { await host.dispose(); }
}
