/* Jet: script de documento (se ejecuta en cada marco antes que la página).
   Escudos cosméticos (estilo Brave) + refuerzo YouTube + modo oscuro. */
(function () {
  'use strict';
  const CFG = /*CFG*/null;
  if (!CFG || window[CFG.k]) return;
  try { Object.defineProperty(window, CFG.k, { value: 1 }); } catch (e) { return; }

  const host = location.hostname;
  const isTop = window === window.top;
  const full = host === CFG.h;              // marco del sitio principal: datos ya incluidos
  const wv = window.chrome && window.chrome.webview;
  // Se guarda la función original antes de que corra la página, y los mensajes van sin prototipo:
  // así la web no puede espiar la clave (tk) con la que Jet distingue este script de una imitación.
  const post = wv && wv.postMessage.bind(wv), bare = Object.setPrototypeOf, TK = CFG.tk;
  const send = (m) => { try { if (post) { m.tk = TK; post(bare(m, null)); } } catch (e) { } };
  const doc = document;
  if (isTop && full) send({ t: 'up' });

  // ------------------------------------------------------------ hojas de estilo
  const sheets = [];
  function sheet() {
    const s = new CSSStyleSheet();
    sheets.push(s);
    adopt();
    return s;
  }
  function adopt() {
    try {
      const cur = doc.adoptedStyleSheets;
      const missing = sheets.filter((s) => !cur.includes(s));
      if (missing.length) doc.adoptedStyleSheets = [...cur, ...missing];
    } catch (e) { }
  }
  const HIDE = '{display:none!important}';
  function rulesFor(selectors, body) {
    let out = '';
    for (const s of selectors) out += s + body + '\n';
    return out;
  }

  // ------------------------------------------------------------ modo ligero (rendimiento)
  // Va antes que nada: el cambio de códec tiene que estar puesto antes de que cargue el reproductor.
  const P = CFG.perf || {};
  const isYT = /(^|\.)(youtube\.com|youtube-nocookie\.com)$/.test(host);
  const isTwitch = /(^|\.)twitch\.tv$/.test(host);

  // Vídeo eficiente: YouTube no recibe los códecs que la tarjeta gráfica de este equipo no
  // decodifica (los decodificaría la CPU). Jet lo detecta una vez; H.264 nunca se bloquea.
  if (P.codec && P.block && isYT) {
    const heavy = new RegExp('\\b(' + P.block + ')\\b', 'i');
    try {
      for (const MS of [window.MediaSource, window.ManagedMediaSource]) {
        if (!MS || !MS.isTypeSupported) continue;
        const orig = MS.isTypeSupported.bind(MS);
        Object.defineProperty(MS, 'isTypeSupported', { value: (t) => heavy.test(t) ? false : orig(t), configurable: true, writable: true });
      }
      const cpt = HTMLMediaElement.prototype.canPlayType;
      HTMLMediaElement.prototype.canPlayType = function (t) { return heavy.test(t) ? '' : cpt.call(this, t); };
      const mc = navigator.mediaCapabilities;
      if (mc && mc.decodingInfo) {
        const di = mc.decodingInfo.bind(mc);
        mc.decodingInfo = (c) => {
          const ct = (c && c.video && c.video.contentType) || '';
          return heavy.test(ct) ? Promise.resolve({ supported: false, smooth: false, powerEfficient: false }) : di(c);
        };
      }
    } catch (e) { }
  }

  // Calidad máxima en YouTube (0 = automática): se guarda como preferencia del propio reproductor.
  if (P.ytq && isYT && isTop) {
    try {
      const now = Date.now();
      localStorage.setItem('yt-player-quality', JSON.stringify({
        data: JSON.stringify({ quality: P.ytq, previousQuality: P.ytq }), expiration: now + 31536e6, creation: now,
      }));
    } catch (e) { }
  }

  // Sin reproducción automática de fondo: vistas previas al pasar el ratón (YouTube), luz ambiental
  // (YouTube) y el vídeo destacado de la portada (Twitch). Si los pulsas, se reproducen con normalidad.
  if (P.fx && (isYT || isTwitch)) {
    const auto = isYT
      ? 'ytd-video-preview, #video-preview, #inline-preview-player'
      : '[data-a-target^="featured-item"], .featured-content-carousel__wrapper';
    let lastPress = { el: null, at: 0 };
    doc.addEventListener('pointerdown', (e) => { lastPress = { el: e.target, at: Date.now() }; }, true);
    doc.addEventListener('play', (e) => {
      const v = e.target;
      if (!(v instanceof HTMLMediaElement)) return;
      const box = v.closest && v.closest(auto);
      if (!box) return;
      // Si has pulsado tú dentro (de la vista previa o del carrusel entero), se respeta.
      const area = (isTwitch && v.closest('.featured-content-carousel__wrapper')) || box;
      if (Date.now() - lastPress.at < 4000 && lastPress.el && area.contains(lastPress.el)) return;
      try { v.pause(); } catch (err) { }
    }, true);
    if (isYT) {
      try {
        const s = new CSSStyleSheet();
        s.replaceSync('#cinematics,#cinematics-container,ytd-video-preview{display:none!important}');
        const add = () => { try { if (!doc.adoptedStyleSheets.includes(s)) doc.adoptedStyleSheets = [...doc.adoptedStyleSheets, s]; } catch (e) { } };
        add();
        doc.addEventListener('DOMContentLoaded', add);
      } catch (e) { }
    }
  }

  // ------------------------------------------------------------ escudos
  if (!CFG.off && /^https?:$/.test(location.protocol)) {
    let mainSheet = null, genSheet = null, genRules = '';
    const procedural = [];

    const applyCosmetic = (c) => {
      if (!c) return;
      let css = rulesFor(c.hide || [], HIDE);
      for (const raw of c.procedural || []) {
        try {
          const f = JSON.parse(raw);
          const sel = f.selector || [];
          const pureCss = sel.length === 1 && sel[0].type === 'css-selector';
          const act = f.action;
          if (pureCss && act && act.type === 'style') css += sel[0].arg + '{' + act.arg + '}\n';
          else if (pureCss && !act) css += sel[0].arg + HIDE + '\n';
          else procedural.push(f);
        } catch (e) { }
      }
      if (css) { mainSheet = mainSheet || sheet(); try { mainSheet.replaceSync(css); } catch (e) { } }
      if (procedural.length) scheduleProcedural();
      generic = !c.generichide;
    };

    const addGeneric = (sels) => {
      if (!sels || !sels.length) return;
      genSheet = genSheet || sheet();
      genRules += rulesFor(sels, HIDE);
      try { genSheet.replaceSync(genRules); } catch (e) { }
    };

    // ---- filtros procedurales (:has-text, :upward, :xpath, :remove()...)
    const toRegex = (a) => {
      const m = /^\/(.+)\/([imsu]*)$/.exec(a);
      if (m) { try { return new RegExp(m[1], m[2]); } catch (e) { } }
      return null;
    };
    const matcher = (a) => {
      const re = toRegex(a);
      return re ? (s) => re.test(s) : (s) => s.includes(a);
    };
    const OPS = {
      'has-text': (nodes, a) => { const t = matcher(a); return nodes.filter((n) => t(n.textContent || '')); },
      'min-text-length': (nodes, a) => nodes.filter((n) => (n.textContent || '').length >= +a),
      'matches-path': (nodes, a) => (matcher(a)(location.pathname + location.search) ? nodes : []),
      'upward': (nodes, a) => {
        const out = new Set();
        for (let n of nodes) {
          if (/^\d+$/.test(a)) { let k = +a; while (n && k-- > 0) n = n.parentElement; }
          else n = n.parentElement && n.parentElement.closest(a);
          if (n && n !== doc.documentElement && n !== doc.body) out.add(n);
        }
        return [...out];
      },
      'xpath': (nodes, a) => {
        const out = [];
        for (const ctx of nodes) {
          try {
            const r = doc.evaluate(a, ctx, null, XPathResult.ORDERED_NODE_SNAPSHOT_TYPE, null);
            for (let i = 0; i < r.snapshotLength; i++) if (r.snapshotItem(i).nodeType === 1) out.push(r.snapshotItem(i));
          } catch (e) { }
        }
        return out;
      },
      'matches-attr': (nodes, a) => {
        const m = /^\s*("?)(.+?)\1\s*(?:=\s*("?)(.*?)\3)?\s*$/.exec(a);
        if (!m) return [];
        const name = matcher(m[2]), val = m[4] !== undefined ? matcher(m[4]) : null;
        return nodes.filter((n) => [...n.attributes].some((at) => name(at.name) && (!val || val(at.value))));
      },
    };
    for (const [op, pseudo] of [['matches-css', null], ['matches-css-before', '::before'], ['matches-css-after', '::after']]) {
      OPS[op] = (nodes, a) => {
        const i = a.indexOf(':');
        if (i < 0) return [];
        const prop = a.slice(0, i).trim(), test = matcher(a.slice(i + 1).trim());
        return nodes.filter((n) => test(getComputedStyle(n, pseudo).getPropertyValue(prop)));
      };
    }
    const select = (ops) => {
      let nodes = null;
      for (const { type, arg } of ops) {
        if (type === 'css-selector') {
          if (nodes === null) { try { nodes = [...doc.querySelectorAll(arg)]; } catch (e) { return []; } }
          else {
            const out = [];
            for (const n of nodes) { try { out.push(...n.querySelectorAll(':scope ' + arg)); } catch (e) { } }
            nodes = out;
          }
        } else {
          if (nodes === null) nodes = type === 'xpath' ? [doc] : [...doc.querySelectorAll('*')];
          const fn = OPS[type];
          if (!fn) return [];
          nodes = fn(nodes, arg);
        }
        if (!nodes.length) return nodes;
      }
      return nodes || [];
    };
    const applied = new WeakSet();
    const runProcedural = () => {
      for (const f of procedural) {
        let nodes;
        try { nodes = select(f.selector); } catch (e) { continue; }
        const act = f.action;
        for (const n of nodes) {
          if (!act) { if (!applied.has(n)) { applied.add(n); n.style.setProperty('display', 'none', 'important'); } }
          else if (act.type === 'remove') n.remove();
          else if (act.type === 'style') n.style.cssText += ';' + act.arg.replace(/;?\s*$/, '').split(';').map((d) => d + ' !important').join(';');
          else if (act.type === 'remove-attr') n.removeAttribute(act.arg);
          else if (act.type === 'remove-class') n.classList.remove(act.arg);
        }
      }
    };
    let procTimer = 0;
    function scheduleProcedural() {
      if (procTimer || !procedural.length) return;
      procTimer = setTimeout(() => { procTimer = 0; runProcedural(); }, doc.readyState === 'loading' ? 0 : 120);
    }

    // ---- ocultado genérico por clases e ids (como Brave: solo se piden los que aparecen)
    let generic = true;
    const seenC = new Set(), seenI = new Set();
    let qC = [], qI = [], flushTimer = 0;
    const collect = (el) => {
      const id = el.id;
      if (id && typeof id === 'string' && !seenI.has(id)) { seenI.add(id); qI.push(id); }
      const cl = el.classList;
      if (cl) for (let i = 0; i < cl.length; i++) { const c = cl[i]; if (!seenC.has(c)) { seenC.add(c); qC.push(c); } }
    };
    const flush = () => {
      flushTimer = 0;
      if (!generic || (!qC.length && !qI.length)) { qC = []; qI = []; return; }
      if (seenC.size + seenI.size > 20000) { generic = false; qC = []; qI = []; return; } // página que genera clases sin fin
      send({ t: 'cid', u: location.href, c: qC, i: qI });
      qC = []; qI = [];
    };
    const scan = (root) => {
      if (root.nodeType !== 1) return;
      collect(root);
      const list = root.querySelectorAll('[class],[id]');
      for (let i = 0; i < list.length; i++) collect(list[i]);
    };

    const observer = new MutationObserver((records) => {
      for (const r of records) {
        if (r.type === 'attributes') { if (generic) collect(r.target); }
        else for (const n of r.addedNodes) if (n.nodeType === 1) { if (generic) scan(n); if (dark.on) dark.queue(n); }
      }
      if (!flushTimer && (qC.length || qI.length)) flushTimer = setTimeout(flush, doc.readyState === 'loading' ? 20 : 60);
      scheduleProcedural();
    });
    observer.observe(doc, { childList: true, subtree: true, attributes: true, attributeFilter: ['class', 'id'] });

    wv && wv.addEventListener('message', (ev) => {
      const m = ev.data;
      if (!m || typeof m !== 'object') return;
      if (m.t === 'css') addGeneric(m.s);
      else if (m.t === 'init' && !full) applyCosmetic(m.c);
    });

    if (full) applyCosmetic(CFG.c);
    else if (host) send({ t: 'init', u: location.href });

    doc.addEventListener('DOMContentLoaded', () => { adopt(); if (doc.documentElement) scan(doc.documentElement); flush(); runProcedural(); }, { once: true });

    // ---- refuerzo para YouTube: si un anuncio llega a colarse, se silencia y se salta.
    if (/(^|\.)youtube(-nocookie)?\.com$/.test(host)) {
      sheet().replaceSync([
        'ytd-ad-slot-renderer', 'ytd-in-feed-ad-layout-renderer', 'ytd-promoted-sparkles-web-renderer',
        'ytd-display-ad-renderer', 'ytd-companion-slot-renderer', 'ytd-action-companion-ad-renderer',
        'ytd-banner-promo-renderer', 'ytd-statement-banner-renderer', 'ytd-player-legacy-desktop-watch-ads-renderer',
        '#player-ads', '#masthead-ad', '.ytp-ad-overlay-container', '.ytp-ad-image-overlay', '.ytp-featured-product',
        'ytd-rich-item-renderer:has(ytd-ad-slot-renderer)', 'ytd-rich-section-renderer:has(ytd-statement-banner-renderer)',
        'ytd-search-pyv-renderer', 'ytd-merch-shelf-renderer', 'ytm-promoted-sparkles-web-renderer',
        'ytd-enforcement-message-view-model', 'tp-yt-paper-dialog:has(ytd-enforcement-message-view-model)',
      ].join(',') + HIDE);
      const tick = () => {
        const p = doc.querySelector('#movie_player, .html5-video-player');
        if (!p) return;
        const v = p.querySelector('video');
        const ad = p.classList.contains('ad-showing') || p.classList.contains('ad-interrupting');
        if (ad && v) {
          if (!v.__pl) v.__pl = { m: v.muted, r: v.playbackRate };
          v.muted = true;
          try { v.playbackRate = 16; } catch (e) { }
          if (isFinite(v.duration) && v.duration > 0 && v.currentTime < v.duration - 0.25) v.currentTime = v.duration - 0.1;
          for (const b of p.querySelectorAll('.ytp-skip-ad-button,.ytp-ad-skip-button,.ytp-ad-skip-button-modern,.ytp-ad-skip-button-container button')) b.click();
        } else if (v && v.__pl) {
          v.muted = v.__pl.m; v.playbackRate = v.__pl.r || 1; delete v.__pl;
        }
      };
      setInterval(tick, 250);
    }
  }

  // ------------------------------------------------------------ clic central (abrir en segundo plano)
  doc.addEventListener('mousedown', (e) => { if (e.button === 1) send({ t: 'mid' }); }, true);

  // ------------------------------------------------------------ estilo propio del sitio (y mods)
  if (CFG.css && full) { try { sheet().replaceSync(CFG.css); } catch (e) { } }

  // ------------------------------------------------------------ gestos de ratón (botón derecho + trazo)
  if (CFG.g) {
    let pts = null, dirs = '', lx = 0, ly = 0, done = 0;
    doc.addEventListener('mousedown', (e) => { if (e.button === 2) { pts = 1; dirs = ''; lx = e.clientX; ly = e.clientY; } }, true);
    doc.addEventListener('mousemove', (e) => {
      if (!pts || !(e.buttons & 2)) return;
      const dx = e.clientX - lx, dy = e.clientY - ly;
      if (Math.abs(dx) < 30 && Math.abs(dy) < 30) return;
      const d = Math.abs(dx) > Math.abs(dy) ? (dx > 0 ? 'R' : 'L') : (dy > 0 ? 'D' : 'U');
      if (dirs[dirs.length - 1] !== d && dirs.length < 5) dirs += d;
      lx = e.clientX; ly = e.clientY;
    }, { capture: true, passive: true });
    doc.addEventListener('mouseup', (e) => {
      if (e.button !== 2 || !pts) return;
      pts = null;
      if (dirs) { done = Date.now(); send({ t: 'gesture', g: dirs }); }
    }, true);
    doc.addEventListener('contextmenu', (e) => { if (Date.now() - done < 400) { e.preventDefault(); e.stopImmediatePropagation(); } }, true);
  }

  // ------------------------------------------------------------ vista flotante: Alt+clic (o Mayús+clic) en un enlace
  if (CFG.gl && CFG.gl !== 'off') {
    doc.addEventListener('click', (e) => {
      if (e.button !== 0 || !(CFG.gl === 'shift' ? e.shiftKey : e.altKey) || e.ctrlKey) return;
      const a = e.target && e.target.closest && e.target.closest('a[href]');
      if (!a || !/^https?:/.test(a.href)) return;
      e.preventDefault(); e.stopImmediatePropagation();
      send({ t: 'glance', u: a.href });
    }, true);
  }

  // ------------------------------------------------------------ reproducción automática bloqueada en este sitio
  if (CFG.ap === false) {
    let lastInput = 0;
    const mark = () => { lastInput = Date.now(); };
    doc.addEventListener('pointerdown', mark, true);
    doc.addEventListener('keydown', mark, true);
    doc.addEventListener('play', (e) => {
      const v = e.target;
      if (v instanceof HTMLMediaElement && Date.now() - lastInput > 1500) { try { v.pause(); } catch (err) { } }
    }, true);
  }

  // ------------------------------------------------------------ color de la web y modo lectura (solo marco superior)
  if (isTop && full) {
    const once = (f) => { if (doc.readyState === 'loading') doc.addEventListener('DOMContentLoaded', f, { once: true }); else f(); };
    if (CFG.col) once(() => {
      const meta = [...doc.querySelectorAll('meta[name="theme-color"]')].find((m) => !m.media || matchMedia(m.media).matches);
      let hex = null;
      if (meta && meta.content) {
        const probe = doc.createElement('i');
        probe.style.color = meta.content; probe.style.display = 'none';
        (doc.body || doc.documentElement).appendChild(probe);
        const c = /rgba?\(([^)]+)\)/.exec(getComputedStyle(probe).color);
        probe.remove();
        if (c) { const p = c[1].split(/[\s,/]+/).map(parseFloat); if (p.length < 4 || p[3] > 0.5) hex = '#' + p.slice(0, 3).map((x) => Math.round(x).toString(16).padStart(2, '0')).join(''); }
      }
      send({ t: 'color', c: hex });
    });
    // ¿Hay un artículo? (prueba barata, en un momento de calma tras la carga)
    addEventListener('load', () => {
      const idle2 = window.requestIdleCallback || ((f) => setTimeout(f, 300));
      idle2(() => {
        let n = 0, chars = 0;
        const ps = doc.querySelectorAll('article p, main p, [itemprop="articleBody"] p, .post p, .entry-content p, p');
        for (let i = 0; i < ps.length && i < 400; i++) { const l = (ps[i].textContent || '').trim().length; if (l > 140) { n++; chars += l; } }
        if (n >= 4 && chars > 1800) send({ t: 'readerable', v: true });
      });
    }, { once: true });
  }

  // ------------------------------------------------------------ modo oscuro (solo marco superior)
  const dark = { on: false, queue() { } };
  if (isTop && /^https?:$/.test(location.protocol)) {
    const MEDIA = 'img:not(picture img),picture,video,canvas,embed,object,svg image,[data-pl-bg],' +
      'iframe[src*="youtube"],iframe[src*="vimeo"],iframe[src*="twitch"],iframe[src*="dailymotion"],iframe[src*="maps"]';
    const darkSheet = sheet();
    darkSheet.replaceSync(
      'html{filter:invert(.92) hue-rotate(180deg)!important;background:#fff!important;min-height:100%}\n' +
      MEDIA + '{filter:invert(1) hue-rotate(180deg)!important}\n' +
      '[data-pl-bg] :is(img,picture,video,canvas,[data-pl-bg]){filter:none!important}\n' +
      ':fullscreen,:fullscreen :is(img,video,canvas,picture,[data-pl-bg]){filter:none!important}\n' +
      'html{scrollbar-color:#6b6b6b #ececec}');
    darkSheet.disabled = true;
    const prelude = sheet();
    prelude.replaceSync('html{background:#18191d!important}');
    prelude.disabled = true;

    const rgb = (s) => {
      const m = /rgba?\(([^)]+)\)/.exec(s || '');
      if (!m) return null;
      const p = m[1].split(/[\s,/]+/).filter(Boolean).map(parseFloat);
      return { r: p[0], g: p[1], b: p[2], a: p.length > 3 ? p[3] : 1 };
    };
    const lum = (c) => (0.2126 * c.r + 0.7152 * c.g + 0.0722 * c.b) / 255;
    const opaque = (el) => { const c = rgb(getComputedStyle(el).backgroundColor); return c && c.a > 0.6 ? c : null; };
    const pageBg = () => {
      for (const el of [doc.body, doc.documentElement]) { const c = el && opaque(el); if (c) return c; }
      const cs = getComputedStyle(doc.documentElement).colorScheme || '';
      return /dark/.test(cs) ? { r: 20, g: 20, b: 20, a: 1 } : { r: 255, g: 255, b: 255, a: 1 };
    };
    // ¿La página es clara? Muestrea varios puntos de la ventana.
    const isLight = () => {
      if (!doc.body) return null;
      // Se mide la página tal cual es, sin los fondos que pone el propio modo oscuro.
      const was = [prelude.disabled, darkSheet.disabled];
      prelude.disabled = darkSheet.disabled = true;
      try { return measure(); } finally { [prelude.disabled, darkSheet.disabled] = was; }
    };
    const measure = () => {
      const W = innerWidth, H = innerHeight, base = pageBg();
      let light = 0, n = 0;
      for (const [x, y] of [[.5, .5], [.25, .3], [.75, .3], [.5, .85], [.12, .6], [.88, .6], [.5, .12]]) {
        let el = doc.elementFromPoint(W * x, H * y), c = null;
        for (; el && !c; el = el.parentElement) c = opaque(el);
        n++; if (lum(c || base) > 0.5) light++;
      }
      return light * 2 > n;
    };

    let bgIdx = 0, bgList = null;
    const markBg = (el) => {
      if (el.nodeType !== 1 || /^(IMG|VIDEO|CANVAS|PICTURE|IFRAME|SVG|SCRIPT|STYLE)$/.test(el.tagName)) return;
      const bi = getComputedStyle(el).backgroundImage;
      if (bi && bi !== 'none' && bi.indexOf('url(') >= 0 && el.offsetWidth > 24 && el.offsetHeight > 24) el.setAttribute('data-pl-bg', '');
    };
    const idle = window.requestIdleCallback || ((f) => setTimeout(() => f({ timeRemaining: () => 8 }), 50));
    const scanBgs = () => {
      bgList = doc.getElementsByTagName('*'); bgIdx = 0;
      const step = () => {
        const end = performance.now() + 8;
        for (; bgIdx < bgList.length && bgIdx < 5000 && performance.now() < end; bgIdx++) markBg(bgList[bgIdx]);
        if (bgIdx < bgList.length && bgIdx < 5000) idle(step);
      };
      idle(step);
    };
    let pend = [], pendTimer = 0;
    dark.queue = (n) => {
      if (pend.length < 300) pend.push(n);
      if (!pendTimer) pendTimer = setTimeout(() => {
        pendTimer = 0;
        const items = pend; pend = [];
        idle(() => { for (const n of items) { markBg(n); const all = n.getElementsByTagName ? n.getElementsByTagName('*') : []; for (let i = 0; i < all.length && i < 200; i++) markBg(all[i]); } });
      }, 300);
    };

    let enabled = CFG.dark, decided = false;
    const set = (invert) => {
      dark.on = invert;
      darkSheet.disabled = !invert;
      prelude.disabled = true;
      if (invert) scanBgs();
    };
    const decide = (final) => {
      if (!enabled) return;
      const l = isLight();
      if (l === null) return;
      if (!decided || final) { set(l); decided = true; }
    };
    if (enabled) {
      prelude.disabled = false; // evita el destello blanco mientras se decide
      doc.addEventListener('DOMContentLoaded', () => decide(false), { once: true });
      addEventListener('load', () => setTimeout(() => decide(true), 50), { once: true });
      if (doc.readyState !== 'loading') decide(false); // el script llegó con la página ya leída
      setTimeout(() => { if (!decided) decide(false); }, 2500);
    }
    wv && wv.addEventListener('message', (ev) => {
      const m = ev.data;
      if (!m || m.t !== 'dark') return;
      enabled = !!m.on;
      if (!enabled) { set(false); decided = false; }
      else decide(true);
    });
  }
})();
