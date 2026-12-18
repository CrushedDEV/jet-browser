/* Jet · utilidades compartidas de las páginas internas (sin dependencias).
   Se carga en <head> para aplicar el tema antes del primer pintado. */
(() => {
  'use strict';
  // Las páginas de Jet no se dejan meter en un marco de otra web (evita engaños con clics).
  if (window.top !== window) { document.documentElement.innerHTML = ''; throw new Error('pluma: marco no permitido'); }
  // En la primera carga de una vista nueva, chrome.webview puede llegar un instante después: se espera.
  let wv = window.chrome && window.chrome.webview;
  const bridge = new Promise((res) => {
    if (wv) { res(wv); return; }
    let n = 0;
    const tick = () => { wv = window.chrome && window.chrome.webview; if (wv || ++n > 100) res(wv); else setTimeout(tick, 20); };
    tick();
  });
  const root = document.documentElement;
  const THEME_CACHE = 'jet.tema';
  let appliedVars = [];

  /* ---------- tema ---------- */
  function applyTheme(t) {
    if (!t || typeof t !== 'object') return;
    const vars = t.vars || {};
    const next = [];
    for (const k in vars) {
      let v = vars[k];
      if (v == null || v === '') continue;
      const name = k.startsWith('--') ? k : '--' + k;
      if (typeof v === 'number') v = name === '--radius' ? v + 'px' : String(v);
      root.style.setProperty(name, v);
      next.push(name);
    }
    for (const n of appliedVars) if (!next.includes(n)) root.style.removeProperty(n);
    appliedVars = next;
    const dark = t.dark !== false;
    root.style.colorScheme = dark ? 'dark' : 'light';
    root.dataset.scheme = dark ? 'dark' : 'light';
  }
  function useTheme(t) {
    applyTheme(t);
    try { localStorage.setItem(THEME_CACHE, JSON.stringify(t)); } catch { /* sin almacenamiento */ }
  }
  try { applyTheme(JSON.parse(localStorage.getItem(THEME_CACHE) || 'null')); } catch { /* caché inválida */ }

  /* ---------- mensajería con el host ---------- */
  let seq = 0;
  const pending = new Map();
  const handlers = Object.create(null);

  bridge.then((w) => {
    if (!w) return;
    w.addEventListener('message', (e) => {
      let m = e.data;
      if (typeof m === 'string') { try { m = JSON.parse(m); } catch { return; } }
      if (!m || typeof m !== 'object') return;
      if (m.t === 'api') {
        const p = pending.get(m.id);
        if (!p) return;
        pending.delete(m.id);
        if (m.e) p.reject(new Error(m.e)); else p.resolve(m.r);
      } else if (m.t === 'event') {
        const list = handlers[m.name];
        if (list) for (const fn of list) { try { fn(m.data); } catch (err) { console.error(err); } }
      }
    });
  });

  function api(method, args) {
    return bridge.then((w) => new Promise((resolve, reject) => {
      if (!w) { reject(new Error('Esta página solo funciona dentro de Jet')); return; }
      const id = ++seq;
      pending.set(id, { resolve, reject });
      w.postMessage({ t: 'api', id, m: method, a: args || {} });
    }));
  }
  function onEvent(name, fn) { (handlers[name] || (handlers[name] = [])).push(fn); }

  onEvent('theme', useTheme);
  api('theme.get').then(useTheme, () => {});

  /* ---------- DOM ---------- */
  const $ = (sel, ctx) => (ctx || document).querySelector(sel);
  const $$ = (sel, ctx) => Array.from((ctx || document).querySelectorAll(sel));

  function addKids(n, kids) {
    for (const c of kids) {
      if (c == null || c === false) continue;
      if (Array.isArray(c)) addKids(n, c);
      else n.append(c instanceof Node ? c : String(c));
    }
  }
  function el(tag, props, ...kids) {
    const n = document.createElement(tag);
    if (props) {
      for (const k in props) {
        const v = props[k];
        if (v == null) continue;
        if (k === 'class') n.className = v;
        else if (k === 'text') n.textContent = v;
        else if (k === 'html') n.innerHTML = v;
        else if (k === 'style') { if (typeof v === 'string') n.style.cssText = v; else Object.assign(n.style, v); }
        else if (k === 'dataset') Object.assign(n.dataset, v);
        else if (k.startsWith('on') && typeof v === 'function') n.addEventListener(k.slice(2), v);
        else if (k in n && k !== 'list' && !k.includes('-')) n[k] = v;
        else if (v !== false) n.setAttribute(k, v === true ? '' : v);
      }
    }
    addKids(n, kids);
    return n;
  }

  function debounce(fn, ms) {
    let t = 0, args = null, self = null;
    const run = () => { t = 0; const a = args; args = null; fn.apply(self, a); };
    const d = function (...a) { args = a; self = this; clearTimeout(t); t = setTimeout(run, ms); };
    d.flush = () => { if (t) { clearTimeout(t); run(); } };
    d.cancel = () => { clearTimeout(t); t = 0; args = null; };
    d.pending = () => !!t;
    return d;
  }

  /* ---------- aviso ---------- */
  let toastEl = null, toastT = 0;
  function toast(text) {
    if (!toastEl) {
      toastEl = el('div', { class: 'toast', role: 'status', 'aria-live': 'polite' });
      document.body.append(toastEl);
    }
    toastEl.textContent = text;
    toastEl.classList.add('show');
    clearTimeout(toastT);
    toastT = setTimeout(() => toastEl.classList.remove('show'), 2000);
  }

  /* ---------- diálogo modal ---------- */
  // o: { title, text, body, ok, cancel (texto o false), danger, validate() }
  function dialog(o) {
    return new Promise((resolve) => {
      const ok = el('button', { type: 'submit', class: 'btn primary' + (o.danger ? ' danger' : ''), text: o.ok || 'Aceptar' });
      const cancel = o.cancel === false ? null : el('button', { type: 'button', class: 'btn', text: o.cancel || 'Cancelar' });
      const form = el('form', { method: 'dialog' },
        o.title && el('h3', { text: o.title }),
        o.text && el('p', { class: 'dlg-text', text: o.text }),
        o.body,
        el('div', { class: 'foot' }, cancel, ok));
      const d = el('dialog', { class: 'dlg', 'aria-label': o.title || o.text || 'Diálogo' }, form);
      let result = false;
      form.addEventListener('submit', (e) => {
        e.preventDefault();
        if (o.validate && !o.validate()) return;
        result = true;
        d.close();
      });
      if (cancel) cancel.addEventListener('click', () => d.close());
      d.addEventListener('click', (e) => { if (e.target === d) d.close(); });
      d.addEventListener('close', () => { d.remove(); resolve(result); });
      document.body.append(d);
      d.showModal();
      const first = form.querySelector('[autofocus]') || form.querySelector('input:not([type=hidden]),select,textarea') || ok;
      first.focus();
      if (first.select && first.type === 'text') first.select();
    });
  }
  const confirmDialog = (text, okLabel, danger = true) => dialog({ text, ok: okLabel || 'Aceptar', danger });

  /* ---------- controles pequeños ---------- */
  function toggle(checked, onChange, label) {
    const input = el('input', { type: 'checkbox', role: 'switch', checked: !!checked, 'aria-label': label });
    const n = el('label', { class: 'switch' }, input, el('span'));
    input.addEventListener('change', () => { if (onChange) onChange(input.checked); });
    n.input = input;
    n.set = (v) => { input.checked = !!v; };
    return n;
  }
  function seg(options, value, onChange, label) {
    const n = el('div', { class: 'seg', role: 'group', 'aria-label': label });
    const btns = options.map(([v, l]) => {
      const b = el('button', { type: 'button', text: l });
      b._v = v;
      b.addEventListener('click', () => { n.set(v); if (onChange) onChange(v); });
      return b;
    });
    n.append(...btns);
    n.set = (v) => { for (const b of btns) b.setAttribute('aria-pressed', String(b._v === v)); };
    n.set(value);
    return n;
  }

  /* ---------- iconos de sitios ---------- */
  const PALETTE = ['#767eff', '#ff7043', '#26a69a', '#ab47bc', '#42a5f5', '#ef5350', '#ffca28', '#66bb6a'];
  const hostOf = (u) => { try { return new URL(u).hostname.replace(/^www\./, ''); } catch { return u || ''; } };
  function hash(s) { let h = 0; for (let i = 0; i < s.length; i++) h = (h * 31 + s.charCodeAt(i)) | 0; return Math.abs(h); }
  function favicon(url, i) {
    const box = el('span', { class: 'ico', 'aria-hidden': 'true' });
    let u = null;
    try { u = new URL(url); } catch { /* no es una URL */ }
    const host = u ? u.hostname.replace(/^www\./, '') : '';
    const letter = el('b', { text: (host[0] || '?').toUpperCase() });
    letter.style.color = PALETTE[(i == null ? hash(host) : i) % PALETTE.length];
    box.append(letter);
    if (u && (u.protocol === 'https:' || u.protocol === 'http:')) {
      const img = new Image();
      img.alt = '';
      img.loading = 'lazy';
      img.decoding = 'async';
      img.referrerPolicy = 'no-referrer';
      img.onload = () => { if (img.naturalWidth > 4) box.classList.add('ok'); else img.remove(); };
      img.onerror = () => img.remove();
      img.src = u.origin + '/favicon.ico';
      box.append(img);
    }
    return box;
  }

  const svg = (d) => '<svg viewBox="0 0 16 16" aria-hidden="true">' + d + '</svg>';
  const ICON = {
    x: svg('<path d="M4 4l8 8M12 4l-8 8"/>'),
    up: svg('<path d="M4 10l4-4 4 4"/>'),
    down: svg('<path d="M4 6l4 4 4-4"/>'),
    plus: svg('<path d="M8 3v10M3 8h10"/>'),
    pencil: svg('<path d="M10.5 3.2l2.3 2.3L6.2 12.1 3.5 12.5l.4-2.7z"/>'),
    trash: svg('<path d="M3 4.5h10M6.5 4.5V3h3v1.5M4.5 4.5l.6 8.5h5.8l.6-8.5"/>'),
    folder: svg('<path d="M2 4.5a1 1 0 0 1 1-1h3l1.5 1.5H13a1 1 0 0 1 1 1V12a1 1 0 0 1-1 1H3a1 1 0 0 1-1-1z"/>'),
    search: svg('<circle cx="7" cy="7" r="4.5"/><path d="M10.5 10.5L14 14"/>'),
    back: svg('<path d="M10 3L5 8l5 5"/>'),
    chevron: svg('<path d="M6 4l4 4-4 4"/>'),
    grip: svg('<path d="M6 4h.01M10 4h.01M6 8h.01M10 8h.01M6 12h.01M10 12h.01" stroke-width="2.2"/>'),
    reset: svg('<path d="M3 8a5 5 0 1 0 1.5-3.6M3 3v2.5h2.5"/>'),
    star: svg('<path d="M8 2.5l1.7 3.5 3.8.5-2.8 2.7.7 3.8L8 11.2 4.6 13l.7-3.8L2.5 6.5l3.8-.5z"/>'),
  };

  Object.assign(window, {
    api, onEvent, $, $$, el, debounce, toast, dialog, confirmDialog,
    toggle, seg, favicon, hostOf, ICON, applyTheme: useTheme,
  });
})();
