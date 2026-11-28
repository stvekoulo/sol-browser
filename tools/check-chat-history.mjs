import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { createHash, randomUUID } from 'node:crypto';
import { access, mkdir, readFile, utimes, writeFile } from 'node:fs/promises';
import { resolve } from 'node:path';
import { sidebarHost } from './sidebar-check-host.mjs';

const host = await sidebarHost(process.argv[2] ?? 'bin/sol-chat-x64/Sol.exe');
const account = 'sol-chat-history-fixture';
const idOf = id => id.replaceAll('-', '');
const fileOf = (subject, id) => resolve(host.profile, 'chat-history', createHash('sha256').update(subject).digest('hex').toUpperCase(), `${idOf(id)}.bin`);
const evidence = resolve('bin/chat-review');
let ui, chat;

function protect(file, data, entropy) {
  const path = file.replaceAll("'", "''");
  const payload = Buffer.from(JSON.stringify(data)).toString('base64');
  execFileSync('powershell.exe', ['-NoProfile', '-NonInteractive', '-Command',
    `Add-Type -AssemblyName System.Security; [IO.File]::WriteAllBytes('${path}',[Security.Cryptography.ProtectedData]::Protect([Convert]::FromBase64String('${payload}'),[Text.Encoding]::UTF8.GetBytes('${entropy}'),[Security.Cryptography.DataProtectionScope]::CurrentUser))`], { windowsHide: true });
}

function authenticate(subject) {
  // Le jeton contient une fin de ligne. Le client .NET rejette cet en-tête avant une requête HTTP.
  protect(resolve(host.profile, 'chatgpt.bin'), {
    ClientId: 'oaiapp_test', Subject: subject, Email: 'history@example.invalid', IdToken: 'fixture',
    AccessToken: 'offline-fixture\ninvalid-header', RefreshToken: '', Expires: new Date(Date.now() + 3600000).toISOString(),
    Scopes: 'openid chatgpt.tokens.use.direct',
  }, 'Sol.ChatGPT');
}

const send = c => ui.evaluate(`chrome.webview.postMessage(${JSON.stringify(JSON.stringify(c))})`);
const state = () => chat.evaluate('window.__chat');
async function click(selector) {
  const locate = `document.querySelector(${JSON.stringify(selector)})`;
  await host.wait(() => chat.evaluate(`!!${locate}&&!${locate}.disabled`), `button ${selector} is ready`);
  await chat.evaluate(`${locate}.click()`);
}
const shot = async name => writeFile(resolve(evidence, name), Buffer.from((await chat.call('Page.captureScreenshot', { format: 'png' })).data, 'base64'));

async function launch() {
  ui = await host.launch(820, 1180);
  await send({ type: 'chat.toggle' });
  chat = await host.connect('#chat');
  await host.wait(() => chat.evaluate('!!document.querySelector(".sol-chat")'), 'chat view is mounted');
  await chat.call('Runtime.enable');
  chat.on('Runtime.exceptionThrown', ({ exceptionDetails }) => console.error(exceptionDetails.exception?.description ?? exceptionDetails.text));
  await chat.evaluate(`chrome.webview.addEventListener('message',e=>{
    if(e.data.chat)window.__chat=e.data;
    if(e.data.chatHistory)window.__history=e.data;
    if(e.data.event==='chat.file.complete')window.__files=(window.__files??[]).concat(e.data);
  });chrome.webview.postMessage(JSON.stringify({type:'chat.ready'}))`);
  await host.wait(() => state().then(c => c?.ready), 'native chat signed in with test credentials');
  await host.wait(() => chat.evaluate('!!document.querySelector(".sol-chat-input textarea")'), 'chat is ready for messages');
}

