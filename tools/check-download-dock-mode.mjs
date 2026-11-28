import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { resolve } from 'node:path';
import { sidebarHost } from './sidebar-check-host.mjs';

const bytes = Buffer.alloc(32768, 7);
const host = await sidebarHost(process.argv[2], { downloads: true, serve(req, res) {
  if (!req.url.startsWith('/dock-fixture/')) return false;
  res.writeHead(200, { 'Content-Type': 'application/octet-stream', 'Content-Length': bytes.length,
    'Content-Disposition': `attachment; filename="${req.url.split('/').at(-1)}"` });
  res.end(bytes);
  return true;
}});

const expanded = dock => dock.evaluate('document.querySelector(".sol-download-stack")?.getAttribute("aria-expanded")');
let ui, page;
async function launch() {
  ui = await host.launch();
  page = await host.connect(host.origin + '/2');
}
async function download(name, mode) {
  await page.evaluate(`setTimeout(() => {
    const link = document.createElement('a');
    link.href = ${JSON.stringify(host.origin + '/dock-fixture/' + name)};
    link.download = ${JSON.stringify(name)};
    document.body.append(link);
    link.click();
  }, 0)`);
  const dock = await host.connect('#dock');
  await host.wait(async () => (await expanded(dock)) === String(mode), `${name} uses ${mode ? 'normal' : 'reduced'} mode`);
  await host.wait(() => readFile(resolve(host.base, 'downloads', name)).then(data => data.equals(bytes)).catch(() => false), `${name} completed`);
  if (mode) assert(await dock.evaluate(`document.querySelector('.download-card')?.textContent.includes(${JSON.stringify(name)})`));
  else assert.equal(await dock.evaluate('document.querySelectorAll(".download-card").length'), 0);
  return dock;
}
async function toggle(dock, mode) {
  await dock.evaluate('document.querySelector(".sol-download-stack-footer").click()');
  await host.wait(async () => (await expanded(dock)) === String(mode), 'dock displays the selected mode');
  const settings = JSON.parse(await readFile(resolve(host.profile, 'settings.json'), 'utf8'));
  assert.equal(settings.DownloadDockExpanded, mode);
}
try {
  await launch();
  await toggle(await download('first.bin', true), false);
  await host.close(ui);
  await launch();
  await toggle(await download('second.bin', false), true);
  await host.close(ui);
  await launch();
  await download('third.bin', true);
  console.log('PASS default normal mode and both explicit choices restored after restarting Sol');
} finally {
  try { if (ui) await host.close(ui); }
  finally { await host.dispose(); }
}
