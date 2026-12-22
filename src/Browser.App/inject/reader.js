// Executed on demand, with Mozilla Readability scoped in the same function.
(() => {
  const old = document.getElementById('sol-reader-view');
  if (old?.solArticle) { old.solRestore(); old.remove(); return false; }
  if (!document.body || document.querySelectorAll('*').length > 60000) return 'unsupported';
  const article = new Readability(document.cloneNode(true), { maxElemsToParse: 60000, serializer: el => el }).parse();
  if (!article || article.textContent.trim().length < 500 || article.textContent.length > 500000) return 'unsupported';
  // Shared plain-text representation: no website HTML, scripts or handlers are rendered.
  const blocks = [...article.content.querySelectorAll('h1,h2,h3,h4,p,li,blockquote,pre')]
    .filter(el => !el.parentElement?.closest('li,blockquote,pre'))
    .map(el => ({ kind: el.tagName.toLowerCase(), text: el.textContent.trim() }))
    .filter(b => b.text).slice(0, 3000);
  if (!blocks.length) blocks.push({ kind: 'p', text: article.textContent });
  const host = document.createElement('div'); host.id = 'sol-reader-view';
  const previousFocus = document.activeElement, previousInert = document.body.inert;
  host.solRestore = () => { document.body.inert = previousInert; if (previousFocus?.isConnected) previousFocus.focus({ preventScroll: true }); };
  host.style.cssText = 'position:fixed!important;inset:0!important;z-index:2147483647!important;display:block!important;';
  const root = host.attachShadow({ mode: 'open' });
  const style = document.createElement('style');
  style.textContent = `:host{--bg:#eef0e2;--fg:#171719;--accent:#64784e;color-scheme:light}*{box-sizing:border-box}.view{position:absolute;inset:0;overflow:auto;background:var(--bg);color:var(--fg);font:20px/1.75 system-ui,sans-serif;overscroll-behavior:contain}nav{position:fixed;bottom:18px;left:50%;transform:translateX(-50%);z-index:1;display:flex;justify-content:center;gap:4px;padding:5px;background:color-mix(in srgb,var(--bg) 90%,transparent);backdrop-filter:blur(18px);border:1px solid color-mix(in srgb,var(--fg) 12%,transparent);border-radius:999px;box-shadow:0 5px 24px #0002}button{font:14px system-ui;color:inherit;background:color-mix(in srgb,var(--fg) 6%,transparent);border:1px solid color-mix(in srgb,var(--fg) 12%,transparent);border-radius:999px;padding:8px 14px;cursor:pointer}button:focus-visible,a:focus-visible{outline:2px solid var(--accent);outline-offset:3px}button:disabled{opacity:.4;cursor:default}main{max-width:760px;margin:auto;padding:38px 24px 80px;overflow-wrap:anywhere}h1{font-size:1.8em;line-height:1.2;margin:0 0 20px}h2,h3,h4{line-height:1.4}p{margin:1em 0}.meta{font-size:14px;opacity:.7;margin-bottom:34px}a{color:inherit}blockquote{border-inline-start:3px solid var(--accent);margin-inline:0;padding-inline-start:20px}pre{white-space:pre-wrap;font-size:.85em} @media(max-width:500px){main{padding:24px 20px 60px}h1{font-size:1.5em}}`;
  root.append(style);
  const view = document.createElement('div'); view.className = 'view';
  const nav = document.createElement('nav'); nav.setAttribute('aria-label', readerOptions.en ? 'Reader settings' : 'Réglages de lecture');
  let size = 20;
  const button = (label, action) => { const b = document.createElement('button'); b.textContent = label; b.onclick = action; nav.append(b); return b; };
  const smaller = button('A−', () => resize(-2)), larger = button('A+', () => resize(2));
  smaller.setAttribute('aria-label', readerOptions.en ? 'Smaller text' : 'Réduire le texte');
  larger.setAttribute('aria-label', readerOptions.en ? 'Larger text' : 'Agrandir le texte');
  function resize(delta) { size = Math.max(16, Math.min(32, size + delta)); view.style.fontSize = size + 'px'; smaller.disabled = size === 16; larger.disabled = size === 32; }
  const main = document.createElement('main'); main.lang = article.lang || document.documentElement.lang;
  if (article.dir === 'rtl') main.dir = 'rtl';
  const heading = document.createElement('h1'); heading.textContent = article.title || document.title; main.append(heading);
  const meta = document.createElement('div'); meta.className = 'meta';
  meta.textContent = [article.byline, new URL(location.href).hostname].filter(Boolean).join(' · '); main.append(meta);
  for (const block of blocks) { const el = document.createElement(block.kind === 'li' ? 'p' : block.kind); el.textContent = (block.kind === 'li' ? '• ' : '') + block.text; main.append(el); }
  view.append(nav, main); root.append(view);
  host.solArticle = { title: heading.textContent, author: article.byline, url: location.href, language: main.lang, blocks };
  document.documentElement.append(host);
  document.body.inert = true;
  view.tabIndex = -1; view.focus({ preventScroll: true });
  return true;
})()
