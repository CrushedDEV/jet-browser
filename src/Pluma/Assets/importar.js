/* Jet · selector de importación de marcadores.
   openImport({ from, name }) muestra lo que hay en el otro navegador para elegir qué traer,
   cambiar el orden (arrastrando) y mover cosas entre "tu barra" y "otros". Devuelve cuántos
   marcadores se importaron, o null si se cancela. Necesita ui.js (api, el). */
(() => {
  'use strict';
  const css = `
  .imp-back { position: fixed; inset: 0; z-index: 1000; display: grid; place-items: center; background: rgba(5,6,10,.6);
              backdrop-filter: blur(6px); animation: impFade .25s ease both; }
  .imp-back.out { animation: impFade .2s ease reverse both; }
  @keyframes impFade { from { opacity: 0; } }
  .imp { width: min(680px, 94vw); max-height: min(780px, 88vh); display: flex; flex-direction: column; text-align: left;
         background: var(--surface, #1c1d22); color: var(--text, #eceef2); border: 1px solid var(--border, #3a3c43);
         border-radius: 18px; box-shadow: 0 30px 90px rgba(0,0,0,.55); animation: impIn .45s cubic-bezier(.22,1,.36,1) both; overflow: hidden; }
  .imp-back.out .imp { animation: impIn .2s ease reverse both; }
  @keyframes impIn { from { opacity: 0; transform: translateY(18px) scale(.97); } }
  .imp header { padding: 20px 22px 12px; }
  .imp header b { font-size: 18px; } .imp header p { margin: 4px 0 0; color: var(--dim, #9a9dab); font-size: 13px; }
  .imp .itools { display: flex; gap: 6px; padding: 0 22px 10px; font-size: 12.5px; }
  .imp .itools button { background: none; border: 0; color: var(--accent, #767eff); cursor: pointer; font: inherit; padding: 4px 6px; border-radius: 6px; }
  .imp .itools button:hover { background: var(--hover, rgba(255,255,255,.07)); }
  .imp .body { overflow: auto; padding: 0 12px 12px; flex: 1; }
  .imp h4 { margin: 12px 10px 6px; font-size: 11.5px; text-transform: uppercase; letter-spacing: .08em; color: var(--dim, #9a9dab); display: flex; gap: 8px; align-items: center; }
  .imp h4 span { font-weight: 400; text-transform: none; letter-spacing: 0; }
  .imp ul { list-style: none; margin: 0; padding: 0; }
  .imp ul ul { padding-left: 22px; }
  .imp .izone { min-height: 38px; border-radius: 10px; padding: 2px 0; transition: background .15s; }
  .imp .izone.iover { background: color-mix(in srgb, var(--accent, #767eff) 10%, transparent); }
  .imp .iempty { color: var(--dim, #9a9dab); font-size: 12.5px; padding: 10px 12px; }
  .imp .irow { display: flex; align-items: center; gap: 8px; padding: 5px 8px; border-radius: 9px; cursor: default; position: relative; }
  .imp .irow:hover { background: var(--hover, rgba(255,255,255,.06)); }
  .imp .irow.ioff > *:not(.igrip):not(input) { opacity: .45; }
  .imp .irow.idrag { opacity: .35; }
  .imp .irow.ibefore::before, .imp .irow.iafter::after { content: ""; position: absolute; left: 8px; right: 8px; height: 2px; border-radius: 2px; background: var(--accent, #767eff); }
  .imp .irow.ibefore::before { top: -1px; } .imp .irow.iafter::after { bottom: -1px; }
  .imp .irow.iinto { box-shadow: inset 0 0 0 2px var(--accent, #767eff); }
  .imp .igrip { width: 14px; color: var(--dim, #9a9dab); cursor: grab; opacity: 0; transition: opacity .15s; font-size: 12px; text-align: center; flex: none; }
  .imp .irow:hover .igrip { opacity: 1; }
  .imp input[type=checkbox] { width: 16px; height: 16px; accent-color: var(--accent, #767eff); flex: none; margin: 0; cursor: pointer; }
  .imp .ichev { width: 16px; flex: none; text-align: center; color: var(--dim, #9a9dab); cursor: pointer; transition: transform .2s; font-size: 11px; }
  .imp .ichev.closed { transform: rotate(-90deg); }
  .imp .ifav { width: 16px; height: 16px; flex: none; border-radius: 4px; display: grid; place-items: center; font-size: 10px; font-weight: 700;
              background: rgba(255,255,255,.08); overflow: hidden; }
  .imp .ifav img { width: 16px; height: 16px; }
  .imp .it { flex: 1; min-width: 0; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; font-size: 13.5px; }
  .imp .ih { color: var(--dim, #9a9dab); font-size: 12px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; max-width: 180px; }
  .imp .idup { font-size: 11px; color: var(--dim, #9a9dab); background: rgba(255,255,255,.07); padding: 2px 7px; border-radius: 99px; flex: none; }
  .imp .in { font-size: 11.5px; color: var(--dim, #9a9dab); flex: none; }
  .imp footer { display: flex; align-items: center; gap: 10px; padding: 14px 22px; border-top: 1px solid var(--border, #3a3c43); }
  .imp footer .icount { flex: 1; color: var(--dim, #9a9dab); font-size: 13px; }
  .imp footer button { border-radius: 999px; padding: 9px 18px; font: 600 13.5px var(--font, "Segoe UI", sans-serif); cursor: pointer; border: 1px solid var(--border, #3a3c43);
                       background: transparent; color: inherit; transition: transform .15s, background .15s; }
  .imp footer button:hover { background: var(--hover, rgba(255,255,255,.07)); }
  .imp footer .go { background: var(--accent, #767eff); border-color: transparent; color: #fff; }
  .imp footer .go:hover { background: color-mix(in srgb, var(--accent, #767eff), #fff 12%); transform: translateY(-1px); }
  .imp footer .go:disabled { opacity: .5; transform: none; }
  @media (prefers-reduced-motion: reduce) { .imp, .imp-back { animation: none !important; } }`;
  let styled = false;

  const host = (u) => { try { return new URL(u).hostname.replace(/^www\./, ''); } catch { return ''; } };
  const links = (nodes) => nodes.reduce((n, x) => n + (x.type === 'link' ? 1 : links(x.children || [])), 0);
  const onLinks = (nodes) => nodes.reduce((n, x) => n + (x.type === 'link' ? (x.on ? 1 : 0) : onLinks(x.children || [])), 0);
  function prep(nodes) { for (const n of nodes) { n.on = n.type === 'link' ? !n.dup : true; n.open = false; if (n.children) prep(n.children); } return nodes; }
  function setAll(nodes, v) { for (const n of nodes) { if (n.type === 'link') n.on = v; else setAll(n.children || [], v); } }
  function picked(nodes) {
    const out = [];
    for (const n of nodes) {
      if (n.type === 'link') { if (n.on) out.push({ type: 'link', title: n.title, url: n.url }); }
      else { const c = picked(n.children || []); if (c.length) out.push({ type: 'folder', title: n.title, children: c }); }
    }
    return out;
  }

  window.openImport = function ({ from, name }) {
    if (!styled) { const s = document.createElement('style'); s.textContent = css; document.head.appendChild(s); styled = true; }
    return new Promise(async (resolve) => {
      let data;
      try { data = await api('bookmarks.preview', { from }); } catch (e) { toast('No se pudieron leer los marcadores de ' + name); resolve(null); return; }
      const lists = { bar: prep(data.bar || []), other: prep(data.other || []) };

      const back = el('div', { class: 'imp-back' });
      const body = el('div', { class: 'body' });
      const count = el('span', { class: 'icount' });
      const go = el('button', { class: 'go', type: 'button' });
      const close = (v) => { back.classList.add('out'); setTimeout(() => back.remove(), 200); document.removeEventListener('keydown', key); resolve(v); };
      const key = (e) => { if (e.key === 'Escape') close(null); };
      document.addEventListener('keydown', key);

      // ---- arrastrar para ordenar (dentro de una carpeta, entre carpetas o entre "barra" y "otros")
      let dragging = null; // { arr, i }
      const clearMarks = () => body.querySelectorAll('.ibefore,.iafter,.iinto,.iover').forEach((x) => x.classList.remove('ibefore', 'iafter', 'iinto', 'iover'));
      function moveTo(targetArr, index) {
        if (!dragging) return;
        const [item] = dragging.arr.splice(dragging.i, 1);
        if (targetArr === dragging.arr && index > dragging.i) index--;
        targetArr.splice(Math.max(0, Math.min(index, targetArr.length)), 0, item);
        dragging = null;
        render();
      }
      const contains = (node, arr) => node.children && (node.children === arr || node.children.some((c) => contains(c, arr)));

      function rowFor(n, arr, i) {
        const li = el('li');
        const isFolder = n.type !== 'link';
        const cb = el('input', { type: 'checkbox' });
        if (isFolder) { const all = links(n.children || []), on = onLinks(n.children || []); cb.checked = on > 0 && on === all; cb.indeterminate = on > 0 && on < all; }
        else cb.checked = n.on;
        cb.addEventListener('change', () => { if (isFolder) setAll(n.children || [], cb.checked); else n.on = cb.checked; render(); });
        const fav = el('span', { class: 'ifav' });
        if (isFolder) fav.textContent = '📁';
        else {
          fav.textContent = (host(n.url)[0] || '?').toUpperCase();
          const img = new Image(); img.referrerPolicy = 'no-referrer';
          img.onload = () => { if (img.naturalWidth > 4) { fav.textContent = ''; fav.appendChild(img); } };
          try { img.src = new URL(n.url).origin + '/favicon.ico'; } catch { }
        }
        const row = el('div', { class: 'irow' + (!isFolder && !n.on ? ' ioff' : ''), draggable: 'true', title: n.url || n.title },
          el('span', { class: 'igrip', text: '⋮⋮' }),
          isFolder ? el('span', { class: 'ichev' + (n.open ? '' : ' closed'), text: '▾' }) : el('span', { class: 'ichev' }),
          cb, fav, el('span', { class: 'it', text: n.title || host(n.url) || '(sin título)' }),
          isFolder ? el('span', { class: 'in', text: links(n.children || []) + ' marcadores' }) : el('span', { class: 'ih', text: host(n.url) }),
          n.dup ? el('span', { class: 'idup', text: 'Ya lo tienes' }) : null);
        if (isFolder) row.querySelector('.ichev').addEventListener('click', () => { n.open = !n.open; render(); });
        row.addEventListener('dragstart', (e) => { dragging = { arr, i }; e.dataTransfer.effectAllowed = 'move'; e.dataTransfer.setData('text/plain', ''); setTimeout(() => row.classList.add('idrag'), 0); });
        row.addEventListener('dragend', () => { row.classList.remove('idrag'); clearMarks(); });
        row.addEventListener('dragover', (e) => {
          if (!dragging || (dragging.arr === arr && dragging.i === i)) return;
          const moving = dragging.arr[dragging.i];
          e.preventDefault(); e.stopPropagation();
          clearMarks();
          const r = row.getBoundingClientRect(), y = (e.clientY - r.top) / r.height;
          if (isFolder && y > .3 && y < .7 && moving !== n && !contains(moving, n.children)) row.classList.add('iinto');
          else row.classList.add(y < .5 ? 'ibefore' : 'iafter');
        });
        row.addEventListener('drop', (e) => {
          if (!dragging) return;
          e.preventDefault(); e.stopPropagation();
          const cls = row.classList;
          if (cls.contains('iinto')) { n.open = true; moveTo(n.children, n.children.length); }
          else moveTo(arr, cls.contains('ibefore') ? i : i + 1);
        });
        li.appendChild(row);
        if (isFolder && n.open) li.appendChild(listFor(n.children));
        return li;
      }
      function listFor(arr) {
        const ul = el('ul');
        arr.forEach((n, i) => ul.appendChild(rowFor(n, arr, i)));
        return ul;
      }
      function zone(title, sub, arr) {
        const z = el('div', { class: 'izone' });
        if (arr.length) z.appendChild(listFor(arr)); else z.appendChild(el('div', { class: 'iempty', text: 'Arrastra aquí lo que quieras tener en este sitio.' }));
        z.addEventListener('dragover', (e) => { if (!dragging) return; e.preventDefault(); clearMarks(); z.classList.add('iover'); });
        z.addEventListener('dragleave', (e) => { if (!z.contains(e.relatedTarget)) z.classList.remove('iover'); });
        z.addEventListener('drop', (e) => { if (!dragging) return; e.preventDefault(); moveTo(arr, arr.length); });
        return [el('h4', {}, title, el('span', { text: sub })), z];
      }
      function render() {
        const st = body.scrollTop;
        body.textContent = '';
        body.append(...zone('Tu barra de marcadores', '· se muestra bajo la barra de direcciones', lists.bar),
                    ...zone('Otros marcadores', '· en la carpeta «Importados de ' + name + '»', lists.other));
        body.scrollTop = st;
        const n = onLinks(lists.bar) + onLinks(lists.other);
        count.textContent = n + ' de ' + (links(lists.bar) + links(lists.other)) + ' marcadores seleccionados';
        go.textContent = n ? `Importar ${n}` : 'Importar';
        go.disabled = !n;
      }

      go.addEventListener('click', async () => {
        go.disabled = true; go.textContent = 'Importando…';
        try {
          const r = await api('bookmarks.importTree', { from, bar: picked(lists.bar), other: picked(lists.other) });
          close(r.count || 0);
        } catch (e) { toast('No se pudo importar'); go.disabled = false; render(); }
      });
      const total = links(lists.bar) + links(lists.other), dups = total - onLinks(lists.bar) - onLinks(lists.other);
      const panel = el('div', { class: 'imp', role: 'dialog', 'aria-label': 'Importar marcadores de ' + name },
        el('header', {}, el('b', { text: 'Importar marcadores de ' + name }),
          el('p', { text: 'Marca lo que quieras traer y arrastra para cambiar el orden o pasar cosas entre tu barra y otros marcadores.' + (dups ? ` Los ${dups} que ya tienes están desmarcados.` : '') })),
        el('div', { class: 'itools' },
          el('button', { type: 'button', text: 'Marcar todo', onclick: () => { setAll(lists.bar, true); setAll(lists.other, true); render(); } }),
          el('button', { type: 'button', text: 'Desmarcar todo', onclick: () => { setAll(lists.bar, false); setAll(lists.other, false); render(); } })),
        body,
        el('footer', {}, count, el('button', { type: 'button', text: 'Cancelar', onclick: () => close(null) }), go));
      back.appendChild(panel);
      back.addEventListener('mousedown', (e) => { if (e.target === back) close(null); });
      document.body.appendChild(back);
      render();
      go.focus();
    });
  };
})();