try {
  const earlier = { Id: randomUUID(), Title: 'Plan de navigation', Revision: randomUUID(), Updated: new Date(2025, 10, 30).toISOString(),
    Messages: [{ Role: 'user', Text: 'Plan de navigation', Files: ['annexe.pdf'] }, { Role: 'assistant', Text: 'Le plan est prêt.', Files: [] }] };
  const latest = { Id: randomUUID(), Title: 'Préparer la revue Sol', Revision: randomUUID(), Updated: new Date(2025, 11, 2).toISOString(),
    Messages: [{ Role: 'user', Text: 'Préparer la revue Sol', Files: [] }, { Role: 'assistant', Text: 'Voici les étapes proposées pour la revue.', Files: [] }] };
  for (const thread of [earlier, latest]) {
    const file = fileOf(account, thread.Id);
    await mkdir(resolve(file, '..'), { recursive: true });
    protect(file, thread, 'Sol.ChatArchive.v1');
    await utimes(file, new Date(thread.Updated), new Date(thread.Updated));
  }
  await mkdir(evidence, { recursive: true });
  authenticate(account);
  await launch();
  assert.equal((await state()).threadTitle, latest.Title);
  await click('.sol-chat-history-toggle');
  await host.wait(() => chat.evaluate('document.querySelectorAll(".sol-chat-history-open").length===2'), 'both conversations in history');
  await chat.call('Emulation.setDeviceMetricsOverride', { width: 380, height: 760, deviceScaleFactor: 1, mobile: false });
  await shot('history.png');
  await send({ type: 'settings.set', id: 'theme', index: 2 });
  await host.wait(() => chat.evaluate('document.documentElement.dataset.theme==="dark"'), 'dark theme');
  await chat.call('Emulation.setDeviceMetricsOverride', { width: 260, height: 690, deviceScaleFactor: 1, mobile: false });
  await shot('history-dark-narrow.png');
  assert(await chat.evaluate('document.documentElement.scrollWidth<=innerWidth+1&&[...document.querySelectorAll(".sol-chat-history-row button")].every(item=>item.getBoundingClientRect().right<=innerWidth)'));
  await chat.evaluate('document.querySelector(".sol-chat-history input").focus()');
  await chat.call('Input.insertText', { text: 'navigation' });
  await host.wait(() => chat.evaluate('document.querySelectorAll(".sol-chat-history-open").length===1'), 'history search filters');
  await click('.sol-chat-history-open');
  await host.wait(() => state().then(c => c?.threadId === idOf(earlier.Id)), 'loaded earlier chat');
  assert(await chat.evaluate('document.querySelector(".sol-chat-sent-files")?.textContent.includes("annexe.pdf")'));
  await click('.sol-chat-new');
  await host.wait(() => state().then(c => c?.messages.length === 0), 'new conversation starts empty');

  await host.wait(() => chat.evaluate('document.querySelector(".sol-chat-context")?.getAttribute("aria-pressed")==="true"'), 'page context available');
  await click('.sol-chat-context');
  await host.wait(() => chat.evaluate('document.querySelector(".sol-chat-context")?.getAttribute("aria-pressed")==="false"'), 'context can be disabled');
  await chat.evaluate(`(()=>{
    const data=new DataTransfer();
    data.items.add(new File(['Un rapport utile.'],'rapport.txt',{type:'text/plain'}));
    data.items.add(new File(['invalid'],'invalide.bin',{type:'application/octet-stream'}));
    data.items.add(new File([${JSON.stringify('nom,valeur\nSol,1')}],'tableau.csv',{type:'text/plain'}));
    document.querySelector('.sol-chat').dispatchEvent(new DragEvent('drop',{dataTransfer:data,bubbles:true,cancelable:true}));
  })()`);
  await host.wait(() => chat.evaluate('window.__files?.length===3&&window.__chat?.attachments?.length===2&&!window.__chat.attaching'), 'valid files survive an invalid file in the middle');
  assert.match((await state()).attachmentError, /invalide\.bin/);
  assert.deepEqual((await state()).attachments.map(file => file.name), ['rapport.txt', 'tableau.csv']);
  await send({ type: 'chat.capture' });
  await host.wait(() => state().then(c => c?.attachments?.length === 3 && c.attachments[2].image?.startsWith('data:image/jpeg;base64,')), 'real page capture has a lightweight preview');
  assert((await state()).attachments[2].image.length < 65536);
  await chat.call('Emulation.setDeviceMetricsOverride', { width: 380, height: 760, deviceScaleFactor: 1, mobile: false });
  await shot('composer.png');
  await click('.sol-chat-file-list li:last-child button');
  await host.wait(() => state().then(c => c?.attachments?.length === 2), 'prepared file can be removed');
  await click('.sol-chat-input button[type="submit"]');
  await host.wait(() => state().then(c => c?.messages.some(m => m.files?.includes('rapport.txt')) && !c.busy), 'file-only message is recorded before inference');
  const sent = await state();
  const saved = await readFile(fileOf(account, sent.threadId));
  assert(!saved.includes(Buffer.from('rapport.txt')), 'history is encrypted on disk');
  await host.close(ui);
  await launch();
  assert.equal((await state()).threadId, sent.threadId);
  assert.equal((await state()).threadTitle, 'rapport.txt');
  assert.deepEqual((await state()).messages[0].files, ['rapport.txt', 'tableau.csv']);
  await click('.sol-chat-history-toggle');
  await host.wait(() => chat.evaluate('document.querySelectorAll(".sol-chat-history-open").length===3'), 'new conversation is in history after restart');
  await chat.evaluate(`Array.from(document.querySelectorAll('.sol-chat-history-row')).find(row=>row.textContent.includes('Plan de navigation')).querySelector('button[aria-label]').click()`);
  await click('.sol-chat-history-confirm button:last-child');
  await host.wait(() => chat.evaluate('document.querySelectorAll(".sol-chat-history-open").length===2'), 'deleted conversation disappears');
  await assert.rejects(access(fileOf(account, earlier.Id)));
  await host.close(ui);

  authenticate('different-fixture-account');
  await launch();
  assert.equal((await state()).messages.length, 0);
  await click('.sol-chat-history-toggle');
  await host.wait(() => chat.evaluate('window.__history?.items.length===0'), 'history is scoped to the connected account');
  const setting = id => readFile(resolve(host.profile, 'settings.json'), 'utf8').then(JSON.parse).then(settings => settings[id]);
  await send({ type: 'settings.set', id: 'aiAutoApproveActions', index: 1 });
  await host.wait(() => state().then(c => c?.autoApproveActions), 'standing action approval remains available');
  await send({ type: 'settings.set', id: 'aiAutoApproveActions', index: 0 });
  await host.wait(() => setting('SolAiAutoApproveActions').then(value => value === false), 'standing approval can be revoked');
  await send({ type: 'window.private' });
  await host.wait(() => ui.evaluate('window.__sidebarState.privateMode&&!window.__sidebarState.chatOpen'), 'private tabs close the chat');
  await send({ type: 'chat.toggle' });
  await send({ type: 'settings.set', id: 'aiAutoApproveActions', index: 1 });
  assert.equal(await setting('SolAiAutoApproveActions'), false, 'private context cannot grant standing approval');
  console.log('PASS encrypted local chat history, restart, search, deletion, account isolation, file batch, screenshot, attachment-only send, page context and private permissions');
} catch (error) {
  if (chat) console.error(await chat.evaluate(`JSON.stringify({text:document.body.innerText.slice(0,550),buttons:[...document.querySelectorAll('button')].map(b=>[b.getAttribute('aria-label'),b.className]).slice(0,12)})`).catch(() => null));
  throw error;
} finally {
  try { if (ui) await host.close(ui); }
  finally { await host.dispose(); }
}
