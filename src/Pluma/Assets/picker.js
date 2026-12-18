/* Jet: "Bloquear un elemento". Resalta lo que hay bajo el ratón; al hacer clic propone un selector. */
(function (accent) {
  'use strict';
  if (window.__plPicker) return 'ya';
  window.__plPicker = 1;
  const wv = window.chrome && window.chrome.webview;
  const host = document.createElement('div');
  host.style.cssText = 'all:initial;position:fixed;inset:0;z-index:2147483647;pointer-events:none';
  const root = host.attachShadow({ mode: 'closed' });
  root.innerHTML = `<style>
    .box{position:fixed;border:2px solid ${accent};background:color-mix(in srgb,${accent} 18%,transparent);border-radius:3px;transition:all .06s;pointer-events:none}
    .bar{position:fixed;left:50%;bottom:18px;transform:translateX(-50%);display:flex;gap:8px;align-items:center;pointer-events:auto;
      background:#24252a;color:#eceef2;font:13px "Segoe UI",system-ui,sans-serif;padding:10px 12px;border-radius:12px;box-shadow:0 8px 30px rgba(0,0,0,.45);max-width:90vw}
    input{background:#18191d;color:#eceef2;border:1px solid #3a3c43;border-radius:8px;padding:6px 8px;font:12px Consolas,monospace;width:340px}
    button{border:0;border-radius:8px;padding:7px 12px;font:inherit;cursor:pointer;background:#3a3c43;color:#eceef2}
    button.ok{background:${accent};color:#fff} .n{color:#9a9dab;white-space:nowrap}</style>
    <div class="box" hidden></div>
    <div class="bar"><span class="msg">Haz clic en lo que quieras bloquear · Esc para cancelar</span></div>`;
  document.documentElement.appendChild(host);
  const box = root.querySelector('.box'), bar = root.querySelector('.bar');
  let cur = null, picking = true;

  const end = () => { picking = false; host.remove(); window.__plPicker = 0; document.removeEventListener('mousemove', move, true); document.removeEventListener('click', click, true); document.removeEventListener('keydown', key, true); };
  const key = (e) => { if (e.key === 'Escape') { e.preventDefault(); end(); } };
  const move = (e) => {
    if (!picking) return;
    const el = document.elementFromPoint(e.clientX, e.clientY);
    if (!el || el === host || el === document.documentElement || el === document.body) { box.hidden = true; cur = null; return; }
    cur = el;
    const r = el.getBoundingClientRect();
    box.hidden = false;
    Object.assign(box.style, { left: r.left + 'px', top: r.top + 'px', width: r.width + 'px', height: r.height + 'px' });
  };
  const good = (c) => /^[a-zA-Z][\w-]{1,40}$/.test(c) && !/\d{4,}|[a-f0-9]{8,}/i.test(c);
  const part = (el) => {
    if (el.id && good(el.id)) return '#' + CSS.escape(el.id);
    const cls = [...el.classList].filter(good).slice(0, 3).map((c) => '.' + CSS.escape(c)).join('');
    return el.localName + cls;
  };
  const selectorFor = (el) => {
    let sel = part(el), node = el;
    for (let i = 0; i < 3 && document.querySelectorAll(sel).length > 20 && node.parentElement && node.parentElement !== document.body; i++) {
      node = node.parentElement;
      sel = part(node) + ' > ' + sel;
    }
    return sel;
  };
  const click = (e) => {
    if (!picking || !cur) return;
    e.preventDefault(); e.stopImmediatePropagation();
    picking = false;
    const sel = selectorFor(cur);
    bar.innerHTML = '<input spellcheck="false"><span class="n"></span><button class="ok">Bloquear</button><button class="no">Cancelar</button>';
    const input = bar.querySelector('input'), n = bar.querySelector('.n');
    input.value = sel;
    const count = () => { try { const k = document.querySelectorAll(input.value).length; n.textContent = k + (k === 1 ? ' elemento' : ' elementos'); return k; } catch (err) { n.textContent = 'selector no válido'; return 0; } };
    count();
    input.addEventListener('input', count);
    bar.querySelector('.no').onclick = end;
    bar.querySelector('.ok').onclick = () => {
      if (!count()) return;
      const s = document.createElement('style');
      s.textContent = input.value + '{display:none!important}';
      document.documentElement.appendChild(s);
      try { wv && wv.postMessage({ t: 'pick', sel: input.value }); } catch (err) { }
      end();
    };
    input.focus();
  };
  document.addEventListener('mousemove', move, true);
  document.addEventListener('click', click, true);
  document.addEventListener('keydown', key, true);
  return 'ok';
})
