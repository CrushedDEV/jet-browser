/* Jet: modo lectura. Se inyecta tras Readability.js con las preferencias del lector y los colores del tema. */
(function (P) {
  'use strict';
  if (window.__plReader) return 'ya';
  let art = null;
  try { art = new Readability(document.cloneNode(true), { charThreshold: 300 }).parse(); } catch (e) { }
  if (!art || !art.content) return 'no';
  window.__plReader = 1;
  try { window.stop(); } catch (e) { }

  const wv = window.chrome && window.chrome.webview;
  const send = (m) => { try { wv && wv.postMessage(m); } catch (e) { } };
  const esc = (s) => String(s || '').replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));
  const words = (art.textContent || '').trim().split(/\s+/).length;
  const minutes = Math.max(1, Math.round(words / 230));
  const site = art.siteName || location.hostname.replace(/^www\./, '');

  const css = `
    :root{--bg:${P.bg};--text:${P.text};--dim:${P.dim};--accent:${P.accent};--size:${P.size}px;--width:${P.width}px}
    *{box-sizing:border-box}
    html,body{margin:0;background:var(--bg);color:var(--text)}
    body{font:var(--size)/1.7 ${P.font === 'sans' ? '"Segoe UI Variable Text","Segoe UI",system-ui,sans-serif' : 'Charter,"Iowan Old Style",Georgia,Cambria,serif'};
      -webkit-font-smoothing:antialiased;text-rendering:optimizeLegibility}
    .bar{position:sticky;top:0;display:flex;gap:6px;justify-content:flex-end;align-items:center;padding:10px 16px;
      background:color-mix(in srgb,var(--bg) 88%,transparent);backdrop-filter:blur(8px);font:13px "Segoe UI",system-ui,sans-serif;z-index:2}
    .bar .site{margin-right:auto;color:var(--dim)}
    .bar button{border:0;background:transparent;color:var(--text);font:inherit;padding:6px 10px;border-radius:8px;cursor:pointer}
    .bar button:hover{background:color-mix(in srgb,var(--text) 9%,transparent)}
    main{max-width:var(--width);margin:0 auto;padding:18px 24px 120px}
    h1{font-size:1.9em;line-height:1.2;margin:.4em 0 .3em;letter-spacing:-.01em}
    .meta{color:var(--dim);font:14px "Segoe UI",system-ui,sans-serif;margin-bottom:2em}
    a{color:var(--accent)}
    img,video,figure{max-width:100%;height:auto;border-radius:6px}
    figure{margin:1.5em 0} figcaption{color:var(--dim);font-size:.85em}
    pre,code{font-family:Consolas,"Cascadia Mono",monospace;font-size:.88em}
    pre{overflow:auto;padding:14px;border-radius:8px;background:color-mix(in srgb,var(--text) 7%,transparent)}
    blockquote{margin:1.2em 0;padding-left:1em;border-left:3px solid var(--accent);color:var(--dim)}
    table{border-collapse:collapse;max-width:100%} td,th{border:1px solid color-mix(in srgb,var(--text) 18%,transparent);padding:4px 8px}`;

  document.adoptedStyleSheets = [];
  for (const a of [...document.documentElement.attributes]) document.documentElement.removeAttribute(a.name);
  document.documentElement.lang = art.lang || document.documentElement.lang || 'es';
  document.documentElement.innerHTML =
    '<head><meta charset="utf-8"><title>' + esc(art.title) + '</title><style>' + css + '</style></head>' +
    '<body><div class="bar"><span class="site">' + esc(site) + '</span>' +
    '<button id="pl-m" title="Texto más pequeño">A−</button><button id="pl-p" title="Texto más grande">A+</button>' +
    '<button id="pl-f" title="Cambiar fuente">' + (P.font === 'sans' ? 'Serif' : 'Sans') + '</button>' +
    '<button id="pl-w" title="Ancho de la columna">Ancho</button><button id="pl-x" title="Salir del modo lectura">✕ Salir</button></div>' +
    '<main><h1>' + esc(art.title) + '</h1><div class="meta">' + esc([art.byline, minutes + ' min de lectura'].filter(Boolean).join(' · ')) +
    '</div><article>' + art.content + '</article></main></body>';
  window.scrollTo(0, 0);

  const root = document.documentElement.style;
  const save = () => send({ t: 'readerPrefs', font: P.font, size: P.size, width: P.width });
  const $ = (id) => document.getElementById(id);
  $('pl-m').onclick = () => { P.size = Math.max(14, P.size - 1); root.setProperty('--size', P.size + 'px'); save(); };
  $('pl-p').onclick = () => { P.size = Math.min(26, P.size + 1); root.setProperty('--size', P.size + 'px'); save(); };
  $('pl-w').onclick = () => { P.width = P.width >= 860 ? 580 : P.width + 140; root.setProperty('--width', P.width + 'px'); save(); };
  $('pl-f').onclick = () => {
    P.font = P.font === 'sans' ? 'serif' : 'sans';
    document.body.style.fontFamily = P.font === 'sans' ? '"Segoe UI Variable Text","Segoe UI",system-ui,sans-serif' : 'Charter,"Iowan Old Style",Georgia,Cambria,serif';
    $('pl-f').textContent = P.font === 'sans' ? 'Serif' : 'Sans';
    save();
  };
  $('pl-x').onclick = () => send({ t: 'reader', on: false });
  document.addEventListener('keydown', (e) => { if (e.key === 'Escape') send({ t: 'reader', on: false }); });
  return 'ok';
})
