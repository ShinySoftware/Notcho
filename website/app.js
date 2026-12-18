/* Notcho, the browser copy. Peek, panel and HUD modes, thirty tabs (Translation and Display new in 4.0, Post in 4.1, virtual displays in 4.2), the controls bar,
   the quick entry popup and Settings, plus the site's own animations at the bottom. */
(() => {
  'use strict';

  const $ = (s, r = document) => r.querySelector(s);
  const $$ = (s, r = document) => Array.from(r.querySelectorAll(s));
  const clamp = (v, a, b) => Math.min(b, Math.max(a, v));
  const rnd = (a, b) => a + Math.random() * (b - a);
  const esc = s => String(s).replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const uid = () => Math.random().toString(36).slice(2, 9);
  const reduced = matchMedia('(prefers-reduced-motion: reduce)').matches;
  // Christmas, in December by the visitor's own calendar; ?theme=xmas or ?theme=none tries it either way. Every bit of
  // the theme's CSS hangs off this one class on <html>, so the rest of the year the site is exactly as it was.
  const xmas = (() => {
    const theme = new URLSearchParams(location.search).get('theme');
    if (theme === 'xmas') return true;
    if (theme === 'none') return false;
    return new Date().getMonth() === 11;
  })();
  document.documentElement.classList.toggle('xmas', xmas);
  // The site's language (i18n.js): a phrase app.js builds itself, in French or Spanish when it's showing.
  const tx = s => (window.NotchoI18n ? window.NotchoI18n.t(s) : s);
  // Dates in the site's language; in English, the browser's own locale as before.
  // A block of HTML from the table by its text, as i18n.js finds the page's own blocks (a <br> counts as a space).
  const txHtml = html => { const key = html.replace(/<br\s*\/?>/g, ' ').replace(/<[^>]+>/g, '').replace(/\s+/g, ' ').trim(); const said = tx(key); return said === key ? html : said; };
  const siteLang = () => { const l = document.documentElement.lang || 'en'; return l === 'en' ? [] : l; };

  // The home page was once the whole site: an old link to a section that moved (index.html#releases, #deck, #works)
  // lands on the page that section is on now. The features' cards are still here.
  (() => {
    const id = decodeURIComponent(location.hash.slice(1));
    if (!id || document.body.dataset.page !== 'home' || document.getElementById(id) || !/^[\w-]+$/.test(id)) return;
    const MOVED = {
      releases: 'releases.html', deck: 'deck.html', phone: 'deck.html', power: 'docs/technology.html', shiny: 'docs/technology.html',
      headliners: 'features.html', 'share-show': 'features.html', works: 'features.html', plate: 'features.html', gallery: 'features.html', 'new-in-5': 'features.html'
    };
    const page = MOVED[id] || (/^v\d/.test(id) ? 'releases.html' : null);
    if (page) location.replace(page.startsWith('docs/') ? page : `${page}#${id}`);
  })();

  const store = {
    get(k, d) { try { const v = localStorage.getItem('notcho.' + k); return v ? JSON.parse(v) : d; } catch { return d; } },
    set(k, v) { try { localStorage.setItem('notcho.' + k, JSON.stringify(v)); } catch { /* storage unavailable */ } }
  };

  // ---------- icons (lucide's node data, rendered to strings) ----------
  const pascal = n => n.replace(/(^|-)([a-z0-9])/g, (_, __, c) => c.toUpperCase());
  function ic(name, cls = '') {
    const lib = window.lucide;
    const node = lib && lib.icons && lib.icons[pascal(name)];
    const kids = !node ? [] : node[0] === 'svg' ? node[2] || [] : node;
    const inner = kids.map(([t, a]) => `<${t} ${Object.entries(a).filter(([k]) => k !== 'key').map(([k, v]) => `${k}="${v}"`).join(' ')}/>`).join('');
    return `<svg class="${cls}" xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${inner}</svg>`;
  }
  const fillIcons = (root = document) => $$('[data-ic]', root).forEach(el => { el.innerHTML = ic(el.dataset.ic); });

  // ---------- time helpers ----------
  const pad = n => String(n).padStart(2, '0');
  const mss = s => { s = Math.max(0, Math.round(s)); return `${Math.floor(s / 60)}:${pad(s % 60)}`; };
  const clock = d => d.toLocaleTimeString(siteLang(), { hour: 'numeric', minute: '2-digit' });
  const stamp = d => `${d.getHours()}.${pad(d.getMinutes())}.${pad(d.getSeconds())}`;
  const sameDay = (a, b) => a.getFullYear() === b.getFullYear() && a.getMonth() === b.getMonth() && a.getDate() === b.getDate();
  const dayStart = d => new Date(d.getFullYear(), d.getMonth(), d.getDate());
  const addDays = (d, n) => new Date(d.getFullYear(), d.getMonth(), d.getDate() + n);
  function ago(t) {
    const s = (Date.now() - t) / 1000;
    if (s < 60) return tx('now');
    if (s < 3600) return `${Math.floor(s / 60)}m`;
    if (s < 86400) return `${Math.floor(s / 3600)}h`;
    return `${Math.floor(s / 86400)}d`;
  }
  function dayLabel(d) {
    const today = dayStart(new Date());
    if (sameDay(d, today)) return tx('Today');
    if (sameDay(d, addDays(today, 1))) return tx('Tomorrow');
    if (sameDay(d, addDays(today, -1))) return tx('Yesterday');
    return d.toLocaleDateString(siteLang(), { weekday: 'long' });
  }

  // ---------- toasts ----------
  function toast(msg, { icon = 'check', radar = false, ms = 2800 } = {}) {
    const el = document.createElement('div');
    el.className = 'toast';
    el.innerHTML = `${radar ? '<span class="radar"></span>' : ic(icon)}<span>${esc(msg)}</span>`;
    $('#toasts').appendChild(el);
    setTimeout(() => { el.classList.add('out'); setTimeout(() => el.remove(), 300); }, ms);
  }
  async function copyText(text) {
    try { await navigator.clipboard.writeText(text); return true; } catch { return false; }
  }

  // ---------- state ----------
  const TABS = [
    { id: 'media', icon: 'music', name: 'Now Playing', c: '#FF375F', side: 'l' },
    { id: 'deck', icon: 'layout-grid', name: 'NotchoDeck', c: '#FFC93C', side: 'l' },
    { id: 'weather', icon: 'cloud-sun', name: 'Weather', c: '#64D2FF', side: 'l' },
    { id: 'sports', icon: 'trophy', name: 'Sports', c: '#30D158', side: 'l' },
    { id: 'stocks', icon: 'trending-up', name: 'Stocks', c: '#30D158', side: 'l' },
    { id: 'news', icon: 'newspaper', name: 'News', c: '#FF453A', side: 'l' },
    { id: 'rss', icon: 'rss', name: 'RSS', c: '#FF9F0A', side: 'l' },
    { id: 'social', icon: 'messages-square', name: 'Social', c: '#1185FE', side: 'l' },
    { id: 'code', icon: 'code', name: 'Code', c: '#BF5AF2', side: 'l' },
    { id: 'tray', icon: 'inbox', name: 'File Tray', c: '#30D158', side: 'l' },
    { id: 'stats', icon: 'cpu', name: 'System', c: '#BF5AF2', side: 'l' },
    { id: 'processes', icon: 'layers', name: 'Processes', c: '#5E5CE6', side: 'l' },
    { id: 'capture', icon: 'scan', name: 'Capture', c: '#0A84FF', side: 'l' },
    { id: 'mirror', icon: 'square-user', name: 'Mirror', c: '#BF5AF2', side: 'l' },
    { id: 'notes', icon: 'audio-lines', name: 'Voice Notes', c: '#FF375F', side: 'r' },
    { id: 'tasks', icon: 'list-checks', name: 'Tasks', c: '#30D158', side: 'r' },
    { id: 'clipboard', icon: 'clipboard-list', name: 'Clipboard', c: '#64D2FF', side: 'r' },
    { id: 'calendar', icon: 'calendar-days', name: 'Calendar', c: '#FF453A', side: 'r' },
    { id: 'contacts', icon: 'contact', name: 'Contacts', c: '#0A84FF', side: 'r' },
    { id: 'timer', icon: 'timer', name: 'Timer', c: '#FF9F0A', side: 'r' },
    { id: 'awake', icon: 'coffee', name: 'Keep Awake', c: '#FFD60A', side: 'r' },
    { id: 'calculator', icon: 'calculator', name: 'Calculator', c: '#FF9F0A', side: 'r' },
    { id: 'units', icon: 'ruler', name: 'Units', c: '#64D2FF', side: 'r' },
    { id: 'converter', icon: 'refresh-cw', name: 'Converter', c: '#BF5AF2', side: 'r' },
    { id: 'passwords', icon: 'key-round', name: 'Passwords', c: '#FFD60A', side: 'r' },
    { id: 'share', icon: 'folder-up', name: 'Share', c: '#0A84FF', side: 'r' },
    { id: 'prompter', icon: 'align-left', name: 'Teleprompter', c: '#FFD60A', side: 'r' },
    { id: 'translation', icon: 'languages', name: 'Translation', c: '#64D2FF', side: 'r' },
    { id: 'post', icon: 'square-pen', name: 'Post', c: '#1185FE', side: 'r' },
    { id: 'display', icon: 'monitor', name: 'Display', c: '#0A84FF', side: 'r' }
  ];
  // New in 3.0: the strip holds your favourites (up to 14, full size); every other tab is in All tabs,
  // grouped as in the app; Off hides a tab everywhere.
  const MAX_FAVS = 14;
  const DEFAULT_FAVS = ['media', 'deck', 'weather', 'calendar', 'stats', 'tray', 'calculator', 'timer', 'share', 'passwords'];
  const TAB_GROUPS = [
    ['Now', ['media', 'deck', 'weather', 'calendar', 'sports', 'timer', 'awake']],
    ['Info', ['stocks', 'news', 'rss', 'social', 'code', 'contacts']],
    ['Tools', ['calculator', 'units', 'converter', 'passwords', 'prompter', 'translation', 'post']],
    ['Files', ['tray', 'share', 'clipboard', 'notes', 'tasks']],
    ['System', ['stats', 'processes', 'capture', 'mirror', 'display']]
  ];
  const tabById = id => TABS.find(t => t.id === id);
  function loadTabPrefs() {
    const known = id => TABS.some(t => t.id === id);
    const favs = store.get('favs', null);
    if (Array.isArray(favs)) return { favs: favs.filter(known).slice(0, MAX_FAVS), off: (store.get('off', []) || []).filter(known) };
    // From 2.x: the tabs that were on become favourites (as many as fit), the ones turned off stay off.
    const hidden = store.get('hidden', null);
    if (Array.isArray(hidden) && hidden.length) {
      const on = TABS.filter(t => !hidden.includes(t.id)).map(t => t.id);
      return { favs: on.slice(0, MAX_FAVS), off: hidden.filter(known) };
    }
    return { favs: DEFAULT_FAVS.slice(), off: [] };
  }
  function saveTabPrefs() { store.set('favs', S.favs); store.set('off', S.off); }

  let CAM_W = 180, WING_W = 104;
  const fitNotch = () => { const small = innerWidth < 640; CAM_W = small ? 80 : 180; WING_W = small ? 84 : 104; };
  fitNotch();

  const S = {
    mode: 'peek',
    tab: store.get('tab', 'media'),
    pinned: false,
    sticky: false,
    volume: 55,
    bright: 100,
    ...loadTabPrefs(),
    launcher: false,
    hoverDelay: store.get('hoverDelay', 150),
    unit: store.get('unit', 'auto'),
    hudVol: store.get('hudVol', true),
    hudBright: store.get('hudBright', true),
    ctlVol: store.get('ctlVol', true),
    ctlBright: store.get('ctlBright', true),
    opened: false,
    // New in 4.0: the strip along the bottom (the app's default) or the top, and a panel height of your own.
    stripBottom: store.get('stripBottom', true),
    panelH: store.get('panelH', 0)
  };
  if (!TABS.some(t => t.id === S.tab)) S.tab = 'media';

  const notch = $('#notch');
  const L = { peek: $('#peekLayer'), panel: $('#panelLayer'), hud: $('#hudLayer') };
  let view = null;      // the mounted tab view
  let hudTimer = 0;
  let dragActive = false;

  // ======================================================================
  //  MEDIA
  // ======================================================================
  const TRACKS = [
    { t: 'Glass Harbour', a: 'Lumen Tide', al: 'Night Ferries', d: 214, c: '#c084fc', art: ['#f472b6', '#7c3aed', '#22d3ee'], k: 'sun' },
    { t: 'Paper Satellites', a: 'Odd Weather', al: 'Low Orbit', d: 187, c: '#38bdf8', art: ['#7dd3fc', '#1e3a8a', '#0c4a6e'], k: 'rings' },
    { t: 'Copper Morning', a: 'The Finch Avenue', al: 'Kettle Songs', d: 243, c: '#fb923c', art: ['#fdba74', '#c2410c', '#451a03'], k: 'wave' },
    { t: 'Slow Static', a: 'Marlowe & the Sea', al: 'Signal / Noise', d: 198, c: '#4ade80', art: ['#86efac', '#065f46', '#022c22'], k: 'grid' }
  ];
  const M = { i: 0, pos: 47, playing: true };
  function artBg(tr) {
    const [a, b, c] = tr.art;
    if (tr.k === 'sun') return `radial-gradient(circle at 50% 62%, ${a} 0 21%, transparent 22%), radial-gradient(circle at 50% 62%, transparent 0 30%, ${a}55 31% 33%, transparent 34%), linear-gradient(165deg, ${b}, ${c})`;
    if (tr.k === 'rings') return `repeating-radial-gradient(circle at 28% 72%, ${a} 0 5%, ${b} 5% 10%, ${c} 10% 15%)`;
    if (tr.k === 'wave') return `repeating-linear-gradient(-28deg, ${a} 0 9%, ${b} 9% 18%, ${c} 18% 27%)`;
    return `conic-gradient(from 45deg at 50% 50%, ${a}, ${b}, ${c}, ${a})`;
  }
  const track = () => TRACKS[M.i];
  function mediaSkip(dir) {
    if (dir < 0 && M.pos > 3) { M.pos = 0; }
    else { M.i = (M.i + dir + TRACKS.length) % TRACKS.length; M.pos = 0; }
    onMediaChanged(true);
  }
  function onMediaChanged(swap) {
    renderPeek();
    if (S.mode === 'panel') {
      if (S.tab === 'media') refresh(swap);
      renderControls();
    }
  }
  function mediaTick() {
    if (!M.playing) return;
    M.pos += 1;
    if (M.pos >= track().d) { mediaSkip(1); return; }
    const fill = $('#mFill');
    if (fill) {
      fill.style.width = (M.pos / track().d * 100) + '%';
      $('#mPos').textContent = mss(M.pos);
      $('#mRem').textContent = '-' + mss(track().d - M.pos);
    }
  }
  const mediaView = {
    html() {
      const tr = track();
      return `<div class="media" style="--accent:${tr.c}">
        <div class="m-art${this.swap ? ' swap' : ''}" style="background:${artBg(tr)}"></div>
        <div class="grow">
          <div class="row"><div class="grow"><div class="m-title ell">${esc(tr.t)}</div><div class="m-sub ell">${esc(tr.a)} — ${esc(tr.al)}</div></div>
            <span class="p-bars ${M.playing ? 'on' : ''}" style="--accent:${tr.c}"><i></i><i></i><i></i><i></i></span></div>
          <div class="m-scrub"><span id="mPos" class="tnum">${mss(M.pos)}</span><div class="m-track" data-act="mScrub"><div class="m-fill" id="mFill" style="width:${M.pos / tr.d * 100}%"></div></div><span id="mRem" class="tnum">-${mss(tr.d - M.pos)}</span></div>
          <div class="m-btns">
            <button type="button" data-act="mPrev" aria-label="Previous">${ic('rewind')}</button>
            <button type="button" class="big" data-act="mPlay" aria-label="${M.playing ? 'Pause' : 'Play'}">${ic(M.playing ? 'pause' : 'play')}</button>
            <button type="button" data-act="mNext" aria-label="Next">${ic('fast-forward')}</button>
          </div>
        </div></div>`;
    }
  };

  // ======================================================================
  //  WEATHER
  // ======================================================================
  const PLACES = [
    { n: 'Whitby', lat: 43.88, lon: -78.94, here: true, base: 6 },
    { n: 'Toronto', lat: 43.65, lon: -79.38, base: 7 },
    { n: 'London', lat: 51.51, lon: -0.13, base: 10 },
    { n: 'Tokyo', lat: 35.68, lon: 139.69, base: 14 }
  ];
  const W = { i: 0, data: {}, loading: {} };
  const useF = () => S.unit === 'f' || (S.unit === 'auto' && /^en-US$/i.test(navigator.language || ''));
  const deg = c => Math.round(useF() ? c * 9 / 5 + 32 : c) + '°';
  function wCode(code, day) {
    if (code === 0) return day ? { i: 'sun', l: 'Clear', y: true } : { i: 'moon-star', l: 'Clear' };
    if (code <= 2) return day ? { i: 'cloud-sun', l: 'Partly cloudy' } : { i: 'cloud-moon', l: 'Partly cloudy' };
    if (code === 3) return { i: 'cloud', l: 'Cloudy' };
    if (code <= 48) return { i: 'cloud-fog', l: 'Fog' };
    if (code <= 57) return { i: 'cloud-drizzle', l: 'Drizzle' };
    if (code <= 67 || (code >= 80 && code <= 82)) return { i: 'cloud-rain', l: 'Rain' };
    if (code <= 86) return { i: 'cloud-snow', l: 'Snow' };
    return { i: 'cloud-lightning', l: 'Thunderstorm' };
  }
  function sky(code, day) {
    if (!day) return 'linear-gradient(110deg,#1e2a5e,#121838 48%,#1c1c1e)';
    if (code <= 1) return 'linear-gradient(110deg,#2f6fd6,#21468f 46%,#1c1c1e)';
    if (code <= 3) return 'linear-gradient(110deg,#4e6688,#2b3a52 46%,#1c1c1e)';
    return 'linear-gradient(110deg,#3d5277,#253247 46%,#1c1c1e)';
  }
  const STOPS = [[-15, [94, 92, 230]], [-5, [100, 210, 255]], [5, [90, 200, 250]], [12, [99, 230, 160]], [20, [255, 214, 10]], [27, [255, 159, 10]], [35, [255, 69, 58]]];
  function tempColor(c) {
    const i = STOPS.findIndex(s => s[0] >= c);
    if (i <= 0) return `rgb(${STOPS[i < 0 ? STOPS.length - 1 : 0][1]})`;
    const [t0, c0] = STOPS[i - 1], [t1, c1] = STOPS[i];
    const f = (c - t0) / (t1 - t0);
    return `rgb(${c0.map((v, k) => Math.round(v + (c1[k] - v) * f))})`;
  }
  function seeded(seed) { let s = seed; return () => { s = (s * 9301 + 49297) % 233280; return s / 233280; }; }
  function fakeWeather(p) {
    const r = seeded(p.n.length * 977 + new Date().getDate());
    const now = new Date();
    const codes = [0, 1, 2, 3, 3, 61, 2, 0];
    const hours = Array.from({ length: 12 }, (_, k) => {
      const d = new Date(now.getTime() + k * 3600e3);
      const h = d.getHours();
      const t = p.base + 5 * Math.sin((h - 9) / 24 * Math.PI * 2) + r() * 1.5;
      return { h: k === 0 ? 'Now' : d.toLocaleTimeString(siteLang(), { hour: 'numeric' }).replace(' ', ''), t, code: codes[Math.floor(r() * codes.length)], day: h >= 7 && h < 18 };
    });
    const days = Array.from({ length: 7 }, (_, k) => {
      const lo = p.base - 4 + r() * 5, hi = lo + 5 + r() * 6;
      return { d: k === 0 ? 'Today' : addDays(now, k).toLocaleDateString(siteLang(), { weekday: 'short' }), lo, hi, code: codes[Math.floor(r() * codes.length)] };
    });
    days[0].lo = Math.min(days[0].lo, hours[0].t - 1); days[0].hi = Math.max(days[0].hi, hours[0].t + 1);
    return { now: { t: hours[0].t, code: hours[0].code, day: hours[0].day }, hours, days, live: false };
  }
  async function loadWeather(i) {
    const p = PLACES[i];
    if (W.data[p.n] || W.loading[p.n]) return;
    W.loading[p.n] = true;
    W.data[p.n] = fakeWeather(p);
    try {
      const url = `https://api.open-meteo.com/v1/forecast?latitude=${p.lat}&longitude=${p.lon}&current=temperature_2m,weather_code,is_day&hourly=temperature_2m,weather_code,is_day&daily=weather_code,temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=7`;
      const res = await fetch(url);
      const j = await res.json();
      const nowKey = j.current.time.slice(0, 13);
      const start = Math.max(0, j.hourly.time.findIndex(t => t.slice(0, 13) === nowKey));
      const hours = Array.from({ length: 12 }, (_, k) => {
        const idx = start + k;
        const hr = Number(j.hourly.time[idx].slice(11, 13));
        const label = k === 0 ? 'Now' : siteLang().length ? new Date(2000, 0, 1, hr).toLocaleTimeString(siteLang(), { hour: 'numeric' }).replace(' ', '') : `${hr % 12 || 12}${hr < 12 ? 'AM' : 'PM'}`;
        return { h: label, t: k === 0 ? j.current.temperature_2m : j.hourly.temperature_2m[idx], code: k === 0 ? j.current.weather_code : j.hourly.weather_code[idx], day: !!(k === 0 ? j.current.is_day : j.hourly.is_day[idx]) };
      });
      const days = j.daily.time.map((t, k) => ({
        d: k === 0 ? 'Today' : new Date(t + 'T12:00').toLocaleDateString(siteLang(), { weekday: 'short' }),
        lo: j.daily.temperature_2m_min[k], hi: j.daily.temperature_2m_max[k], code: j.daily.weather_code[k]
      }));
      W.data[p.n] = { now: { t: j.current.temperature_2m, code: j.current.weather_code, day: !!j.current.is_day }, hours, days, live: true };
    } catch { /* offline or blocked: keep the sample forecast */ }
    W.loading[p.n] = false;
    if (i === 0) renderPeek();
    if (S.mode === 'panel' && S.tab === 'weather' && W.i === i) refresh();
  }
  const weatherView = {
    html() {
      const p = PLACES[W.i];
      const w = W.data[p.n] || fakeWeather(p);
      const cur = wCode(w.now.code, w.now.day);
      const min = Math.min(...w.days.map(d => d.lo)), max = Math.max(...w.days.map(d => d.hi));
      const span = Math.max(1, max - min);
      const days = w.days.map((d, k) => {
        const c = wCode(d.code, true);
        const left = (d.lo - min) / span * 100, width = (d.hi - d.lo) / span * 100;
        const dot = k === 0 ? `<em style="left:${(clamp(w.now.t, d.lo, d.hi) - min) / span * 100}%"></em>` : '';
        return `<div class="w-day"><span>${d.d}</span><span style="color:${c.y ? 'var(--n-yellow)' : '#fff'};display:flex">${ic(c.i)}</span><span class="lo tnum">${deg(d.lo)}</span>
          <span class="w-bar"><i style="left:${left}%;width:${width}%;--a:${tempColor(d.lo)};--b:${tempColor(d.hi)};animation-delay:${k * 50}ms"></i>${dot}</span><span class="hi tnum">${deg(d.hi)}</span></div>`;
      }).join('');
      const hours = w.hours.map(h => {
        const c = wCode(h.code, h.day);
        return `<div><span>${h.h}</span><i style="color:${c.y ? 'var(--n-yellow)' : '#fff'}">${ic(c.i)}</i><b class="tnum">${deg(h.t)}</b></div>`;
      }).join('');
      return `<div class="w-now" style="--sky:${sky(w.now.code, w.now.day)}">
          <div class="w-head">
            <div>
              <div class="w-place">${p.here ? ic('navigation') : ''}${esc(p.n)}
                <span class="w-nav"><button class="n-icon" type="button" data-act="wPrev" aria-label="Previous place">${ic('chevron-left')}</button><button class="n-icon" type="button" data-act="wNext" aria-label="Next place">${ic('chevron-right')}</button></span></div>
              <div class="w-cond"><span style="color:${cur.y ? 'var(--n-yellow)' : '#fff'};display:flex">${ic(cur.i)}</span>${cur.l}</div>
            </div>
            <div><button class="w-temp tnum" type="button" data-act="wUnit" title="Switch °C and °F">${deg(w.now.t)}</button><div class="w-hl tnum">H:${deg(w.days[0].hi)}  L:${deg(w.days[0].lo)}</div></div>
          </div>
          <div class="w-hours">${hours}</div>
        </div>
        <div class="n-card w-days"><div class="n-cap">7-day forecast</div>${days}
          <div class="w-src">${w.live ? 'Live from Open-Meteo' : 'Sample forecast (live data from Open-Meteo when it can be reached)'}</div></div>`;
    },
    mount() { loadWeather(W.i); }
  };

  // ======================================================================
  //  SPORTS
  // ======================================================================
  // Made-up teams with initials for logos: the app shows the real ones, from ESPN.
  const TEAMS = {
    SAL: { n: 'Salsa City Peppers', s: 'Peppers', c: '#ff453a', r: '14-5-2' },
    GUA: { n: 'Guac Valley Avocados', s: 'Avocados', c: '#30d158', r: '12-6-3' },
    QUE: { n: 'Queso Bay Melts', s: 'Melts', c: '#ffd60a', r: '11-8-1' },
    JAL: { n: 'Jalapeño Heights', s: 'Heights', c: '#63e6a0', r: '9-9-2' },
    CHP: { n: 'Chipotle Smoke', s: 'Smoke', c: '#ff9f0a', r: '8-10-3' },
    TOR: { n: 'Tortilla Flats FC', s: 'Flats', c: '#e8c07a', r: '7-2-1' },
    PIC: { n: 'Pico Harbour', s: 'Harbour', c: '#64d2ff', r: '6-3-1' },
    CRE: { n: 'Crema Rovers', s: 'Rovers', c: '#bf5af2', r: '5-4-1' },
    NAC: { n: 'Nacho Libre Luchadores', s: 'Luchadores', c: '#ff375f', r: '15-4' },
    CHU: { n: 'Churro Town Twisters', s: 'Twisters', c: '#ff9f0a', r: '12-6' }
  };
  const SP = { filter: 'mine', page: 'scores', game: null, mine: ['SAL', 'TOR'] };
  const SP_GAMES = [
    { id: 1, lg: 'hockey', a: 'GUA', h: 'SAL', as: 2, hs: 3, st: 'live', clock: '3rd 6:41', tv: 'Nacho TV', per: [[1, 1, 0], [0, 2, 1]],
      stats: [['Shots', 24, 31], ['Power Play %', 33.3, 50], ['Faceoff %', 46.2, 53.8], ['Hits', 21, 17], ['Blocked Shots', 9, 14]],
      lead: [['Goals', 'M. Verde 2', 'R. Rojo 1'], ['Assists', 'A. Lima 1', 'D. Fuego 2']] },
    { id: 2, lg: 'hockey', a: 'QUE', h: 'JAL', as: 4, hs: 1, st: 'final', clock: 'Final', per: [[2, 1, 1], [0, 1, 0]],
      stats: [['Shots', 35, 22], ['Power Play %', 50, 0], ['Faceoff %', 55, 45], ['Hits', 18, 25]],
      lead: [['Goals', 'Q. Blanco 2', 'J. Picante 1']] },
    { id: 3, lg: 'hockey', a: 'CHP', h: 'GUA', st: 'pre', time: '7:00 PM', tv: 'Fixins+' },
    { id: 4, lg: 'soccer', a: 'PIC', h: 'TOR', as: 1, hs: 1, st: 'live', clock: "67'", tv: 'Queso Sports', per: [[1, 0], [0, 1]],
      stats: [['Possession %', 44, 56], ['Shots', 9, 14], ['Shots on Target', 3, 6], ['Corners', 4, 7], ['Fouls', 11, 8]],
      lead: [['Goals', 'P. Mar 1', 'T. Maiz 1']] },
    { id: 5, lg: 'soccer', a: 'CRE', h: 'PIC', st: 'pre', time: '2:30 PM', tv: 'Queso Sports' },
    { id: 6, lg: 'hoops', a: 'CHU', h: 'NAC', as: 98, hs: 104, st: 'final', clock: 'Final/OT', per: [[24, 22, 27, 21, 4], [20, 30, 22, 22, 10]],
      stats: [['Field Goal %', 44, 49], ['3-Point %', 31, 38], ['Rebounds', 41, 47], ['Assists', 22, 27], ['Turnovers', 15, 11]],
      lead: [['Points', 'C. Azucar 31', 'N. Queso 28'], ['Rebounds', 'C. Canela 12', 'N. Libre 14']] }
  ];
  const SP_LEAGUES = [['hockey', 'Hockey'], ['soccer', 'Soccer'], ['hoops', 'Hoops']];
  const SP_TABLES = {
    hockey: { cols: ['GP', 'W', 'L', 'OTL', 'PTS'], rows: [['SAL', 21, 14, 5, 2, 30], ['GUA', 21, 12, 6, 3, 27], ['QUE', 20, 11, 8, 1, 23], ['JAL', 20, 9, 9, 2, 20], ['CHP', 21, 8, 10, 3, 19]] },
    soccer: { cols: ['GP', 'W', 'D', 'L', 'PTS'], rows: [['TOR', 10, 7, 1, 2, 22], ['PIC', 10, 6, 1, 3, 19], ['CRE', 10, 5, 1, 4, 16]] },
    hoops: { cols: ['W', 'L', 'PCT', 'STRK'], rows: [['NAC', 15, 4, '.789', 'W3'], ['CHU', 12, 6, '.667', 'L1']] }
  };
  const spLogo = (k, size = 26) => `<span class="sp-logo" style="--c:${TEAMS[k].c};--z:${size}px">${k[0]}</span>`;
  // The state of play: a red clock while it's on, the final, or the start time and the network.
  const spMid = g => g.st === 'live' ? `<span class="sp-live"><i></i>${esc(g.clock)}</span><small>${esc(g.tv || '')}</small>`
    : g.st === 'final' ? `<span class="n-sec">${esc(g.clock)}</span>` : `<span>${esc(g.time)}</span><small>${esc(g.tv || '')}</small>`;
  function spCard(g) {
    const pre = g.st === 'pre', fin = g.st === 'final';
    const score = (mine, other, k) => pre ? `<span class="sp-rec">${TEAMS[k].r}</span>` : `<b class="tnum${fin && mine < other ? ' lost' : ''}">${mine}</b>`;
    const mid = spMid(g);
    return `<button class="sp-card" type="button" data-act="spGame" data-id="${g.id}">
      <span class="sp-team">${spLogo(g.a)}<small>${g.a}</small></span>${score(g.as, g.hs, g.a)}
      <span class="sp-mid">${mid}</span>${score(g.hs, g.as, g.h)}<span class="sp-team">${spLogo(g.h)}<small>${g.h}</small></span></button>`;
  }
  function spGamePage(g) {
    const pre = g.st === 'pre';
    const side = k => `<span class="sp-side">${spLogo(k, 44)}<b>${TEAMS[k].s}</b><small>${TEAMS[k].r}</small></span>`;
    const big = (m, o) => `<b class="sp-big tnum${g.st === 'final' && m < o ? ' lost' : ''}">${pre ? '' : m}</b>`;
    let html = `<div class="sp-head" style="--c:${TEAMS[g.h].c}">${side(g.a)}${big(g.as, g.hs)}<span class="sp-mid">${spMid(g)}</span>${big(g.hs, g.as)}${side(g.h)}</div>`;
    if (pre) return html + `<div class="n-card n-sec">Team stats show here once it starts.</div>`;
    const labels = g.lg === 'soccer' ? ['1H', '2H'] : g.per[0].map((_, i) => g.lg === 'hockey' && i > 2 ? 'OT' : g.lg === 'hoops' && i > 3 ? 'OT' : i + 1);
    const line = (k, p, t) => `<span>${k}</span>${p.map(v => `<span class="n-sec">${v}</span>`).join('')}<b>${t}</b>`;
    html += `<div class="n-card sp-line" style="--n:${labels.length}"><span></span>${labels.map(l => `<span class="n-ter">${l}</span>`).join('')}<span class="n-ter">T</span>${line(g.a, g.per[0], g.as)}${line(g.h, g.per[1], g.hs)}</div>`;
    const bars = g.stats.map(([l, a, h]) => {
      const sh = a / (a + h) * 100;
      return `<div class="sp-stat"><b class="${a >= h ? '' : 'n-sec'}">${a}</b><span class="n-sec">${l}</span><b class="${h >= a ? '' : 'n-sec'}">${h}</b>
        <i style="--s:${sh}%;--a:${TEAMS[g.a].c};--h:${TEAMS[g.h].c};--ao:${a >= h ? 1 : .45};--ho:${h >= a ? 1 : .45}"></i></div>`;
    }).join('');
    const leads = g.lead.map(([c, a, h]) => `<div class="sp-lead"><b>${a}</b><span class="n-sec">${c}</span><b>${h}</b></div>`).join('');
    return html + `<div class="n-card stack"><div class="sp-stats-head">${spLogo(g.a, 18)}<span class="n-cap">Team stats</span>${spLogo(g.h, 18)}</div>${bars}</div>
      <div class="n-card stack"><div class="n-cap" style="text-align:center">Leaders</div>${leads}</div>`;
  }
  const sportsView = {
    html() {
      if (SP.page === 'game') {
        const g = SP_GAMES.find(x => x.id === SP.game);
        return `<div class="stack"><div class="row"><button class="n-icon" type="button" data-act="spBack" aria-label="Back">${ic('chevron-left')}</button><b>${tx('{0} at {1}').replace('{0}', TEAMS[g.a].s).replace('{1}', TEAMS[g.h].s)}</b></div>${spGamePage(g)}</div>`;
      }
      const chip = (id, label, icon) => `<button class="sp-chip${SP.filter === id ? ' on' : ''}" type="button" data-act="spFilter" data-id="${id}">${icon ? ic(icon) : ''}${label}</button>`;
      const head = `<div class="sp-top"><div class="row" style="gap:6px">${chip('mine', 'My Teams', 'star')}${SP_LEAGUES.map(([id, l]) => chip(id, l)).join('')}</div>
        <span class="sp-seg"><button class="n-icon${SP.page === 'scores' ? ' on' : ''}" type="button" data-act="spPage" data-id="scores" aria-label="Scores">${ic('trophy')}</button><button class="n-icon${SP.page === 'standings' ? ' on' : ''}" type="button" data-act="spPage" data-id="standings" aria-label="Standings">${ic('list-ordered')}</button></span></div>`;
      if (SP.page === 'standings') {
        const lg = SP.filter === 'mine' ? 'hockey' : SP.filter;
        const t = SP_TABLES[lg];
        const rows = t.rows.map(([k, ...v], i) => `<div class="sp-row${SP.mine.includes(k) ? ' fav' : ''}" style="--n:${t.cols.length}"><span class="n-ter">${i + 1}</span>${spLogo(k, 16)}<span class="ell">${TEAMS[k].s}</span>${v.map(x => `<span>${x}</span>`).join('')}</div>`).join('');
        return `<div class="stack">${head}<div class="n-card"><div class="sp-row n-cap" style="--n:${t.cols.length}"><span></span><span></span><span>${SP_LEAGUES.find(l => l[0] === lg)[1]}</span>${t.cols.map(c => `<span>${c}</span>`).join('')}</div>${rows}</div></div>`;
      }
      const games = SP_GAMES.filter(g => SP.filter === 'mine' ? SP.mine.includes(g.a) || SP.mine.includes(g.h) : g.lg === SP.filter);
      const today = new Date().toLocaleDateString(siteLang(), { month: 'short', day: 'numeric' });
      return `<div class="stack">${head}<div class="sp-day"><button class="n-icon" type="button" data-act="spDay" aria-label="Previous day">${ic('chevron-left')}</button><b>Today <span class="n-ter">${today}</span></b><button class="n-icon" type="button" data-act="spDay" aria-label="Next day">${ic('chevron-right')}</button></div>
        <div class="sp-grid">${games.map(spCard).join('')}</div></div>`;
    }
  };

  // ======================================================================
  //  NEWS + RSS
  //  Made-up networks and headlines: the real tab reads the networks you pick (CBC, BBC, Fox News…).
  // ======================================================================
  const min = n => Date.now() - n * 60e3;
  const NW_SOURCES = { nacho: ['Nacho Daily', '#ff453a'], salsa: ['Salsa Times', '#64d2ff'], queso: ['Queso Wire', '#ffd60a'] };
  const NW_STORIES = {
    top: [
      ['queso', 'City council votes to make Taco Tuesday a civic holiday', 'The motion passed 9 to 2 after a lengthy debate over whether Wednesday deserved a turn.', 4],
      ['nacho', 'Record crowds line up for the first guacamole of the season', 'Growers say the avocado harvest is the best in a decade, and the lines agree.', 18],
      ['salsa', 'Hot sauce shortage eases as new peppers reach shelves', 'Restaurants that rationed their bottles all summer can finally stop counting drops.', 41],
      ['queso', 'Local band plays a three-hour set entirely in kazoo', 'Fans called it brave. Neighbours called it something else.', 66],
      ['nacho', 'Study finds snacks taste better when shared, surprising nobody', 'Researchers say the effect doubles when the snack is nachos.', 130]
    ],
    world: [
      ['salsa', 'Summit agrees on a standard size for tortilla chips', 'Delegates spent two days on the question of the perfect scoop.', 9],
      ['nacho', 'Festival of chillies draws visitors from forty countries', 'The hottest pepper on show was handled with tongs and great respect.', 37],
      ['queso', 'Cheese exports climb for the fifth straight month', 'Analysts credit a global craving for anything that melts.', 92]
    ],
    tech: [
      ['salsa', 'New laptops put a live panel around the camera', 'The notch, once a nuisance, is quietly becoming the busiest pixels on the screen.', 12],
      ['queso', 'Phone makers race to put more cheese in the camera bump', 'Not literally. Probably.', 75]
    ]
  };
  const NW = { filter: 'top' };
  const RSS_FEEDS = [['chips', 'The Chip Blog'], ['dip', 'Dip of the Day']];
  const RSS_STORIES = [
    ['dip', 'Seven-layer dip, ranked layer by layer', 'Beans make a strong showing. Olives remain divisive.', 25],
    ['chips', 'Why the corner chip is always the best chip', 'More crunch, more seasoning, more joy. A short essay.', 180],
    ['dip', 'Is queso a dip or a lifestyle?', 'We asked around. Nobody wanted to answer.', 300],
    ['chips', 'Baked or fried: an honest taste test', 'Spoiler: we ate both bowls before taking notes.', 1440]
  ];
  const RS = { filter: 'all' };
  function feedRow(source, color, t, summary, minsAgo) {
    return `<div class="list-row nw-row"><div class="grow"><div class="nw-meta"><b style="color:${color}">${esc(source)}</b><span>${tx('{0} ago').replace('{0}', ago(min(minsAgo)))}</span></div>
      <div class="nw-title">${esc(t)}</div><div class="nw-sum ell">${esc(summary)}</div></div></div>`;
  }
  const feedChip = (act, cur, id, label) => `<button class="sp-chip${cur === id ? ' on' : ''}" type="button" data-act="${act}" data-id="${id}">${label}</button>`;
  const feedFoot = '<p class="n-ter" style="margin:8px 2px 0;font-size:12px">In the app, a click opens the story in your browser.</p>';
  const newsView = {
    html() {
      const chips = [['top', 'Top Stories'], ['world', 'World'], ['tech', 'Technology']].map(([id, l]) => feedChip('nwFilter', NW.filter, id, l)).join('');
      const rows = NW_STORIES[NW.filter].map(([src, t, sum, m]) => feedRow(NW_SOURCES[src][0], NW_SOURCES[src][1], t, sum, m)).join('');
      return `<div class="row" style="gap:6px;margin-bottom:10px">${chips}</div><div class="n-card nw-list">${rows}</div>${feedFoot}`;
    }
  };
  const rssView = {
    html() {
      const chips = [['all', 'All'], ...RSS_FEEDS].map(([id, l]) => feedChip('rsFilter', RS.filter, id, l)).join('');
      const rows = RSS_STORIES.filter(([f]) => RS.filter === 'all' || RS.filter === f)
        .map(([f, t, sum, m]) => feedRow(RSS_FEEDS.find(x => x[0] === f)[1], '#ff9f0a', t, sum, m)).join('');
      return `<div class="row" style="gap:6px;margin-bottom:10px">${chips}</div><div class="n-card nw-list">${rows}</div>${feedFoot}`;
    }
  };

  // ======================================================================
  //  SOCIAL
  // ======================================================================
  // Bluesky and X accounts, filed under categories of your own. Made-up accounts, like everything here.
  const SO_POSTS = [
    ['Tech', 'bsky', 'Salsa Labs', 'salsa.dev', 'Shipped: the notch now shows your CI builds. Green checkmarks taste better than they look.', 8, [12, 30, 214], '#1185FE'],
    ['Friends', 'bsky', 'Carmen Queso', 'carmen.bsky.social', 'Made the seven-layer dip. Ate the seven layers. Regret nothing.', 41, [4, 2, 58], '#FF9F0A'],
    ['Tech', 'x', 'Jalapeño Weekly', 'jalapenoweekly', 'Hot take: the best widget is the one you never have to open. Hover and go.', 95, [33, 120, 870], '#8E8E93', 'Salsa Labs'],
    ['Friends', 'bsky', 'Diego Nacho', 'diego.bsky.social', 'Who left one chip in the bag? Show yourself.', 180, [21, 6, 140], '#30D158'],
    ['Tech', 'bsky', 'Guac Ops', 'guac.ops', 'Postmortem: the avocado shortage was a caching bug. It was always a caching bug.', 420, [9, 44, 380], '#BF5AF2']
  ];
  const SO = { filter: 'all' };
  const socialView = {
    html() {
      const chips = [['all', 'All'], ['Tech', 'Tech'], ['Friends', 'Friends']].map(([id, l]) => feedChip('soFilter', SO.filter, id, l)).join('');
      const rows = SO_POSTS.filter(p => SO.filter === 'all' || p[0] === SO.filter).map(([, net, who, handle, text, m, [re, rp, lk], c, by]) =>
        `<div class="list-row so-row"><span class="so-av" style="--c:${c}">${esc(who[0])}</span><div class="grow">
          ${by ? `<div class="so-by">${ic('repeat-2')}${tx('Reposted by {0}').replace('{0}', esc(by))}</div>` : ''}
          <div class="so-meta"><b>${esc(who)}</b><span>@${esc(handle)} · ${ago(min(m))}${net === 'x' ? ' · X' : ''}</span></div>
          <div class="so-text">${esc(text)}</div>
          <div class="so-stats"><span>${ic('message-circle')}${re}</span><span>${ic('repeat-2')}${rp}</span><span>${ic('heart')}${lk}</span></div></div></div>`).join('');
      return `<div class="row" style="gap:6px;margin-bottom:10px">${chips}</div><div class="n-card nw-list">${rows}</div>
        <p class="n-ter" style="margin:8px 2px 0;font-size:12px">In the app, a click opens the post. Bluesky needs no account; X needs your own API token.</p>`;
    }
  };

  // ======================================================================
  //  CODE
  // ======================================================================
  // GitHub, GitLab, Azure DevOps and Gitea accounts: open issues, pull requests and CI builds.
  const CD_ITEMS = {
    issues: [
      ['shinysalsa', 'GitHub', 'shinysalsa/dip', '#212', 'Queso solidifies when left in the notch overnight', 'carmen', 25, 4, [['bug', '#F85149']]],
      ['nacho-group', 'GitLab', 'nacho-group/chips', '#87', 'Corner chips should be sorted first', 'diego', 180, 2, [['enhancement', '#6E49CB']]],
      ['shinysalsa', 'GitHub', 'shinysalsa/hat', '#14', 'Sombrero brim clips the menu bar on small screens', 'guac', 1440, 7, [['ui', '#0A84FF']]]
    ],
    prs: [
      ['shinysalsa', 'GitHub', 'shinysalsa/dip', '#218', 'Keep the queso warm with a background job', 'salsa', 12, 3, [['feature', '#3FB950']]],
      ['nacho-group', 'GitLab', 'nacho-group/chips', '!42', 'Draft: extra-crunchy mode', 'diego', 95, 0, [], true],
      ['shinysalsa', 'GitHub', 'shinysalsa/hat', '#16', 'Fold the brim when the notch is closed', 'carmen', 300, 5, []]
    ]
  };
  const CD_BUILDS = [
    ['shinysalsa', 'GitHub', 'shinysalsa/dip', 'main', 'Build', 'Keep the queso warm', 'running', 3, null, 'salsa'],
    ['shinysalsa', 'GitHub', 'shinysalsa/hat', 'main', 'Release', 'v2.1.0', 'ok', 40, '6m 12s', 'carmen'],
    ['nacho-group', 'GitLab', 'nacho-group/chips', 'extra-crunchy', 'Pipeline', '#1182 · merge request', 'fail', 96, '2m 48s', 'diego'],
    ['shinysalsa', 'GitHub', 'shinysalsa/dip', 'main', 'Build', 'Fix the cheese pull', 'ok', 200, '4m 03s', 'guac'],
    ['nacho-group', 'GitLab', 'nacho-group/chips', 'main', 'Pipeline', '#1181 · push', 'cancel', 420, '0m 37s', 'diego']
  ];
  const CD = { filter: 'all', view: 'prs' };
  const CD_STATE = { ok: ['circle-check', '#3FB950', 'Succeeded'], fail: ['circle-x', '#F85149', 'Failed'], running: ['refresh-cw', '#D29922', 'Running'], cancel: ['circle-minus', '#8B949E', 'Cancelled'] };
  const codeView = {
    html() {
      const chips = [['all', 'All'], ['shinysalsa', 'shinysalsa'], ['nacho-group', 'nacho-group']].map(([id, l]) => feedChip('cdFilter', CD.filter, id, l)).join('');
      const views = [['issues', 'Issues'], ['prs', 'PRs'], ['builds', 'Builds']].map(([id, l]) => `<button class="sp-chip cd-view${CD.view === id ? ' on' : ''}" type="button" data-act="cdView" data-id="${id}">${l}</button>`).join('');
      const mine = r => CD.filter === 'all' || r[0] === CD.filter;
      const rows = CD.view === 'builds'
        ? CD_BUILDS.filter(mine).map(([, prov, repo, branch, name, title, st, m, took, who]) => {
            const [icon, c, word] = CD_STATE[st];
            return `<div class="list-row cd-row"><span class="cd-ic" style="color:${c}">${ic(icon)}</span><div class="grow">
              <div class="nw-meta"><b style="color:var(--n-purple,#BF5AF2)">${prov}</b><b>${esc(repo)}</b><span style="color:#64D2FF">${esc(branch)}</span><span>${ago(min(m))}</span></div>
              <div class="nw-title">${esc(name)} · ${esc(title)}</div>
              <div class="nw-sum" style="color:${st === 'fail' ? c : ''}">${[tx(word), took, who].filter(Boolean).join(' · ')}</div></div></div>`;
          }).join('')
        : CD_ITEMS[CD.view].filter(mine).map(([, prov, repo, num, title, who, m, comments, labels, draft]) => `<div class="list-row cd-row">
            <span class="cd-ic" style="color:${draft ? '#8B949E' : '#3FB950'}">${ic(CD.view === 'prs' ? 'git-pull-request' : 'circle-dot')}</span><div class="grow">
            <div class="nw-meta"><b style="color:var(--n-purple,#BF5AF2)">${prov}</b><b>${esc(repo)} ${esc(num)}</b><span>${ago(min(m))}</span>${draft ? '<b style="color:#8B949E">Draft</b>' : ''}</div>
            <div class="nw-title">${esc(title)}</div>
            <div class="nw-meta">${esc(who)}${comments ? `<span class="cd-c">${ic('message-circle')}${comments}</span>` : ''}${labels.map(([l, c]) => `<span class="cd-label" style="--c:${c}">${esc(l)}</span>`).join('')}</div></div></div>`).join('');
      return `<div class="row" style="gap:6px;margin-bottom:10px;justify-content:space-between"><span class="row" style="gap:6px">${chips}</span><span class="row" style="gap:4px">${views}</span></div>
        <div class="n-card nw-list">${rows}</div>
        <p class="n-ter" style="margin:8px 2px 0;font-size:12px">GitHub, GitLab, Azure DevOps and Gitea / Forgejo. In the app, a click opens it in your browser.</p>`;
    }
  };

  // ======================================================================
  //  STOCKS
  // ======================================================================
  const STOCKS = [
    ['S&P 500', 'S&P 500 Index', 7349.43, 0.71],
    ['NACH', 'Nacho Holdings Inc.', 142.18, 2.36],
    ['SLSA', 'Salsa Systems Corp.', 58.4, -1.12],
    ['QSO.TO', 'Queso Canada Ltd.', 31.07, 0.18]
  ];
  // A day's line for each, wandering from yesterday's close to where it is now.
  function stockLine(change, seed) {
    const r = seeded(seed * 97 + 13), pts = [];
    let v = 0;
    for (let i = 0; i < 40; i++) { v += (r() - .5) * 1.2 + change / 40; pts.push(v); }
    const lo = Math.min(0, ...pts), hi = Math.max(0, ...pts), span = hi - lo || 1;
    const y = p => (30 - (p - lo) / span * 26 - 2).toFixed(1);
    const d = pts.map((p, i) => `${i ? 'L' : 'M'}${(i / 39 * 140).toFixed(1)},${y(p)}`).join(' ');
    const c = change >= 0 ? '#30D158' : '#FF453A';
    return `<svg class="st-line" viewBox="0 0 140 32" preserveAspectRatio="none"><line x1="0" x2="140" y1="${y(0)}" y2="${y(0)}" stroke="rgba(235,235,245,.3)" stroke-dasharray="2 3"/><path d="${d} L140,32 L0,32 Z" fill="${c}" opacity=".18"/><path d="${d}" fill="none" stroke="${c}" stroke-width="1.5" stroke-linejoin="round"/></svg>`;
  }
  const stocksView = {
    html() {
      const rows = STOCKS.map(([sym, name, price, pct], i) => {
        const up = pct >= 0, c = up ? '#30D158' : '#FF453A';
        const chg = price * pct / 100;
        return `<div class="list-row st-row"><div class="grow"><b class="st-sym">${esc(sym)}</b><div class="n-sec ell" style="font-size:12px">${esc(name)}</div></div>
          ${stockLine(pct, i + 1)}
          <div class="st-price"><b>${price.toLocaleString(undefined, { minimumFractionDigits: 2, maximumFractionDigits: 2 })}</b><span style="--c:${c}">${up ? '+' : ''}${chg.toFixed(2)} (${up ? '+' : ''}${pct.toFixed(2)}%)</span></div></div>`;
      }).join('');
      return `<div class="row" style="gap:6px;margin-bottom:10px">${ic('trending-up', 'st-ic')}<b style="color:#30D158;font-size:13px">Markets open</b><span class="n-ter" style="font-size:12px">Prices from Yahoo Finance, may be delayed</span></div>
        <div class="n-card nw-list">${rows}</div>
        <p class="n-ter" style="margin:8px 2px 0;font-size:12px">Add stocks, funds, indexes, currencies or crypto by symbol or by name. In the app, a click opens Yahoo Finance.</p>`;
    }
  };

  // ======================================================================
  //  CONTACTS
  // ======================================================================
  const CONTACTS = [
    { id: 'c1', n: 'Carmen Queso', co: 'Queso Canada', fav: true, c: '#FF9F0A', ph: [['mobile', '+1 416 555 0142']], em: [['work', 'carmen@queso.example']] },
    { id: 'c2', n: 'Diego Nacho', co: 'Chip Logistics', fav: true, c: '#30D158', ph: [['mobile', '+1 514 555 0117']], em: [['home', 'diego@chips.example']] },
    { id: 'c3', n: 'Guadalupe Guac', co: 'Guac Ops', c: '#BF5AF2', ph: [['work', '+1 604 555 0199']], em: [['work', 'lupe@guac.example']] },
    { id: 'c4', n: 'Jalapeño Jones', co: 'Jalapeño Weekly', c: '#FF453A', ph: [['mobile', '+1 312 555 0163']], em: [] },
    { id: 'c5', n: 'Salvador Salsa', co: 'Salsa Labs', fav: true, c: '#0A84FF', ph: [['mobile', '+1 212 555 0108'], ['work', '+1 212 555 0190']], em: [['work', 'sal@salsa.example']] }
  ];
  const CT = { filter: 'fav', open: null };
  const ctLast = p => p.n.split(' ').slice(-1)[0];
  const ctAv = (p, z = 30) => `<span class="ct-av" style="--c:${p.c};--z:${z}px">${esc(p.n.split(' ').map(w => w[0]).join(''))}</span>`;
  const contactsView = {
    html() {
      const p = CONTACTS.find(x => x.id === CT.open);
      if (p) {
        const act = (icon, label, what) => `<button class="n-icon ct-btn" type="button" data-act="ctDo" data-what="${what}" aria-label="${label}" title="${label}">${ic(icon)}</button>`;
        const rows = [
          ...p.ph.map(([k, v]) => `<div class="list-row ct-detail"><div class="grow"><div class="n-cap">${k}</div><div>${esc(v)}</div></div>${act('phone', 'Call', 'call ' + v)}${act('message-circle', 'Message', 'message ' + v)}${act('copy', 'Copy', 'copy ' + v)}</div>`),
          ...p.em.map(([k, v]) => `<div class="list-row ct-detail"><div class="grow"><div class="n-cap">${k}</div><div>${esc(v)}</div></div>${act('mail', 'Email', 'email ' + v)}${act('copy', 'Copy', 'copy ' + v)}</div>`)
        ].join('');
        return `<div class="row" style="gap:10px;margin-bottom:10px"><button class="n-icon" type="button" data-act="ctBack" aria-label="Back to contacts">${ic('chevron-left')}</button>${ctAv(p, 44)}
          <div class="grow"><b style="font-size:16px">${esc(p.n)}</b><div class="n-sec" style="font-size:12px">${esc(p.co)}</div></div>
          <button class="n-icon" type="button" data-act="ctFav" data-id="${p.id}" aria-label="Favourite" style="color:${p.fav ? '#FFD60A' : ''}">${ic('star')}</button></div>
          <div class="n-card nw-list">${rows}</div>`;
      }
      const letters = [...new Set(CONTACTS.map(x => ctLast(x)[0]))].sort();
      const chips = [CONTACTS.some(x => x.fav) ? `<button class="sp-chip${CT.filter === 'fav' ? ' on' : ''}" type="button" data-act="ctFilter" data-id="fav" style="${CT.filter === 'fav' ? 'background:#FFD60A' : 'color:#FFD60A'}">${ic('star')}Favourites</button>` : '',
        ...letters.map(l => feedChip('ctFilter', CT.filter, l, l))].join('');
      const shown = CONTACTS.filter(x => CT.filter === 'fav' ? x.fav : ctLast(x)[0] === CT.filter);
      const rows = shown.map(x => `<button class="list-row ct-row" type="button" data-act="ctOpen" data-id="${x.id}">${ctAv(x)}<span class="grow" style="text-align:left"><b>${esc(x.n)}</b><span class="n-sec" style="display:block;font-size:12px">${esc(x.co)}</span></span><span style="color:${x.fav ? '#FFD60A' : 'var(--n-ter)'}">${ic('star')}</span></button>`).join('');
      return `<div class="row" style="gap:6px;margin-bottom:10px;justify-content:space-between"><span class="row" style="gap:6px">${chips}</span><button class="n-icon" type="button" data-act="ctSearch" aria-label="Search contacts">${ic('search')}</button></div>
        <div class="n-card nw-list">${rows || '<div class="n-sec" style="padding:8px">No one here.</div>'}</div>
        <p class="n-ter" style="margin:8px 2px 0;font-size:12px">On your Mac, from the Contacts app. Nothing leaves your Mac.</p>`;
    }
  };

  // ======================================================================
  //  FILE TRAY
  // ======================================================================
  const DESK = [
    { id: 'd1', name: 'Q4 report.pdf', ext: 'PDF', c: '#ff453a' },
    { id: 'd2', name: 'Lake photo.jpg', ext: 'JPG', c: '#0a84ff', thumb: 'linear-gradient(170deg,#fcd34d,#f97316 40%,#1e3a8a 41%,#0c4a6e)' },
    { id: 'd3', name: 'Keynote.key', ext: 'KEY', c: '#ff9f0a' },
    { id: 'd4', name: 'Assets.zip', ext: 'ZIP', c: '#8e8e93' },
    { id: 'd5', name: 'Trailer.mov', ext: 'MOV', c: '#bf5af2', thumb: 'linear-gradient(135deg,#1e1b4b,#7c3aed 55%,#f472b6)' }
  ];
  const T = { files: [{ id: uid(), name: 'Release notes.txt', ext: 'TXT', c: '#64d2ff' }] };
  function middleEllipsis(s, n = 14) { return s.length <= n ? s : s.slice(0, 6) + '…' + s.slice(-6); }
  function addToTray(f, quiet) {
    T.files.push({ id: uid(), ...f });
    if (!quiet) toast(tx('Added “{0}” to the tray').replace('{0}', f.name), { icon: 'inbox' });
    if (S.mode === 'panel' && S.tab === 'tray') refresh();
  }
  function restoreDesk(f) {
    if (!f.origin) return;
    const el = $(`.dfile[data-id="${f.origin}"]`);
    if (el) el.classList.remove('gone');
  }
  const trayView = {
    html() {
      const tiles = T.files.map(f => `<div class="tile" title="${esc(f.name)}">
          ${f.thumb ? `<span class="fthumb" style="background:${f.thumb.startsWith('data:') || f.thumb.startsWith('blob:') ? `url(${f.thumb})` : f.thumb};background-size:cover"></span>` : `<span class="ftype" style="box-shadow:inset 0 -12px 0 -2px ${f.c}">${esc(f.ext)}</span>`}
          <span class="fname">${esc(middleEllipsis(f.name))}</span>
          <span class="facts"><button class="n-icon" type="button" data-act="tCopy" data-id="${f.id}" aria-label="Copy">${ic('copy')}</button><button class="n-icon" type="button" data-act="tReveal" data-id="${f.id}" aria-label="Reveal">${ic('search')}</button><button class="n-icon" type="button" data-act="tConvert" data-id="${f.id}" aria-label="Convert">${ic('refresh-cw')}</button><button class="n-icon" type="button" data-act="tRemove" data-id="${f.id}" aria-label="Remove">${ic('x')}</button></span>
        </div>`).join('');
      const body = T.files.length ? `<div class="tray-grid">${tiles}</div>` :
        `<div class="drop-zone"><div>${ic('arrow-down-to-line')}<div>Drop files here to shelve them</div><div class="n-ter" style="font-size:11px;margin-top:4px">Try one from the desktop below, or from your own computer</div></div></div>`;
      return `${body}<div class="tray-foot"><span class="n-sec grow">${tx(T.files.length === 1 ? '{0} file' : '{0} files').replace('{0}', T.files.length)}</span>
        <button class="n-btn white" type="button" data-act="tCopyAll" ${T.files.length ? '' : 'disabled'}>${ic('copy')}Copy</button>
        <button class="n-btn" type="button" data-act="tAirDrop" ${T.files.length ? '' : 'disabled'}>${ic('radio')}AirDrop</button>
        <button class="n-btn" type="button" data-act="tRevealAll" ${T.files.length ? '' : 'disabled'}>${ic('folder')}Reveal</button>
        <button class="n-btn red" type="button" data-act="tClear" ${T.files.length ? '' : 'disabled'}>${ic('trash-2')}Clear</button></div>`;
    }
  };

  // ======================================================================
  //  SYSTEM
  // ======================================================================
  const SY = { cpu: 9, gpu: 21, mem: 47, hist: Array.from({ length: 24 }, () => rnd(5, 14)), down: 8, up: 4, dr: 0, dw: 56, t: 0 };
  const memTotal = 16;
  function sysStep() {
    SY.cpu = clamp(SY.cpu + rnd(-6, 6) + (Math.random() < .1 ? rnd(10, 30) : 0) - (SY.cpu > 40 ? 8 : 0), 2, 96);
    SY.gpu = clamp(SY.gpu + rnd(-5, 5), 3, 90);
    SY.mem = clamp(SY.mem + rnd(-.6, .6), 35, 80);
    SY.hist.push(SY.cpu); SY.hist.shift();
    SY.down = Math.max(0, SY.down * rnd(.4, 1.6) + rnd(0, 40) * (Math.random() < .3 ? 1 : 0));
    SY.up = Math.max(0, SY.up * rnd(.4, 1.5) + rnd(0, 10) * (Math.random() < .3 ? 1 : 0));
    SY.dr = Math.random() < .25 ? rnd(0, 3000) : 0;
    SY.dw = Math.random() < .5 ? rnd(4, 400) : 0;
  }
  const rate = kb => kb >= 1024 ? (kb / 1024).toFixed(1) + ' MB/s' : kb >= 1 ? kb.toFixed(1) + ' KB/s' : '0 B/s';
  const RC = 2 * Math.PI * 23;
  function ring(id, label, color, sub) {
    return `<div class="n-card st-ring"><svg viewBox="0 0 54 54"><circle class="bg" cx="27" cy="27" r="23"/><circle class="fg" id="r_${id}" cx="27" cy="27" r="23" stroke="${color}" stroke-dasharray="${RC}" stroke-dashoffset="${RC}"/></svg>
      <div><div class="lbl" style="color:${color}">${label}</div><div class="val" id="v_${id}">0%</div><div class="sub" id="s_${id}">${sub}</div></div></div>`;
  }
  function drawChart() {
    const cv = $('#stChart');
    if (!cv) return;
    const dpr = devicePixelRatio || 1, w = cv.clientWidth, h = cv.clientHeight;
    cv.width = w * dpr; cv.height = h * dpr;
    const g = cv.getContext('2d');
    g.scale(dpr, dpr);
    g.strokeStyle = 'rgba(255,255,255,.06)'; g.lineWidth = 1;
    [0.25, 0.5, 0.75].forEach(f => { g.beginPath(); g.moveTo(0, h * f); g.lineTo(w, h * f); g.stroke(); });
    const pts = SY.hist.map((v, i) => [i / (SY.hist.length - 1) * (w - 6) + 3, h - 3 - v / 100 * (h - 8)]);
    const grad = g.createLinearGradient(0, 0, 0, h);
    grad.addColorStop(0, 'rgba(100,210,255,.35)'); grad.addColorStop(1, 'rgba(100,210,255,0)');
    g.beginPath(); pts.forEach(([x, y], i) => i ? g.lineTo(x, y) : g.moveTo(x, y));
    g.lineTo(pts[pts.length - 1][0], h); g.lineTo(pts[0][0], h); g.closePath(); g.fillStyle = grad; g.fill();
    g.beginPath(); pts.forEach(([x, y], i) => i ? g.lineTo(x, y) : g.moveTo(x, y));
    g.strokeStyle = '#64d2ff'; g.lineWidth = 2; g.lineJoin = 'round'; g.stroke();
    const [lx, ly] = pts[pts.length - 1];
    g.beginPath(); g.arc(lx, ly, 3.5, 0, Math.PI * 2); g.fillStyle = '#fff'; g.fill();
  }
  function sysPaint() {
    [['cpu', SY.cpu], ['gpu', SY.gpu], ['mem', SY.mem]].forEach(([id, v]) => {
      const r = $('#r_' + id);
      if (!r) return;
      r.style.strokeDashoffset = RC * (1 - v / 100);
      $('#v_' + id).textContent = Math.round(v) + '%';
    });
    const sm = $('#s_mem');
    if (!sm) return;
    sm.textContent = tx('{0} GB of {1} GB').replace('{0}', (SY.mem / 100 * memTotal).toFixed(1)).replace('{1}', memTotal + '.0');
    $('#stCpu').textContent = Math.round(SY.cpu) + '%';
    $('#ioDown').textContent = rate(SY.down); $('#ioUp').textContent = rate(SY.up);
    $('#ioR').textContent = rate(SY.dr); $('#ioW').textContent = rate(SY.dw);
    drawChart();
  }
  const statsView = {
    html() {
      return `<div class="st-rings">${ring('cpu', 'CPU', '#64D2FF', 'in use')}${ring('gpu', 'GPU', '#BF5AF2', 'in use')}${ring('mem', 'MEMORY', '#30D158', '')}</div>
        <div class="n-card st-chart"><div class="row"><span class="n-cap grow">CPU · last 24 seconds</span><b id="stCpu" style="color:#64D2FF" class="tnum"></b></div><canvas id="stChart"></canvas></div>
        <div class="st-io">
          <div class="n-card"><div class="n-cap">Network</div><div class="vals"><span><i class="dotico" style="background:#1d3a6e;color:#0a84ff">${ic('arrow-down')}</i><b id="ioDown"></b></span><span><i class="dotico" style="background:#5a1f2a;color:#ff453a">${ic('arrow-up')}</i><b id="ioUp"></b></span></div></div>
          <div class="n-card"><div class="n-cap">Disk</div><div class="vals"><span><i class="dotico" style="background:#4a3412;color:#ff9f0a">${ic('arrow-down')}</i><b id="ioR"></b></span><span><i class="dotico" style="background:#4a4512;color:#ffd60a">${ic('arrow-up')}</i><b id="ioW"></b></span></div></div>
        </div>
        <div class="st-low">
          <div class="n-card"><div class="n-cap" style="margin-bottom:10px">Drives</div>${drivesHtml()}</div>
          <div class="n-card st-speed"><div class="row"><span class="n-cap grow">Speed test</span><button class="n-btn sp-go" type="button" data-act="stSpeed" data-st="btn"></button></div>${speedHtml()}<div class="n-ter sp-when" data-st="when"></div></div>
        </div>`;
    },
    mount() { requestAnimationFrame(sysPaint); this.iv = setInterval(() => { sysStep(); sysPaint(); }, 1000); ST.shown = 0; ST.target = ST.running ? ST.target : ST.last.down; gaugeLoop(); },
    unmount() { clearInterval(this.iv); }
  };

  // ======================================================================
  //  PROCESSES
  // ======================================================================
  const PROCS = [
    ['Safari', '#0a84ff', 14, 1840, 120, 340], ['Xcode', '#64d2ff', 28, 3120, 880, 12], ['Music', '#ff375f', 3, 420, 40, 220],
    ['Slack', '#bf5af2', 6, 980, 30, 64], ['Figma', '#ff9f0a', 11, 1460, 22, 48], ['Terminal', '#8e8e93', 1, 96, 2, 0],
    ['Finder', '#64d2ff', 1, 210, 10, 0], ['Code', '#0a84ff', 9, 1210, 60, 8], ['Docker', '#0a84ff', 12, 2280, 420, 96],
    ['Notcho', '#ffc93c', 1, 148, 1, 3], ['Mail', '#0a84ff', 2, 320, 14, 40], ['Notes', '#ffd60a', 1, 180, 4, 2]
  ].map(([n, c, cpu, mem, disk, net], id) => ({ id, n, c, cpu, mem, disk, net, b: { cpu, mem, disk, net } }));
  const P = { sort: 'cpu', desc: true, ask: -1, askT: 0 };
  const mem = mb => mb >= 1024 ? (mb / 1024).toFixed(1) + ' GB' : Math.round(mb) + ' MB';
  function procStep() {
    PROCS.forEach(p => {
      p.cpu = Math.max(0, p.b.cpu * rnd(.4, 1.8));
      p.mem = p.b.mem * rnd(.97, 1.04);
      p.disk = Math.random() < .5 ? p.b.disk * rnd(0, 2) : 0;
      p.net = Math.random() < .6 ? p.b.net * rnd(0, 2) : 0;
    });
  }
  function procRows() {
    const k = P.sort, dir = P.desc ? -1 : 1;
    const rows = PROCS.slice().sort((a, b) => (k === 'n' ? a.n.localeCompare(b.n) : a[k] - b[k]) * dir).slice(0, 10);
    return rows.map(p => `<tr data-pid="${p.id}"><td><span class="pdot" style="background:${p.c}"></span>${esc(p.n)}</td><td>${p.cpu.toFixed(1)}%</td><td>${mem(p.mem)}</td><td>${rate(p.disk)}</td><td>${rate(p.net)}</td>
      <td style="width:28px"><button class="n-icon kill${P.ask === p.id ? ' ask' : ''}" type="button" data-act="pKill" data-id="${p.id}" aria-label="${esc(tx('Force quit {0}').replace('{0}', p.n))}">${P.ask === p.id ? 'Quit?' : ic('x')}</button></td></tr>`).join('');
  }
  const procView = {
    html() {
      const th = (k, l) => `<th class="${P.sort === k ? 'on' : ''}" data-act="pSort" data-k="${k}">${tx(l)}${P.sort === k ? (P.desc ? ' ↓' : ' ↑') : ''}</th>`;
      return `<div class="n-card"><table class="procs"><thead><tr>${th('n', 'Name')}${th('cpu', 'CPU')}${th('mem', 'Memory')}${th('disk', 'Disk')}${th('net', 'Network')}<th></th></tr></thead><tbody id="pBody">${procRows()}</tbody></table></div>
        <p class="n-ter" style="margin:8px 2px 0;font-size:11px">Your own processes only. Click a heading to sort, again to reverse. The cross asks first, then force quits.</p>`;
    },
    mount() { this.iv = setInterval(() => { procStep(); const b = $('#pBody'); if (b) b.innerHTML = procRows(); }, 1000); },
    unmount() { clearInterval(this.iv); }
  };

  // ======================================================================
  //  CAPTURE: screenshots and recordings (a movie or a GIF) of an area, a window or the screen
  // ======================================================================
  const C = { mode: 'shot', gif: false, recording: false, recStart: 0, recent: [] };
  function captureThumb(label, rect) {
    const cv = document.createElement('canvas');
    cv.width = 320; cv.height = 200;
    const g = cv.getContext('2d');
    const gr = g.createLinearGradient(0, 0, 320, 200);
    gr.addColorStop(0, '#2e1065'); gr.addColorStop(.55, '#0e7490'); gr.addColorStop(1, '#a21caf');
    g.fillStyle = gr; g.fillRect(0, 0, 320, 200);
    g.fillStyle = 'rgba(0,0,0,.55)'; g.fillRect(0, 0, 320, 12);
    if (rect) {
      const sx = 320 / innerWidth, sy = 200 / innerHeight;
      g.strokeStyle = '#fff'; g.lineWidth = 2; g.strokeRect(rect.x * sx, rect.y * sy, rect.w * sx, rect.h * sy);
    }
    g.fillStyle = '#fff'; g.font = '600 18px -apple-system, Geist, sans-serif'; g.fillText(label, 16, 186);
    return cv.toDataURL('image/png');
  }
  function foldAway() { S.sticky = false; setMode('peek'); }
  // New in 4.0: a pick stays highlighted, everything else dimmed, until it's clicked to take it. A click
  // outside picks again; Esc calls it off. A window pick starts held, as the window under the pointer lights up.
  function snapSelect(onDone, preset) {
    const snap = $('#snap'), r = $('#snapRect'), tip = $('#snapTip');
    snap.hidden = false; r.style.display = 'none'; r.classList.remove('held');
    let start = null, rect = null, held = false;
    const draw = () => {
      Object.assign(r.style, { display: 'block', left: rect.x + 'px', top: rect.y + 'px', width: rect.w + 'px', height: rect.h + 'px' });
      r.dataset.size = `${Math.round(rect.w)} × ${Math.round(rect.h)}`;
    };
    const hold = () => { held = true; r.classList.add('held'); tip.textContent = tx(C.mode === 'rec' ? 'Click it to take it and record · click outside to pick again · Esc to cancel' : 'Click it to take it · click outside to pick again · Esc to cancel'); };
    const finish = (ok) => {
      snap.hidden = true; r.classList.remove('held');
      snap.onpointerdown = snap.onpointermove = snap.onpointerup = null;
      document.removeEventListener('keydown', onKey);
      tip.textContent = 'Drag to select an area · Esc to cancel';
      if (ok && rect) onDone(rect);
    };
    const onKey = e => { if (e.key === 'Escape') finish(false); };
    document.addEventListener('keydown', onKey);
    tip.textContent = 'Drag to select an area · Esc to cancel';
    if (preset) { rect = preset; draw(); hold(); }
    snap.onpointerdown = e => {
      if (e.button === 2) { finish(false); return; }
      if (held) {
        const inside = e.clientX >= rect.x && e.clientX <= rect.x + rect.w && e.clientY >= rect.y && e.clientY <= rect.y + rect.h;
        if (inside) { finish(true); return; }
        held = false; r.classList.remove('held'); r.style.display = 'none'; rect = null;
        tip.textContent = 'Drag to select an area · Esc to cancel';
      }
      start = { x: e.clientX, y: e.clientY }; snap.setPointerCapture(e.pointerId);
    };
    snap.onpointermove = e => {
      if (!start) return;
      rect = { x: Math.min(start.x, e.clientX), y: Math.min(start.y, e.clientY), w: Math.abs(e.clientX - start.x), h: Math.abs(e.clientY - start.y) };
      draw();
    };
    snap.onpointerup = () => { start = null; if (rect && rect.w > 6 && rect.h > 6) hold(); else { rect = null; r.style.display = 'none'; } };
  }
  // The recording's own controls, floating beside what's recorded (which stays outlined): Record and Cancel,
  // then Stop and the time. The rest of the page stays usable while it records.
  function recControls(rect) {
    recClose();
    const box = rect || { x: 8, y: 42, w: innerWidth - 16, h: innerHeight - 50 };
    const out = document.createElement('div');
    out.className = 'rec-outline'; out.id = 'recOutline';
    Object.assign(out.style, { left: box.x + 'px', top: box.y + 'px', width: box.w + 'px', height: box.h + 'px' });
    const bar = document.createElement('div');
    bar.className = 'rec-bar'; bar.id = 'recBar';
    const below = box.y + box.h + 60 < innerHeight;
    bar.style.left = clamp(box.x + box.w / 2 - 140, 8, innerWidth - 288) + 'px';
    bar.style.top = (below ? box.y + box.h + 10 : Math.max(44, box.y + box.h - 54)) + 'px';
    document.body.append(out, bar);
    recBarPaint();
    bar.addEventListener('click', e => {
      const b = e.target.closest('[data-rb]');
      if (!b) return;
      if (b.dataset.rb === 'go') { C.recording = true; C.recStart = Date.now(); renderPeek(); recBarPaint(); if (S.tab === 'capture') refresh(); }
      if (b.dataset.rb === 'cancel') recClose();
      if (b.dataset.rb === 'stop') stopRecording();
    });
  }
  function recBarPaint() {
    const bar = $('#recBar');
    if (!bar) return;
    bar.classList.toggle('live', C.recording);
    bar.innerHTML = C.recording
      ? `<span class="rec"></span><b class="tnum" id="recBarT">${mss((Date.now() - C.recStart) / 1000)}</b><span class="rb-what">${C.gif ? 'GIF' : 'Movie'}</span><button type="button" class="rb-stop" data-rb="stop">${ic('square')}Stop</button>`
      : `<button type="button" class="rb-go" data-rb="go">${ic('circle')}Record</button><button type="button" data-rb="cancel">Cancel</button><span class="rb-what">${tx('{0} · keeps the page usable').replace('{0}', tx(C.gif ? 'GIF' : 'Movie'))}</span>`;
  }
  function recClose() { ['#recOutline', '#recBar'].forEach(q => { const el = $(q); if (el) el.remove(); }); }
  function flash() { const f = $('#flash'); f.classList.remove('go'); void f.offsetWidth; f.classList.add('go'); }
  function saveCapture(name, rect, ext = 'png') {
    C.recent.unshift({ name: `${name}.${ext}`, ext, thumb: captureThumb(name, rect) });
    C.recent = C.recent.slice(0, 6);
    toast(tx('{0} saved to the Desktop').replace('{0}', `${name}.${ext}`), { icon: ext === 'png' ? 'camera' : 'video' });
    if (S.mode !== 'panel') openTab('capture');
    else refresh();
  }
  function stopRecording() {
    if (!C.recording) return;
    C.recording = false;
    recClose();
    const t = new Date(), secs = (Date.now() - C.recStart) / 1000;
    saveCapture(`Screen Recording ${stamp(t)}`, C.rect, C.gif ? 'gif' : 'mov');
    toast(tx(C.gif ? 'Recorded {0}, made into a GIF' : 'Recorded {0}').replace('{0}', mss(secs)), { icon: 'video' });
    renderPeek();
  }
  function capture(kind) {
    if (C.recording) { stopRecording(); return; }
    const t = new Date();
    foldAway();
    setTimeout(() => {
      const go = rect => {
        if (C.mode === 'rec') { C.rect = rect; recControls(rect); return; }
        flash();
        saveCapture(`Screenshot ${stamp(t)}`, rect);
      };
      if (kind === 'area') snapSelect(go);
      else if (kind === 'window') snapSelect(go, { x: Math.round(innerWidth * .2), y: Math.round(innerHeight * .18), w: Math.round(innerWidth * .6), h: Math.round(innerHeight * .6) });
      else go(null);
    }, 450);
  }
  const captureView = {
    html() {
      const seg = (act, items, on) => `<span class="seg">${items.map(([k, l]) => `<button type="button" data-act="${act}" data-k="${k}" class="${k === on ? 'on' : ''}">${l}</button>`).join('')}</span>`;
      const head = `<div class="row" style="gap:8px;margin-bottom:10px">${seg('capMode', [['shot', 'Screenshot'], ['rec', 'Record']], C.mode)}${C.mode === 'rec' ? seg('capOut', [['movie', 'Movie'], ['gif', 'GIF']], C.gif ? 'gif' : 'movie') : ''}</div>`;
      const b = (k, i, l, d) => `<button class="cap" type="button" data-act="cap" data-k="${k}">${ic(i)}${l}<span class="n-ter" style="font-weight:400;font-size:10px">${d}</span></button>`;
      const tiles = C.recording
        ? `<div class="n-card row" style="justify-content:space-between"><b style="color:var(--n-red)">${tx('Recording {0}').replace('{0}', mss((Date.now() - C.recStart) / 1000))}</b><button class="n-btn red" type="button" data-act="cap" data-k="stop">${ic('square')}Stop</button></div>`
        : `<div class="cap-grid">${b('area', 'square-dashed', 'Area', 'Drag out a rectangle')}${b('window', 'app-window', 'Window', 'Click a window')}${b('screen', 'monitor', 'Screen', 'The whole screen')}</div>`;
      const latest = C.recent[0];
      const recent = C.recent.length
        ? `<div class="cap-recent">${C.recent.map(f => `<span style="background-image:url(${f.thumb})" title="${f.name}"></span>`).join('')}</div>
          <div class="row" style="justify-content:space-between;margin-top:8px"><span class="n-ter" style="font-size:12px">${latest.name}</span><span class="row" style="gap:6px">
          <button class="n-btn" type="button" data-act="capCopy">${ic('copy')}Copy</button><button class="n-btn" type="button" data-act="capTray">${ic('inbox')}Tray</button><button class="n-btn white" type="button" data-act="capConvert">${ic('refresh-cw')}Convert</button></span></div>`
        : '<p class="n-ter" style="margin:6px 2px;font-size:12px">Your screenshots and recordings show up here.</p>';
      return `${head}${tiles}
        <div class="n-card" style="margin-top:10px"><div class="n-cap">Recent</div>${recent}</div>
        <p class="n-ter" style="margin:8px 2px 0;font-size:11px">The notch folds away first. A pick stays lit until you click it; a recording gets floating Record and Stop controls.</p>`;
    }
  };

  // ======================================================================
  //  MIRROR
  // ======================================================================
  const LOOKS = [
    ['None', ''], ['Mono', 'grayscale(1)'], ['Noir', 'grayscale(1) contrast(1.7) brightness(.9)'], ['Sepia', 'sepia(.85)'],
    ['Vivid', 'saturate(1.9) contrast(1.1)'], ['Chrome', 'saturate(1.35) contrast(1.15) hue-rotate(-8deg)'], ['Fade', 'contrast(.8) brightness(1.08) saturate(.65)'], ['Thermal', 'invert(1) hue-rotate(180deg) saturate(3)']
  ];
  const MR = { look: 0, bright: 50, stream: null, raf: 0, t0: performance.now() };
  const mirrorFilter = () => `${LOOKS[MR.look][1]} brightness(${(.5 + MR.bright / 100).toFixed(2)})`.trim();
  function standIn(cv) {
    const g = cv.getContext('2d');
    const w = cv.width, h = cv.height;
    const t = (performance.now() - MR.t0) / 1000;
    const bg = g.createLinearGradient(0, 0, w, h);
    bg.addColorStop(0, '#5b5446'); bg.addColorStop(.6, '#a9a48f'); bg.addColorStop(1, '#d6dde2');
    g.filter = 'blur(18px)';
    g.fillStyle = bg; g.fillRect(-40, -40, w + 80, h + 80);
    const sway = Math.sin(t * .8) * 10, bob = Math.sin(t * 1.3) * 4;
    g.fillStyle = '#2a2320'; g.beginPath(); g.ellipse(w / 2 + sway * .6, h * 1.02, w * .34, h * .36, 0, 0, Math.PI * 2); g.fill();
    g.fillStyle = '#9a6b58'; g.beginPath(); g.ellipse(w / 2 + sway, h * .48 + bob, w * .12, h * .25, 0, 0, Math.PI * 2); g.fill();
    g.fillStyle = '#3a2a24'; g.beginPath(); g.ellipse(w / 2 + sway, h * .3 + bob, w * .13, h * .12, 0, 0, Math.PI * 2); g.fill();
    g.filter = 'none';
  }
  function mirrorLoop() {
    const cv = $('#mrCanvas');
    if (!cv) return;
    standIn(cv);
    MR.raf = requestAnimationFrame(mirrorLoop);
  }
  function stopCamera() {
    cancelAnimationFrame(MR.raf);
    if (MR.stream) { MR.stream.getTracks().forEach(t => t.stop()); MR.stream = null; }
  }
  async function startCamera() {
    const msg = $('#mrMsg');
    try {
      const stream = await navigator.mediaDevices.getUserMedia({ video: { width: 1280, height: 720 } });
      if (S.tab !== 'mirror' || S.mode !== 'panel') { stream.getTracks().forEach(t => t.stop()); return; }
      MR.stream = stream;
      cancelAnimationFrame(MR.raf);
      const box = $('#mrBox');
      box.innerHTML = '<video id="mrVideo" autoplay playsinline muted></video>';
      const v = $('#mrVideo');
      v.srcObject = stream; v.style.filter = mirrorFilter();
    } catch {
      if (msg) msg.innerHTML = '<span>This browser didn\'t allow the camera, so here\'s a stand-in. On your Mac it\'s your camera, flipped like a mirror.</span>';
    }
  }
  function shutter() {
    const src = $('#mrVideo') || $('#mrCanvas');
    if (!src) return;
    const cv = document.createElement('canvas');
    cv.width = 640; cv.height = 360;
    const g = cv.getContext('2d');
    g.filter = mirrorFilter();
    g.translate(640, 0); g.scale(-1, 1);
    g.drawImage(src, 0, 0, 640, 360);
    const url = cv.toDataURL('image/jpeg', .85);
    const box = $('#mrBox');
    box.animate([{ filter: 'brightness(3)' }, { filter: 'none' }], { duration: 400 });
    addToTray({ name: `Mirror ${stamp(new Date())}.jpg`, ext: 'JPG', c: '#bf5af2', thumb: url }, true);
    toast('Saved to Pictures/Notcho and added to the tray', { icon: 'camera' });
  }
  const mirrorView = {
    html() {
      return `<div class="mirror" id="mrBox"><canvas id="mrCanvas" width="480" height="270" style="filter:${mirrorFilter()}"></canvas>
          <div class="m-msg" id="mrMsg"><span>The camera only runs while this tab is open.</span><button class="n-btn white" type="button" data-act="mrCam">${ic('camera')}Turn on camera</button></div></div>
        <div class="row" style="margin-top:10px;color:var(--n-sec)">${ic('sun')}<input class="slider" id="mrBright" type="range" min="0" max="100" value="${MR.bright}" style="--c:#b8a88a;--v:${MR.bright}%" aria-label="Mirror brightness"><span class="n-ter" style="white-space:nowrap">This view only</span></div>
        <div class="mirror-ctl">
          <div class="looks"><button class="n-icon" type="button" data-act="mrLook" data-d="-1" aria-label="Previous look">${ic('chevron-left')}</button><b id="mrLook">${LOOKS[MR.look][0]}</b><button class="n-icon" type="button" data-act="mrLook" data-d="1" aria-label="Next look">${ic('chevron-right')}</button></div>
          <button class="n-btn white shutter" type="button" data-act="mrShot" aria-label="Take a photo">${ic('camera')}</button>
          <span class="n-btn" style="cursor:default">MacBook Pro Camera ${ic('chevrons-up-down')}</span>
        </div>`;
    },
    mount(root) {
      mirrorLoop();
      $('#mrBright', root).addEventListener('input', e => {
        MR.bright = +e.target.value;
        e.target.style.setProperty('--v', MR.bright + '%');
        const target = $('#mrVideo') || $('#mrCanvas');
        target.style.filter = mirrorFilter();
      });
    },
    unmount() { stopCamera(); }
  };

  // ======================================================================
  //  VOICE NOTES
  // ======================================================================
  const MICS = ['MacBook Pro Microphone', 'AirPods Pro', 'Studio Display Microphone'];
  const N = {
    rec: false, start: 0, mic: 0, recorder: null, chunks: [], analyser: null, stream: null, raf: 0,
    notes: [
      { id: uid(), at: Date.now() - 2.3 * 3600e3, dur: 95, tx: 'Ideas for the 4.0 launch: lead with presentation mode, then Whisper. Show the speed test gauge revving.' },
      { id: uid(), at: Date.now() - 6.8 * 3600e3, dur: 42, tx: 'Pick up tortilla chips, extra cheese and the good salsa.' }
    ],
    // New in 4.0: the words as you speak, the microphone's level, and a bin that asks first.
    tx: store.get('notesTx', true), gain: 70, live: '', ask: null, sr: null, sim: 0,
    playing: null, audio: null, playStart: 0, playRaf: 0
  };
  function noteWhen(at) { const d = new Date(at); return `${dayLabel(d)}, ${clock(d)}`; }
  function meterLoop() {
    const bar = $('#nMeter');
    let level = rnd(.05, .6);
    if (N.analyser) {
      const buf = new Uint8Array(N.analyser.fftSize);
      N.analyser.getByteTimeDomainData(buf);
      level = Math.min(1, Math.sqrt(buf.reduce((s, v) => s + ((v - 128) / 128) ** 2, 0) / buf.length) * 4);
    }
    if (bar) bar.style.width = (level * 100) + '%';
    const tm = $('#nTime');
    if (tm) tm.textContent = mss((Date.now() - N.start) / 1000);
    N.raf = requestAnimationFrame(meterLoop);
  }
  async function toggleRecord() {
    audioCtx();
    if (N.rec) {
      N.rec = false;
      cancelAnimationFrame(N.raf);
      liveStop();
      const dur = (Date.now() - N.start) / 1000;
      const note = { id: uid(), at: Date.now(), dur, tx: N.live.trim() };
      if (N.recorder) {
        N.recorder.onstop = () => { note.url = URL.createObjectURL(new Blob(N.chunks, { type: N.recorder.mimeType || 'audio/webm' })); N.stream.getTracks().forEach(t => t.stop()); N.recorder = null; N.analyser = null; };
        N.recorder.stop();
      }
      N.notes.unshift(note);
      refresh();
      return;
    }
    N.rec = true; N.start = Date.now(); N.chunks = []; N.live = '';
    refresh();
    meterLoop();
    liveStart();
    try {
      N.stream = await navigator.mediaDevices.getUserMedia({ audio: true });
      if (!N.rec) { N.stream.getTracks().forEach(t => t.stop()); return; }
      N.recorder = new MediaRecorder(N.stream);
      N.recorder.ondataavailable = e => N.chunks.push(e.data);
      N.recorder.start();
      const ctx = audioCtx();
      const src = ctx.createMediaStreamSource(N.stream);
      N.analyser = ctx.createAnalyser(); N.analyser.fftSize = 512;
      src.connect(N.analyser);
    } catch {
      toast('No microphone here, so this note will be silent', { icon: 'mic-off' });
    }
  }
  // Live transcription: the browser's recognizer where there is one; elsewhere a sample, a phrase at a
  // time, the way Whisper hands words back once you pause.
  const SAMPLE_TX = ['Okay, quick note for Thursday.', 'Move the review to the afternoon', 'and bring the updated slides.', 'Also, order extra cheese.'];
  function livePaint() { const el = $('#nLive'); if (el) { el.textContent = N.live || 'Listening…'; el.classList.toggle('ph', !N.live); } }
  function liveStart() {
    if (!N.tx) return;
    const Rec = window.SpeechRecognition || window.webkitSpeechRecognition;
    if (Rec) {
      try {
        const r = new Rec(); r.continuous = true; r.interimResults = true; r.lang = navigator.language || 'en-US';
        r.onresult = e => { N.live = Array.from(e.results).map(x => x[0].transcript).join(' '); livePaint(); };
        r.onerror = () => { };
        r.start(); N.sr = r; return;
      } catch { /* fall back to the sample */ }
    }
    let i = 0;
    N.sim = setInterval(() => { if (i < SAMPLE_TX.length) { N.live = (N.live + ' ' + tx(SAMPLE_TX[i++])).trim(); livePaint(); } }, 1700);
  }
  function liveStop() { if (N.sr) { try { N.sr.stop(); } catch { /* already stopped */ } N.sr = null; } clearInterval(N.sim); }
  function stopPlayback() {
    cancelAnimationFrame(N.playRaf);
    if (N.audio) { N.audio.pause(); N.audio = null; }
    N.playing = null;
  }
  function playNote(id) {
    const wasPlaying = N.playing === id;
    stopPlayback();
    if (wasPlaying) { refresh(); return; }
    const note = N.notes.find(n => n.id === id);
    N.playing = id; N.playStart = performance.now();
    if (note.url) { N.audio = new Audio(note.url); N.audio.volume = S.volume / 100; N.audio.play().catch(() => {}); }
    refresh();
    const step = () => {
      const el = $(`#np_${id}`);
      const p = (performance.now() - N.playStart) / 1000 / note.dur;
      if (el) el.style.width = Math.min(100, p * 100) + '%';
      if (p >= 1) { stopPlayback(); refresh(); return; }
      N.playRaf = requestAnimationFrame(step);
    };
    step();
  }
  const notesView = {
    html() {
      const rows = N.notes.map(n => `<div class="note-row">
          <button class="n-icon" type="button" data-act="nPlay" data-id="${n.id}" aria-label="Play" style="color:#fff">${ic(N.playing === n.id ? 'pause' : 'play')}</button>
          <div class="grow"><div style="font-size:14px">${noteWhen(n.at)}</div><div class="note-prog"><i id="np_${n.id}"></i></div></div>
          <span class="n-sec tnum">${mss(n.dur)}</span>
          <button class="n-icon" type="button" data-act="nTray" data-id="${n.id}" aria-label="Put in tray">${ic('inbox')}</button>
          <button class="n-icon" type="button" data-act="nReveal" aria-label="Reveal">${ic('search')}</button>
          ${N.ask === n.id ? `<button class="n-btn red n-sm" type="button" data-act="nDel" data-id="${n.id}">Delete</button><button class="n-btn n-sm" type="button" data-act="nKeep">Keep</button>` : `<button class="n-icon" type="button" data-act="nAsk" data-id="${n.id}" aria-label="Delete">${ic('trash-2')}</button>`}</div>
          ${n.tx ? `<div class="note-tx"><span class="grow">${esc(n.tx)}</span><button class="n-icon" type="button" data-act="nCopyTx" data-id="${n.id}" aria-label="Copy the transcript">${ic('copy')}</button></div>` : ''}`).join('');
      return `<div class="n-card rec-card">
          <button class="rec-btn${N.rec ? ' on' : ''}" type="button" data-act="nRec" aria-label="${N.rec ? 'Stop recording' : 'Record'}">${ic(N.rec ? 'square' : 'mic')}</button>
          <div class="grow"><div class="rec-time${N.rec ? ' on' : ''}" id="nTime">${N.rec ? mss((Date.now() - N.start) / 1000) : '0:00'}</div><div class="meter"><i id="nMeter"></i></div></div>
          <button class="n-btn" type="button" data-act="nMic">${ic('mic')}${MICS[N.mic]}</button></div>
        <div class="n-card n-gain"><span>${ic('mic')}</span><input class="slider" id="nGain" type="range" min="0" max="100" value="${N.gain}" style="--c:#c48ba0;--v:${N.gain}%" aria-label="Microphone level"></div>
        ${N.rec && N.tx ? `<div class="n-card note-live"><span class="n-cap">Transcribing</span><div id="nLive" class="${N.live ? '' : 'ph'}">${esc(N.live || 'Listening…')}</div></div>` : ''}
        <div class="row" style="margin-top:8px"><button class="n-btn${N.tx ? ' tx-on' : ''}" type="button" data-act="nTx">${ic('message-square-text')}Transcribe</button><span class="n-ter" style="font-size:11px">Saved as text beside each note</span></div>
        <div class="n-card" style="margin-top:10px;padding-block:6px">${rows || '<div class="empty">No notes yet. Click the microphone to record one.</div>'}</div>`;
    }
  };

  // ======================================================================
  //  TASKS
  // ======================================================================
  const TK = {
    list: store.get('tasks', [
      { id: 'a', t: 'Send the release notes to the team', done: false },
      { id: 'b', t: 'Review the Windows build', done: false },
      { id: 'c', t: 'Record the demo video', done: true, doneAt: Date.now() }
    ]).filter(x => !x.done || Date.now() - (x.doneAt || 0) < 86400e3)
  };
  const saveTasks = () => store.set('tasks', TK.list);
  const tasksView = {
    html() {
      const open = TK.list.filter(x => !x.done).length;
      const rows = TK.list.map(x => `<div class="list-row"><button class="check${x.done ? ' on' : ''}" type="button" data-act="tkCheck" data-id="${x.id}" aria-label="${x.done ? 'Uncheck' : 'Check off'}">${ic('check')}</button>
        <span class="task-t grow${x.done ? ' done' : ''}">${esc(x.t)}</span><button class="n-icon" type="button" data-act="tkDel" data-id="${x.id}" aria-label="Delete">${ic('x')}</button></div>`).join('');
      return `<div class="row" style="margin-bottom:10px"><span class="n-cap grow">${tx('{0} to do').replace('{0}', open)}</span><button class="n-btn blue" type="button" data-act="tkAdd">${ic('plus')}Add</button></div>
        <div class="n-card" style="padding:6px 12px">${rows || '<div class="empty">Nothing to do. Add a task and it waits here.</div>'}</div>
        <p class="n-ter" style="margin:8px 2px 0;font-size:12px">Checked-off tasks clear away after a day.</p>`;
    }
  };

  // ======================================================================
  //  CLIPBOARD
  // ======================================================================
  const CB = {
    list: store.get('clips', [
      { id: 'x1', t: 'https://shinylib.net', pinned: true, at: Date.now() - 3 * 3600e3 },
      { id: 'x2', t: 'dotnet build -c Release', pinned: false, at: Date.now() - 22 * 60e3 },
      { id: 'x3', t: 'Second copy with two lines\nand this is the second line', pinned: false, at: Date.now() - 4 * 60e3 },
      { id: 'x4', t: '#FFC93C', pinned: false, at: Date.now() - 9 * 60e3 },
      { id: 'x5', t: '~/Desktop/Q3 review.key', pinned: false, at: Date.now() - 41 * 60e3 }
    ])
  };
  const saveClips = () => store.set('clips', CB.list);
  function addClip(text) {
    const t = text.trim();
    if (!t) return;
    const existing = CB.list.find(c => c.t === t);
    CB.list = CB.list.filter(c => c !== existing);
    CB.list.unshift({ id: uid(), t, pinned: existing ? existing.pinned : false, at: Date.now() });
    const unpinned = CB.list.filter(c => !c.pinned);
    const drop = new Set(unpinned.slice(50).map(c => c.id));
    CB.list = CB.list.filter(c => !drop.has(c.id));
    saveClips();
    if (S.mode === 'panel' && S.tab === 'clipboard') refresh();
  }
  // New in 4.0: cards in columns that scroll sideways, pictures included, with All / Images / Files / Text.
  CB.filter = 'all';
  CB.imgs = null;
  function clipArt(a, b, c, label) {
    const cv = document.createElement('canvas'); cv.width = 240; cv.height = 150;
    const g = cv.getContext('2d'), gr = g.createLinearGradient(0, 0, 240, 150);
    gr.addColorStop(0, a); gr.addColorStop(.6, b); gr.addColorStop(1, c);
    g.fillStyle = gr; g.fillRect(0, 0, 240, 150);
    g.fillStyle = 'rgba(255,255,255,.85)'; g.beginPath(); g.arc(180, 44, 18, 0, Math.PI * 2); g.fill();
    g.fillStyle = 'rgba(0,0,0,.35)'; g.beginPath(); g.moveTo(0, 150); g.lineTo(80, 70); g.lineTo(140, 120); g.lineTo(190, 90); g.lineTo(240, 150); g.fill();
    return { id: uid(), img: cv.toDataURL('image/png'), t: label, at: Date.now() - rnd(5, 90) * 60e3, pinned: false };
  }
  function clipImages() { if (!CB.imgs) CB.imgs = [clipArt('#ff9f1c', '#ff5a4e', '#4a1d0c', 'Sunset.png 1200 × 750'), clipArt('#2ec4b6', '#0e7490', '#022c22', 'Lagoon.heic 4032 × 3024')]; return CB.imgs; }
  function addImageClip(url, label) { clipImages(); CB.imgs.unshift({ id: uid(), img: url, t: label, at: Date.now(), pinned: false }); if (S.mode === 'panel' && S.tab === 'clipboard') refresh(); }
  const clipKind = c => c.img ? 'image' : /^https?:\/\//.test(c.t) ? 'link' : /^#([0-9a-f]{3}|[0-9a-f]{6})$/i.test(c.t.trim()) ? 'colour' : /^(~\/|\/)[^\n]+$/.test(c.t.trim()) ? 'file' : 'text';
  const CLIP_LOOK = { text: ['text', '#8e8e93'], link: ['link', '#0a84ff'], colour: ['palette', '#ff9f0a'], file: ['file', '#30d158'], image: ['image', '#bf5af2'] };
  const clipView = {
    html() {
      const all = [...CB.list, ...clipImages()].sort((a, b) => (b.pinned - a.pinned) || (b.at - a.at));
      const want = { all: () => true, images: c => clipKind(c) === 'image', files: c => clipKind(c) === 'file', text: c => ['text', 'link', 'colour'].includes(clipKind(c)) }[CB.filter];
      const shown = all.filter(want);
      const chip = (k, l) => `<button class="cb-chip${CB.filter === k ? ' on' : ''}" type="button" data-act="cbFilter" data-k="${k}">${l}</button>`;
      const card = c => {
        const k = clipKind(c), [icon, col] = CLIP_LOOK[k];
        const body = k === 'image' ? `<span class="cb-img" style="background-image:url(${c.img})"></span>`
          : k === 'colour' ? `<span class="cb-col" style="background:${esc(c.t.trim())}"></span><code>${esc(c.t.trim())}</code>`
          : `<span class="cb-txt${k === 'file' || k === 'link' ? ' mono' : ''}">${esc(c.t)}</span>`;
        return `<div class="cb-card k-${k}${c.pinned ? ' pinned' : ''}" data-act="cbCopy" data-id="${c.id}" role="button" tabindex="0">${body}
          <div class="cb-foot"><span style="color:${col}">${ic(icon)}</span><span class="grow ell">${k === 'image' ? esc(c.t) : ago(c.at)}</span>
          <button class="n-icon" type="button" data-act="cbPin" data-id="${c.id}" aria-label="${c.pinned ? 'Unpin' : 'Pin'}" style="${c.pinned ? 'color:var(--n-orange)' : ''}">${ic('pin')}</button>
          <button class="n-icon" type="button" data-act="cbDel" data-id="${c.id}" aria-label="Remove">${ic('x')}</button></div></div>`;
      };
      return `<div class="row" style="margin-bottom:10px;gap:6px">${chip('all', 'All')}${chip('images', 'Images')}${chip('files', 'Files')}${chip('text', 'Text')}<span class="grow"></span><span class="n-ter" style="font-size:12px">${tx('{0} copied').replace('{0}', all.length)}</span><button class="n-btn" type="button" data-act="cbClear">${ic('trash-2')}Clear</button></div>
        <div class="cb-rail" id="cbRail">${shown.map(card).join('') || `<div class="empty" style="grid-row:span 2">${CB.filter === 'images' ? 'No images copied yet.' : 'Copy something and it shows up here.'}</div>`}</div>
        <p class="n-ter" style="margin:8px 2px 0;font-size:12px">Pick a card to put it back on the clipboard. Copy text on this page, or a screenshot from Capture, to add it.</p>`;
    }
  };

  // ======================================================================
  //  CALENDAR
  // ======================================================================
  function seedEvents() {
    const today = dayStart(new Date()), tom = addDays(today, 1);
    const at = (d, h, m) => new Date(d.getFullYear(), d.getMonth(), d.getDate(), h, m).getTime();
    const soon = new Date(Math.ceil((Date.now() + 38 * 60e3) / 300e3) * 300e3).getTime();
    return [
      { id: 's1', t: 'Standup', at: at(today, 9, 30), mins: 15, c: '#0a84ff' },
      { id: 's2', t: 'Design review', at: soon, mins: 45, c: '#ff9f0a' },
      { id: 's3', t: 'Climbing gym', at: at(today, 21, 30), mins: 90, c: '#30d158' },
      { id: 's4', t: 'Dentist', at: at(tom, 10, 0), mins: 60, c: '#bf5af2' },
      { id: 's5', t: 'Ship the 1.4 release', at: at(tom, 14, 0), mins: 30, c: '#ff375f' }
    ];
  }
  const CAL = { seed: seedEvents(), mine: store.get('events', []), week: 0, sel: null };
  const allEvents = () => [...CAL.seed, ...CAL.mine].sort((a, b) => a.at - b.at);
  const eventsOn = d => allEvents().filter(e => sameDay(new Date(e.at), d));
  function nextMeeting() {
    const now = Date.now();
    return allEvents().find(e => e.at > now && e.at - now <= 15 * 60e3);
  }
  function evRow(e) {
    const now = Date.now();
    const start = new Date(e.at), end = new Date(e.at + e.mins * 60e3);
    const mins = Math.round((e.at - now) / 60e3);
    const soon = e.at > now && mins <= 60 ? `<span class="soon"> ${tx('· in {0} min').replace('{0}', mins)}</span>` : e.at <= now && end > now ? `<span class="soon"> ${tx('· now')}</span>` : '';
    return `<div class="ev" style="--c:${e.c}"><i></i><div class="grow"><div style="font-size:14px;font-weight:600">${esc(e.t)}</div><div class="when">${clock(start)} – ${clock(end)}${soon}</div></div></div>`;
  }
  const calView = {
    html() {
      const today = dayStart(new Date());
      const base = addDays(today, CAL.week * 7 - today.getDay());
      const sel = CAL.sel ? new Date(CAL.sel) : today;
      const days = Array.from({ length: 7 }, (_, k) => {
        const d = addDays(base, k);
        const cls = [sameDay(d, today) ? 'today' : '', d < today ? 'past' : '', sameDay(d, sel) ? 'sel' : '', eventsOn(d).length ? 'has' : ''].join(' ');
        return `<button class="cal-day ${cls}" type="button" data-act="calSel" data-t="${d.getTime()}">${siteLang().length ? d.toLocaleDateString(siteLang(), { weekday: 'narrow' }) : 'SMTWTFS'[k]}<b>${d.getDate()}</b></button>`;
      }).join('');
      let list;
      if (sameDay(sel, today)) {
        const rest = eventsOn(today).filter(e => e.at + e.mins * 60e3 > Date.now());
        const tom = eventsOn(addDays(today, 1));
        list = rest.length + tom.length === 0
          ? `<div class="row" style="padding:6px 2px"><span class="dotico" style="background:rgba(48,209,88,.25);color:var(--n-green);width:24px;height:24px">${ic('check')}</span><span class="n-sec" style="font-size:15px">Nothing else today or tomorrow</span></div>`
          : `${rest.length ? `<div class="n-cap" style="margin-bottom:4px">Today</div>${rest.map(evRow).join('')}` : ''}${tom.length ? `<div class="n-cap" style="margin:10px 0 4px">Tomorrow</div>${tom.map(evRow).join('')}` : ''}`;
      } else {
        const evs = eventsOn(sel);
        list = `<div class="n-cap" style="margin-bottom:4px">${sel.toLocaleDateString(siteLang(), { weekday: 'long', month: 'short', day: 'numeric' })}</div>${evs.length ? evs.map(evRow).join('') : '<div class="n-sec" style="padding:6px 0">No events</div>'}`;
      }
      return `<div class="n-card"><div class="cal-head"><span class="cal-month">${base.toLocaleDateString(siteLang(), { month: 'long', year: 'numeric' })}</span>
          <span class="row" style="gap:2px"><button class="n-icon" type="button" data-act="calAdd" aria-label="New event">${ic('plus')}</button><button class="n-icon" type="button" data-act="calWeek" data-d="-1" aria-label="Previous week">${ic('chevron-left')}</button><button class="n-icon" type="button" data-act="calWeek" data-d="1" aria-label="Next week">${ic('chevron-right')}</button></span></div>
          <div class="cal-week">${days}</div></div>
        <div class="n-card" style="margin-top:10px">${list}</div>`;
    }
  };

  // ======================================================================
  //  TIMER
  // ======================================================================
  const TM = { end: 0, total: 0, left: 0, running: false, paused: false, done: false, to: 0 };
  let actx = null;
  function audioCtx() { actx = actx || new (window.AudioContext || window.webkitAudioContext)(); if (actx.state === 'suspended') actx.resume(); return actx; }
  function chime() {
    try {
      const a = audioCtx(), peak = S.volume / 100 * .35;
      [880, 1174.66, 1567.98, 1174.66, 1567.98].forEach((f, i) => {
        const o = a.createOscillator(), g = a.createGain();
        o.type = 'sine'; o.frequency.value = f;
        const t = a.currentTime + i * .16;
        g.gain.setValueAtTime(0, t); g.gain.linearRampToValueAtTime(peak, t + .02); g.gain.exponentialRampToValueAtTime(.0001, t + 1.1);
        o.connect(g).connect(a.destination); o.start(t); o.stop(t + 1.2);
      });
    } catch { /* no audio */ }
  }
  const timeLeft = () => TM.running ? (TM.paused ? TM.left : Math.max(0, (TM.end - Date.now()) / 1000)) : 0;
  function armTimer() { clearTimeout(TM.to); TM.to = setTimeout(timerDone, TM.end - Date.now()); }
  function startTimer(sec) {
    audioCtx();
    Object.assign(TM, { total: sec, end: Date.now() + sec * 1000, running: true, paused: false, done: false });
    armTimer();
    renderPeek(); refresh();
  }
  function timerDone() {
    Object.assign(TM, { running: false, paused: false, done: true });
    chime();
    renderPeek();
    const wasOpen = S.mode === 'panel';
    S.tab = 'timer';
    if (wasOpen) renderPanel(true); else { S.sticky = true; open(); }
    setTimeout(() => {
      TM.done = false;
      if (S.tab === 'timer' && S.mode === 'panel') refresh();
      if (!wasOpen && S.sticky && !notch.matches(':hover')) close();
    }, 5000);
  }
  function timerPaint() {
    const fg = $('#tmFg');
    if (!fg) return;
    const left = timeLeft();
    const C2 = 2 * Math.PI * 56;
    fg.style.strokeDashoffset = TM.running ? C2 * (1 - left / TM.total) : TM.done ? C2 : 0;
    $('#tmLbl').textContent = mss(Math.ceil(left));
  }
  const timerView = {
    html() {
      const C2 = 2 * Math.PI * 56;
      const left = timeLeft();
      const state = TM.done ? 'Done' : TM.paused ? 'Paused' : TM.running ? 'Remaining' : 'Ready';
      const side = TM.running
        ? `<div class="n-cap">Countdown</div><div class="presets" style="grid-template-columns:repeat(3,1fr)">
            <button class="n-btn" type="button" data-act="tmAdd">${ic('plus')}1 min</button>
            <button class="n-btn white" type="button" data-act="tmPause">${ic(TM.paused ? 'play' : 'pause')}${TM.paused ? 'Resume' : 'Pause'}</button>
            <button class="n-btn red" type="button" data-act="tmCancel">${ic('x')}Cancel</button></div>
            <p class="n-ter" style="font-size:12px;margin:10px 2px 0">It shows in the peek while it runs, then chimes and opens when it's done.</p>`
        : `<div class="n-cap">Start a timer</div><div class="presets">${[1, 5, 10, 15, 25, 45].map(m => `<button class="n-btn" type="button" data-act="tmGo" data-s="${m * 60}">${m} min</button>`).join('')}</div>
            <button class="t-demo" type="button" data-act="tmGo" data-s="10">Or try a 10-second one →</button>`;
      return `<div class="timer"><div class="t-ring${TM.done ? ' done' : ''}"><svg viewBox="0 0 128 128"><circle class="bg" cx="64" cy="64" r="56"/><circle class="fg" id="tmFg" cx="64" cy="64" r="56" stroke-dasharray="${C2}" stroke-dashoffset="${TM.running ? C2 * (1 - left / TM.total) : TM.done ? C2 : C2}"/></svg>
        <div class="lbl"><b id="tmLbl">${mss(Math.ceil(left))}</b><span>${state}</span></div></div><div class="grow">${side}</div></div>`;
    }
  };

  // ======================================================================
  //  KEEP AWAKE
  // ======================================================================
  // The browser can't hold off the computer's sleep, but it can keep the screen on while this page shows:
  // the Screen Wake Lock, where there is one.
  const AW = { on: false, end: 0, total: 0, display: store.get('awDisplay', true), to: 0, lock: null };
  const AW_PRESETS = [15, 30, 60, 120, 240];
  const awName = m => m >= 60 ? tx(m === 60 ? '{0} hour' : '{0} hours').replace('{0}', m / 60) : `${m} min`;
  const hms = s => { s = Math.max(0, Math.ceil(s)); return s >= 3600 ? `${Math.floor(s / 3600)}:${pad(Math.floor(s / 60) % 60)}:${pad(s % 60)}` : mss(s); };
  const awLeft = () => AW.on && AW.end ? Math.max(0, (AW.end - Date.now()) / 1000) : 0;
  async function awLock() {
    const want = AW.on && AW.display;
    if (want && !AW.lock && navigator.wakeLock) {
      try { AW.lock = await navigator.wakeLock.request('screen'); AW.lock.addEventListener('release', () => { AW.lock = null; }); } catch { /* not allowed here */ }
    } else if (!want && AW.lock) {
      AW.lock.release(); AW.lock = null;
    }
  }
  function awStart(mins) {
    clearTimeout(AW.to);
    Object.assign(AW, { on: true, total: mins * 60, end: mins ? Date.now() + mins * 60e3 : 0 });
    if (mins) AW.to = setTimeout(awStop, mins * 60e3);
    awLock(); renderPeek(); refresh();
  }
  function awStop() {
    clearTimeout(AW.to);
    Object.assign(AW, { on: false, end: 0, total: 0 });
    awLock(); renderPeek(); refresh();
  }
  function awPaint() {
    const fg = $('#awFg');
    if (!fg) return;
    const C2 = 2 * Math.PI * 56;
    fg.style.strokeDashoffset = AW.end ? C2 * (1 - awLeft() / AW.total) : AW.on ? 0 : C2;
    $('#awLbl').textContent = AW.end ? hms(awLeft()) : AW.on ? 'On' : 'Off';
  }
  const awakeView = {
    html() {
      const C2 = 2 * Math.PI * 56;
      const offset = AW.end ? C2 * (1 - awLeft() / AW.total) : AW.on ? 0 : C2;
      const cap = !AW.on ? 'Click to start' : AW.end ? tx('Until {0}').replace('{0}', clock(new Date(AW.end))) : 'Until you stop';
      const pick = (on, act, data, body) => `<button class="n-btn${on ? ' yellow' : ''}" type="button" data-act="${act}"${data}>${body}</button>`;
      const presets = [pick(AW.on && !AW.end, 'awGo', ' data-m="0"', `${ic('infinity')}Until I stop`)]
        .concat(AW_PRESETS.map(m => pick(AW.on && AW.total === m * 60, 'awGo', ` data-m="${m}"`, awName(m)))).join('');
      const options = (AW.on && AW.end ? `<button class="n-btn" type="button" data-act="awMore">${ic('plus')}15 min</button>` : '')
        + (AW.on ? `<button class="n-btn red" type="button" data-act="awStop">${ic('x')}Stop</button>` : '')
        + `<button class="n-btn pm-chip${PM.on ? ' on' : ''}" type="button" data-act="awPresent">${ic('presentation')}Present</button>`
        + pick(AW.display, 'awDisplay', '', `${ic('monitor')}Screen stays on`);
      return `<div class="timer"><button class="t-ring awake${AW.on ? ' on' : ''}" type="button" data-act="awToggle" aria-label="${AW.on ? 'Stop keeping awake' : 'Keep awake until I stop'}"><svg viewBox="0 0 128 128"><circle class="bg" cx="64" cy="64" r="56"/><circle class="fg" id="awFg" cx="64" cy="64" r="56" stroke-dasharray="${C2}" stroke-dashoffset="${offset}"/></svg>
        <span class="lbl"><span class="cup">${ic('coffee')}</span><b id="awLbl">${AW.end ? hms(awLeft()) : AW.on ? 'On' : 'Off'}</b><span>${cap}</span></span></button>
        <div class="grow"><div class="n-cap">Keep this computer awake</div><div class="presets">${presets}</div><div class="aw-opts">${options}</div></div></div>`;
    }
  };

  // ======================================================================
  //  CALCULATOR
  // ======================================================================
  const CA = { toks: [], cur: '0', fresh: true, last: null, hist: store.get('calc', [{ e: '0.1 + 0.2', v: '0.3' }, { e: '1,299 × 12', v: '15588' }]) };
  const OPS = { '+': 1, '−': 1, '×': 2, '÷': 2 };
  const tidy = x => Number.isFinite(x) ? String(Number(x.toPrecision(12))) : 'Error';
  function group(s) {
    if (s === 'Error') return s;
    const neg = s.startsWith('-');
    const [i, f] = s.replace('-', '').split('.');
    const g = i.replace(/\B(?=(\d{3})+(?!\d))/g, ',');
    return (neg ? '-' : '') + g + (f !== undefined ? '.' + f : '');
  }
  function evaluate(toks) {
    const out = [toks[0]];
    for (let k = 1; k < toks.length; k += 2) {
      const op = toks[k], n = toks[k + 1];
      if (OPS[op] === 2) { const a = out.pop(); out.push(op === '×' ? a * n : a / n); }
      else { out.push(op, n); }
    }
    let v = out[0];
    for (let k = 1; k < out.length; k += 2) v = out[k] === '+' ? v + out[k + 1] : v - out[k + 1];
    return v;
  }
  function calcKey(k) {
    if (/^[0-9]$/.test(k)) { CA.cur = CA.fresh || CA.cur === '0' ? k : CA.cur.length < 15 ? CA.cur + k : CA.cur; CA.fresh = false; CA.last = null; }
    else if (k === '.') { CA.cur = CA.fresh ? '0.' : CA.cur.includes('.') ? CA.cur : CA.cur + '.'; CA.fresh = false; }
    else if (k === 'AC') { CA.toks = []; CA.cur = '0'; CA.fresh = true; CA.last = null; }
    else if (k === 'C') { CA.cur = '0'; CA.fresh = true; }
    else if (k === '±') { CA.cur = CA.cur.startsWith('-') ? CA.cur.slice(1) : CA.cur === '0' ? '0' : '-' + CA.cur; }
    else if (k === '%') { CA.cur = tidy(parseFloat(CA.cur) / 100); }
    else if (OPS[k]) {
      if (CA.fresh && CA.toks.length && OPS[CA.toks[CA.toks.length - 1]]) CA.toks[CA.toks.length - 1] = k;
      else { CA.toks.push(parseFloat(CA.cur), k); CA.fresh = true; }
      CA.last = k;
    } else if (k === '=') {
      if (!CA.toks.length) return;
      const toks = [...CA.toks, parseFloat(CA.cur)];
      const expr = toks.map(t => typeof t === 'number' ? group(tidy(t)) : t).join(' ');
      const v = tidy(evaluate(toks));
      CA.hist.unshift({ e: expr, v }); CA.hist = CA.hist.slice(0, 20); store.set('calc', CA.hist);
      CA.toks = []; CA.cur = v; CA.fresh = true; CA.last = null;
    }
    refresh();
  }
  const calcView = {
    html() {
      const expr = CA.toks.map(t => typeof t === 'number' ? group(tidy(t)) : t).join(' ');
      const key = (k, cls = '') => `<button class="ck ${cls}${CA.last === k && CA.fresh ? ' sel' : ''}" type="button" data-act="ck" data-k="${k}">${k}</button>`;
      const hasEntry = CA.cur !== '0' && !CA.fresh;
      return `<div class="calc"><div>
          <div class="c-display"><div class="row"><button class="n-icon" type="button" data-act="cCopy" aria-label="Copy the number">${ic('copy')}</button><div class="c-expr grow">${esc(expr)}</div></div><div class="c-val">${group(CA.cur)}</div></div>
          <div class="c-keys">${key(hasEntry ? 'C' : 'AC', 'fn')}${key('±', 'fn')}${key('%', 'fn')}${key('÷', 'op')}${key('7')}${key('8')}${key('9')}${key('×', 'op')}${key('4')}${key('5')}${key('6')}${key('−', 'op')}${key('1')}${key('2')}${key('3')}${key('+', 'op')}${key('0', 'zero')}${key('.')}${key('=', 'op')}</div>
        </div>
        <div class="c-hist"><div class="n-cap">Recent</div><ul>${CA.hist.map((h, i) => `<li data-act="cHist" data-i="${i}"><span>${esc(h.e)}</span>${group(h.v)}</li>`).join('') || '<li class="n-ter">Your sums show here</li>'}</ul></div></div>`;
    }
  };

  // ======================================================================
  //  TELEPROMPTER
  // ======================================================================
  const DEFAULT_SCRIPT = "Welcome to Notcho.\n\nThis is the teleprompter. Your script scrolls right under the camera, so your eyes stay on the lens while you read.\n\nPress the pencil to put your own words here. Slow it down with the turtle, speed it up with the rabbit, and make the text bigger when you sit back from the desk.\n\nThe notch stays open while it runs. Pause it and it folds back into the camera like it was never there.";
  const SPEEDS = [6, 12, 18, 24, 36, 48];
  const PR = { script: store.get('script', DEFAULT_SCRIPT), running: false, y: 0, sp: 2, fs: 24, raf: 0, last: 0 };
  function prLoop(t) {
    const el = $('#prScript');
    if (!el || !PR.running) return;
    const dt = PR.last ? (t - PR.last) / 1000 : 0;
    PR.last = t;
    PR.y += SPEEDS[PR.sp] * 1.6 * dt;
    const max = el.scrollHeight - 140;
    if (PR.y >= max) { PR.y = max; PR.running = false; refresh(); return; }
    el.style.transform = `translateY(${-PR.y}px)`;
    PR.raf = requestAnimationFrame(prLoop);
  }
  function prPlay() {
    PR.running = !PR.running;
    if (PR.running) { const el = $('#prScript'); if (el && PR.y >= el.scrollHeight - 141) PR.y = 0; }
    refresh();
  }
  const prompterView = {
    html() {
      return `<div class="prompter"><div class="script" id="prScript" style="--fs:${PR.fs}px;transform:translateY(${-PR.y}px)">${esc(PR.script === DEFAULT_SCRIPT ? DEFAULT_SCRIPT.split('\n\n').map(tx).join('\n\n') : PR.script)}</div></div>
        <div class="p-ctl">
          <span class="grp"><button class="n-icon" type="button" data-act="prTop" aria-label="Back to the start">${ic('skip-back')}</button><button class="n-icon" type="button" data-act="prNudge" data-d="-40" aria-label="Nudge back">${ic('chevron-up')}</button><button class="n-icon" type="button" data-act="prNudge" data-d="40" aria-label="Nudge forward">${ic('chevron-down')}</button></span>
          <button class="p-play" type="button" data-act="prPlay" aria-label="${PR.running ? 'Pause' : 'Play'}">${ic(PR.running ? 'pause' : 'play')}</button>
          <span class="grp"><button class="n-icon" type="button" data-act="prSpeed" data-d="-1" aria-label="Slower">${ic('turtle')}</button><b class="tnum n-sec" style="width:58px;text-align:center">${SPEEDS[PR.sp]} pt/s</b><button class="n-icon" type="button" data-act="prSpeed" data-d="1" aria-label="Faster">${ic('rabbit')}</button>
            <button class="n-icon" type="button" data-act="prSize" data-d="-2" aria-label="Smaller text" style="font:700 12px var(--sf)">A</button><button class="n-icon" type="button" data-act="prSize" data-d="2" aria-label="Bigger text" style="font:700 18px var(--sf)">A</button>
            <button class="n-icon" type="button" data-act="prEdit" aria-label="Edit the script">${ic('square-pen')}</button></span>
        </div>`;
    },
    mount() { if (PR.running) { PR.last = 0; PR.raf = requestAnimationFrame(prLoop); } },
    unmount() { cancelAnimationFrame(PR.raf); }
  };

  // ======================================================================
  //  UNITS (new in 2.1): a number typed once, shown in every unit
  // ======================================================================
  // Factors to the first-listed base unit; temperature has its own sums.
  const UQ = [
    { n: 'Length', i: 'ruler', d: 2, u: [['Millimeters', 'mm', .001], ['Centimeters', 'cm', .01], ['Meters', 'm', 1], ['Kilometers', 'km', 1000], ['Inches', 'in', .0254], ['Feet', 'ft', .3048], ['Yards', 'yd', .9144], ['Miles', 'mi', 1609.344]] },
    { n: 'Mass', i: 'weight', d: 2, u: [['Grams', 'g', .001], ['Kilograms', 'kg', 1], ['Tonnes', 't', 1000], ['Ounces', 'oz', .028349523125], ['Pounds', 'lb', .45359237], ['Stone', 'st', 6.35029318]] },
    { n: 'Temperature', i: 'thermometer', d: 0, u: [['Celsius', '°C'], ['Fahrenheit', '°F'], ['Kelvins', 'K']] },
    { n: 'Volume', i: 'droplet', d: 1, u: [['Milliliters', 'ml', .001], ['Liters', 'l', 1], ['US cups', 'cup', .2365882365], ['US ounces', 'fl oz', .0295735295625], ['US gallons', 'gal', 3.785411784], ['Imperial gallons', 'gal (UK)', 4.54609]] },
    { n: 'Speed', i: 'gauge', d: 1, u: [['Meters per second', 'm/s', 1], ['Kilometers per hour', 'km/h', 1 / 3.6], ['Miles per hour', 'mph', .44704], ['Knots', 'kn', 1852 / 3600]] },
    { n: 'Data', i: 'hard-drive', d: 3, u: [['Bits', 'b', .125], ['Bytes', 'B', 1], ['Kilobytes', 'KB', 1e3], ['Megabytes', 'MB', 1e6], ['Gigabytes', 'GB', 1e9], ['Terabytes', 'TB', 1e12], ['Mebibytes', 'MiB', 1048576], ['Gibibytes', 'GiB', 1073741824]] },
    { n: 'Time', i: 'clock', d: 3, u: [['Seconds', 's', 1], ['Minutes', 'min', 60], ['Hours', 'h', 3600], ['Days', 'd', 86400], ['Weeks', 'wk', 604800], ['Years', 'yr', 31536000]] },
    { n: 'Area', i: 'square-dashed', d: 1, u: [['Square meters', 'm²', 1], ['Hectares', 'ha', 1e4], ['Square kilometers', 'km²', 1e6], ['Square feet', 'ft²', .09290304], ['Acres', 'ac', 4046.8564224], ['Square miles', 'mi²', 2589988.110336]] }
  ];
  const UN = { q: 0, from: UQ[0].d, input: '1', fresh: true };
  const toK = (v, u) => u === 0 ? v + 273.15 : u === 1 ? (v - 32) * 5 / 9 + 273.15 : v;
  const fromK = (k, u) => u === 0 ? k - 273.15 : u === 1 ? (k - 273.15) * 9 / 5 + 32 : k;
  function unConvert(to) {
    const q = UQ[UN.q], v = parseFloat(UN.input) || 0;
    if (q.n === 'Temperature') return fromK(toK(v, UN.from), to);
    return v * q.u[UN.from][2] / q.u[to][2];
  }
  function unFormat(x) {
    if (!Number.isFinite(x)) return '—';
    const a = Math.abs(x);
    if (a && (a >= 1e12 || a < 1e-6)) return x.toExponential(4).replace('e+', 'E+').replace('e-', 'E-');
    return Number(x.toPrecision(7)).toLocaleString('en-US', { maximumFractionDigits: 10 });
  }
  function unShowInput() {
    const [w, f] = UN.input.split('.');
    const neg = w.startsWith('-');
    const whole = Number(neg ? w.slice(1) : w).toLocaleString('en-US');
    return (neg ? '-' : '') + whole + (f !== undefined ? '.' + f : '');
  }
  function unKey(k) {
    if (k === 'AC') { UN.input = '0'; UN.fresh = true; }
    else if (k === '⌫') { UN.input = UN.fresh || UN.input.length <= 1 || /^-.$/.test(UN.input) ? '0' : UN.input.slice(0, -1); UN.fresh = false; }
    else if (k === '±') { UN.input = UN.input.startsWith('-') ? UN.input.slice(1) : UN.input === '0' ? '0' : '-' + UN.input; UN.fresh = false; }
    else if (k === '.') { if (UN.fresh) UN.input = '0.'; else if (!UN.input.includes('.')) UN.input += '.'; UN.fresh = false; }
    else {
      const neg = UN.input.startsWith('-') && !UN.fresh;
      let d = UN.fresh ? '0' : neg ? UN.input.slice(1) : UN.input;
      if (d.replace(/\D/g, '').length >= 15) return;
      d = d === '0' ? k : d + k;
      UN.input = neg ? '-' + d : d;
      UN.fresh = false;
    }
    unDraw();
  }
  // Keys redraw the numbers in place, as the app does.
  function unDraw() {
    const v = $('#unVal');
    if (!v) return;
    v.textContent = unShowInput();
    $$('[data-un-to]').forEach(el => { el.textContent = unFormat(unConvert(+el.dataset.unTo)); });
  }
  const unitsView = {
    html() {
      const q = UQ[UN.q];
      const quantities = UQ.map((x, i) => `<button class="un-q${i === UN.q ? ' on' : ''}" type="button" data-act="unQ" data-i="${i}">${ic(x.i)}${x.n}</button>`).join('');
      const rows = q.u.map((u, i) => i === UN.from ? '' : `<div class="un-row" role="button" tabindex="0" data-act="unFrom" data-i="${i}"><span class="grow">${u[0]}</span><b data-un-to="${i}">${unFormat(unConvert(i))}</b><span class="n-ter un-ab">${u[1]}</span><button class="n-icon" type="button" data-act="unCopy" data-i="${i}" aria-label="${tx('Copy in {0}').replace('{0}', tx(u[0]))}">${ic('copy')}</button></div>`).join('');
      const key = (k, cls = '') => `<button class="ck ${cls}" type="button" data-act="unKey" data-k="${k}">${k}</button>`;
      return `<div class="units">
        <div class="n-card un-qs">${quantities}</div>
        <div class="un-mid"><div class="n-card un-display"><div class="un-from">${q.u[UN.from][0]}</div><div class="un-val" id="unVal">${unShowInput()}</div></div>
          <div class="n-card un-list">${rows}</div></div>
        <div class="un-keys">${key('AC', 'fn')}${key('⌫', 'fn')}${key('±', 'fn')}${key('7')}${key('8')}${key('9')}${key('4')}${key('5')}${key('6')}${key('1')}${key('2')}${key('3')}${key('0')}${key('.')}<button class="ck un-cp" type="button" data-act="unCopy" data-i="${UN.from}" aria-label="Copy">${ic('copy')}</button></div>
      </div>`;
    }
  };

  // ======================================================================
  //  CONVERTER (new in 2.1): drop a file, pick what it becomes
  // ======================================================================
  // A real picture dropped from your computer really is converted, by the browser's canvas, and saved where you
  // say. Everything else plays along: the app does the real work with Shiny's conversion libraries.
  const CK = {
    image: { ext: ['jpg', 'jpeg', 'png', 'webp', 'gif', 'bmp', 'heic', 'avif'], to: ['JPEG', 'PNG', 'WebP', 'GIF', 'BMP', 'ICO', 'HEIC'], c: '#0a84ff' },
    doc: { ext: ['pdf', 'docx', 'xlsx', 'csv', 'html', 'htm', 'md', 'txt'], to: ['Word', 'Excel', 'CSV', 'HTML', 'PDF', 'Markdown', 'Text'], c: '#ff453a' },
    movie: { ext: ['mov', 'mp4', 'm4v', 'mkv', 'avi', 'webm'], to: ['MP4', 'MOV', 'M4V', 'MKV', 'AVI', 'WebM', 'GIF'], c: '#bf5af2' }
  };
  const NAMES = { jpg: 'JPEG', jpeg: 'JPEG', png: 'PNG', webp: 'WebP', gif: 'GIF', bmp: 'BMP', heic: 'HEIC', avif: 'AVIF', pdf: 'PDF', docx: 'Word', xlsx: 'Excel', csv: 'CSV', html: 'HTML', htm: 'HTML', md: 'Markdown', txt: 'Text', mov: 'MOV', mp4: 'MP4', m4v: 'M4V', mkv: 'MKV', avi: 'AVI', webm: 'WebM' };
  const EXT = { JPEG: 'jpg', PNG: 'png', WebP: 'webp', GIF: 'gif', BMP: 'bmp', ICO: 'ico', HEIC: 'heic', Word: 'docx', Excel: 'xlsx', CSV: 'csv', HTML: 'html', PDF: 'pdf', Markdown: 'md', Text: 'txt', MP4: 'mp4', MOV: 'mov', M4V: 'm4v', MKV: 'mkv', AVI: 'avi', WebM: 'webm' };
  const MIME = { JPEG: 'image/jpeg', PNG: 'image/png', WebP: 'image/webp' };
  const SIZES = ['Original size', '2048 px', '1280 px', '640 px'];
  const MSIZES = ['Original size', '1080p', '720p', '480p'];
  const CV = { items: [], timer: 0 };
  const kb = n => n >= 1048576 ? (n / 1048576).toFixed(1) + ' MB' : Math.max(1, Math.round(n / 1024)) + ' KB';
  function addToConverter(f) {
    const ext = (f.name.split('.').pop() || '').toLowerCase();
    const kind = Object.keys(CK).find(k => CK[k].ext.includes(ext));
    const from = NAMES[ext];
    // A real picture only offers what a browser's canvas can write.
    const can = t => t !== from && (kind !== 'image' || !f.file || MIME[t]);
    const targets = kind ? CK[kind].to.filter(can) : [];
    const it = { id: uid(), name: f.name, kind, from, targets, target: targets[0], size: 0, state: kind && targets.length ? 'ready' : 'unsupported', p: 0, file: f.file, url: null, origin: f.origin,
      details: f.details || (f.file ? kb(f.file.size) : kind === 'movie' ? '2:14 · 1920 × 1080 · 182 MB' : kind === 'image' ? '4032 × 3024 · 3.1 MB' : '240 KB') };
    CV.items.unshift(it);
    if (it.file && kind === 'image') createImageBitmap(it.file).then(b => { it.details = `${b.width} × ${b.height} · ${kb(it.file.size)}`; it.bmp = b; refresh(); }).catch(() => { it.state = 'unsupported'; refresh(); });
    if (S.mode === 'panel' && S.tab === 'converter') refresh();
  }
  async function cvRun(it) {
    if (!it || it.state === 'converting' || it.state === 'unsupported') return;
    it.state = 'converting'; it.p = 0; it.t0 = performance.now();
    refresh();
    const base = it.name.replace(/\.[^.]+$/, '');
    it.out = `${base}.${EXT[it.target]}`;
    if (it.file && it.kind === 'image' && it.bmp) {
      try {
        const edge = [0, 2048, 1280, 640][it.size];
        const s = edge ? Math.min(1, edge / Math.max(it.bmp.width, it.bmp.height)) : 1;
        const cv = document.createElement('canvas');
        cv.width = Math.round(it.bmp.width * s); cv.height = Math.round(it.bmp.height * s);
        const g = cv.getContext('2d');
        if (it.target === 'JPEG') { g.fillStyle = '#fff'; g.fillRect(0, 0, cv.width, cv.height); }
        g.drawImage(it.bmp, 0, 0, cv.width, cv.height);
        const blob = await new Promise(r => cv.toBlob(r, MIME[it.target], .88));
        it.url = URL.createObjectURL(blob);
        it.details = `${cv.width} × ${cv.height} · ${kb(blob.size)}`;
        it.state = 'done';
      } catch { it.state = 'failed'; }
      refresh();
      return;
    }
    // Pretend: a movie takes a few seconds and says how far along it is; the rest is quick.
    const ms = it.kind === 'movie' ? 6500 : 900;
    const tick = () => {
      if (it.state !== 'converting') return;
      it.p = Math.min(1, (performance.now() - it.t0) / ms);
      const bar = $(`#cvb_${it.id}`), txt = $(`#cvt_${it.id}`);
      if (bar) bar.style.width = (it.p * 100).toFixed(1) + '%';
      if (txt) txt.textContent = cvStatus(it);
      if (it.p >= 1) { it.state = 'done'; refresh(); confettiPop(); return; }
      requestAnimationFrame(tick);
    };
    requestAnimationFrame(tick);
  }
  const confettiPop = () => { if (CV.items.every(i => i.state !== 'converting')) toast('Converted. Extra cheese, no extra waiting.', { icon: 'sparkles' }); };
  function cvStatus(it) {
    if (it.state === 'converting') {
      if (it.kind !== 'movie') return tx('Converting to {0}…').replace('{0}', it.target);
      const el = (performance.now() - it.t0) / 1000, left = it.p > .03 ? Math.max(1, Math.ceil(el * (1 - it.p) / it.p)) : 0;
      return tx('Converting to {0} · {1}%').replace('{0}', it.target).replace('{1}', Math.round(it.p * 100)) + (left && el > 1 ? ' ' + tx('· about {0}s left').replace('{0}', left) : '');
    }
    if (it.state === 'done') return tx('Saved as {0}').replace('{0}', it.out);
    if (it.state === 'failed') return tx('Couldn’t convert it. Try another format.');
    if (it.state === 'unsupported') return tx('{0} · nothing here converts this kind of file').replace('{0}', it.details);
    return `${it.from} · ${it.details}`;
  }
  const converterView = {
    html() {
      if (!CV.items.length) return `<div class="drop-zone cv-drop"><div>${ic('refresh-cw')}<div>Drop files on the notch to convert them</div>
        <div class="n-ter" style="font-size:11px;margin-top:4px">A picture, a document or a movie: try one from the desktop below. A real picture from your computer really converts.</div></div></div>`;
      const rows = CV.items.map(it => {
        const chips = it.state === 'converting' || it.state === 'unsupported' ? '' : `<div class="cv-chips"><span class="n-ter">to</span>${it.targets.map(t => `<button class="cv-chip${t === it.target ? ' on' : ''}" type="button" data-act="cvTo" data-id="${it.id}" data-t="${t}">${t}</button>`).join('')}${it.kind === 'image' || it.kind === 'movie' ? `<span class="n-ter">·</span><button class="cv-chip${it.size ? ' size' : ''}" type="button" data-act="cvSize" data-id="${it.id}">${ic('maximize-2')}${(it.kind === 'movie' ? MSIZES : SIZES)[it.size]}</button>` : ''}</div>`;
        const bar = it.state === 'converting' ? `<div class="cv-bar${it.kind === 'movie' ? '' : ' busy'}"><i id="cvb_${it.id}" style="width:${it.kind === 'movie' ? it.p * 100 : 30}%"></i></div>` : '';
        const acts = it.state === 'ready' || it.state === 'failed' ? `<button class="n-btn cv-go" type="button" data-act="cvGo" data-id="${it.id}">${it.state === 'failed' ? 'Try again' : 'Convert'}</button>`
          : it.state === 'done' ? (it.url ? `<a class="n-icon" href="${it.url}" download="${esc(it.out)}" aria-label="${esc(tx('Save {0}').replace('{0}', it.out))}" title="Save it">${ic('download')}</a>` : `<button class="n-icon" type="button" data-act="cvOpen" data-id="${it.id}" aria-label="Open">${ic('external-link')}</button>`) + `<button class="n-icon" type="button" data-act="cvReveal" data-id="${it.id}" aria-label="Reveal">${ic('folder')}</button><button class="n-icon" type="button" data-act="cvTray" data-id="${it.id}" aria-label="Add to the tray" style="color:#64d2ff">${ic('inbox')}</button>`
          : it.state === 'converting' ? `<span class="cv-spin">${ic('loader')}</span>` : '';
        const tone = { converting: 'cv-busy', done: 'cv-ok', failed: 'cv-bad', unsupported: 'cv-warn' }[it.state] || 'n-sec';
        return `<div class="n-card cv-row"><span class="ftype" style="--c:${it.kind ? CK[it.kind].c : '#8e8e93'}"><span>${esc((it.name.split('.').pop() || '').slice(0, 4).toUpperCase())}</span></span>
          <div class="grow cv-info"><b>${esc(it.name)}</b><div class="${tone} cv-st" id="cvt_${it.id}">${esc(cvStatus(it))}</div>${bar}${chips}</div>
          <div class="cv-acts">${acts}${it.state !== 'converting' ? `<button class="n-icon" type="button" data-act="cvRemove" data-id="${it.id}" aria-label="Remove">${ic('x')}</button>` : ''}</div></div>`;
      }).join('');
      const ready = CV.items.filter(i => i.state === 'ready').length;
      return `<div class="cv-list">${rows}</div><div class="tray-foot"><span class="n-sec grow">${tx(CV.items.length === 1 ? '{0} file · drop more on the notch' : '{0} files · drop more on the notch').replace('{0}', CV.items.length)}</span>
        ${ready > 1 ? `<button class="n-btn cv-go" type="button" data-act="cvAll">${ic('refresh-cw')}${tx('Convert all {0}').replace('{0}', ready)}</button>` : ''}
        <button class="n-btn red" type="button" data-act="cvClear">${ic('trash-2')}Clear</button></div>`;
    }
  };


  // ======================================================================
  //  PASSWORDS (new in 2.2): a random password, exactly to the rules
  // ======================================================================
  // Really random: crypto.getRandomValues, with rejection so every character is equally likely.
  const PWK = [
    { k: 'u', label: 'A–Z', name: 'Uppercase', chars: 'ABCDEFGHIJKLMNOPQRSTUVWXYZ' },
    { k: 'l', label: 'a–z', name: 'Lowercase', chars: 'abcdefghijklmnopqrstuvwxyz' },
    { k: 'd', label: '0–9', name: 'Digits', chars: '0123456789' },
    { k: 's', label: '!@#', name: 'Symbols', chars: '!@#$%^&*()-_=+[]{};:,.<>/?~' }
  ];
  const PW_LOOK = 'IlO01o|';
  const PW = store.get('pw', null) || { len: 20, look: false, excl: '', kinds: { u: { on: true, n: 1, ex: false }, l: { on: true, n: 1, ex: false }, d: { on: true, n: 1, ex: false }, s: { on: true, n: 1, ex: false } } };
  PW.picking = false;
  PW.value = '';
  const pwSave = () => store.set('pw', { len: PW.len, look: PW.look, excl: PW.excl, kinds: PW.kinds });
  function pwRand(n) {
    const lim = Math.floor(0x100000000 / n) * n, a = new Uint32Array(1);
    do crypto.getRandomValues(a); while (a[0] >= lim);
    return a[0] % n;
  }
  const pwChars = k => [...PWK.find(x => x.k === k).chars].filter(c => !PW.excl.includes(c) && !(PW.look && PW_LOOK.includes(c))).join('');
  const pwActive = () => PWK.filter(x => PW.kinds[x.k].on && pwChars(x.k).length);
  const pwFiller = () => pwActive().filter(x => !PW.kinds[x.k].ex);
  const pwRequired = () => pwActive().reduce((t, x) => t + PW.kinds[x.k].n, 0);
  const pwFixed = () => !pwFiller().length;
  const pwLength = () => pwFixed() ? pwRequired() : clamp(PW.len, Math.max(4, pwRequired()), Math.max(128, pwRequired()));
  function pwGenerate() {
    const out = [];
    pwActive().forEach(x => { const src = pwChars(x.k); for (let i = 0; i < PW.kinds[x.k].n; i++) out.push(src[pwRand(src.length)]); });
    const pool = pwFiller().map(x => pwChars(x.k)).join('');
    while (pool && out.length < pwLength()) out.push(pool[pwRand(pool.length)]);
    for (let i = out.length - 1; i > 0; i--) { const j = pwRand(i + 1); [out[i], out[j]] = [out[j], out[i]]; }
    PW.value = out.join('');
  }
  function pwBits() {
    const exact = pwActive().filter(x => PW.kinds[x.k].ex);
    let bits = exact.reduce((t, x) => t + PW.kinds[x.k].n * Math.log2(Math.max(1, pwChars(x.k).length)), 0);
    const pool = pwFiller().map(x => pwChars(x.k)).join('').length;
    const rest = pwLength() - exact.reduce((t, x) => t + PW.kinds[x.k].n, 0);
    if (pool > 1) bits += rest * Math.log2(pool);
    return bits;
  }
  const pwStrength = b => b < 45 ? ['Weak', .2, '#ff453a'] : b < 64 ? ['Fair', .45, '#ff9f0a'] : b < 90 ? ['Strong', .75, '#ffd60a'] : ['Very strong', 1, '#30d158'];
  const pwColour = s => s ? [...s].map(c => `<i class="${/[0-9]/.test(c) ? 'pd' : /[A-Za-z]/.test(c) ? '' : 'ps'}">${esc(c)}</i>`).join('') : '<span class="n-ter" style="font-size:13px">Nothing left to make a password from.</span>';
  function pwSettle() { if (!pwFixed()) PW.len = pwLength(); pwGenerate(); pwSave(); }
  function pwDraw() {
    const v = $('#pwVal');
    if (!v) return;
    v.innerHTML = pwColour(PW.value);
    const b = pwBits(), [name, lvl, col] = pwStrength(b);
    $('#pwMeter').style.cssText = `width:${lvl * 100}%;background:${col}`;
    $('#pwStr').textContent = tx('{0} · {1} bits').replace('{0}', tx(name)).replace('{1}', Math.round(b));
    $('#pwLen').textContent = pwLength();
    const sl = $('#pwSlider');
    if (sl) { sl.value = Math.min(64, pwLength()); sl.style.setProperty('--v', (Math.min(64, pwLength()) - 4) / 60 * 100 + '%'); }
    PWK.forEach(x => { const n = $(`#pwN_${x.k}`); if (n) n.textContent = PW.kinds[x.k].n; });
  }
  const passwordsView = {
    html() {
      if (!PW.value) pwGenerate();
      if (PW.picking) {
        const on = new Set(PWK.filter(x => PW.kinds[x.k].on).map(x => x.k));
        const tiles = PWK.map(x => [...x.chars].map(c => {
          const out = PW.excl.includes(c), dim = !on.has(x.k) || (PW.look && PW_LOOK.includes(c));
          return `<button class="pw-tile${out ? ' out' : dim ? ' dim' : ''}" type="button" data-act="pwEx" data-c="${esc(c)}" aria-label="${esc(tx(out ? '{0} excluded' : '{0} used').replace('{0}', c))}">${esc(c)}</button>`;
        }).join('')).join('');
        return `<div class="pw-pick"><div class="row"><b class="grow" style="font-size:13px">${PW.excl ? tx('Leaving out {0}: click one to put it back').replace('{0}', PW.excl.length) : 'Click characters to leave them out'}</b>
          ${PW.excl ? `<button class="n-btn" type="button" data-act="pwExAll">${ic('rotate-ccw')}Put all back</button>` : ''}<button class="n-btn pw-done" type="button" data-act="pwPick">${ic('check')}Done</button></div>
          <div class="pw-grid">${tiles}</div><div class="n-card pw-prev" id="pwVal">${pwColour(PW.value)}</div></div>`;
      }
      const fixed = pwFixed();
      const kinds = PWK.map(x => {
        const k = PW.kinds[x.k], gone = k.on && !pwChars(x.k).length, usable = k.on && !gone;
        return `<div class="pw-row"><button class="pw-chip${k.on ? ' on' : ''}" type="button" data-act="pwKind" data-k="${x.k}">${k.on ? ic('check') : ''}${x.label}</button>
          ${gone ? '<span class="pw-gone">all excluded</span>' : `<button class="pw-mode${k.ex ? ' ex' : ''}${usable ? '' : ' off'}" type="button" data-act="pwMode" data-k="${x.k}">${k.ex ? 'exactly' : 'at least'}</button>`}
          <span class="pw-step${usable ? '' : ' off'}"><button class="ck" type="button" data-act="pwN" data-k="${x.k}" data-d="-1" aria-label="${tx('Fewer {0}').replace('{0}', tx(x.name))}">${ic('minus')}</button><b id="pwN_${x.k}">${k.n}</b><button class="ck" type="button" data-act="pwN" data-k="${x.k}" data-d="1" aria-label="${tx('More {0}').replace('{0}', tx(x.name))}">${ic('plus')}</button></span></div>`;
      }).join('');
      const b = pwBits(), [name, lvl, col] = pwStrength(b), len = pwLength();
      return `<div class="pw">
        <div class="pw-left"><div class="n-card pw-screen"><div class="pw-val" id="pwVal">${pwColour(PW.value)}</div></div>
          <div class="row pw-gauge"><span class="pw-bar grow"><i id="pwMeter" style="width:${lvl * 100}%;background:${col}"></i></span><span class="n-sec" id="pwStr" style="font-size:11px">${tx('{0} · {1} bits').replace('{0}', tx(name)).replace('{1}', Math.round(b))}</span></div>
          <div class="pw-btns"><button class="n-btn" type="button" data-act="pwNew">${ic('refresh-cw')}New</button><button class="n-btn pw-copy" type="button" data-act="pwCopy">${ic('copy')}Copy</button></div></div>
        <div class="pw-opts">
          <div class="pw-row"><b class="pw-lab">Length</b><input class="slider grow${fixed ? ' off' : ''}" id="pwSlider" type="range" min="4" max="64" value="${Math.min(64, len)}" style="--c:#64d2ff;--v:${(Math.min(64, len) - 4) / 60 * 100}%" aria-label="Length">
            <span class="pw-step${fixed ? ' off' : ''}"><button class="ck" type="button" data-act="pwLen" data-d="-1" aria-label="Shorter">${ic('minus')}</button><b id="pwLen">${len}</b><button class="ck" type="button" data-act="pwLen" data-d="1" aria-label="Longer">${ic('plus')}</button></span></div>
          ${kinds}
          <div class="pw-row"><button class="pw-chip${PW.look ? ' on' : ''}" type="button" data-act="pwLook">${PW.look ? ic('check') : ''}No I l 1 O 0</button>
            <button class="pw-chip ex${PW.excl ? ' on' : ''}" type="button" data-act="pwPick">${ic('circle-minus')}${PW.excl ? tx('Excluding {0}').replace('{0}', PW.excl.length) : 'Exclude…'}</button></div>
        </div></div>`;
    },
    mount(wrap) {
      const sl = $('#pwSlider', wrap);
      if (sl) sl.addEventListener('input', () => { if (pwFixed()) return; PW.len = clamp(+sl.value, Math.max(4, pwRequired()), 128); pwSettle(); pwDraw(); });
    }
  };

  // ======================================================================
  //  SHARE (new in 2.2): a folder on this computer, for anyone you give the link
  // ======================================================================
  // Plays along: the app serves a real folder with Shiny.Net.HttpServer, uploads resume over tus and the public
  // link is a real tunnel. Here a couple of visitors drop by once you start.
  const SHA = 'ABCDEFGHJKMNPQRSTUVWXYZ23456789';
  const shCode = () => { const c = Array.from({ length: 8 }, () => SHA[pwRand(SHA.length)]).join(''); return `${c.slice(0, 4)}-${c.slice(4)}`; };
  const SH = { on: false, starting: false, folder: 'Holiday photos', write: store.get('shWrite', false), useCode: store.get('shCode', true), code: store.get('shCodeText', '') || shCode(), tunnel: 'off', url: '', reqs: [], xfers: [], iv: 0, script: [] };
  store.set('shCodeText', SH.code);
  const shLocal = () => 'https://192.168.1.24:47901/';
  const shSize = n => n >= 1e9 ? (n / 1e9).toFixed(1) + ' GB' : n >= 1e6 ? (n / 1e6).toFixed(1) + ' MB' : Math.max(1, Math.round(n / 1e3)) + ' KB';
  const shLeft = s => s < 60 ? tx('{0}s left').replace('{0}', Math.max(1, Math.round(s))) : tx('{0} min left').replace('{0}', Math.round(s / 60));
  function shInvite(url, pub) {
    return [`I'm sharing a folder with you: "${SH.folder}".`, '', `Open it here: ${url}`,
      SH.useCode ? `Access code: ${SH.code}` : 'No code needed: the link is all you need.', '',
      SH.write ? 'You can download files, and upload your own (big uploads pick up where they left off if the connection drops).' : 'You can download anything in it. If a big download stops part way, your browser can resume it.',
      pub ? 'The link works from anywhere, for as long as I\'m sharing.' : 'The link works on the same network as me (the same Wi-Fi).',
      ...(pub ? [] : ['Your browser may say the connection isn\'t private the first time. That\'s this computer\'s own certificate, so it\'s fine to continue.'])].join('\n');
  }
  const shLog = (who, what, tone = '') => { SH.reqs.unshift({ t: new Date(), who, what, tone, at: Date.now() }); SH.reqs = SH.reqs.slice(0, 40); };
  function shStart() {
    SH.starting = true; refresh();
    setTimeout(() => {
      SH.starting = false; SH.on = true; SH.reqs = []; SH.xfers = [];
      const t0 = Date.now(), who = '192.168.1.31';
      // A visitor enters the code, looks around and downloads; later, on read & write, sends something back.
      SH.script = [
        [1500, () => SH.useCode && shLog(who, 'Entered the code', 'ok')],
        [2200, () => shLog(who, 'Opened the share')],
        [3000, () => shLog(who, 'Browsed /')],
        [4200, () => shLog(who, 'Browsed /Lake trip')],
        [5200, () => { shLog(who, 'Downloaded Lake trip/sunset.mov', 'teal'); SH.xfers.unshift({ id: uid(), up: false, name: 'Lake trip/sunset.mov', who, total: 482e6, done: 0, rate: 38e6, state: 'go' }); }],
        [9000, () => shLog('192.168.1.40', 'Opened the share')],
        [14000, () => { if (!SH.write) { shLog('192.168.1.40', 'Refused: upload to a read-only share', 'bad'); return; } shLog('192.168.1.40', 'Uploading Group shot.jpg', 'orange'); SH.xfers.unshift({ id: uid(), up: true, name: 'Group shot.jpg', who: '192.168.1.40', total: 24e6, done: 0, rate: 3.2e6, state: 'go' }); }]
      ].map(([ms, fn]) => ({ at: t0 + ms, fn }));
      clearInterval(SH.iv);
      SH.iv = setInterval(shTick, 500);
      refresh(); renderPeek();
      toast('Sharing “Holiday photos”', { icon: 'folder-up' });
    }, 900);
  }
  function shStop() {
    clearInterval(SH.iv); SH.on = false; SH.tunnel = 'off'; SH.url = ''; SH.script = [];
    SH.xfers.forEach(x => { if (x.state === 'go') x.state = 'cut'; });
    refresh(); renderPeek();
  }
  function shTick() {
    const now = Date.now();
    SH.script.filter(s => !s.ran && s.at <= now).forEach(s => { s.ran = true; s.fn(); if (S.mode === 'panel' && S.tab === 'share') shDrawActivity(true); });
    SH.xfers.filter(x => x.state === 'go').forEach(x => {
      x.speed = x.rate * (.85 + Math.random() * .3);
      x.done = Math.min(x.total, x.done + x.speed / 2);
      if (x.done >= x.total) { x.state = 'done'; x.speed = 0; if (x.up) shLog(x.who, 'Uploaded Group shot.jpg', 'ok'); }
    });
    if (S.mode === 'panel' && S.tab === 'share') shDrawActivity(false);
  }
  // Who's on it: anyone seen in the last two minutes, or with a transfer going.
  function shGlance() {
    if (!SH.on) return null;
    const people = new Set([...SH.reqs.filter(r => Date.now() - r.at < 120e3 && r.tone !== 'bad').map(r => r.who), ...SH.xfers.filter(x => x.state === 'go').map(x => x.who)]);
    if (!people.size) return null;
    const down = SH.xfers.filter(x => x.state === 'go' && !x.up).reduce((t, x) => t + (x.speed || 0), 0);
    const up = SH.xfers.filter(x => x.state === 'go' && x.up).reduce((t, x) => t + (x.speed || 0), 0);
    return { people: people.size, down, up };
  }
  function shXfer(x) {
    const col = x.state === 'done' ? '#30d158' : x.state === 'cut' ? '#ff9f0a' : x.up ? '#ff9f0a' : '#64d2ff', p = x.done / x.total;
    const st = x.state === 'done' ? tx('done') : x.state === 'cut' ? tx('stopped part way, can resume') : `${shSize(x.speed || 0)}/s · ${shLeft((x.total - x.done) / Math.max(1, x.speed || x.rate))}`;
    return `<div class="sh-x"><div class="row"><span style="color:${col}">${ic(x.up ? 'circle-arrow-up' : 'circle-arrow-down')}</span><b class="grow ell">${esc(x.name)}</b><b style="color:${col}">${Math.round(p * 100)}%</b></div>
      <span class="sh-bar"><i style="width:${p * 100}%;background:${col}"></i></span><div class="n-sec sh-st">${tx('{0} of {1}').replace('{0}', shSize(x.done)).replace('{1}', shSize(x.total))} · ${st} · ${esc(x.who)}</div></div>`;
  }
  function shDrawActivity(all) {
    const el = $('#shAct');
    if (!el) return;
    const going = SH.xfers.filter(x => x.state === 'go').length;
    $('#shActT').textContent = going ? tx(going === 1 ? 'Activity · {0} transfer going' : 'Activity · {0} transfers going').replace('{0}', going)
      : SH.reqs.length ? tx(SH.reqs.length === 1 ? 'Activity · {0} request' : 'Activity · {0} requests').replace('{0}', SH.reqs.length) : tx('Activity');
    $('#shX').innerHTML = SH.xfers.slice(0, 2).map(shXfer).join('');
    if (!all) return;
    el.innerHTML = SH.reqs.length ? SH.reqs.map(r => `<div class="sh-r"><span class="n-ter">${clock(r.t)}</span><span class="grow ell sh-${r.tone || 'plain'}">${esc(r.what)}</span><span class="n-ter">${esc(r.who)}</span></div>`).join('')
      : `<div class="n-ter" style="font-size:12px">${SH.on ? 'Nobody\'s opened the share yet.' : 'Share a folder with phones and computers on this network, or with anyone through a public link.'}</div>`;
  }
  const shareView = {
    html() {
      const tunnelText = SH.tunnel === 'on' ? SH.url : SH.tunnel === 'opening' ? 'Opening a public link…' : !SH.on ? 'Off' : SH.useCode ? 'Off · anyone on the internet, with the code' : 'Off · anyone on the internet';
      return `<div class="share">
        <div class="sh-ctl">
          <div class="sh-line"><button class="sh-go${SH.on ? ' stop' : ''}" type="button" data-act="shGo" ${SH.starting ? 'disabled' : ''}>${ic(SH.on ? 'square' : 'play')}${SH.on ? 'Stop sharing' : 'Start sharing'}</button>
            <span class="grow sh-status${SH.on ? ' on' : ''}">${SH.starting ? 'Starting…' : SH.on ? (SH.write ? 'Sharing · read & write · HTTPS' : 'Sharing · read only · HTTPS') : 'Not sharing'}</span></div>
          <div class="sh-line"><span style="color:#0a84ff">${ic('folder')}</span><b class="grow ell">${esc(SH.folder)}</b><button class="n-btn sh-sm" type="button" data-act="shFolder">Choose…</button></div>
          <div class="sh-line"><button class="sh-chip ro${SH.write ? '' : ' on'}" type="button" data-act="shWrite" data-w="0">${ic('circle-arrow-down')}Read only</button><button class="sh-chip rw${SH.write ? ' on' : ''}" type="button" data-act="shWrite" data-w="1">${ic('circle-arrow-up')}Read &amp; write</button></div>
          <div class="sh-line"><button class="sh-chip code${SH.useCode ? ' on' : ''}" type="button" data-act="shCodeT">${ic('lock')}${SH.useCode ? 'Code' : 'No code'}</button>
            ${SH.useCode ? `<b class="grow sh-code">${SH.code}</b><button class="n-icon sh-ib" type="button" data-act="shNewCode" title="New code (signs everyone out)" aria-label="New code">${ic('refresh-cw')}</button>` : '<span class="grow sh-open">Anyone with the address</span>'}</div>
          <div class="sh-line"><span class="sh-pill">This network</span><span class="grow ell n-sec sh-url">${SH.on ? shLocal() : 'Start sharing to get an address'}</span>${SH.on ? `<button class="n-icon sh-ib" type="button" data-act="shCopy" data-pub="0" title="Copy an invitation" aria-label="Copy an invitation with this network's address">${ic('copy')}</button>` : ''}</div>
          <div class="sh-line"><button class="sh-chip link${SH.tunnel !== 'off' ? ' on' : ''}" type="button" data-act="shTunnel" ${SH.on ? '' : 'disabled'}>${ic('link')}Public link</button><span class="grow ell n-sec sh-url">${esc(tunnelText)}</span>${SH.tunnel === 'on' ? `<button class="n-icon sh-ib" type="button" data-act="shCopy" data-pub="1" title="Copy an invitation" aria-label="Copy an invitation with the public link">${ic('copy')}</button>` : ''}</div>
        </div>
        <div class="n-card sh-act"><b id="shActT" style="font-size:12px">Activity</b><div id="shX"></div><div class="sh-reqs" id="shAct"></div></div>
      </div>`;
    },
    mount() { shDrawActivity(true); }
  };

  // ======================================================================
  //  NOTCHODECK (new in 2.0): keys that drive the rest of this copy
  // ======================================================================
  const ND = { remote: false, code: '', volumeBefore: 55, ticker: 0 };
  const ndQr = () => {
    const n = 21, cells = [];
    let seed = 11;
    const rand = () => (seed = (seed * 16807) % 2147483647) / 2147483647;
    const finder = (x, y) => x < 7 && y < 7 || x >= n - 7 && y < 7 || x < 7 && y >= n - 7;
    for (let y = 0; y < n; y++) for (let x = 0; x < n; x++) if (!finder(x, y) && rand() > .5) cells.push(`<rect x="${x}" y="${y}" width="1" height="1"/>`);
    const fp = (x, y) => `<rect x="${x}" y="${y}" width="7" height="7"/><rect x="${x + 1}" y="${y + 1}" width="5" height="5" fill="#fff"/><rect x="${x + 2}" y="${y + 2}" width="3" height="3"/>`;
    return `<svg viewBox="-1 -1 ${n + 2} ${n + 2}" shape-rendering="crispEdges"><rect x="-1" y="-1" width="${n + 2}" height="${n + 2}" fill="#fff"/><g fill="#000">${fp(0, 0)}${fp(n - 7, 0)}${fp(0, n - 7)}${cells.join('')}</g></svg>`;
  };
  // What each key looks like now, and what it does. Active keys glow in their colour, as in the app.
  const NDK = [
    () => ({ i: 'skip-back', l: 'Previous', run: () => A.mPrev() }),
    () => ({ i: M.playing ? 'pause' : 'play', l: M.playing ? 'Pause' : 'Play', on: M.playing, ink: '#30D158', run: () => A.mPlay() }),
    () => ({ i: 'skip-forward', l: 'Next', run: () => A.mNext() }),
    () => ({ i: 'volume-1', l: 'Quieter', run: () => pressKey('vol-down') }),
    () => ({ i: 'volume-2', l: 'Louder', run: () => pressKey('vol-up') }),
    () => ({ i: S.volume === 0 ? 'volume-x' : 'volume-2', l: S.volume === 0 ? 'Muted' : 'Mute', on: S.volume === 0, bg: S.volume === 0 ? '#FF453A' : '#5E5CE6', run: () => { if (S.volume === 0) setVolume(ND.volumeBefore || 55); else { ND.volumeBefore = S.volume; setVolume(0); } renderControls(); } }),
    () => ({ i: 'coffee', l: AW.on ? 'Awake' : 'Keep awake', on: AW.on, ink: '#FFD60A', run: () => A.awToggle() }),
    () => ({ i: 'hourglass', l: TM.running ? mss(Math.ceil(timeLeft())) : '5 min', on: TM.running, ink: '#FF9F0A', run: () => TM.running ? A.tmCancel() : startTimer(300) }),
    () => ({ i: 'sun', l: 'Brighter', run: () => pressKey('bright-up') }),
    () => ({ i: 'party-popper', l: 'Fiesta', bg: '#FF9F0A', ink: '#1a0d05', run: () => nachoRain() }),
    () => ({ i: 'globe', l: 'shinylib.net', bg: '#0A84FF', run: () => toast('On your Mac, this opens shinylib.net', { icon: 'globe' }) }),
    () => ({ i: 'rocket', l: 'Spotify', bg: '#1DB954', ink: '#06210f', run: () => toast('On your Mac, this opens Spotify', { icon: 'rocket' }) }),
    () => ({ i: 'layers', l: 'Stand-up', bg: '#C62A1F', run: () => ndStandUp() }),
    () => ({ i: 'presentation', l: PM.on ? 'Presenting' : 'Present', on: PM.on, ink: '#FF9F0A', run: () => presentToggle() }),
    () => ({ i: 'folder', l: 'More', run: () => { const d = document.getElementById('deck'); if (d) d.scrollIntoView({ behavior: reduced ? 'auto' : 'smooth' }); else location.href = 'deck.html'; } })
  ];
  // A multi action: pause the music, start a 15-minute timer, keep awake. Three steps, one key.
  function ndStandUp() {
    if (M.playing) A.mPlay();
    startTimer(15 * 60);
    if (!AW.on) awStart(0);
    toast('Stand-up: paused the music, 15-minute timer, keeping awake. 3 steps, 1 key.', { icon: 'layers' });
  }
  const deckView = {
    html() {
      const keys = NDK.map((k, n) => {
        const f = k();
        return `<button class="dkk${f.on ? ' active' : ''}" type="button" data-act="nd" data-k="${n}" style="--bg:${f.bg || '#1C1C1E'};--ink:${'on' in f ? (f.on ? f.ink || '#fff' : '#fff') : f.ink || '#fff'}" aria-label="${esc(f.l)}"><span class="dkk-ic">${ic(f.i)}</span><span class="dkk-l">${esc(f.l)}</span></button>`;
      }).join('');
      const pair = ND.remote ? `<div class="nd-pair"><div class="dk-qrcard">${ndQr()}</div><div><b>Use this deck on your phone</b><p>Scan with the phone's camera, or open <span style="color:var(--n-teal)">http://192.168.0.42:47800</span> and enter the code.</p><div class="nd-code">${ND.code.slice(0, 3)} ${ND.code.slice(3)}</div><p>On your Mac, that's real. Here, scroll down for the phone.</p></div></div>` : '';
      return `<div class="nd"><div class="nd-bar"><div class="n-cap">NotchoDeck</div><div class="grp">
          <button class="n-btn" type="button" data-act="ndEdit">${ic('square-pen')}Edit</button>
          <button class="n-btn${ND.remote ? ' yellow' : ''}" type="button" data-act="ndRemote">${ic('radio')}Remote</button></div></div>
        ${pair}<div class="dk-bezel"><div class="dk-keys">${keys}</div></div></div>`;
    },
    mount() { clearInterval(ND.ticker); ND.ticker = setInterval(() => { if (S.tab === 'deck' && S.mode === 'panel') refresh(); }, 1000); },
    unmount() { clearInterval(ND.ticker); }
  };

  // ======================================================================
  //  TRANSLATION (new in 4.0): typed right in the card, or said, and read aloud
  //  The app sends the text to MyMemory, or DeepL with your key. This copy carries a small phrasebook
  //  instead, so nothing you type here leaves the page.
  // ======================================================================
  const LANGS = [['en', 'English', 'en-US'], ['es', 'Spanish', 'es-ES'], ['fr', 'French', 'fr-FR'], ['de', 'German', 'de-DE'], ['it', 'Italian', 'it-IT'], ['pt', 'Portuguese', 'pt-PT'], ['nl', 'Dutch', 'nl-NL']];
  const langName = c => (LANGS.find(l => l[0] === c) || [c, c])[1];
  const PHRASES = [
    { en: 'The quarterly review moved to Thursday afternoon. Bring the updated slides.', es: 'La revisión trimestral se ha trasladado al jueves por la tarde. Traiga las diapositivas actualizadas.', fr: 'La revue trimestrielle a été déplacée à jeudi après-midi. Apportez les diapositives mises à jour.', de: 'Die Quartalsbesprechung wurde auf Donnerstagnachmittag verschoben. Bringen Sie die aktualisierten Folien mit.', it: 'La revisione trimestrale è stata spostata a giovedì pomeriggio. Porta le slide aggiornate.', pt: 'A revisão trimestral foi transferida para quinta-feira à tarde. Traga os slides atualizados.', nl: "De kwartaalbespreking is verplaatst naar donderdagmiddag. Neem de bijgewerkte dia's mee." },
    { en: 'Where can I get the best nachos in town?', es: '¿Dónde puedo comer los mejores nachos de la ciudad?', fr: 'Où puis-je manger les meilleurs nachos de la ville ?', de: 'Wo bekomme ich die besten Nachos der Stadt?', it: 'Dove posso mangiare i migliori nachos della città?', pt: 'Onde posso comer os melhores nachos da cidade?', nl: "Waar kan ik de beste nacho's van de stad krijgen?" },
    { en: 'Extra cheese, please.', es: 'Más queso, por favor.', fr: "Plus de fromage, s'il vous plaît.", de: 'Extra Käse, bitte.', it: 'Formaggio extra, per favore.', pt: 'Queijo extra, por favor.', nl: 'Extra kaas, alstublieft.' },
    { en: 'The meeting starts in five minutes.', es: 'La reunión empieza en cinco minutos.', fr: 'La réunion commence dans cinq minutes.', de: 'Das Meeting beginnt in fünf Minuten.', it: 'La riunione inizia tra cinque minuti.', pt: 'A reunião começa em cinco minutos.', nl: 'De vergadering begint over vijf minuten.' },
    { en: 'Thank you very much!', es: '¡Muchas gracias!', fr: 'Merci beaucoup !', de: 'Vielen Dank!', it: 'Grazie mille!', pt: 'Muito obrigado!', nl: 'Hartelijk dank!' }
  ];
  // Word by word, for anything the phrasebook doesn't know: [es, fr, de, it, pt, nl].
  const WORDS = {
    hello: ['hola', 'bonjour', 'hallo', 'ciao', 'olá', 'hallo'], goodbye: ['adiós', 'au revoir', 'tschüss', 'arrivederci', 'adeus', 'tot ziens'],
    good: ['bueno', 'bon', 'gut', 'buono', 'bom', 'goed'], morning: ['mañana', 'matin', 'Morgen', 'mattina', 'manhã', 'ochtend'], night: ['noche', 'nuit', 'Nacht', 'notte', 'noite', 'nacht'],
    thanks: ['gracias', 'merci', 'danke', 'grazie', 'obrigado', 'bedankt'], yes: ['sí', 'oui', 'ja', 'sì', 'sim', 'ja'], no: ['no', 'non', 'nein', 'no', 'não', 'nee'],
    please: ['por favor', "s'il vous plaît", 'bitte', 'per favore', 'por favor', 'alstublieft'], cheese: ['queso', 'fromage', 'Käse', 'formaggio', 'queijo', 'kaas'],
    nachos: ['nachos', 'nachos', 'Nachos', 'nachos', 'nachos', "nacho's"], meeting: ['reunión', 'réunion', 'Meeting', 'riunione', 'reunião', 'vergadering'],
    today: ['hoy', "aujourd'hui", 'heute', 'oggi', 'hoje', 'vandaag'], tomorrow: ['mañana', 'demain', 'morgen', 'domani', 'amanhã', 'morgen'],
    coffee: ['café', 'café', 'Kaffee', 'caffè', 'café', 'koffie'], water: ['agua', 'eau', 'Wasser', 'acqua', 'água', 'water'], friend: ['amigo', 'ami', 'Freund', 'amico', 'amigo', 'vriend'],
    the: ['el', 'le', 'der', 'il', 'o', 'de'], is: ['es', 'est', 'ist', 'è', 'é', 'is'], and: ['y', 'et', 'und', 'e', 'e', 'en'], with: ['con', 'avec', 'mit', 'con', 'com', 'met'],
    i: ['yo', 'je', 'ich', 'io', 'eu', 'ik'], love: ['amo', "j'aime", 'liebe', 'amo', 'amo', 'hou van'], music: ['música', 'musique', 'Musik', 'musica', 'música', 'muziek'],
    weather: ['tiempo', 'météo', 'Wetter', 'meteo', 'tempo', 'weer'], computer: ['ordenador', 'ordinateur', 'Computer', 'computer', 'computador', 'computer'],
    phone: ['teléfono', 'téléphone', 'Telefon', 'telefono', 'telefone', 'telefoon'], screen: ['pantalla', 'écran', 'Bildschirm', 'schermo', 'ecrã', 'scherm'],
    time: ['tiempo', 'temps', 'Zeit', 'tempo', 'tempo', 'tijd'], where: ['dónde', 'où', 'wo', 'dove', 'onde', 'waar'], what: ['qué', 'quoi', 'was', 'cosa', 'o que', 'wat'],
    my: ['mi', 'mon', 'mein', 'mio', 'meu', 'mijn'], your: ['tu', 'ton', 'dein', 'tuo', 'teu', 'jouw'], new: ['nuevo', 'nouveau', 'neu', 'nuovo', 'novo', 'nieuw'],
    day: ['día', 'jour', 'Tag', 'giorno', 'dia', 'dag'], big: ['grande', 'grand', 'groß', 'grande', 'grande', 'groot'], hot: ['caliente', 'chaud', 'heiß', 'caldo', 'quente', 'heet'],
    see: ['ver', 'voir', 'sehen', 'vedere', 'ver', 'zien'], later: ['luego', 'plus tard', 'später', 'dopo', 'depois', 'later'], you: ['tú', 'tu', 'du', 'tu', 'você', 'jij'],
    slides: ['diapositivas', 'diapositives', 'Folien', 'slide', 'slides', "dia's"], notch: ['muesca', 'encoche', 'Notch', 'notch', 'entalhe', 'notch']
  };
  const TR = { from: 'auto', to: 'es', text: '', out: '', detected: 'en', pick: null, listening: false, t: 0, rec: null };
  const norm = t => t.trim().toLowerCase().replace(/[\s¿¡]+/g, ' ').replace(/[ .!?,]+$/, '');
  function trDetect(text) {
    const n = norm(text);
    for (const p of PHRASES) for (const [c] of LANGS) if (norm(p[c]) === n) return c;
    const words = n.split(/[^\p{L}']+/u).filter(Boolean);
    const score = { en: words.filter(w => WORDS[w]).length };
    LANGS.slice(1).forEach(([c], i) => { score[c] = words.filter(w => Object.values(WORDS).some(v => v[i].toLowerCase() === w)).length; });
    return Object.entries(score).sort((a, b) => b[1] - a[1])[0][1] > 0 ? Object.entries(score).sort((a, b) => b[1] - a[1])[0][0] : 'en';
  }
  function trWords(text, from, to) {
    const fi = LANGS.findIndex(l => l[0] === from) - 1, ti = LANGS.findIndex(l => l[0] === to) - 1;
    return text.replace(/[\p{L}']+/gu, w => {
      const lw = w.toLowerCase();
      const en = from === 'en' ? (WORDS[lw] ? lw : null) : Object.keys(WORDS).find(k => WORDS[k][fi].toLowerCase() === lw);
      if (!en) return w;
      const out = to === 'en' ? en : WORDS[en][ti];
      return w[0] === w[0].toUpperCase() ? out[0].toUpperCase() + out.slice(1) : out;
    });
  }
  function translate(text, from, to) {
    if (!text.trim() || from === to) return text;
    const n = norm(text);
    const p = PHRASES.find(x => norm(x[from]) === n);
    return p ? p[to] : trWords(text, from, to);
  }
  const trFrom = () => TR.from === 'auto' ? TR.detected : TR.from;
  function trRun(now) {
    clearTimeout(TR.t);
    const go = () => {
      TR.detected = trDetect(TR.text);
      if (TR.from === 'auto' && TR.detected === TR.to) TR.to = TR.detected === 'en' ? 'es' : 'en';
      TR.out = translate(TR.text, trFrom(), TR.to);
      trPaint();
    };
    if (now) go(); else { TR.t = setTimeout(go, 450); const o = $('#trOut'); if (o && TR.text.trim()) o.classList.add('busy'); }
  }
  function trPaint() {
    const o = $('#trOut');
    if (!o) return;
    o.classList.remove('busy');
    o.textContent = TR.out || '';
    o.classList.toggle('ph', !TR.out);
    if (!TR.out) o.textContent = 'The translation shows here as you pause.';
    const f = $('#trFromName');
    if (f) f.textContent = TR.from === 'auto' ? (TR.text.trim() ? tx('{0} (detected)').replace('{0}', tx(langName(TR.detected))) : 'Detect language') : langName(TR.from);
    const l = $('#trLeftCap');
    if (l) l.textContent = langName(trFrom());
    const r = $('#trRightCap');
    if (r) r.textContent = langName(TR.to);
  }
  function speak(text, lang) {
    if (!('speechSynthesis' in window) || !text.trim()) { toast('This browser has no voices to read it with. The app uses the computer\'s own.', { icon: 'volume-x' }); return; }
    speechSynthesis.cancel();
    const u = new SpeechSynthesisUtterance(text);
    u.lang = (LANGS.find(l => l[0] === lang) || LANGS[0])[2];
    speechSynthesis.speak(u);
  }
  const SR = window.SpeechRecognition || window.webkitSpeechRecognition;
  function trListen() {
    if (TR.listening) { if (TR.rec) TR.rec.stop(); TR.listening = false; refresh(); return; }
    if (!SR) {
      // No recognizer in this browser: say a sample instead, the way Whisper hands back a phrase once you pause.
      TR.listening = true; refresh();
      setTimeout(() => { TR.listening = false; TR.text = PHRASES[1][trFrom()] || PHRASES[1].en; trRun(true); refresh(); toast('This browser can\'t listen, so here\'s a sample. In the app, Speak uses Apple\'s recognizer or Whisper.', { icon: 'mic' }); }, 1500);
      return;
    }
    const r = new SR();
    r.lang = (LANGS.find(l => l[0] === trFrom()) || LANGS[0])[2];
    r.interimResults = true;
    r.onresult = e => { TR.text = Array.from(e.results).map(x => x[0].transcript).join(' '); const i = $('#trIn'); if (i) i.value = TR.text; trRun(); };
    r.onend = () => { TR.listening = false; TR.rec = null; trRun(true); if (S.tab === 'translation') refresh(); };
    r.onerror = () => toast('The microphone wasn\'t allowed, so nothing was heard', { icon: 'mic-off' });
    TR.rec = r; TR.listening = true; r.start(); refresh();
  }
  const translationView = {
    html() {
      if (TR.pick) {
        const cells = (TR.pick === 'from' ? [['auto', 'Detect language']] : []).concat(LANGS.map(l => [l[0], l[1]]))
          .map(([c, n]) => `<button class="tr-lang${(TR.pick === 'from' ? TR.from : TR.to) === c ? ' on' : ''}" type="button" data-act="trSet" data-c="${c}">${n}</button>`).join('');
        return `<div class="tr-head"><span class="n-cap grow">${TR.pick === 'from' ? 'Translate from' : 'Translate into'}</span><button class="n-btn" type="button" data-act="trPick" data-w="">Done</button></div>
          <div class="tr-grid">${cells}</div><p class="n-ter" style="margin:8px 2px 0;font-size:11px">The app has 32 languages; this copy's phrasebook has seven.</p>`;
      }
      const fromLbl = TR.from === 'auto' ? (TR.text.trim() ? tx('{0} (detected)').replace('{0}', tx(langName(TR.detected))) : 'Detect language') : langName(TR.from);
      return `<div class="tr-head">
          <button class="n-btn" type="button" data-act="trPick" data-w="from">${ic(TR.from === 'auto' ? 'sparkles' : 'chevron-down')}<span id="trFromName">${fromLbl}</span></button>
          <button class="n-icon tr-swap" type="button" data-act="trSwap" aria-label="Swap the languages">${ic('arrow-left-right')}</button>
          <button class="n-btn tr-to" type="button" data-act="trPick" data-w="to">${ic('chevron-down')}${langName(TR.to)}</button>
          <span class="grow"></span><span class="n-ter ell" style="font-size:11px;min-width:0">A phrasebook here · MyMemory or DeepL in the app</span></div>
        <div class="tr-cards">
          <div class="n-card tr-card"><div class="row"><span class="n-cap grow" id="trLeftCap">${langName(trFrom())}</span><button class="n-icon" type="button" data-act="trSay" data-side="in" aria-label="Read it aloud">${ic('volume-2')}</button></div>
            <textarea id="trIn" class="tr-in" placeholder="Type or paste here. On a Mac you type right in the notch." spellcheck="false">${esc(TR.text)}</textarea>
            <div class="row"><button class="n-btn" type="button" data-act="trPaste">${ic('clipboard-paste')}Paste</button><button class="n-btn${TR.listening ? ' red live' : ' red'}" type="button" data-act="trSpeak">${ic(TR.listening ? 'square' : 'mic')}${TR.listening ? 'Listening…' : 'Speak'}</button><button class="n-icon" type="button" data-act="trClear" aria-label="Clear">${ic('x')}</button></div></div>
          <div class="n-card tr-card"><div class="row"><span class="n-cap grow" id="trRightCap" style="color:var(--n-teal)">${langName(TR.to)}</span><button class="n-icon" type="button" data-act="trSay" data-side="out" aria-label="Read the translation aloud" style="color:var(--n-teal)">${ic('volume-2')}</button></div>
            <div id="trOut" class="tr-out${TR.out ? '' : ' ph'}">${TR.out ? esc(TR.out) : 'The translation shows here as you pause.'}</div>
            <div class="row"><button class="n-btn tr-copy" type="button" data-act="trCopy">${ic('copy')}Copy</button><button class="n-btn" type="button" data-act="trSay" data-side="out" style="color:var(--n-orange)">${ic('volume-2')}Listen</button></div></div>
        </div>
        <div class="tr-samples">${PHRASES.slice(0, 4).map((p, i) => `<button type="button" data-act="trSample" data-i="${i}">${esc(p.en)}</button>`).join('')}</div>`;
    }
  };

  // ======================================================================
  //  POST (new in 4.1): write a post once, with @Alias for people, and copy it as each network needs it.
  //  X and Bluesky get the person's handle; LinkedIn and Facebook only tag someone picked from their own
  //  typeahead, so they get the name to type @ before. Discord gets <@id> for a user ID, else @username.
  //  Each network counts the length its own way, out of the most it takes.
  // ======================================================================
  const PO_NETS = [
    { id: 'x', name: 'X', limit: 280, c: '#ffffff' },
    { id: 'bluesky', name: 'Bluesky', limit: 300, c: '#1185FE' },
    { id: 'linkedin', name: 'LinkedIn', limit: 3000, c: '#64d2ff' },
    { id: 'facebook', name: 'Facebook', limit: 63206, c: '#7EA6FF' },
    { id: 'discord', name: 'Discord', limit: 2000, c: '#949CF7' }
  ];
  const PO_PEOPLE = [
    { alias: 'Jon', name: 'Jon Smith', x: 'jonsmith', bluesky: 'jon', linkedin: '', facebook: '', discord: 'jonsmith' },
    { alias: 'Priya', name: 'Priya Patel', x: 'priya_builds', bluesky: 'priya.dev', linkedin: 'Priya Patel', facebook: 'Priya P.', discord: '284719305612847193' },
    { alias: 'Sam', name: 'Sam Lee', x: '', bluesky: 'samlee', linkedin: 'Samuel Lee', facebook: '', discord: '' }
  ];
  const PO = { text: store.get('postDraft', 'Notcho 4.1 is out! Thanks @Jon and @Priya for the testing. https://shinysoftware.github.io/Notcho/'), net: store.get('postNet', 'x'), picking: false };
  const poNet = () => PO_NETS.find(n => n.id === PO.net) || PO_NETS[0];
  const poMention = (p, net) => {
    const there = (p[net] || '').trim().replace(/^@/, '');
    if (!there) return p.name;
    if (net === 'x') return '@' + there;
    if (net === 'bluesky') return '@' + (there.includes('.') ? there : there + '.bsky.social');
    if (net === 'discord') return /^\d{17,20}$/.test(there) ? `<@${there}>` : '@' + there;
    return there;
  };
  const poRender = (text, net) => text.replace(/(?<![\p{L}\p{N}_@.])@([\p{L}\p{N}_]+(?:\.[\p{L}\p{N}_]+)*)/gu, (m, a) => {
    const p = PO_PEOPLE.find(x => x.alias.toLowerCase() === a.toLowerCase());
    return p ? poMention(p, net) : m;
  });
  const poWeightX = s => [...s].reduce((n, ch) => { const c = ch.codePointAt(0); return n + ((c <= 4351 || (c >= 8192 && c <= 8205) || (c >= 8208 && c <= 8223) || (c >= 8242 && c <= 8247)) ? 1 : 2); }, 0);
  function poCount(text, net) {
    const t = text.normalize('NFC');
    if (net === 'x') { let total = 0, last = 0; for (const m of t.matchAll(/https?:\/\/\S+/g)) { total += poWeightX(t.slice(last, m.index)) + 23; last = m.index + m[0].length; } return total + poWeightX(t.slice(last)); }
    if (net === 'bluesky') return 'Segmenter' in Intl ? [...new Intl.Segmenter().segment(t)].length : [...t].length;
    return [...t].length;
  }
  const poMentioned = () => { const a = new Set([...PO.text.matchAll(/@([\p{L}\p{N}_]+)/gu)].map(m => m[1].toLowerCase())); return PO_PEOPLE.filter(p => a.has(p.alias.toLowerCase())); };
  function poLeft(net) {
    const n = poCount(poRender(PO.text, net.id), net.id), left = net.limit - n;
    return left < 0 ? `<b style="color:var(--n-red)">${tx('{0} over').replace('{0}', (-left).toLocaleString())}</b>` : `${n.toLocaleString()} / ${net.limit.toLocaleString()}`;
  }
  function poPaint() {
    store.set('postDraft', PO.text);
    const net = poNet(), out = poRender(PO.text, net.id);
    const o = $('#poOut');
    if (!o) return;
    o.textContent = out.trim() ? out : tx('The post, as {0} needs it, shows here.').replace('{0}', net.name);
    o.classList.toggle('ph', !out.trim());
    PO_NETS.forEach(n => { const c = $(`#poCnt-${n.id}`); if (c) c.innerHTML = poLeft(n); });
    const tip = $('#poTip');
    if (tip) tip.innerHTML = poTip(net);
  }
  function poTip(net) {
    if (net.id === 'x' || net.id === 'bluesky' || net.id === 'discord') return '';
    const names = poMentioned().map(p => poMention(p, net.id));
    return names.length ? `${ic('at-sign')}<span>${tx('Type @ before each name on {0}: {1}').replace('{0}', net.name).replace('{1}', names.map(esc).join(', '))}</span>` : '';
  }
  const postView = {
    html() {
      if (PO.picking) {
        return `<div class="tr-head"><span class="n-cap grow">Mention someone</span><button class="n-btn" type="button" data-act="poPick">Done</button></div>
          <div class="po-people">${PO_PEOPLE.map(p => `<button type="button" class="po-person" data-act="poAdd" data-a="${p.alias}"><b>@${p.alias}</b><span>${esc(p.name)}</span></button>`).join('')}</div>
          <p class="n-ter" style="margin:8px 2px 0;font-size:11px">In the app, people come from Settings ▸ Post, with their handle or name on each network.</p>`;
      }
      const net = poNet(), out = poRender(PO.text, net.id);
      return `<div class="tr-head po-nets">${PO_NETS.map(n => `<button class="po-net${n.id === net.id ? ' on' : ''}" style="--c:${n.c}" type="button" data-act="poNet" data-n="${n.id}">${n.name}<small id="poCnt-${n.id}">${poLeft(n)}</small></button>`).join('')}</div>
        <div class="tr-cards">
          <div class="n-card tr-card"><div class="row"><span class="n-cap grow">Post</span></div>
            <textarea id="poIn" class="tr-in" placeholder="Write the post once. Type @ and an alias to mention someone." spellcheck="false">${esc(PO.text)}</textarea>
            <div class="row"><button class="n-btn" type="button" data-act="poPick">${ic('at-sign')}Mention</button><button class="n-btn" type="button" data-act="poPaste">${ic('clipboard-paste')}Paste</button><button class="n-icon" type="button" data-act="poClear" aria-label="Clear">${ic('x')}</button></div></div>
          <div class="n-card tr-card"><div class="row"><span class="n-cap grow" style="color:${net.c}">${net.name}</span></div>
            <div id="poOut" class="tr-out${out.trim() ? '' : ' ph'}">${out.trim() ? esc(out) : tx('The post, as {0} needs it, shows here.').replace('{0}', net.name)}</div>
            <div class="po-tip" id="poTip">${poTip(net)}</div>
            <div class="row"><button class="n-btn tr-copy" type="button" data-act="poCopy">${ic('copy')}${tx('Copy for {0}').replace('{0}', net.name)}</button></div></div>
        </div>`;
    }
  };

  // ======================================================================
  //  DISPLAY (new in 4.0): brightness, contrast and resolution for every monitor
  //  The built-in panel's brightness dims this page, and its "looks like" sizes zoom it. A new
  //  resolution is a trial: 15 seconds to keep it, or it goes back by itself.
  // ======================================================================
  const DS = {
    mons: [
      { id: 'b', name: 'Built-in Retina Display', icon: 'laptop', hz: 120, px: '3024 × 1964', looks: true, contrast: null, note: 'Built-in displays have no contrast control',
        res: [['1147 × 745', 1.22], ['1352 × 878', 1.1], ['1512 × 982', 1], ['1800 × 1169', .86]], cur: 2, def: 2 },
      { id: 'x', name: 'LG UltraFine 27', icon: 'monitor', hz: 60, px: '3840 × 2160', looks: false, bright: 72, contrast: 50, via: 'DDC/CI',
        res: [['1920 × 1080', 1], ['2560 × 1440', 1], ['3008 × 1692', 1], ['3840 × 2160', 1]], cur: 1, def: 1 }
    ],
    pending: null,
    // Virtual displays (new in 4.2): [w, h, hidpi], each with a window shown or not.
    virt: [],
    sizes: [[1280, 720, false], [1920, 1080, false], [2560, 1440, false], [3840, 2160, false], [1920, 1080, true]]
  };
  const dsVName = ([w, h, hi]) => `${w} × ${h}${hi ? ' HiDPI' : ''}`;
  function dsVirtSizes(v) {
    return DS.sizes.map((s, i) => {
      const on = v && v.size === i;
      return `<button class="ds-res ds-vres${on ? ' on' : ''}" type="button" data-act="${v ? 'dsVResize' : 'dsVAdd'}" data-v="${v ? v.id : ''}" data-i="${i}">${v ? '' : ic('plus')}${dsVName(s)}</button>`;
    }).join('');
  }
  function dsVirtCards() {
    const cards = DS.virt.map(v => {
      const [w, h] = DS.sizes[v.size];
      return `<div class="n-card ds-card"><div class="row"><span style="color:#bf5af2">${ic('monitor')}</span><b class="ell">Notcho ${w} × ${h}</b><span class="ds-virtual grow">VIRTUAL</span><span class="n-ter tnum" style="font-size:12px">${dsVName(DS.sizes[v.size])}</span></div>
        <div class="row" style="gap:6px"><button class="n-btn ds-vbtn${v.win ? ' on' : ''}" type="button" data-act="dsVWin" data-v="${v.id}">${ic('app-window')}${v.win ? 'Hide Window' : 'Show in Window'}</button><button class="n-btn ds-vrm" type="button" data-act="dsVRemove" data-v="${v.id}">${ic('x')}Remove</button></div>
        <div class="ds-grid">${dsVirtSizes(v)}</div>${v.win ? `<div class="ds-vwin"><span class="ds-vbar"><i></i><i></i><i></i>Notcho ${w} × ${h}</span><span class="ds-vdesk"><b>${tx('A clean {0} desktop').replace('{0}', `${w} × ${h}`)}</b>Share this one window in a call</span></div>` : ''}</div>`;
    }).join('');
    const add = `<div class="n-card ds-card"><div class="row"><span style="color:#bf5af2">${ic('monitor-up')}</span><b class="grow">Add a Virtual Display</b></div>
      <div class="n-sec" style="font-size:12px">A display that isn't there, at the size you pick. Share its window in a call for a clean desktop, or use it as extra space.</div>
      <div class="ds-grid">${dsVirtSizes(null)}</div></div>`;
    return cards + add;
  }
  function dsApply() {
    const b = DS.mons[0];
    $('#top').style.zoom = b.res[b.cur][1] === 1 ? '' : b.res[b.cur][1];
  }
  function dsTry(mon, i) {
    if (DS.pending) dsRevert();
    DS.pending = { mon: mon.id, was: mon.cur, at: Date.now() + 15e3 };
    mon.cur = i; dsApply(); refresh();
  }
  function dsKeep() { DS.pending = null; refresh(); toast('Kept the new resolution', { icon: 'check' }); }
  function dsRevert() {
    if (!DS.pending) return;
    const m = DS.mons.find(x => x.id === DS.pending.mon);
    m.cur = DS.pending.was; DS.pending = null; dsApply(); refresh();
  }
  function dsTick() {
    if (!DS.pending) return;
    const left = Math.ceil((DS.pending.at - Date.now()) / 1000);
    if (left <= 0) { dsRevert(); toast('Went back to the resolution you had', { icon: 'undo-2' }); return; }
    const c = $('#dsCount');
    if (c) c.textContent = left === 1 ? tx('Going back in 1 second') : tx('Going back in {0} seconds').replace('{0}', left);
  }
  const dsSlider = (id, icon, v, c) => `<label class="ds-sl">${ic(icon)}<input class="slider" type="range" min="0" max="100" value="${v}" data-ds="${id}" style="--c:${c};--v:${v}%"></label>`;
  const displayView = {
    html() {
      const banner = DS.pending ? (() => {
        const m = DS.mons.find(x => x.id === DS.pending.mon);
        return `<div class="n-card ds-banner"><div class="grow"><b>${tx('Keep {0} on {1}?').replace('{0}', m.res[m.cur][0]).replace('{1}', m.name)}</b><div class="n-sec" id="dsCount" style="font-size:12px">${tx('Going back in {0} seconds').replace('{0}', Math.ceil((DS.pending.at - Date.now()) / 1000))}</div></div>
          <button class="n-btn" type="button" data-act="dsRevert">${ic('undo-2')}Revert</button><button class="n-btn ds-keep" type="button" data-act="dsKeep">${ic('check')}Keep</button></div>`;
      })() : '';
      const cards = DS.mons.map(m => {
        const bright = m.id === 'b' ? Math.round((S.bright - 10) / 90 * 100) : m.bright;
        const chips = m.res.map(([r], i) => `<button class="ds-res${i === m.cur ? ' on' : ''}" type="button" data-act="dsRes" data-m="${m.id}" data-i="${i}">${i === m.def ? ic('star') : ''}${r}</button>`).join('');
        return `<div class="n-card ds-card"><div class="row"><span style="color:var(--n-teal)">${ic(m.icon)}</span><b class="grow ell">${m.name}</b><span class="n-ter tnum" style="font-size:12px">${m.res[m.cur][0]} · ${m.hz} Hz${m.via ? ` · ${m.via}` : ''}</span></div>
          ${dsSlider(m.id + 'b', 'sun', bright, '#ff9f0a')}
          ${m.contrast === null ? `<div class="ds-note">${ic('contrast')}${m.note}</div>` : dsSlider(m.id + 'c', 'contrast', m.contrast, '#64d2ff')}
          <div class="row" style="margin-top:4px"><span class="n-cap grow">${m.looks ? 'Looks like' : 'Resolution'}</span><span class="n-ter" style="font-size:11px">${ic('star')} default</span></div>
          <div class="ds-grid">${chips}</div>${m.id === 'x' ? `<div class="ds-prev" id="dsPrev" style="filter:brightness(${.4 + m.bright / 100 * .8}) contrast(${.5 + m.contrast / 100})"><span>LG UltraFine 27</span></div>` : ''}</div>`;
      }).join('');
      return `${banner}<div class="ds-cards">${cards}${dsVirtCards()}</div>`;
    }
  };

  // ======================================================================
  //  SPEED TEST (new in 4.0): a gauge that revs while it measures, beside the drives
  // ======================================================================
  const ST = { running: false, phase: '', shown: 0, target: 0, down: 0, up: 0, ping: 0, jitter: 0, last: { down: 440, up: 185, ping: 34, jitter: 4.6, at: Date.now() - 3 * 3600e3 }, raf: 0, t0: 0, plan: null };
  const G_MAX = 500, G_A0 = -225, G_SWEEP = 270;
  const gAng = v => G_A0 + G_SWEEP * Math.min(1, Math.max(0, v / G_MAX));
  const gPt = (a, r) => [60 + r * Math.cos(a * Math.PI / 180), 60 + r * Math.sin(a * Math.PI / 180)];
  function gaugeSvg() {
    const [x0, y0] = gPt(G_A0, 48), [x1, y1] = gPt(G_A0 + G_SWEEP, 48);
    const arc = `M${x0.toFixed(1)} ${y0.toFixed(1)} A48 48 0 1 1 ${x1.toFixed(1)} ${y1.toFixed(1)}`;
    const ticks = Array.from({ length: 11 }, (_, i) => { const a = G_A0 + G_SWEEP * i / 10, [a1, b1] = gPt(a, 39), [a2, b2] = gPt(a, i % 2 ? 41 : 37); return `<line x1="${a1.toFixed(1)}" y1="${b1.toFixed(1)}" x2="${a2.toFixed(1)}" y2="${b2.toFixed(1)}"/>`; }).join('');
    const labels = [0, 100, 200, 300, 400, 500].map(v => { const [x, y] = gPt(gAng(v), 30); return `<text x="${x.toFixed(1)}" y="${(y + 2.5).toFixed(1)}">${v}</text>`; }).join('');
    const len = (G_SWEEP / 360 * 2 * Math.PI * 48).toFixed(1);
    return `<svg class="sg" viewBox="0 0 120 120" aria-hidden="true"><path class="sg-track" d="${arc}"/><path class="sg-fill" d="${arc}" stroke-dasharray="${len}" stroke-dashoffset="${len}" data-len="${len}"/>
      <g class="sg-ticks">${ticks}</g><g class="sg-lbl">${labels}</g><text class="sg-what" x="60" y="44">Download</text>
      <g class="sg-needle"><line x1="60" y1="60" x2="60" y2="24"/><circle cx="60" cy="60" r="4"/></g>
      <text class="sg-val" x="60" y="99">0</text><text class="sg-unit" x="60" y="109">Mbps</text></svg>`;
  }
  function gaugePaint() {
    const v = ST.shown, what = ST.running ? (ST.phase === 'up' ? 'Upload' : ST.phase === 'ping' ? 'Latency' : 'Download') : 'Download';
    $$('.sg').forEach(g => {
      g.querySelector('.sg-needle').style.transform = `rotate(${gAng(v) + 90}deg)`;
      const f = g.querySelector('.sg-fill'), len = +f.dataset.len;
      f.style.strokeDashoffset = len * (1 - Math.min(1, v / G_MAX));
      f.classList.toggle('up', ST.phase === 'up' && ST.running);
      g.querySelector('.sg-val').textContent = Math.round(v);
      g.querySelector('.sg-what').textContent = tx(what);
    });
    const r = ST.running ? ST : ST.last;
    $$('[data-st]').forEach(el => {
      const k = el.dataset.st;
      if (k === 'down') el.textContent = r.down ? `${Math.round(r.down)} Mbps` : '–';
      if (k === 'up') el.textContent = r.up ? `${Math.round(r.up)} Mbps` : '–';
      if (k === 'ping') el.textContent = r.ping ? `${Math.round(r.ping)} ms` : '–';
      if (k === 'jitter') el.textContent = r.jitter ? tx('jitter {0} ms').replace('{0}', r.jitter.toFixed(1)) : '';
      if (k === 'when') el.textContent = ST.running ? { ping: 'Measuring latency…', down: 'Testing download…', up: 'Testing upload…' }[ST.phase] : Date.now() - ST.last.at < 60e3 ? tx('Tested just now · speed.cloudflare.com') : tx('Tested {0} ago · speed.cloudflare.com').replace('{0}', ago(ST.last.at));
      if (k === 'btn') { el.innerHTML = `${ic(ST.running ? 'square' : 'gauge')}${ST.running ? 'Stop' : 'Test speed'}`; }
    });
  }
  function gaugeLoop() {
    cancelAnimationFrame(ST.raf);
    const step = () => {
      ST.shown += (ST.target - ST.shown) * (reduced ? 1 : .14);
      gaugePaint();
      if (ST.running || Math.abs(ST.target - ST.shown) > .5) ST.raf = requestAnimationFrame(step);
      else { ST.shown = ST.target; gaugePaint(); }
    };
    step();
  }
  function speedTest() {
    if (ST.running) { ST.running = false; clearInterval(ST.iv); ST.target = ST.last.down; gaugeLoop(); return; }
    const top = { down: rnd(320, 620), up: rnd(90, 240), ping: rnd(14, 38) };
    Object.assign(ST, { running: true, phase: 'ping', down: 0, up: 0, ping: 0, jitter: 0, t0: Date.now() });
    ST.target = 0;
    gaugeLoop();
    ST.iv = setInterval(() => {
      const t = (Date.now() - ST.t0) / 1000;
      if (t < 1.4) { ST.phase = 'ping'; ST.ping = top.ping + rnd(-3, 3); ST.jitter = rnd(1.5, 6); ST.target = 0; }
      else if (t < 6.4) { ST.phase = 'down'; const p = Math.min(1, (t - 1.4) / 2.2); ST.down = top.down * (1 - (1 - p) ** 3) * rnd(.93, 1.05); ST.target = ST.down; }
      else if (t < 7) { ST.target = 0; }
      else if (t < 11) { ST.phase = 'up'; const p = Math.min(1, (t - 7) / 1.8); ST.up = top.up * (1 - (1 - p) ** 3) * rnd(.9, 1.06); ST.target = ST.up; }
      else {
        clearInterval(ST.iv);
        ST.running = false;
        ST.last = { down: top.down, up: top.up, ping: ST.ping, jitter: ST.jitter, at: Date.now() };
        ST.target = top.down;
        toast(tx('{0} Mbps down, {1} up, {2} ms').replace('{0}', Math.round(top.down)).replace('{1}', Math.round(top.up)).replace('{2}', Math.round(ST.ping)), { icon: 'gauge' });
      }
      gaugeLoop();
    }, 160);
  }
  const DRIVES = [['Macintosh HD', 'hard-drive', 1.2, 2.0, '#64d2ff'], ['Backups', 'archive', 1.6, 4.0, '#30d158'], ['Untitled SD', 'save', 0.02, 0.064, '#ff9f0a']];
  const tb = v => v >= 1 ? `${v.toFixed(1)} TB` : `${Math.round(v * 1000)} GB`;
  const drivesHtml = () => DRIVES.map(([n, i, free, all, c]) => `<div class="dr"><div class="row"><span style="color:${c}">${ic(i)}</span><b class="grow ell">${n}</b><span class="n-sec tnum" style="font-size:12px">${tx('{0} free of {1}').replace('{0}', tb(free)).replace('{1}', tb(all))}</span></div><span class="dr-bar"><i style="width:${(1 - free / all) * 100}%;background:${c}"></i></span></div>`).join('');
  const speedHtml = () => `<div class="sp-wrap">${gaugeSvg()}<div class="sp-vals"><span class="sp-k" style="color:#0a84ff">${ic('circle-arrow-down')}Download</span><b data-st="down"></b><span class="sp-k" style="color:#ff375f">${ic('circle-arrow-up')}Upload</span><b data-st="up"></b><span class="sp-k" style="color:#30d158">${ic('gauge')}Latency</span><b><span data-st="ping"></span> <small class="n-ter" data-st="jitter"></small></b></div></div>`;

  // ======================================================================
  //  WHISPER (new in 4.0): speech to text on this computer; models you pick, downloads that resume
  // ======================================================================
  const WH = {
    engine: store.get('sttEngine', 'whisper'),
    models: [
      { id: 'tiny', n: 'Tiny', mb: 78, kind: 'Multilingual', what: 'Fastest; fine for short notes' },
      { id: 'base.en', n: 'Base English', mb: 148, kind: 'English only', what: 'Quick and accurate in English', rec: true },
      { id: 'base', n: 'Base', mb: 148, kind: 'Multilingual', what: 'Quick, in any language' },
      { id: 'small', n: 'Small', mb: 488, kind: 'Multilingual', what: 'Better with accents and noise' },
      { id: 'large-v3-turbo', n: 'Large v3 Turbo', mb: 1620, kind: 'Multilingual', what: 'The best it gets, on a fast computer' }
    ],
    dl: {}, iv: 0
  };
  const whState = id => WH.dl[id] || { st: 'none', got: 0, speed: 0 };
  const mbText = mb => mb >= 1000 ? `${(mb / 1000).toFixed(1)} GB` : `${Math.round(mb)} MB`;
  function whLine(m) {
    const d = whState(m.id);
    if (d.st === 'go') return tx('{0} of {1} · {2} MB/s · {3} sec left').replace('{0}', mbText(d.got)).replace('{1}', mbText(m.mb)).replace('{2}', d.speed.toFixed(1)).replace('{3}', Math.max(1, Math.ceil((m.mb - d.got) / d.speed)));
    if (d.st === 'paused') return tx('Paused at {0} of {1}').replace('{0}', mbText(d.got)).replace('{1}', mbText(m.mb));
    if (d.st === 'verify') return 'Verifying…';
    if (d.st === 'done') return 'Downloaded · checked against its SHA-256';
    return `${mbText(m.mb)} · ${tx(m.kind)}`;
  }
  const whActive = () => WH.models.find(m => ['go', 'paused', 'verify'].includes(whState(m.id).st));
  function whTick() {
    let any = false;
    WH.models.forEach(m => {
      const d = WH.dl[m.id];
      if (!d) return;
      if (d.st === 'go') {
        any = true;
        d.speed = clamp(d.speed + rnd(-2, 2), 9, 28);
        d.got = Math.min(m.mb, d.got + d.speed * .25);
        if (d.got >= m.mb) { d.st = 'verify'; setTimeout(() => { d.st = 'done'; whPaint(); toast(tx('Whisper {0} is ready. Speech to text works offline now.').replace('{0}', m.n), { icon: 'badge-check' }); }, 1200); }
      }
    });
    whPaint();
    if (!any) { clearInterval(WH.iv); WH.iv = 0; }
  }
  function whDo(id, what) {
    const m = WH.models.find(x => x.id === id), d = WH.dl[id] || (WH.dl[id] = { st: 'none', got: 0, speed: 14 });
    if (what === 'get') { const busy = whActive(); if (busy && busy !== m) { toast(tx('One at a time: Whisper {0} is still coming down').replace('{0}', busy.n), { icon: 'info' }); return; } d.st = 'go'; }
    if (what === 'pause') d.st = 'paused';
    if (what === 'resume') d.st = 'go';
    if (what === 'cancel' || what === 'delete') { d.st = 'none'; d.got = 0; }
    if (what === 'use') { WH.use = id; toast(tx('Using Whisper {0}').replace('{0}', m.n), { icon: 'audio-lines' }); }
    if (d.st === 'go' && !WH.iv) WH.iv = setInterval(whTick, 250);
    whPaint();
  }
  function whRow(m) {
    const d = whState(m.id), p = d.got / m.mb;
    const b = (w, l, cls = '') => `<button class="n-btn ${cls}" type="button" data-wh="${w}" data-id="${m.id}">${l}</button>`;
    const btns = d.st === 'go' ? b('pause', 'Pause') + b('cancel', 'Cancel', 'red') : d.st === 'paused' ? b('resume', 'Resume', 'blue') + b('cancel', 'Cancel', 'red')
      : d.st === 'done' ? (WH.use === m.id ? '<span class="wh-using">In use</span>' : b('use', 'Use')) + b('delete', 'Delete', 'red') : d.st === 'verify' ? '' : b('get', `${ic('download')}Download`, 'white');
    return `<div class="wh-row${d.st === 'go' ? ' going' : ''}"><div class="grow"><div class="row" style="gap:8px"><b>${m.n}</b>${m.rec ? '<span class="wh-rec">Recommended</span>' : ''}</div>
      <div class="n-sec wh-line">${whLine(m)}</div>${d.st !== 'none' && d.st !== 'done' ? `<span class="wh-bar"><i style="width:${p * 100}%"></i></span>` : `<div class="n-ter" style="font-size:11px">${m.what}</div>`}</div><span class="row" style="gap:6px">${btns}</span></div>`;
  }
  function whPaint() {
    $$('[data-whlist]').forEach(el => { el.innerHTML = WH.models.map(whRow).join(''); });
    renderPeek();
  }

  // ======================================================================
  //  PRESENTATION (new in 4.0): one switch tidies the desktop and keeps the screen on, then puts it back
  // ======================================================================
  const PM = { on: false, startedAwake: false };
  function presentToggle() {
    PM.on = !PM.on;
    document.body.classList.toggle('presenting', PM.on);
    if (PM.on) {
      PM.startedAwake = !AW.on;
      if (!AW.on) awStart(0);
      toast('Presentation mode: desktop icons hidden, the Dock hidden, the screen stays on', { icon: 'presentation' });
    } else {
      if (PM.startedAwake && AW.on) awStop();
      PM.startedAwake = false;
      toast('Put back the way it was', { icon: 'undo-2' });
    }
    renderPeek(); refresh();
    $$('[data-pm]').forEach(el => el.classList.toggle('on', PM.on));
  }

  const VIEWS = {
    media: mediaView, deck: deckView, weather: weatherView, sports: sportsView, stocks: stocksView, news: newsView, rss: rssView, social: socialView, code: codeView, tray: trayView, stats: statsView, processes: procView, capture: captureView,
    mirror: mirrorView, notes: notesView, tasks: tasksView, clipboard: clipView, calendar: calView, contacts: contactsView, timer: timerView,
    awake: awakeView, calculator: calcView, units: unitsView, converter: converterView, passwords: passwordsView, share: shareView, prompter: prompterView,
    translation: translationView, post: postView, display: displayView
  };

  // ======================================================================
  //  PEEK / PANEL / HUD
  // ======================================================================
  const peekParts = () => withWhisper(withShare(withCup(peekBase())));
  // A Whisper model coming down (new in 4.0): how far it's got, always shown while it downloads.
  function withWhisper(p) {
    const m = typeof whActive === 'function' && whActive();
    if (!m) return p;
    const d = whState(m.id), text = d.st === 'paused' ? 'paused' : d.st === 'verify' ? 'checking' : `${Math.floor(d.got / m.mb * 100)}%`;
    return { ...p, rk: `${p.rk}|wh${text}`, right: `<span class="ico" style="color:var(--n-teal)">${ic('audio-lines')}</span><span class="p-sh">${text}</span>${p.right}` };
  }
  // Someone on the share (new in 2.2): how many, and while files move, how fast and which way.
  function withShare(p) {
    const g = shGlance();
    if (!g) return p;
    const moving = g.down + g.up > 0, speed = moving ? `${shSize(g.down + g.up)}/s` : '';
    const icon = g.down && !g.up ? 'circle-arrow-down' : g.up && !g.down ? 'circle-arrow-up' : 'folder-up';
    const col = g.down && !g.up ? 'var(--n-teal)' : g.up && !g.down ? 'var(--n-orange)' : '#0a84ff';
    const text = moving ? (g.people > 1 ? `${speed} · ${g.people}` : speed) : String(g.people);
    return { ...p, rk: `${p.rk}|sh${text}`, right: `<span class="ico" style="color:${col}">${ic(icon)}</span><span class="p-sh">${text}</span>${p.right}` };
  }
  // A cup ahead of whatever ends the right wing, while keeping awake.
  function withCup(p) {
    if (!AW.on) return p;
    return { ...p, rk: `${p.rk}|cup`, right: `<span class="ico" style="color:var(--n-yellow)">${ic('coffee')}</span>${p.right}` };
  }
  function peekBase() {
    const tr = track();
    const left = `<span class="p-art" style="background:${artBg(tr)}"></span><span class="p-bars ${M.playing ? 'on' : ''}" style="--accent:${tr.c}"><i></i><i></i><i></i><i></i></span>`;
    if (C.recording) return { left, rk: 'rec', right: `<span class="rec"></span><span id="pkR">${mss((Date.now() - C.recStart) / 1000)}</span>` };
    if (N.rec) return { left, rk: 'rec', right: `<span class="rec"></span><span id="pkR">${mss((Date.now() - N.start) / 1000)}</span>` };
    if (TM.running) return { left, rk: 'timer', right: `<span class="ico" style="color:var(--n-orange)">${ic('timer')}</span><span id="pkR" style="color:var(--n-orange)">${mss(Math.ceil(timeLeft()))}</span>` };
    const mt = nextMeeting();
    if (mt) return { left, rk: 'meet', right: `<span class="ico meet">${ic('calendar-days')}</span><span id="pkR">${tx('in {0} min').replace('{0}', Math.max(1, Math.round((mt.at - Date.now()) / 60e3)))}</span>` };
    const w = W.data[PLACES[0].n];
    if (w) {
      const c = wCode(w.now.code, w.now.day);
      return { left, rk: `w${w.now.code}${w.now.day}`, right: `<span class="ico" style="color:${c.y ? 'var(--n-yellow)' : '#fff'}">${ic(c.i)}</span><span id="pkR">${deg(w.now.t)}</span>` };
    }
    return { left, rk: 'none', right: '' };
  }
  let peekKey = '';
  function renderPeek() {
    const p = peekParts();
    const key = `${M.i}|${M.playing}|${p.rk}`;
    const r = $('#pkR', L.peek);
    if (key === peekKey && r) {
      const tmp = document.createElement('div');
      tmp.innerHTML = p.right;
      r.textContent = $('#pkR', tmp).textContent;
      return;
    }
    peekKey = key;
    L.peek.innerHTML = `<div class="wing l" style="width:${WING_W}px">${p.left}</div><div class="cam" style="width:${CAM_W}px"></div><div class="wing r" style="width:${WING_W}px">${p.right}</div>`;
    if (S.mode === 'peek') sizeTo();
  }
  function renderHud(kind) {
    const v = kind === 'vol' ? S.volume : S.bright;
    const icon = kind === 'vol' ? (v === 0 ? 'volume-x' : v < 50 ? 'volume-1' : 'volume-2') : (v < 50 ? 'sun-dim' : 'sun');
    L.hud.innerHTML = `<span class="ico">${ic(icon)}</span><span style="width:${CAM_W}px"></span><span class="hud-r"><span class="hud-bar"><i style="width:${v}%"></i></span><span class="hud-n">${v}</span></span>`;
    L.hud.style.width = (CAM_W + 2 * WING_W + 40) + 'px';
  }
  function showHud(kind) {
    if ((kind === 'vol' && !S.hudVol) || (kind === 'bright' && !S.hudBright)) return;
    if (S.mode === 'panel') { renderControls(); return; }
    renderHud(kind);
    if (S.mode !== 'hud') setMode('hud');
    clearTimeout(hudTimer);
    hudTimer = setTimeout(() => { if (S.mode === 'hud') setMode('peek'); }, 1500);
  }

  const visibleTabs = () => TABS.filter(t => !S.off.includes(t.id));
  function renderPanel(fresh) {
    if (S.off.includes(S.tab) || !tabById(S.tab)) S.tab = S.favs[0] || (visibleTabs()[0] || TABS[0]).id;
    const favs = S.favs.map(tabById).filter(Boolean);
    // As in the app: the favourites, the open one carrying its name; a tab opened from All tabs joins the
    // end for as long as it's showing; then the All tabs button.
    const btn = t => {
      const on = !S.launcher && S.tab === t.id;
      return `<button class="tab${on ? ' on' : ''}" type="button" data-act="tab" data-id="${t.id}" title="${t.name}" aria-label="${t.name}">${ic(t.icon)}${on ? `<span>${t.name}</span>` : ''}</button>`;
    };
    const current = tabById(S.tab);
    const visiting = !S.launcher && current && !S.favs.includes(S.tab)
      ? `<span class="tab visit on">${ic(current.icon)}<span>${current.name}</span><button class="visit-star" type="button" data-act="favTab" data-id="${current.id}" title="${tx('Put {0} on the strip').replace('{0}', tx(current.name))}" aria-label="${tx('Put {0} on the strip').replace('{0}', tx(current.name))}">${ic('star')}</button></span>`
      : '';
    const all = `<button class="tab all${S.launcher ? ' on' : ''}" type="button" data-act="allTabs" title="All tabs" aria-label="All tabs" aria-pressed="${S.launcher}">${ic('grid-2x2')}<span>All tabs</span></button>`;
    const strip = `<div class="tabs"><div class="grp"><div class="favs">${favs.map(btn).join('')}</div><span class="strip-sep"></span>${visiting}${all}</div>
      <div class="grp">
        <button class="tab pin${S.pinned ? ' on' : ''}" type="button" data-act="pin" title="Keep open" aria-label="Keep the panel open" aria-pressed="${S.pinned}">${ic('pin')}</button>
        <button class="tab" type="button" data-act="settings" title="Settings" aria-label="Settings">${ic('settings')}</button></div></div>`;
    const grip = '<div class="p-grip" id="pGrip" title="Drag to make the panel taller. Double-click to fit each tab." aria-hidden="true"><i></i></div>';
    L.panel.classList.toggle('strip-bottom', S.stripBottom);
    L.panel.innerHTML = S.stripBottom
      ? `<div class="body" id="pBodyWrap"></div><div class="controls" id="pCtl"></div>${strip}${grip}`
      : `${strip}<div class="body" id="pBodyWrap"></div><div class="controls" id="pCtl"></div>${grip}`;
    const bw = $('#pBodyWrap');
    if (bw && S.panelH) bw.style.minHeight = S.panelH + 'px';
    fitTabs();
    renderBody(fresh);
    renderControls();
  }
  // A safety net, as in the app: favourites rarely need it, but with a long name open and a full strip,
  // the favourites' buttons share what's left so the pin and gear stay in.
  function fitTabs() {
    const bar = L.panel.querySelector('.tabs');
    if (!bar) return;
    const [left, right] = bar.querySelectorAll('.grp');
    const favs = left.querySelector('.favs');
    const on = favs.querySelector('.tab.on');
    const others = favs.children.length - (on ? 1 : 0);
    // The open tab grows into place, so it's measured by its name rather than how wide it is yet.
    const label = on ? on.querySelector('span') : null;
    const style = on ? getComputedStyle(on) : null;
    const onWidth = on ? (label ? label.scrollWidth : 0) + 16 + parseFloat(style.columnGap || 0) + parseFloat(style.paddingLeft) + parseFloat(style.paddingRight) : 0;
    const extras = [...left.children].filter(c => c !== favs).reduce((w, c) => w + c.offsetWidth + 8, 0);
    const room = bar.clientWidth - right.offsetWidth - extras - onWidth - 6;
    const width = Math.max(16, Math.min(30, Math.floor(room / Math.max(1, others))));
    bar.style.setProperty('--tab-w', `${width}px`);
  }
  // All tabs: every tab that isn't off, as a tile in its group. A star puts it on the strip.
  const launcherView = {
    html() {
      const n = S.favs.length, full = n >= MAX_FAVS;
      const tile = id => {
        const t = tabById(id), fav = S.favs.includes(id);
        return `<div class="ltile${fav ? ' fav' : ''}"><button class="tile-open" type="button" data-act="openFrom" data-id="${id}" style="--c:${t.c}">${ic(t.icon)}<span>${t.name}</span></button><button class="tile-star${fav ? ' on' : ''}" type="button" data-act="star" data-id="${id}" title="${fav ? 'Take it off the strip' : 'Put it on the strip'}" aria-label="${tx(fav ? 'Take {0} off the strip' : 'Put {0} on the strip').replace('{0}', tx(t.name))}" aria-pressed="${fav}">${ic('star')}</button></div>`;
      };
      const groups = TAB_GROUPS.map(([name, ids]) => {
        const shown = ids.filter(id => !S.off.includes(id) && tabById(id));
        return shown.length ? `<div class="lg"><h4>${name}</h4><div class="lt">${shown.map(tile).join('')}</div></div>` : '';
      }).join('');
      const off = S.off.length ? `<p class="launch-off">${tx(S.off.length === 1 ? '{0} tab turned off in Settings.' : '{0} tabs turned off in Settings.').replace('{0}', S.off.length)}</p>` : '';
      return `<div class="launch"><div class="launch-head"><span>Click a tab to open it. The star puts it on the strip.</span><b class="${full ? 'full' : ''}">${tx(full ? 'Strip full: {0} of {1}' : '{0} of {1} on the strip').replace('{0}', n).replace('{1}', MAX_FAVS)}</b></div>${groups}${off}</div>`;
    }
  };
  function toggleFav(id) {
    if (S.favs.includes(id)) {
      if (S.favs.length === 1) { toast('Keep at least one tab on the strip', { icon: 'info' }); return; }
      S.favs = S.favs.filter(f => f !== id);
    } else {
      if (S.favs.length >= MAX_FAVS) { toast(tx('The strip holds {0}. Take one off first.').replace('{0}', MAX_FAVS), { icon: 'info' }); return; }
      S.favs = [...S.favs, id];
      toast(tx('{0} is on the strip').replace('{0}', tx(tabById(id).name)), { icon: 'star' });
    }
    saveTabPrefs();
  }

  function renderBody(fresh) {
    if (view && view.unmount) view.unmount();
    const wrap = $('#pBodyWrap');
    if (!wrap) return;
    const v = S.launcher ? launcherView : VIEWS[S.tab];
    if (fresh) v.swap = false;
    wrap.innerHTML = `<div class="view${fresh ? '' : ' stay'}">${v.html()}</div>`;
    view = v;
    if (v.mount) v.mount(wrap);
  }
  function refresh(swap) {
    if (S.mode !== 'panel') return;
    (S.launcher ? launcherView : VIEWS[S.tab]).swap = !!swap;
    renderBody(false);
  }
  const warm = (v, h0, h1) => `hsl(${h0 + (h1 - h0) * v / 100} 85% 70%)`;
  function renderControls() {
    const el = $('#pCtl');
    if (!el) return;
    const vc = warm(S.volume, 232, 320), bc = warm(S.bright, 48, 26);
    // Either slider can be turned off in Settings (new in 2.2); the other takes the whole width.
    el.innerHTML = `<button class="n-btn pp" type="button" data-act="mPlay" aria-label="${M.playing ? 'Pause' : 'Play'}">${ic(M.playing ? 'pause' : 'play')}</button>
      ${S.ctlVol ? `<label class="ctl">${ic(S.volume === 0 ? 'volume-x' : 'volume-1')}<input class="slider" id="ctlVol" type="range" min="0" max="100" value="${S.volume}" style="--c:${vc};--v:${S.volume}%" aria-label="Volume"></label>` : ''}
      ${S.ctlBright ? `<label class="ctl">${ic('sun')}<input class="slider" id="ctlBright" type="range" min="10" max="100" value="${S.bright}" style="--c:${bc};--v:${(S.bright - 10) / 90 * 100}%" aria-label="Brightness"></label>` : ''}`;
  }
  function setVolume(v) { S.volume = clamp(Math.round(v), 0, 100); if (N.audio) N.audio.volume = S.volume / 100; }
  function setBright(v) { S.bright = clamp(Math.round(v), 10, 100); $('#dim').style.opacity = ((100 - S.bright) / 90 * .72).toFixed(3); }

  function sizeTo() {
    const layer = L[S.mode];
    const w = Math.max(CAM_W, layer.offsetWidth), h = Math.max(34, layer.offsetHeight);
    notch.style.width = w + 'px';
    notch.style.height = h + 'px';
    let s = 1;
    if (S.mode === 'panel') s = Math.min(1, (innerWidth - 12) / w, (innerHeight - 12) / h);
    notch.style.setProperty('--s', s.toFixed(3));
  }
  function setMode(m) {
    const was = S.mode;
    S.mode = m;
    Object.entries(L).forEach(([k, el]) => el.classList.toggle('on', k === m));
    notch.classList.toggle('is-panel', m === 'panel');
    notch.classList.toggle('is-hud', m === 'hud');
    if (was === 'panel' && m !== 'panel') {
      if (view && view.unmount) view.unmount();
      view = null;
      setTimeout(() => { if (S.mode !== 'panel') L.panel.innerHTML = ''; }, 320);
    }
    if (m === 'panel' && was !== 'panel') renderPanel(true);
    if (m === 'peek') renderPeek();
    sizeTo();
  }
  function open() {
    if (S.mode === 'panel') return;
    setMode('panel');
    if (!S.opened) {
      S.opened = true;
      notch.classList.remove('attract');
    }
  }
  function close() { S.sticky = false; if (S.mode === 'panel') setMode('peek'); }
  // Picking from All tabs shrinks the panel out from under the pointer: a moment's grace, so it doesn't fold away.
  let graceUntil = 0;
  const keepOpen = () => Date.now() < graceUntil || S.pinned || N.rec || PR.running || dragActive || !$('#entry').hidden || TM.done || !!DS.pending || (document.activeElement && (document.activeElement.id === 'trIn' || document.activeElement.id === 'poIn'));
  function openTab(id) {
    // Turned off, it comes back into All tabs; a tab that isn't a favourite shows as the visiting pill.
    if (S.off.includes(id)) { S.off = S.off.filter(h => h !== id); saveTabPrefs(); }
    const changed = S.tab !== id || S.launcher;
    S.launcher = false;
    S.tab = id; store.set('tab', id);
    S.sticky = true;
    if (S.mode === 'panel') { if (changed) renderPanel(true); }
    else open();
  }

  // hover: open after the hover delay, fold back shortly after leaving
  let openT = 0, closeT = 0;
  notch.addEventListener('pointerenter', e => {
    if (e.pointerType === 'touch') return;
    clearTimeout(closeT);
    if (S.mode !== 'panel') openT = setTimeout(open, S.hoverDelay);
  });
  notch.addEventListener('pointerleave', e => {
    if (e.pointerType === 'touch') return;
    clearTimeout(openT);
    S.sticky = false;
    clearTimeout(closeT);
    closeT = setTimeout(() => { if (!keepOpen() && !notch.matches(':hover')) close(); }, 380);
  });
  notch.addEventListener('click', e => {
    // The screen recording's red dot stops it, as on the Mac.
    if (C.recording && e.target.closest('.rec, #pkR')) { stopRecording(); return; }
    if (S.mode !== 'panel' && whActive() && e.target.closest('.p-sh')) { openSettings(); setTimeout(() => { const sp = $('#setSpeech'); if (sp) sp.scrollIntoView({ block: 'start' }); }, 50); return; }
    if (S.mode !== 'panel' && !e.target.closest('[data-act]')) open();
  });
  notch.addEventListener('keydown', e => { if ((e.key === 'Enter' || e.key === ' ') && e.target === notch && S.mode !== 'panel') { e.preventDefault(); S.sticky = true; open(); } });
  document.addEventListener('pointerdown', e => {
    if (S.mode !== 'panel' || keepOpen()) return;
    if (e.target.closest('#notchWrap, #entry, #settings, #snap, .toasts, [data-open-tab], [data-open-launcher], [data-key], .dfile, .chip')) return;
    close();
  });
  document.addEventListener('keydown', e => {
    const typing = e.target.closest('input, textarea, select, [contenteditable]');
    if (e.key === 'Escape' && !$('#settings').hidden) { $('#settings').hidden = true; return; }
    if (e.key === 'Escape' && $('#entry').hidden && S.mode === 'panel' && !S.pinned) close();
    if (typing) return;
    const map = { '-': 'vol-down', '=': 'vol-up', '+': 'vol-up', '[': 'bright-down', ']': 'bright-up', F1: 'bright-down', F2: 'bright-up', F11: 'vol-down', F12: 'vol-up' };
    if (map[e.key]) { pressKey(map[e.key]); const k = $(`.key[data-key="${map[e.key]}"]`); if (k) { k.classList.add('press'); setTimeout(() => k.classList.remove('press'), 120); } }
  });
  function pressKey(k) {
    if (k === 'vol-up') { setVolume(S.volume + 6.25); showHud('vol'); }
    if (k === 'vol-down') { setVolume(S.volume - 6.25); showHud('vol'); }
    if (k === 'bright-up') { setBright(S.bright + 6.25); showHud('bright'); }
    if (k === 'bright-down') { setBright(S.bright - 6.25); showHud('bright'); }
  }

  new ResizeObserver(() => { if (S.mode === 'panel') sizeTo(); }).observe(L.panel);
  addEventListener('resize', () => { fitNotch(); peekKey = ''; renderPeek(); sizeTo(); });

  // ---------- panel actions ----------
  const A = {
    tab: b => { if (S.tab === b.dataset.id && !S.launcher) return; S.launcher = false; S.tab = b.dataset.id; store.set('tab', S.tab); renderPanel(true); },
    allTabs: () => { graceUntil = Date.now() + 1500; S.launcher = !S.launcher; renderPanel(true); },
    openFrom: b => { graceUntil = Date.now() + 1500; S.launcher = false; S.tab = b.dataset.id; store.set('tab', S.tab); renderPanel(true); },
    star: b => { toggleFav(b.dataset.id); renderPanel(false); },
    favTab: b => { toggleFav(b.dataset.id); renderPanel(false); },
    pin: () => { S.pinned = !S.pinned; renderPanel(false); toast(S.pinned ? 'Pinned: the panel stays open' : 'Unpinned', { icon: 'pin' }); },
    settings: () => openSettings(),
    mPlay: () => { M.playing = !M.playing; onMediaChanged(false); },
    mPrev: () => mediaSkip(-1),
    mNext: () => mediaSkip(1),
    mScrub: (b, e) => { const r = b.getBoundingClientRect(); M.pos = Math.round(clamp((e.clientX - r.left) / r.width, 0, 1) * (track().d - 1)); refresh(); },
    spFilter: b => { SP.filter = b.dataset.id; refresh(); },
    nwFilter: b => { NW.filter = b.dataset.id; refresh(); },
    rsFilter: b => { RS.filter = b.dataset.id; refresh(); },
    soFilter: b => { SO.filter = b.dataset.id; refresh(); },
    cdFilter: b => { CD.filter = b.dataset.id; refresh(); },
    cdView: b => { CD.view = b.dataset.id; refresh(); },
    ctFilter: b => { CT.filter = b.dataset.id; refresh(); },
    ctOpen: b => { CT.open = b.dataset.id; refresh(); },
    ctBack: () => { CT.open = null; refresh(); },
    ctFav: b => { const p = CONTACTS.find(x => x.id === b.dataset.id); p.fav = !p.fav; refresh(); },
    ctSearch: () => toast('In the app, the search is typed into a popup: the notch never takes the keyboard', { icon: 'search' }),
    ctDo: b => {
      const [what, ...rest] = b.dataset.what.split(' ');
      const value = rest.join(' ');
      if (what === 'copy') { copyText(value); toast(tx('Copied {0}').replace('{0}', value), { icon: 'copy' }); return; }
      toast(tx({ call: 'On your Mac this calls {0} with FaceTime', message: 'On your Mac this opens Messages to {0}', email: 'On your Mac this starts an email to {0}' }[what]).replace('{0}', value), { icon: { call: 'phone', message: 'message-circle', email: 'mail' }[what] });
    },
    spPage: b => { SP.page = b.dataset.id; refresh(); },
    spGame: b => { SP.game = Number(b.dataset.id); SP.page = 'game'; refresh(); },
    spBack: () => { SP.page = 'scores'; refresh(); },
    spDay: () => toast('The app steps through the days with ‹ ›', { icon: 'calendar-days' }),
    wPrev: () => { W.i = (W.i - 1 + PLACES.length) % PLACES.length; refresh(); },
    wNext: () => { W.i = (W.i + 1) % PLACES.length; refresh(); },
    wUnit: () => { S.unit = useF() ? 'c' : 'f'; store.set('unit', S.unit); refresh(); renderPeek(); },
    tCopy: b => { const f = T.files.find(x => x.id === b.dataset.id); copyText(f.name); toast(tx('Copied “{0}”. ⌘V in Finder pastes it.').replace('{0}', f.name), { icon: 'copy' }); },
    tReveal: b => { const f = T.files.find(x => x.id === b.dataset.id); toast(tx('Revealed “{0}” in Finder').replace('{0}', f.name), { icon: 'folder' }); },
    tRemove: b => { const f = T.files.find(x => x.id === b.dataset.id); T.files = T.files.filter(x => x !== f); restoreDesk(f); refresh(); },
    tCopyAll: () => { copyText(T.files.map(f => f.name).join('\n')); toast(tx(T.files.length === 1 ? 'Copied {0} file. ⌘V in Finder pastes them.' : 'Copied {0} files. ⌘V in Finder pastes them.').replace('{0}', T.files.length), { icon: 'copy' }); },
    tAirDrop: () => { toast('Looking for AirDrop devices…', { radar: true, ms: 2000 }); setTimeout(() => toast('On your Mac this opens the AirDrop sheet', { icon: 'radio' }), 2100); },
    tRevealAll: () => toast('Revealed in Finder', { icon: 'folder' }),
    tClear: () => { T.files.forEach(restoreDesk); T.files = []; refresh(); },
    pSort: b => { const k = b.dataset.k; P.desc = P.sort === k ? !P.desc : k !== 'n'; P.sort = k; refresh(); },
    pKill: b => {
      const id = +b.dataset.id;
      const p = PROCS.find(x => x.id === id);
      if (P.ask !== id) { P.ask = id; clearTimeout(P.askT); P.askT = setTimeout(() => { P.ask = -1; const pb = $('#pBody'); if (pb) pb.innerHTML = procRows(); }, 3000); $('#pBody').innerHTML = procRows(); return; }
      P.ask = -1;
      if (p.n === 'Notcho') { toast('Nice try. Notcho stays.', { icon: 'shield' }); $('#pBody').innerHTML = procRows(); return; }
      const row = $(`tr[data-pid="${id}"]`);
      if (row) row.classList.add('gone');
      setTimeout(() => { PROCS.splice(PROCS.indexOf(p), 1); const pb = $('#pBody'); if (pb) pb.innerHTML = procRows(); }, 300);
      toast(tx('Force quit {0}').replace('{0}', p.n), { icon: 'x' });
    },
    cap: b => capture(b.dataset.k),
    capCopy: () => { const f = C.recent[0]; if (f.ext !== 'png') { toast('Copied the file. ⌘V in Finder pastes it.', { icon: 'copy' }); return; } addImageClip(f.thumb, f.name); toast(tx('{0} copied as a picture, and it\'s in the Clipboard tab').replace('{0}', f.name), { icon: 'copy' }); },
    stSpeed: () => speedTest(),
    trPick: b => { TR.pick = b.dataset.w || null; refresh(); },
    trSet: b => { if (TR.pick === 'from') TR.from = b.dataset.c; else TR.to = b.dataset.c; if (TR.from === TR.to) TR.to = TR.from === 'en' ? 'es' : 'en'; TR.pick = null; trRun(true); refresh(); },
    trSwap: () => { const f = trFrom(); TR.from = TR.to; TR.to = f; if (TR.out) { TR.text = TR.out; } trRun(true); refresh(); },
    trPaste: () => { const c = CB.list[0]; if (!c) { toast('Nothing on the clipboard to paste', { icon: 'clipboard' }); return; } TR.text = c.t; trRun(true); refresh(); },
    trSpeak: () => trListen(),
    trClear: () => { TR.text = ''; TR.out = ''; refresh(); },
    trCopy: () => { if (!TR.out) return; copyText(TR.out); toast('Copied the translation', { icon: 'copy' }); },
    trSay: b => speak(b.dataset.side === 'in' ? TR.text : TR.out, b.dataset.side === 'in' ? trFrom() : TR.to),
    poNet: b => { PO.net = b.dataset.n; store.set('postNet', PO.net); refresh(); },
    poPick: () => { PO.picking = !PO.picking; refresh(); },
    poAdd: b => { const gap = !PO.text || /\s$/.test(PO.text) ? '' : ' '; PO.text += gap + '@' + b.dataset.a + ' '; PO.picking = false; poPaint(); refresh(); },
    poPaste: () => { const c = CB.list[0]; if (!c) { toast('Nothing on the clipboard to paste', { icon: 'clipboard' }); return; } PO.text = c.t; poPaint(); refresh(); },
    poClear: () => { PO.text = ''; poPaint(); refresh(); },
    poCopy: () => { const out = poRender(PO.text, PO.net); if (!out.trim()) return; copyText(out); toast(tx('Copied, ready to paste into {0}').replace('{0}', poNet().name), { icon: 'copy' }); },
    trSample: b => { TR.text = PHRASES[+b.dataset.i].en; TR.from = 'auto'; trRun(true); refresh(); },
    dsRes: b => { const m = DS.mons.find(x => x.id === b.dataset.m), i = +b.dataset.i; if (i === m.cur && !DS.pending) return; dsTry(m, i); },
    dsKeep: () => dsKeep(),
    dsVAdd: b => {
      const id = (DS.virt.reduce((n, v) => Math.max(n, v.id), 0)) + 1;
      DS.virt.push({ id, size: +b.dataset.i, win: false });
      refresh(); toast(tx('Added a {0} virtual display').replace('{0}', dsVName(DS.sizes[+b.dataset.i])), { icon: 'monitor-up' });
    },
    dsVResize: b => { const v = DS.virt.find(x => x.id === +b.dataset.v); if (v) { v.size = +b.dataset.i; refresh(); } },
    dsVWin: b => { const v = DS.virt.find(x => x.id === +b.dataset.v); if (v) { v.win = !v.win; refresh(); } },
    dsVRemove: b => { DS.virt = DS.virt.filter(x => x.id !== +b.dataset.v); refresh(); },
    dsRevert: () => dsRevert(),
    awPresent: () => presentToggle(),
    capMode: b => { C.mode = b.dataset.k; refresh(); },
    capOut: b => { C.gif = b.dataset.k === 'gif'; refresh(); },
    capTray: () => { const f = C.recent[0]; addToTray({ name: f.name, ext: f.ext.toUpperCase(), c: '#0a84ff', thumb: f.ext === 'png' ? f.thumb : undefined }, true); toast(tx('{0} put in the tray').replace('{0}', f.name), { icon: 'inbox' }); },
    capConvert: () => { addToConverter({ name: C.recent[0].name }); openTab('converter'); },
    nd: b => {
      b.classList.add('pressed');
      const f = NDK[+b.dataset.k]();
      setTimeout(() => { f.run(); refresh(); }, 140);
    },
    ndEdit: () => toast('On your Mac, Edit lets you drag keys around. Try Wiggle mode in the NotchoDeck section below.', { icon: 'move' }),
    ndRemote: () => { ND.remote = !ND.remote; ND.code = String(Math.floor(Math.random() * 1e6)).padStart(6, '0'); refresh(); renderPeek(); },
    mrCam: () => startCamera(),
    mrLook: b => {
      MR.look = (MR.look + +b.dataset.d + LOOKS.length) % LOOKS.length;
      $('#mrLook').textContent = LOOKS[MR.look][0];
      const target = $('#mrVideo') || $('#mrCanvas');
      target.style.filter = mirrorFilter();
    },
    mrShot: () => shutter(),
    nRec: () => toggleRecord(),
    nMic: () => { N.mic = (N.mic + 1) % MICS.length; refresh(); },
    nPlay: b => playNote(b.dataset.id),
    nTray: b => { const n = N.notes.find(x => x.id === b.dataset.id); addToTray({ name: `Voice note ${stamp(new Date(n.at))}.m4a`, ext: 'M4A', c: '#ff375f' }); },
    nReveal: () => toast('Revealed in Finder', { icon: 'folder' }),
    nAsk: b => { N.ask = b.dataset.id; refresh(); },
    nKeep: () => { N.ask = null; refresh(); },
    nTx: () => { N.tx = !N.tx; store.set('notesTx', N.tx); refresh(); },
    nCopyTx: b => { const n = N.notes.find(x => x.id === b.dataset.id); copyText(n.tx); toast('Copied the transcript', { icon: 'copy' }); },
    nDel: b => { if (N.playing === b.dataset.id) stopPlayback(); N.notes = N.notes.filter(x => x.id !== b.dataset.id); refresh(); },
    tkCheck: b => { const x = TK.list.find(t => t.id === b.dataset.id); x.done = !x.done; x.doneAt = Date.now(); saveTasks(); refresh(); },
    tkDel: b => { TK.list = TK.list.filter(t => t.id !== b.dataset.id); saveTasks(); refresh(); },
    tkAdd: () => openEntry({
      label: 'New task', placeholder: 'What needs doing?', hint: 'Return adds it and clears the box for the next. Esc closes.',
      submit: v => { TK.list.unshift({ id: uid(), t: v, done: false }); saveTasks(); refresh(); return true; }
    }),
    cbCopy: b => {
      const im = clipImages().find(x => x.id === b.dataset.id);
      if (im) { im.at = Date.now(); refresh(); toast('The picture is back on the clipboard, ready to paste', { icon: 'clipboard-check' }); return; }
      const c = CB.list.find(x => x.id === b.dataset.id);
      copyText(c.t);
      c.at = Date.now();
      CB.list = [c, ...CB.list.filter(x => x !== c)]; saveClips();
      refresh();
      toast('Back on the clipboard, ready to paste', { icon: 'clipboard-check' });
    },
    cbPin: b => { const c = CB.list.find(x => x.id === b.dataset.id) || clipImages().find(x => x.id === b.dataset.id); c.pinned = !c.pinned; saveClips(); refresh(); },
    cbDel: b => { CB.list = CB.list.filter(x => x.id !== b.dataset.id); CB.imgs = clipImages().filter(x => x.id !== b.dataset.id); saveClips(); refresh(); },
    cbClear: () => { CB.list = CB.list.filter(x => x.pinned); CB.imgs = clipImages().filter(x => x.pinned); saveClips(); refresh(); },
    calSel: b => { CAL.sel = +b.dataset.t; refresh(); },
    calWeek: b => { CAL.week += +b.dataset.d; refresh(); },
    calAdd: () => {
      const today = dayStart(new Date());
      const sel = CAL.sel ? new Date(CAL.sel) : today;
      const dayOpts = [today, addDays(today, 1), ...(sel > addDays(today, 1) ? [sel] : [])].map(d => `<option value="${d.getTime()}"${sameDay(d, sel) ? ' selected' : ''}>${dayLabel(d)}${sameDay(d, today) || sameDay(d, addDays(today, 1)) ? '' : ' ' + d.getDate()}</option>`).join('');
      const nextHalf = Math.ceil((new Date().getHours() * 60 + new Date().getMinutes() + 1) / 30) * 30;
      const times = Array.from({ length: 48 }, (_, k) => k * 30).map(m => { const d = new Date(today.getTime() + m * 60e3); return `<option value="${m}"${m === Math.min(nextHalf, 1410) ? ' selected' : ''}>${clock(d)}</option>`; }).join('');
      openEntry({
        label: 'New event', placeholder: 'Coffee with Sam', hint: 'Return adds it to your calendar. Esc closes.',
        extra: `<select id="evDay" aria-label="Day">${dayOpts}</select><select id="evTime" aria-label="Time">${times}</select><select id="evLen" aria-label="Length"><option value="30">30 min</option><option value="60" selected>1 hour</option><option value="90">1.5 hours</option></select>`,
        submit: v => {
          const at = +$('#evDay').value + +$('#evTime').value * 60e3;
          const colors = ['#0a84ff', '#30d158', '#ff9f0a', '#bf5af2', '#ff375f', '#64d2ff'];
          CAL.mine.push({ id: uid(), t: v, at, mins: +$('#evLen').value, c: colors[CAL.mine.length % colors.length] });
          store.set('events', CAL.mine);
          CAL.sel = dayStart(new Date(at)).getTime();
          refresh(); renderPeek();
          toast(tx('Added “{0}”, {1} at {2}').replace('{0}', v).replace('{1}', dayLabel(new Date(at))).replace('{2}', clock(new Date(at))), { icon: 'calendar-plus' });
          return false;
        }
      });
    },
    tmGo: b => startTimer(+b.dataset.s),
    tmAdd: () => { if (TM.paused) TM.left += 60; else { TM.end += 60e3; armTimer(); } TM.total += 60; timerPaint(); renderPeek(); },
    tmPause: () => {
      if (TM.paused) { TM.end = Date.now() + TM.left * 1000; TM.paused = false; armTimer(); }
      else { TM.left = timeLeft(); TM.paused = true; clearTimeout(TM.to); }
      refresh(); renderPeek();
    },
    tmCancel: () => { clearTimeout(TM.to); Object.assign(TM, { running: false, paused: false }); refresh(); renderPeek(); },
    awGo: b => awStart(+b.dataset.m),
    awToggle: () => { if (AW.on) awStop(); else awStart(0); },
    awStop: () => awStop(),
    awMore: () => { AW.end += 15 * 60e3; AW.total += 15 * 60; clearTimeout(AW.to); AW.to = setTimeout(awStop, AW.end - Date.now()); refresh(); },
    awDisplay: () => { AW.display = !AW.display; store.set('awDisplay', AW.display); awLock(); refresh(); },
    ck: b => calcKey(b.dataset.k),
    cCopy: () => { const raw = CA.cur; copyText(raw); addClip(raw); toast(tx('Copied {0}').replace('{0}', raw), { icon: 'copy' }); },
    unQ: b => { UN.q = +b.dataset.i; UN.from = UQ[UN.q].d; UN.input = '1'; UN.fresh = true; refresh(); },
    unFrom: b => { const v = unConvert(+b.dataset.i); UN.from = +b.dataset.i; UN.input = Number.isFinite(v) ? String(Number(v.toPrecision(10))) : '0'; UN.fresh = true; refresh(); },
    unKey: b => unKey(b.dataset.k),
    pwNew: () => { pwGenerate(); pwDraw(); },
    pwCopy: () => { if (!PW.value) return; copyText(PW.value); toast('Copied, marked concealed: clipboard histories leave it out', { icon: 'key-round' }); },
    pwLen: b => { if (pwFixed()) return; PW.len = clamp(pwLength() + +b.dataset.d, Math.max(4, pwRequired()), 128); pwSettle(); pwDraw(); },
    pwN: b => { const k = PW.kinds[b.dataset.k]; k.n = clamp(k.n + +b.dataset.d, 0, 64); pwSettle(); if (pwFixed()) refresh(); else pwDraw(); },
    pwKind: b => { const k = PW.kinds[b.dataset.k]; if (k.on && PWK.filter(x => PW.kinds[x.k].on).length === 1) { toast('Keep at least one kind of character', { icon: 'info' }); return; } k.on = !k.on; pwSettle(); refresh(); },
    pwMode: b => { const k = PW.kinds[b.dataset.k]; k.ex = !k.ex; pwSettle(); refresh(); },
    pwLook: () => { PW.look = !PW.look; pwSettle(); refresh(); },
    pwPick: () => { PW.picking = !PW.picking; refresh(); },
    pwEx: b => { const c = b.dataset.c; PW.excl = PW.excl.includes(c) ? PW.excl.replace(c, '') : PW.excl + c; pwSettle(); refresh(); },
    pwExAll: () => { PW.excl = ''; pwSettle(); refresh(); },
    shGo: () => SH.on ? shStop() : shStart(),
    shFolder: () => { const names = ['Holiday photos', 'Band practice', 'Client handoff', 'Recipes']; SH.folder = names[(names.indexOf(SH.folder) + 1) % names.length]; refresh(); toast(tx(SH.on ? 'Sharing “{0}” now' : 'Sharing “{0}” when you start').replace('{0}', tx(SH.folder)), { icon: 'folder' }); },
    shWrite: b => { SH.write = b.dataset.w === '1'; store.set('shWrite', SH.write); refresh(); },
    shCodeT: () => { SH.useCode = !SH.useCode; store.set('shCode', SH.useCode); refresh(); },
    shNewCode: () => { SH.code = shCode(); store.set('shCodeText', SH.code); refresh(); toast('New code. Anyone with the old one has to enter this one.', { icon: 'lock' }); },
    shTunnel: () => {
      if (!SH.on) return;
      if (SH.tunnel !== 'off') { SH.tunnel = 'off'; SH.url = ''; refresh(); return; }
      SH.tunnel = 'opening'; refresh();
      setTimeout(() => { if (SH.tunnel !== 'opening') return; SH.tunnel = 'on'; SH.url = `https://${Array.from({ length: 5 }, () => 'abcdefghjkmnpqrstuvwxyz'[pwRand(23)]).join('')}.run.pinggy-free.link`; refresh(); }, 1400);
    },
    shCopy: b => { const pub = b.dataset.pub === '1'; copyText(shInvite(pub ? SH.url : shLocal(), pub)); toast('Invitation copied: the address, the code and what they can do', { icon: 'copy' }); },
    unCopy: b => { const u = UQ[UN.q].u[+b.dataset.i], t = `${unFormat(unConvert(+b.dataset.i))} ${u[1]}`; copyText(t); addClip(t); toast(tx('Copied {0}').replace('{0}', t), { icon: 'copy' }); },
    cbFilter: b => { CB.filter = b.dataset.k; refresh(); },
    cvTo: b => { const it = CV.items.find(i => i.id === b.dataset.id); it.target = b.dataset.t; if (it.state === 'done' || it.state === 'failed') it.state = 'ready'; refresh(); },
    cvSize: b => { const it = CV.items.find(i => i.id === b.dataset.id); it.size = (it.size + 1) % 4; if (it.state === 'done') it.state = 'ready'; refresh(); },
    cvGo: b => cvRun(CV.items.find(i => i.id === b.dataset.id)),
    cvAll: () => CV.items.filter(i => i.state === 'ready').forEach(cvRun),
    cvOpen: b => { const it = CV.items.find(i => i.id === b.dataset.id); toast(tx('Opened “{0}”').replace('{0}', it.out), { icon: 'external-link' }); },
    cvReveal: b => { const it = CV.items.find(i => i.id === b.dataset.id); toast(tx('Revealed “{0}” in Finder').replace('{0}', it.out), { icon: 'folder' }); },
    cvTray: b => { const it = CV.items.find(i => i.id === b.dataset.id); const ext = it.out.split('.').pop().toUpperCase(); addToTray({ name: it.out, ext, c: CK[it.kind].c }); },
    cvRemove: b => { const it = CV.items.find(i => i.id === b.dataset.id); CV.items = CV.items.filter(i => i !== it); if (it.origin) restoreDesk(it); refresh(); },
    cvClear: () => { CV.items.filter(i => i.state !== 'converting').forEach(i => i.origin && restoreDesk(i)); CV.items = CV.items.filter(i => i.state === 'converting'); refresh(); },
    tConvert: b => { const f = T.files.find(x => x.id === b.dataset.id); addToConverter({ name: f.name }); openTab('converter'); },
    cHist: b => { CA.cur = CA.hist[+b.dataset.i].v; CA.fresh = true; refresh(); },
    prPlay: () => prPlay(),
    prTop: () => { PR.y = 0; refresh(); },
    prNudge: b => { const el = $('#prScript'); PR.y = clamp(PR.y + +b.dataset.d, 0, Math.max(0, el.scrollHeight - 140)); el.style.transform = `translateY(${-PR.y}px)`; },
    prSpeed: b => { PR.sp = clamp(PR.sp + +b.dataset.d, 0, SPEEDS.length - 1); refresh(); },
    prSize: b => { PR.fs = clamp(PR.fs + +b.dataset.d, 16, 40); refresh(); },
    prEdit: () => openEntry({
      label: 'Teleprompter script', multiline: true, value: PR.script, hint: '⌘ Return (or Ctrl Return) saves. Esc closes.',
      extra: '<button type="button" id="entrySave">Save script</button><button type="button" id="entryReset">Use the sample</button>',
      submit: v => { PR.script = v; PR.y = 0; store.set('script', v); refresh(); toast('Script saved', { icon: 'square-pen' }); return false; }
    })
  };
  L.panel.addEventListener('click', e => {
    const b = e.target.closest('[data-act]');
    if (!b || b.disabled || !A[b.dataset.act]) return;
    e.stopPropagation();
    A[b.dataset.act](b, e);
  });
  L.panel.addEventListener('input', e => {
    if (e.target.id === 'ctlVol') { setVolume(+e.target.value); e.target.style.setProperty('--v', S.volume + '%'); e.target.style.setProperty('--c', warm(S.volume, 232, 320)); }
    if (e.target.id === 'ctlBright') { setBright(+e.target.value); e.target.style.setProperty('--v', (S.bright - 10) / 90 * 100 + '%'); e.target.style.setProperty('--c', warm(S.bright, 48, 26)); }
    if (e.target.id === 'trIn') { TR.text = e.target.value; trRun(); }
    if (e.target.id === 'poIn') { PO.text = e.target.value; poPaint(); }
    if (e.target.id === 'nGain') { N.gain = +e.target.value; e.target.style.setProperty('--v', N.gain + '%'); }
    const ds = e.target.dataset.ds;
    if (ds) {
      const v = +e.target.value;
      e.target.style.setProperty('--v', v + '%');
      if (ds === 'bb') { setBright(10 + v * .9); renderControls(); }
      if (ds === 'xb') DS.mons[1].bright = v;
      if (ds === 'xc') DS.mons[1].contrast = v;
      const pv = $('#dsPrev');
      if (pv) pv.style.filter = `brightness(${.4 + DS.mons[1].bright / 100 * .8}) contrast(${.5 + DS.mons[1].contrast / 100})`;
    }
  });

  // New in 4.0: drag the panel's bottom edge to make it taller. Every tab gets that height, never shorter
  // than it needs; a double-click goes back to fitting each tab.
  L.panel.addEventListener('pointerdown', e => {
    const g = e.target.closest('#pGrip');
    if (!g) return;
    e.preventDefault();
    const bw = $('#pBodyWrap');
    const s = parseFloat(getComputedStyle(notch).getPropertyValue('--s')) || 1;
    const y0 = e.clientY, h0 = bw.offsetHeight;
    dragActive = true; g.classList.add('on');
    const move = ev => { const h = Math.round(clamp(h0 + (ev.clientY - y0) / s, 0, innerHeight / s - 160)); bw.style.minHeight = h + 'px'; };
    const up = () => {
      removeEventListener('pointermove', move); removeEventListener('pointerup', up);
      dragActive = false; g.classList.remove('on');
      S.panelH = parseFloat(bw.style.minHeight) || 0; store.set('panelH', S.panelH);
    };
    addEventListener('pointermove', move); addEventListener('pointerup', up);
  });
  L.panel.addEventListener('dblclick', e => {
    if (!e.target.closest('#pGrip')) return;
    S.panelH = 0; store.set('panelH', 0);
    const bw = $('#pBodyWrap'); if (bw) bw.style.minHeight = '';
    toast('Back to fitting each tab', { icon: 'move-vertical' });
  });

  // ---------- quick entry popup ----------
  let entryCfg = null;
  function openEntry(cfg) {
    entryCfg = cfg;
    const box = $('#entry'), inp = $('#entryInput'), area = $('#entryArea');
    $('#entryLabel').textContent = cfg.label;
    $('#entryHint').textContent = cfg.hint || '';
    $('#entryExtra').innerHTML = cfg.extra || '';
    inp.hidden = !!cfg.multiline; area.hidden = !cfg.multiline;
    inp.placeholder = tx(cfg.placeholder || '');
    inp.value = ''; area.value = cfg.value || '';
    $('#entryLabel').setAttribute('for', cfg.multiline ? 'entryArea' : 'entryInput');
    box.hidden = false;
    (cfg.multiline ? area : inp).focus();
    const save = $('#entrySave');
    if (save) save.onclick = submitEntry;
    const reset = $('#entryReset');
    if (reset) reset.onclick = () => { area.value = DEFAULT_SCRIPT; };
  }
  function closeEntry() { $('#entry').hidden = true; entryCfg = null; }
  function submitEntry() {
    if (!entryCfg) return;
    const val = (entryCfg.multiline ? $('#entryArea').value : $('#entryInput').value).trim();
    if (!val) return;
    const keep = entryCfg.submit(val);
    if (keep) { $('#entryInput').value = ''; $('#entryInput').focus(); }
    else closeEntry();
  }
  $('#entryForm').addEventListener('submit', e => { e.preventDefault(); submitEntry(); });
  $('#entryArea').addEventListener('keydown', e => { if (e.key === 'Enter' && (e.metaKey || e.ctrlKey)) { e.preventDefault(); submitEntry(); } });
  $('#entry').addEventListener('keydown', e => { if (e.key === 'Escape') { e.stopPropagation(); closeEntry(); } });
  $('#entry').addEventListener('pointerdown', e => { if (e.target.id === 'entry') closeEntry(); });

  // ---------- settings window ----------
  function settingsHTML() {
    // New in 3.0: on the strip (in order), in All tabs, or off. Favourites first, as they sit on the strip.
    const where = id => S.favs.includes(id) ? 'strip' : S.off.includes(id) ? 'off' : 'all';
    const ordered = [...S.favs, ...TABS.map(t => t.id).filter(id => !S.favs.includes(id) && !S.off.includes(id)), ...S.off].map(tabById).filter(Boolean);
    const tabRows = ordered.map(t => {
      const w = where(t.id), i = S.favs.indexOf(t.id);
      const seg = [['strip', 'Strip'], ['all', 'All tabs'], ['off', 'Off']].map(([k, label]) => `<button type="button" data-set="where" data-id="${t.id}" data-w="${k}" class="${w === k ? 'on' : ''}" aria-pressed="${w === k}">${label}</button>`).join('');
      const move = w === 'strip'
        ? `<span class="set-move"><button type="button" data-set="move" data-id="${t.id}" data-d="-1" aria-label="${tx('Move {0} left').replace('{0}', tx(t.name))}" ${i === 0 ? 'disabled' : ''}>${ic('chevron-up')}</button><button type="button" data-set="move" data-id="${t.id}" data-d="1" aria-label="${tx('Move {0} right').replace('{0}', tx(t.name))}" ${i === S.favs.length - 1 ? 'disabled' : ''}>${ic('chevron-down')}</button></span>`
        : '';
      return `<div class="set-row tab-${w}"><span class="set-tab">${ic(t.icon)}${t.name}</span><span class="row">${move}<span class="seg" role="group" aria-label="${tx('Where {0} goes').replace('{0}', tx(t.name))}">${seg}</span></span></div>`;
    }).join('');
    const seg = ['auto', 'c', 'f'].map(u => `<button type="button" data-set="unit" data-u="${u}" class="${S.unit === u ? 'on' : ''}">${{ auto: 'Automatic', c: '°C', f: '°F' }[u]}</button>`).join('');
    return `<div class="set-sec"><h5>Notch</h5><div class="set-box">
        <div class="set-row"><span>Hover before opening</span><span class="row"><input class="slider" type="range" id="setDelay" min="0" max="1000" step="50" value="${S.hoverDelay}" style="--v:${S.hoverDelay / 10}%"><b class="tnum" id="setDelayV" style="width:56px;text-align:right">${S.hoverDelay} ms</b></span></div>
        <div class="set-row"><label for="setPin">Keep the panel open (pin)</label><input class="switch" type="checkbox" id="setPin" data-set="pin" ${S.pinned ? 'checked' : ''}></div>
        <div class="set-row"><label for="setStrip">Strip along the bottom</label><input class="switch" type="checkbox" id="setStrip" data-set="stripBottom" ${S.stripBottom ? 'checked' : ''}></div>
        <div class="set-row"><span>Panel height<br><span class="n-ter" style="font-size:11px">Drag the panel's bottom edge to change it</span></span><button class="n-btn" type="button" data-set="fitPanel">${S.panelH ? 'Fit each tab' : 'Fits each tab'}</button></div></div></div>
      <div class="set-sec"><h5>Tabs <span class="set-count">${tx('{0} of {1} on the strip').replace('{0}', S.favs.length).replace('{1}', MAX_FAVS)}</span></h5><div class="set-box">${tabRows}</div><p class="set-foot">On the strip: full size, in this order. All tabs: one click away, under the grid button. Off: hidden everywhere.</p></div>
      <div class="set-sec" id="setSpeech"><h5>Speech to Text <span class="set-count">new in 4.0</span></h5><div class="set-box">
        <div class="set-row"><span>Engine</span><span class="seg">${[['platform', 'Apple'], ['whisper', 'Whisper']].map(([k, l]) => `<button type="button" data-set="engine" data-k="${k}" class="${WH.engine === k ? 'on' : ''}">${l}</button>`).join('')}</span></div>
        <div data-whlist>${WH.models.map(whRow).join('')}</div></div>
        <p class="set-foot">Whisper runs on your computer: free, MIT licensed, and offline once a model is here. Nothing downloads until you ask; a download carries on where it left off. (On this page the downloads are pretend.)</p></div>
      <div class="set-sec"><h5>Weather</h5><div class="set-box"><div class="set-row"><span>Temperature</span><span class="seg">${seg}</span></div></div></div>
      <div class="set-sec"><h5>Volume and brightness</h5><div class="set-box">
        <div class="set-row"><label for="setHv">Show volume changes</label><input class="switch" type="checkbox" id="setHv" data-set="hudVol" ${S.hudVol ? 'checked' : ''}></div>
        <div class="set-row"><label for="setHb">Show brightness changes</label><input class="switch" type="checkbox" id="setHb" data-set="hudBright" ${S.hudBright ? 'checked' : ''}></div>
        <div class="set-row"><label for="setCv">Volume slider in the open notch</label><input class="switch" type="checkbox" id="setCv" data-set="ctlVol" ${S.ctlVol ? 'checked' : ''}></div>
        <div class="set-row"><label for="setCb">Brightness slider in the open notch</label><input class="switch" type="checkbox" id="setCb" data-set="ctlBright" ${S.ctlBright ? 'checked' : ''}></div></div></div>
      <div class="set-sec"><h5>About</h5><div class="set-box"><div class="set-row"><span>Notcho for the web<br><span class="n-ter" style="font-size:11px">A browser copy. Get the real one for your Mac.</span></span><a class="n-btn white" href="https://github.com/ShinySoftware/Notcho/releases/latest" target="_blank" rel="noopener" style="text-decoration:none">Download</a></div></div></div>`;
  }
  function openSettings() {
    const s = $('#settings');
    $('#settingsBody').innerHTML = settingsHTML();
    s.hidden = false;
    const win = $('#settingsWin');
    win.style.left = ''; win.style.top = ''; win.style.transform = '';
  }
  function afterTabsChanged() {
    saveTabPrefs();
    if (S.mode === 'panel') renderPanel(false);
    const body = $('#settingsBody'), top = body.scrollTop;
    body.innerHTML = settingsHTML();
    body.scrollTop = top;
  }
  function setWhere(id, w) {
    const was = S.favs.includes(id) ? 'strip' : S.off.includes(id) ? 'off' : 'all';
    if (was === w) return;
    if (w === 'strip' && S.favs.length >= MAX_FAVS) { toast(tx('The strip holds {0}. Take one off first.').replace('{0}', MAX_FAVS), { icon: 'info' }); return; }
    if (was === 'strip' && S.favs.length === 1) { toast('Keep at least one tab on the strip', { icon: 'info' }); return; }
    S.favs = S.favs.filter(f => f !== id);
    S.off = S.off.filter(f => f !== id);
    if (w === 'strip') S.favs.push(id);
    if (w === 'off') S.off.push(id);
    if (w === 'off' && S.tab === id) S.tab = S.favs[0];
    afterTabsChanged();
  }
  function moveFav(id, d) {
    const i = S.favs.indexOf(id), j = i + d;
    if (i < 0 || j < 0 || j >= S.favs.length) return;
    const next = S.favs.slice();
    [next[i], next[j]] = [next[j], next[i]];
    S.favs = next;
    afterTabsChanged();
  }
  $('#settingsClose').addEventListener('click', () => { $('#settings').hidden = true; });
  $('#settingsBody').addEventListener('change', e => {
    const el = e.target;
    if (el.dataset.set === 'pin') { S.pinned = el.checked; if (S.mode === 'panel') renderPanel(false); }
    if (el.dataset.set === 'stripBottom') { S.stripBottom = el.checked; store.set('stripBottom', S.stripBottom); if (S.mode === 'panel') renderPanel(false); }
    if (el.dataset.set === 'hudVol') { S.hudVol = el.checked; store.set('hudVol', S.hudVol); }
    if (el.dataset.set === 'hudBright') { S.hudBright = el.checked; store.set('hudBright', S.hudBright); }
    if (el.dataset.set === 'ctlVol' || el.dataset.set === 'ctlBright') { S[el.dataset.set] = el.checked; store.set(el.dataset.set, el.checked); renderControls(); }
  });
  $('#settingsBody').addEventListener('input', e => {
    if (e.target.id !== 'setDelay') return;
    S.hoverDelay = +e.target.value; store.set('hoverDelay', S.hoverDelay);
    e.target.style.setProperty('--v', S.hoverDelay / 10 + '%');
    $('#setDelayV').textContent = S.hoverDelay + ' ms';
  });
  $('#settingsBody').addEventListener('click', e => {
    const w = e.target.closest('[data-set="where"]');
    if (w) { setWhere(w.dataset.id, w.dataset.w); return; }
    const m = e.target.closest('[data-set="move"]');
    if (m) { moveFav(m.dataset.id, +m.dataset.d); return; }
    const fp = e.target.closest('[data-set="fitPanel"]');
    if (fp) { S.panelH = 0; store.set('panelH', 0); fp.textContent = 'Fits each tab'; if (S.mode === 'panel') renderPanel(false); return; }
    const en = e.target.closest('[data-set="engine"]');
    if (en) { WH.engine = en.dataset.k; store.set('sttEngine', WH.engine); $$('[data-set="engine"]').forEach(x => x.classList.toggle('on', x === en)); return; }
    const b = e.target.closest('[data-set="unit"]');
    if (!b) return;
    S.unit = b.dataset.u; store.set('unit', S.unit);
    $$('[data-set="unit"]').forEach(x => x.classList.toggle('on', x === b));
    renderPeek(); refresh();
  });
  (() => {
    const bar = $('#settingsBar'), win = $('#settingsWin');
    let start = null;
    bar.addEventListener('pointerdown', e => {
      if (e.target.closest('button')) return;
      const r = win.getBoundingClientRect();
      start = { x: e.clientX - r.left, y: e.clientY - r.top };
      bar.setPointerCapture(e.pointerId);
    });
    bar.addEventListener('pointermove', e => {
      if (!start) return;
      win.style.transform = 'none';
      win.style.left = clamp(e.clientX - start.x, 0, innerWidth - 80) + 'px';
      win.style.top = clamp(e.clientY - start.y, 0, innerHeight - 40) + 'px';
    });
    bar.addEventListener('pointerup', () => { start = null; });
  })();

  // ---------- drops: real files, and the desktop's files ----------
  const isFileDrag = e => Array.from(e.dataTransfer?.types || []).includes('Files');
  notch.addEventListener('dragenter', e => { if (!isFileDrag(e)) return; e.preventDefault(); notch.classList.add('dropping'); if (S.mode === 'panel' && (S.tab === 'tray' || S.tab === 'converter')) return; openTab('tray'); });
  notch.addEventListener('dragover', e => { if (isFileDrag(e)) { e.preventDefault(); e.dataTransfer.dropEffect = 'copy'; } });
  notch.addEventListener('dragleave', e => { if (!notch.contains(e.relatedTarget)) notch.classList.remove('dropping'); });
  notch.addEventListener('drop', e => {
    e.preventDefault();
    notch.classList.remove('dropping');
    const files = Array.from(e.dataTransfer.files || []);
    if (S.mode === 'panel' && S.tab === 'converter') {
      files.forEach(f => addToConverter({ name: f.name, file: f }));
      if (files.length) toast(tx(files.length === 1 ? '{0} file to convert' : '{0} files to convert').replace('{0}', files.length), { icon: 'refresh-cw' });
      return;
    }
    files.forEach(f => {
      const ext = (f.name.split('.').pop() || 'FILE').slice(0, 4).toUpperCase();
      addToTray({ name: f.name, ext, c: '#64d2ff', thumb: f.type.startsWith('image/') ? URL.createObjectURL(f) : null }, true);
    });
    if (files.length) toast(tx(files.length === 1 ? 'Shelved {0} file in the tray' : 'Shelved {0} files in the tray').replace('{0}', files.length), { icon: 'inbox' });
  });
  addEventListener('dragover', e => { if (isFileDrag(e)) e.preventDefault(); });
  addEventListener('drop', e => { if (isFileDrag(e)) e.preventDefault(); });

  // The desktop's files are the home page's; other pages have none.
  const desk = $('#deskFiles');
  function renderDesk() {
    if (!desk) return;
    desk.innerHTML = DESK.map(f => `<div class="dfile" data-id="${f.id}" role="button" tabindex="0" aria-label="${esc(tx('{0}: drag onto the notch, or press Enter to shelve it').replace('{0}', f.name))}">
      <span class="ftype" style="--c:${f.c};${f.thumb ? `background:${f.thumb}` : ''}"><span>${f.ext}</span></span><small>${esc(f.name)}</small></div>`).join('');
  }
  function shelveDesk(el) {
    const f = DESK.find(d => d.id === el.dataset.id);
    el.classList.add('gone');
    addToTray({ name: f.name, ext: f.ext, c: f.c, thumb: f.thumb, origin: f.id }, true);
    toast(tx('Shelved “{0}” in the tray').replace('{0}', f.name), { icon: 'inbox' });
  }
  function convertDesk(el) {
    const f = DESK.find(d => d.id === el.dataset.id);
    el.classList.add('gone');
    addToConverter({ name: f.name, origin: f.id });
    toast(tx('“{0}” is ready to convert').replace('{0}', f.name), { icon: 'refresh-cw' });
  }
  function nearNotch(x, y, pad) {
    const r = notch.getBoundingClientRect();
    return x > r.left - pad && x < r.right + pad && y < r.bottom + pad;
  }
  if (desk) desk.addEventListener('keydown', e => {
    const el = e.target.closest('.dfile');
    if (el && (e.key === 'Enter' || e.key === ' ')) { e.preventDefault(); openTab('tray'); shelveDesk(el); }
  });
  if (desk) desk.addEventListener('pointerdown', e => {
    const el = e.target.closest('.dfile');
    if (!el || el.classList.contains('gone')) return;
    e.preventDefault();
    const r = el.getBoundingClientRect();
    const ghost = el.cloneNode(true);
    ghost.classList.add('dragging');
    Object.assign(ghost.style, { left: r.left + 'px', top: r.top + 'px', width: r.width + 'px' });
    document.body.appendChild(ghost);
    const off = { x: e.clientX - r.left, y: e.clientY - r.top };
    el.style.opacity = '.3';
    dragActive = true;
    let moved = false;
    const move = ev => {
      moved = true;
      ghost.style.left = ev.clientX - off.x + 'px';
      ghost.style.top = ev.clientY - off.y + 'px';
      const near = nearNotch(ev.clientX, ev.clientY, 140);
      if (near && (S.mode !== 'panel' || (S.tab !== 'tray' && S.tab !== 'converter'))) openTab('tray');
      notch.classList.toggle('dropping', nearNotch(ev.clientX, ev.clientY, 30));
    };
    const up = ev => {
      removeEventListener('pointermove', move);
      removeEventListener('pointerup', up);
      dragActive = false;
      el.style.opacity = '';
      const hit = nearNotch(ev.clientX, ev.clientY, 30);
      notch.classList.remove('dropping');
      if (hit) {
        const nr = notch.getBoundingClientRect();
        ghost.animate([{ transform: 'scale(1.1) rotate(-4deg)' }, { transform: `translate(${nr.left + nr.width / 2 - ev.clientX}px, ${nr.top + 60 - ev.clientY}px) scale(.2)`, opacity: 0 }], { duration: 350, easing: 'cubic-bezier(.5,0,.75,0)' }).onfinish = () => ghost.remove();
        if (S.tab === 'converter') convertDesk(el); else shelveDesk(el);
        return;
      }
      if (!moved) { ghost.remove(); return; }
      const back = el.getBoundingClientRect();
      ghost.animate([{ left: ghost.style.left, top: ghost.style.top }, { left: back.left + 'px', top: back.top + 'px' }], { duration: 400, easing: 'cubic-bezier(.22,1.18,.36,1)' }).onfinish = () => ghost.remove();
      ghost.style.left = back.left + 'px'; ghost.style.top = back.top + 'px';
    };
    addEventListener('pointermove', move);
    addEventListener('pointerup', up);
  });

  // copying text on the page feeds the Clipboard tab
  document.addEventListener('copy', e => {
    if (e.target.closest && e.target.closest('#notchWrap')) return;
    const sel = String(getSelection() || '').trim();
    if (sel) { addClip(sel); toast('Added to the Clipboard tab', { icon: 'clipboard-list' }); }
  });

  // ---------- page hooks into the notch ----------
  document.addEventListener('click', e => {
    const w = e.target.closest('[data-wh]');
    if (w) { whDo(w.dataset.id, w.dataset.wh); return; }
    const pm = e.target.closest('[data-pm]');
    if (pm) presentToggle();
    const ss = e.target.closest('[data-open-settings-speech]');
    if (ss) { openSettings(); setTimeout(() => { const sp = $('#setSpeech'); if (sp) sp.scrollIntoView({ block: 'start' }); }, 50); }
    const o = e.target.closest('[data-open-tab]');
    if (o) { e.preventDefault(); openTab(o.dataset.openTab); }
    // New in 3.0: buttons on the page that open All tabs in the notch.
    const l = e.target.closest('[data-open-launcher]');
    if (l) { e.preventDefault(); graceUntil = Date.now() + 1500; S.launcher = true; S.sticky = true; if (S.mode === 'panel') renderPanel(true); else open(); }
    const k = e.target.closest('[data-key]');
    if (k) pressKey(k.dataset.key);
  });

  // ---------- the one-second clock ----------
  function secondTick() {
    mediaTick();
    if (TM.running && !TM.paused) timerPaint();
    if (AW.end) awPaint();
    dsTick();
    if (C.recording) { const t = $('#recBarT'); if (t) t.textContent = mss((Date.now() - C.recStart) / 1000); }
    renderPeek();
    if (S.mode === 'panel' && S.tab === 'calendar' && new Date().getSeconds() === 0) refresh();
    const d = new Date();
    $('#mbClock').textContent = `${d.toLocaleDateString(siteLang(), { weekday: 'short' })} ${clock(d)}`;
  }

  // ======================================================================
  //  SITE ANIMATIONS
  // ======================================================================
  function splitTitle() {
    const h = $('#heroTitle');
    if (!h) return;
    let i = 0;
    const wrapWords = node => {
      const frag = document.createDocumentFragment();
      node.textContent.split(/(\s+)/).forEach(part => {
        if (!part) return;
        if (/^\s+$/.test(part)) { frag.appendChild(document.createTextNode(part)); return; }
        const s = document.createElement('span');
        s.className = 'w'; s.textContent = part; s.style.animationDelay = (0.35 + i++ * 0.09) + 's';
        frag.appendChild(s);
      });
      return frag;
    };
    Array.from(h.childNodes).forEach(n => {
      if (n.nodeType === 3) { h.replaceChild(wrapWords(n), n); return; }
      if (n.tagName === 'EM') { const s = document.createElement('span'); s.className = 'w'; s.style.animationDelay = (0.35 + i++ * 0.09 + .1) + 's'; h.replaceChild(s, n); s.appendChild(n); }
    });
  }

  function reveals() {
    const io = new IntersectionObserver(entries => entries.filter(en => en.isIntersecting).forEach(en => {
      const el = en.target;
      const sibs = Array.from(el.parentElement.children).filter(x => x.classList.contains('reveal'));
      el.style.animationDelay = Math.min(sibs.indexOf(el), 8) * 60 + 'ms';
      el.classList.add('in');
      io.unobserve(el);
    }), { threshold: .12 });
    $$('.reveal').forEach(el => io.observe(el));
  }

  function tilt() {
    if (reduced || matchMedia('(hover: none)').matches) return;
    $$('.tilt').forEach(c => {
      c.addEventListener('pointermove', e => {
        const r = c.getBoundingClientRect();
        const x = (e.clientX - r.left) / r.width, y = (e.clientY - r.top) / r.height;
        c.style.transform = `perspective(900px) rotateX(${(.5 - y) * 6}deg) rotateY(${(x - .5) * 8}deg) translateY(-4px)`;
        c.style.setProperty('--gx', x * 100 + '%'); c.style.setProperty('--gy', y * 100 + '%');
      });
      c.addEventListener('pointerleave', () => { c.style.transform = ''; });
    });
    $$('.magnetic').forEach(b => {
      b.addEventListener('pointermove', e => {
        const r = b.getBoundingClientRect();
        b.style.transform = `translate(${(e.clientX - r.left - r.width / 2) * .18}px, ${(e.clientY - r.top - r.height / 2) * .3}px)`;
      });
      b.addEventListener('pointerleave', () => { b.style.transform = ''; });
    });
  }

  function spotlight() {
    const hero = $('#hero');
    if (!hero) return;
    hero.addEventListener('pointermove', e => {
      const r = hero.getBoundingClientRect();
      hero.style.setProperty('--mx', e.clientX - r.left + 'px');
      hero.style.setProperty('--my', e.clientY - r.top + 'px');
    });
  }

  function progress() {
    const bar = $('#progress');
    const upd = () => { const h = document.documentElement.scrollHeight - innerHeight; bar.style.transform = `scaleX(${h > 0 ? scrollY / h : 0})`; };
    addEventListener('scroll', upd, { passive: true }); upd();
  }

  function ticker() {
    const track = $('#ticker');
    if (!track) return;
    const chips = TABS.map(t => `<button class="chip" type="button" data-open-tab="${t.id}" style="--c:${t.c}"><span class="ci">${ic(t.icon)}</span>${t.name}</button>`).join('');
    track.innerHTML = chips + chips.replace(/<button /g, '<button tabindex="-1" aria-hidden="true" ');
  }

  function counters() {
    const io = new IntersectionObserver(es => es.filter(e => e.isIntersecting).forEach(e => {
      const el = e.target, to = +el.dataset.to, t0 = performance.now();
      const step = t => { const p = Math.min(1, (t - t0) / 1200); el.textContent = Math.round(to * (1 - (1 - p) ** 3)); if (p < 1) requestAnimationFrame(step); };
      requestAnimationFrame(step);
      io.unobserve(el);
    }), { threshold: .6 });
    $$('.count').forEach(el => io.observe(el));
  }

  function timeline() {
    const poll = $('#tlPoll'), ev = $('#tlEvents');
    if (!poll) return;
    let visible = false;
    new IntersectionObserver(es => { visible = es[0].isIntersecting; }).observe($('.timeline'));
    const spawn = (track, cls, html, c) => {
      const m = document.createElement('span');
      m.className = 'tl-mark ' + cls;
      if (html) m.textContent = html;
      if (c) m.style.setProperty('--c', c);
      m.addEventListener('animationend', () => m.remove());
      track.appendChild(m);
    };
    setInterval(() => { if (visible && !document.hidden) spawn(poll, 'p'); }, 350);
    const EV = [['Track changed', '#ff375f'], ['Volume', '#2ec4b6'], ['Brightness', '#ff9f0a'], ['Paused', '#ff375f'], ['Timer done', '#ff9f0a'], ['Meeting soon', '#ff453a'], ['File dropped', '#64d2ff']];
    const next = () => setTimeout(() => {
      if (visible && !document.hidden) { const [l, c] = EV[Math.floor(Math.random() * EV.length)]; spawn(ev, 'e', l, c); }
      next();
    }, rnd(1600, 3800));
    next();
  }

  function gallery() {
    const SHOTS = [
      ['translation', 'Translation', 'New in 4.0: type right in the notch, or say it, and read either side aloud.'],
      ['display', 'Display', 'New in 4.0: brightness, contrast and resolution for every monitor, with a keep-or-revert countdown.'],
      ['stats', 'System', 'New in 4.0: drive space and a speed test with a gauge that revs, under the rings and the CPU chart.'],
      ['capture', 'Capture', 'New in 4.0: our own. Screenshots, movies and GIFs of an area, a window or the screen.'],
      ['notes', 'Voice Notes', 'New in 4.0: transcribed as you speak, with the microphone\'s level right there.'],
      ['keepawake', 'Keep Awake', 'New in 4.0: the Present chip turns on presentation mode, and puts everything back after.'],
      ['deck', 'NotchoDeck', 'New in 2.0: keys and dials in the notch. Turn on Remote and the same deck is on your phone.'],
      ['weather', 'Weather', 'The conditions now, the next twelve hours and the week, from where you are or any city you add.'],
      ['media', 'Now Playing', 'Apple Music and Spotify, on a card tinted with the artwork\'s colour.'],
      ['processes', 'Processes', 'Your busiest processes. Sort by any column; the cross force quits after asking once.'],
      ['all-tabs', 'All tabs', 'New in 3.0: a bigger plate. Your favourites on the strip, every other tab a click away, Translation and Display now among them.'],
      ['share', 'Share', 'New in 3.0: share a folder on your network or through a public link, and watch every transfer.'],
      ['passwords', 'Passwords', 'New in 3.0: random passwords made to your rules, copied without leaving a trace.'],
      ['converter', 'Converter', 'Drop a picture, a document or a movie on the notch and pick what it becomes. New in 4.0: size, quality and metadata.'],
      ['units', 'Units', 'New in 2.1: type a number once and see it in every unit.'],
      ['calculator', 'Calculator', 'Clicked, not typed, with × and ÷ before + and −, in decimals.'],
      ['timer', 'Timer', 'Presets from 1 to 45 minutes. The countdown shows in the peek.'],
      ['teleprompter', 'Teleprompter', 'Your script scrolls right under the lens.'],
      ['tray', 'File Tray', 'Drop files on the notch, then copy, AirDrop or reveal them.']
    ];
    const sec = $('#gallery'), tabs = $('#gTabs'), stage = $('#gStage'), cap = $('#gCap');
    if (!sec) return;
    tabs.innerHTML = SHOTS.map(([k, n], i) => `<button class="g-tab" type="button" role="tab" data-i="${i}">${n}</button>`).join('');
    stage.innerHTML = SHOTS.map(([k, n]) => `<img class="g-shot" src="assets/screens/${k}.png" alt="${esc(tx('Notcho {0} tab, screenshot').replace('{0}', tx(n)))}" loading="lazy" width="640">`).join('');
    let cur = 0, timer = 0, visible = false;
    const show = i => {
      cur = (i + SHOTS.length) % SHOTS.length;
      $$('.g-tab', tabs).forEach((t, k) => { t.classList.toggle('on', k === cur); t.setAttribute('aria-selected', k === cur); });
      $$('.g-shot', stage).forEach((im, k) => im.classList.toggle('on', k === cur));
      cap.textContent = tx(SHOTS[cur][2]);
      clearTimeout(timer);
      if (visible && !sec.classList.contains('paused')) timer = setTimeout(() => show(cur + 1), 4500);
    };
    tabs.addEventListener('click', e => { const b = e.target.closest('.g-tab'); if (b) { sec.classList.add('paused'); show(+b.dataset.i); } });
    new IntersectionObserver(es => { visible = es[0].isIntersecting; show(cur); }, { threshold: .3 }).observe(sec);
    show(0);
  }

  // ======================================================================
  //  NEW IN 4.0: the showcase. One feature at a time on a big stage, each with a demo you can poke,
  //  stepping on by itself until you touch it (never with reduced motion).
  // ======================================================================
  const WORKS = [
    {
      id: 'present', icon: 'presentation', c: '#FF9F0A', name: 'Presentation', line: 'Present from your phone',
      kicker: 'On NotchoDeck', title: 'One key and you\'re<br><em>ready to present.</em>', tab: 'deck', shot: ['keepawake', 'Keep Awake with the Present chip'],
      text: 'Presentation mode hides the desktop icons and the Dock and keeps the screen on, then puts everything back exactly as it was. Slide keys move PowerPoint, Keynote and Google Slides along, and the Deck\'s phone app gains a Remote page: a touchpad, a keyboard and big slide buttons driving the computer\'s real mouse and keyboard.',
      points: ['Only what Notcho changed is put back, even after a crash', 'Press keys: any shortcut on a key, like Cmd+Shift+4', 'Phones drive only with your switch, their permission and the system\'s'],
      html: () => `<div class="wv-pres">
        <div class="wp-mac"><div class="wp-screen" id="wpScreen"><div class="wp-icons"><i></i><i></i><i></i><i></i></div>
          <div class="wp-slide" id="wpSlide"><small>Q3 review</small><b id="wpTitle">${tx('Slide {0}').replace('{0}', 1)}</b><span class="wp-bar"></span><span class="wp-bar s"></span></div>
          <div class="wp-black" id="wpBlack"></div><div class="wp-dock"><i></i><i></i><i></i><i></i><i></i><i></i></div><span class="wp-cur" id="wpCur">${ic('mouse-pointer-2')}</span></div><div class="wp-base"></div></div>
        <div class="wp-phone"><div class="wp-pstat"><span class="dot"></span>Connected</div><div class="wp-pad" id="wpPad"><span>Touchpad</span></div>
          <div class="wp-btns"><button type="button" data-wp="back">${ic('chevron-left')}</button><button type="button" class="next" data-wp="next">Next${ic('chevron-right')}</button><button type="button" data-wp="black">${ic('square')}</button></div>
          <button type="button" class="wp-mode${PM.on ? ' on' : ''}" data-pm>${ic('presentation')}Presentation mode</button></div></div>`,
      mount(root) {
        let n = 1, cx = 50, cy = 50;
        const cur = $('#wpCur', root), title = $('#wpTitle', root), slide = $('#wpSlide', root), black = $('#wpBlack', root);
        const place = () => { cur.style.left = cx + '%'; cur.style.top = cy + '%'; };
        const go = d => { n = clamp(n + d, 1, 12); title.textContent = tx('Slide {0}').replace('{0}', n); slide.classList.remove('flip'); void slide.offsetWidth; slide.classList.add('flip'); };
        root.addEventListener('click', e => {
          const b = e.target.closest('[data-wp]');
          if (!b) return;
          if (b.dataset.wp === 'next') go(1);
          if (b.dataset.wp === 'back') go(-1);
          if (b.dataset.wp === 'black') black.classList.toggle('on');
        });
        const pad = $('#wpPad', root);
        let last = null;
        pad.addEventListener('pointerdown', e => { last = [e.clientX, e.clientY]; pad.setPointerCapture(e.pointerId); pad.classList.add('touch'); });
        pad.addEventListener('pointermove', e => {
          if (!last) return;
          cx = clamp(cx + (e.clientX - last[0]) * .6, 2, 96); cy = clamp(cy + (e.clientY - last[1]) * .9, 4, 92); last = [e.clientX, e.clientY]; place();
        });
        pad.addEventListener('pointerup', () => { last = null; pad.classList.remove('touch'); cur.classList.remove('click'); void cur.offsetWidth; cur.classList.add('click'); });
        place();
        const auto = setInterval(() => { if (!root.matches(':hover')) go(n >= 12 ? -11 : 1); }, 2600);
        return () => clearInterval(auto);
      }
    },
    {
      id: 'translate', icon: 'languages', c: '#64D2FF', name: 'Translation', line: 'Type it or say it',
      kicker: 'A new tab', title: 'Say it in one language.<br><em>Read it in another.</em>', tab: 'translation', shot: ['translation', 'Translation, English to Spanish'],
      text: 'Type right in the notch on a Mac, paste, or just say it. The translation appears as you pause, and either side reads itself aloud in a voice for its language. MyMemory translates for free with no account; save a DeepL key and DeepL does instead.',
      points: ['32 languages, the source detected for you', 'Swap the two sides to translate a reply back', 'Speak uses Apple\'s recognizer or Whisper, offline'],
      html: () => `<div class="wv-tr"><div class="wt-langs">${LANGS.slice(1).map(([c, n]) => `<button type="button" data-wt="${c}" class="${c === 'es' ? 'on' : ''}">${n}</button>`).join('')}</div>
        <div class="wt-cards"><div class="wt-card"><span class="n-cap">English</span><p id="wtIn"></p><span class="wt-caret"></span></div>
        <div class="wt-arrow">${ic('arrow-right')}</div>
        <div class="wt-card out"><span class="n-cap" id="wtTo">Spanish</span><p id="wtOut"></p><button type="button" class="wt-say" data-wt-say>${ic('volume-2')}Listen</button></div></div></div>`,
      mount(root) {
        let lang = 'es', i = 0, t = 0, timer = 0;
        const inEl = $('#wtIn', root), outEl = $('#wtOut', root);
        const type = () => {
          const src = PHRASES[i % PHRASES.length].en;
          if (t <= src.length) { inEl.textContent = src.slice(0, t); t += reduced ? src.length + 1 : 2; outEl.classList.add('wait'); timer = setTimeout(type, 40); return; }
          outEl.classList.remove('wait');
          outEl.textContent = PHRASES[i % PHRASES.length][lang];
          timer = setTimeout(() => { i++; t = 0; type(); }, 3200);
        };
        root.addEventListener('click', e => {
          const b = e.target.closest('[data-wt]');
          if (b) { lang = b.dataset.wt; $$('[data-wt]', root).forEach(x => x.classList.toggle('on', x === b)); $('#wtTo', root).textContent = langName(lang); outEl.textContent = PHRASES[i % PHRASES.length][lang]; }
          if (e.target.closest('[data-wt-say]')) speak(outEl.textContent, lang);
        });
        type();
        return () => clearTimeout(timer);
      }
    },
    {
      id: 'display', icon: 'monitor', c: '#0A84FF', name: 'Display', line: 'Every monitor, from the notch',
      kicker: 'A new tab', title: 'Every monitor.<br><em>One little panel.</em>', tab: 'display', shot: ['display', 'Display, the built-in Retina display'],
      text: 'Brightness, contrast and resolution for each display. External monitors are changed over DDC/CI, the way their own buttons do it. A new resolution is a trial: keep it within 15 seconds or it goes back by itself, so a mode your monitor can\'t show never strands you.',
      points: ['Retina "looks like" sizes, the default starred', 'New in 4.2: virtual displays, to share in a call or keep as extra space', 'On Windows and Linux too (ddcutil, xrandr)'],
      html: () => `<div class="wv-ds"><div class="wd-mon"><div class="wd-scr" id="wdScr"><div class="wd-win a"></div><div class="wd-win b"></div><div class="wd-win c"></div></div><div class="wd-neck"></div><div class="wd-foot"></div>
        <div class="wd-banner" id="wdBanner" hidden><b id="wdAsk"></b><span id="wdLeft"></span><button type="button" data-wd="revert">Revert</button><button type="button" class="keep" data-wd="keep">Keep</button></div></div>
        <div class="wd-ctl"><label>${ic('sun')}<input class="slider" type="range" min="10" max="100" value="80" id="wdB" style="--c:#ff9f0a;--v:80%"></label><label>${ic('contrast')}<input class="slider" type="range" min="0" max="100" value="50" id="wdC" style="--c:#64d2ff;--v:50%"></label>
        <div class="wd-res">${['1920 × 1080', '2560 × 1440', '3008 × 1692', '3840 × 2160'].map((r, i) => `<button type="button" data-wd="${i}" class="${i === 1 ? 'on' : ''}">${i === 1 ? ic('star') : ''}${r}</button>`).join('')}</div></div></div>`,
      mount(root) {
        const scr = $('#wdScr', root), b = $('#wdB', root), c = $('#wdC', root), banner = $('#wdBanner', root);
        let cur = 1, was = 1, until = 0, iv = 0;
        const scales = [1.3, 1, .86, .7];
        const paint = () => { scr.style.filter = `brightness(${b.value / 80}) contrast(${.5 + c.value / 100})`; scr.style.setProperty('--z', scales[cur]); };
        const chips = () => $$('.wd-res button', root).forEach((x, i) => x.classList.toggle('on', i === cur));
        const end = keep => { clearInterval(iv); banner.hidden = true; if (!keep) { cur = was; chips(); paint(); } };
        root.addEventListener('input', e => { if (e.target.matches('.slider')) { e.target.style.setProperty('--v', ((e.target.value - e.target.min) / (e.target.max - e.target.min) * 100) + '%'); paint(); } });
        root.addEventListener('click', e => {
          const x = e.target.closest('[data-wd]');
          if (!x) return;
          const k = x.dataset.wd;
          if (k === 'keep') { end(true); return; }
          if (k === 'revert') { end(false); return; }
          if (+k === cur) return;
          if (banner.hidden) was = cur;
          cur = +k; chips(); paint();
          until = Date.now() + 15e3; banner.hidden = false;
          $('#wdAsk', root).textContent = tx('Keep {0}?').replace('{0}', x.textContent);
          clearInterval(iv);
          const tick = () => { const s = Math.ceil((until - Date.now()) / 1000); if (s <= 0) { end(false); return; } $('#wdLeft', root).textContent = tx('Going back in {0} s').replace('{0}', s); };
          tick(); iv = setInterval(tick, 250);
        });
        paint();
        return () => clearInterval(iv);
      }
    },
    {
      id: 'whisper', icon: 'audio-lines', c: '#30D158', name: 'Whisper', line: 'Speech to text, offline',
      kicker: 'Settings ▸ Speech to Text', title: 'It listens on your computer.<br><em>Your voice stays there.</em>', tab: 'notes', shot: ['notes', 'Voice Notes with Transcribe on'],
      text: 'Pick the computer\'s own recognizer or Whisper, OpenAI\'s speech recognition run right on your computer by whisper.cpp: free, MIT licensed, and offline once its model is here. Voice notes are written out as you speak, Translation\'s Speak and the Teleprompter\'s follow-my-voice use it too.',
      points: ['Models from Tiny (78 MB) to Large v3 Turbo (1.6 GB)', 'Downloads pause, resume and survive a restart', 'Checked against an exact size and SHA-256'],
      html: () => `<div class="wv-wh"><div class="ww-wave" aria-hidden="true">${Array.from({ length: 28 }, (_, i) => `<i style="--i:${i}"></i>`).join('')}</div>
        <div class="ww-list" data-whlist>${WH.models.map(whRow).join('')}</div><p class="ww-note">Press Download. On this page the download is pretend; in the app it's real, and its progress shows on the closed notch.</p></div>`,

    },
    {
      id: 'capture', icon: 'scan', c: '#FF453A', name: 'Capture', line: 'Our own, and better for it',
      kicker: 'Rebuilt from scratch', title: 'Point. Hold. Click.<br><em>Got it.</em>', tab: 'capture', shot: ['capture', 'Capture'],
      text: 'Screenshots, movies and GIFs of an area, a window or a screen, with no other app. A pick stays highlighted until you click it, so you can check it first. A recording gets small floating Record and Stop controls beside it, and you keep working while it records.',
      points: ['The notch and its controls never end up in the shot', 'Copy, Tray or Convert the latest with one click', 'Pointer, sound, microphone and a 3, 5 or 10 second delay'],
      html: () => `<div class="wv-cap"><div class="wc-mode"><button type="button" data-wc="shot" class="on">${ic('camera')}Screenshot</button><button type="button" data-wc="rec">${ic('circle-dot')}Record</button></div>
        <div class="wc-desk" id="wcDesk"><div class="wc-win w1"><i></i><i></i><i></i></div><div class="wc-win w2"><i></i><i></i><i></i></div><div class="wc-pick" id="wcPick" hidden><span id="wcSize"></span></div>
          <div class="wc-tip" id="wcTip">Drag out an area</div><div class="wc-bar" id="wcBar" hidden></div><div class="wc-flash" id="wcFlash"></div></div>
        <div class="wc-recent" id="wcRecent"></div></div>`,
      mount(root) {
        const desk = $('#wcDesk', root), pick = $('#wcPick', root), tip = $('#wcTip', root), bar = $('#wcBar', root);
        let mode = 'shot', start = null, r = null, held = false, recT = 0, recAt = 0, n = 0;
        const rel = e => { const b = desk.getBoundingClientRect(); return [clamp(e.clientX - b.left, 0, b.width), clamp(e.clientY - b.top, 0, b.height)]; };
        const draw = () => { Object.assign(pick.style, { left: r.x + 'px', top: r.y + 'px', width: r.w + 'px', height: r.h + 'px' }); pick.hidden = false; $('#wcSize', root).textContent = `${Math.round(r.w * 2)} × ${Math.round(r.h * 2)}`; };
        const reset = () => { held = false; r = null; pick.hidden = true; pick.classList.remove('held', 'rec'); bar.hidden = true; clearInterval(recT); tip.textContent = 'Drag out an area'; };
        const shot = kind => {
          n++;
          const f = $('#wcFlash', root); f.classList.remove('go'); void f.offsetWidth; f.classList.add('go');
          $('#wcRecent', root).insertAdjacentHTML('afterbegin', `<span class="${kind}"><b>${kind === 'mov' ? ic('video') : ic('image')}</b>${tx(kind === 'mov' ? 'Recording {0}' : 'Screenshot {0}').replace('{0}', n)}</span>`);
          $$('#wcRecent span', root).slice(4).forEach(x => x.remove());
        };
        const recBar = live => {
          bar.hidden = false;
          bar.style.left = clamp(r.x + r.w / 2 - 90, 4, desk.clientWidth - 184) + 'px';
          bar.style.top = Math.min(r.y + r.h + 8, desk.clientHeight - 40) + 'px';
          bar.innerHTML = live ? `<span class="rec"></span><b id="wcT">0:00</b><button type="button" data-wcb="stop">${ic('square')}Stop</button>` : `<button type="button" class="go" data-wcb="go">${ic('circle')}Record</button><button type="button" data-wcb="cancel">Cancel</button>`;
        };
        root.addEventListener('click', e => {
          const m = e.target.closest('[data-wc]');
          if (m) { mode = m.dataset.wc; $$('[data-wc]', root).forEach(x => x.classList.toggle('on', x === m)); reset(); return; }
          const b = e.target.closest('[data-wcb]');
          if (!b) return;
          if (b.dataset.wcb === 'go') { pick.classList.add('rec'); recAt = Date.now(); recBar(true); tip.textContent = 'Recording. Keep working; Stop when you\'re done'; recT = setInterval(() => { const t = $('#wcT', root); if (t) t.textContent = mss((Date.now() - recAt) / 1000); }, 500); }
          if (b.dataset.wcb === 'stop') { shot('mov'); reset(); }
          if (b.dataset.wcb === 'cancel') reset();
        });
        desk.addEventListener('pointerdown', e => {
          if (e.target.closest('.wc-bar') || pick.classList.contains('rec')) return;
          const [x, y] = rel(e);
          if (held) {
            if (x >= r.x && x <= r.x + r.w && y >= r.y && y <= r.y + r.h) {
              if (mode === 'shot') { shot('png'); reset(); } else { recBar(false); tip.textContent = 'Record, or Cancel'; }
              return;
            }
            reset();
          }
          start = [x, y]; desk.setPointerCapture(e.pointerId);
        });
        desk.addEventListener('pointermove', e => {
          if (!start) return;
          const [x, y] = rel(e);
          r = { x: Math.min(x, start[0]), y: Math.min(y, start[1]), w: Math.abs(x - start[0]), h: Math.abs(y - start[1]) }; draw();
        });
        desk.addEventListener('pointerup', () => {
          if (!start) return;
          start = null;
          if (r && r.w > 10 && r.h > 10) { held = true; pick.classList.add('held'); tip.textContent = mode === 'shot' ? 'Held. Click inside to take it, outside to pick again' : 'Held. Click inside to get the Record button'; }
          else reset();
        });
        // A first pick, so there's something to see before anyone touches it.
        const demo = setTimeout(() => { if (r) return; r = { x: desk.clientWidth * .18, y: desk.clientHeight * .2, w: desk.clientWidth * .46, h: desk.clientHeight * .5 }; draw(); held = true; pick.classList.add('held'); tip.textContent = 'Held. Click inside to take it, outside to pick again'; }, 700);
        return () => { clearTimeout(demo); clearInterval(recT); };
      }
    },
    {
      id: 'system', icon: 'gauge', c: '#BF5AF2', name: 'Speed test', line: 'A gauge that revs',
      kicker: 'In the System tab', title: 'How fast is it, really?<br><em>Watch the needle.</em>', tab: 'stats', shot: ['stats', 'System with drives and the speed test'],
      text: 'The System tab gains a row: every drive with its free space, and a speed test beside it. Press Test speed and Shiny\'s gauge revs with the readings, download then upload in megabits a second, then latency and jitter, measured against Cloudflare.',
      points: ['The last result stays on the gauge', 'Drives come and go as you plug them in', 'Drag the panel taller and the row takes the room'],
      html: () => `<div class="wv-st"><div class="ws-gauge">${gaugeSvg()}<button class="btn btn-primary" type="button" data-act-st data-st="btn"></button></div>
        <div class="ws-side"><div class="ws-vals"><div><span style="color:#0a84ff">${ic('circle-arrow-down')}Download</span><b data-st="down"></b></div><div><span style="color:#ff375f">${ic('circle-arrow-up')}Upload</span><b data-st="up"></b></div><div><span style="color:#30d158">${ic('gauge')}Latency</span><b data-st="ping"></b><small data-st="jitter"></small></div></div>
        <div class="ws-drives">${drivesHtml()}</div><p class="ws-when" data-st="when"></p></div></div>`,
      mount(root) { root.addEventListener('click', e => { if (e.target.closest('[data-act-st]')) speedTest(); }); ST.shown = 0; ST.target = ST.running ? ST.target : ST.last.down; gaugeLoop(); }
    },
    {
      id: 'clipboard', icon: 'clipboard-list', c: '#64D2FF', name: 'Clipboard', line: 'A carousel of cards',
      kicker: 'Rebuilt', title: 'Everything you copied.<br><em>Pictures too.</em>', tab: 'clipboard', shot: null,
      text: 'The Clipboard tab is now a carousel of cards that scrolls a page at a time. Text shows a few lines; links, colours and file paths get a look of their own, and pictures you copy are kept with a thumbnail. Filter to All, Images, Files or Text, and pin the ones you reuse.',
      points: ['Pinned cards stay first and survive Clear', 'The same picture copied twice is kept once', 'Concealed passwords are never kept'],
      html: () => {
        const cards = [['image', 'Sunset.png', '#ff9f1c,#ff5a4e'], ['link', 'https://shinylib.net', ''], ['colour', '#FFC93C', ''], ['text', 'Bring the updated slides to Thursday\'s review.', ''], ['file', '~/Desktop/Q3 review.key', ''], ['image', 'Lagoon.heic', '#2ec4b6,#0e7490'], ['text', 'dotnet build -c Release', ''], ['colour', '#2EC4B6', ''], ['link', 'https://github.com/ShinySoftware/Notcho', ''], ['file', '~/Movies/demo.gif', '']];
        const look = { image: ['image', '#bf5af2'], link: ['link', '#0a84ff'], colour: ['palette', '#ff9f0a'], text: ['text', '#8e8e93'], file: ['file', '#30d158'] };
        const group = k => k === 'image' ? 'images' : k === 'file' ? 'files' : 'text';
        return `<div class="wv-cb"><div class="wb-chips">${[['all', 'All'], ['images', 'Images'], ['files', 'Files'], ['text', 'Text']].map(([k, l]) => `<button type="button" data-wb="${k}" class="${k === 'all' ? 'on' : ''}">${l}</button>`).join('')}</div>
          <div class="wb-rail" id="wbRail">${cards.map(([k, t, g], i) => `<div class="wb-card" data-g="${group(k)}" style="--d:${i * 60}ms">${k === 'image' ? `<span class="wb-img" style="background:linear-gradient(135deg,${g})"></span>` : k === 'colour' ? `<span class="wb-col" style="background:${t}"></span><code>${t}</code>` : `<span class="wb-t${k === 'text' ? '' : ' mono'}">${esc(t)}</span>`}
            <span class="wb-foot"><span style="color:${look[k][1]}">${ic(look[k][0])}</span>${k === 'image' ? t : ['2m', '5m', '12m', '20m', '1h', '2h', '3h', '4h', '5h', '1d'][i]}</span></div>`).join('')}</div></div>`;
      },
      mount(root) {
        const rail = $('#wbRail', root);
        root.addEventListener('click', e => {
          const b = e.target.closest('[data-wb]');
          if (!b) return;
          $$('[data-wb]', root).forEach(x => x.classList.toggle('on', x === b));
          $$('.wb-card', root).forEach(c => { c.hidden = b.dataset.wb !== 'all' && c.dataset.g !== b.dataset.wb; });
          rail.scrollTo({ left: 0, behavior: reduced ? 'auto' : 'smooth' });
        });
        const auto = setInterval(() => { if (root.matches(':hover') || reduced) return; const max = rail.scrollWidth - rail.clientWidth; rail.scrollTo({ left: rail.scrollLeft >= max - 4 ? 0 : rail.scrollLeft + rail.clientWidth * .5, behavior: 'smooth' }); }, 2400);
        return () => clearInterval(auto);
      }
    },
    {
      id: 'converter', icon: 'refresh-cw', c: '#FFD60A', name: 'Converter', line: 'Size, quality, metadata',
      kicker: 'More in the Converter', title: 'Shrink it. Strip it.<br><em>Lose nothing you meant to keep.</em>', tab: 'converter', shot: ['converter', 'Converter'],
      text: 'Pick a size and a quality, and see what a file carries before it goes anywhere: the camera, the date, and in orange, where it was taken. Remove the location, remove it all, or edit the title, author and date. Choose (same) to change only the metadata, rewritten without re-encoding a pixel. Animated GIFs go in and come out too.',
      points: ['2048, 1280 or 640 px, or 75%, 50% or 25%', 'High, Medium or Low quality, where it matters', '"1.2 MB, 73% smaller" once it\'s done'],
      html: () => `<div class="wv-cv"><div class="wv-file"><span class="wv-thumb"></span><div class="grow"><b>IMG_4021.HEIC</b><span>4032 × 3024 · 4.4 MB</span><span class="wv-meta" id="wvMeta">${ic('map-pin')}iPhone 15 Pro · 12 Aug 2026 · Banff, Alberta</span></div></div>
        <div class="wv-row"><span>To</span>${['JPEG', 'PNG', 'WebP', '(same)'].map((f, i) => `<button type="button" data-cvf="${f}" class="${i === 0 ? 'on' : ''}">${f}</button>`).join('')}</div>
        <div class="wv-row"><span>Size</span><button type="button" class="step teal" data-cvs>2048 px</button><span>Quality</span><button type="button" class="step orange" data-cvq>High quality</button></div>
        <div class="wv-row"><span>Metadata</span>${['Keep', 'Remove location', 'Remove all', 'Edit'].map((m, i) => `<button type="button" data-cvm="${m}" class="${i === 1 ? 'on' : ''}">${m === 'Edit' ? ic('pencil') : ''}${m}</button>`).join('')}</div>
        <div class="wv-go"><button class="btn btn-primary" type="button" data-cvgo>Convert</button><span id="wvOut"></span></div></div>`,
      mount(root) {
        const sizes = ['2048 px', '1280 px', '640 px', '75% · 3024 px', '50% · 2016 px', '25% · 1008 px', 'Original size'], qs = ['High quality', 'Medium quality', 'Low quality'];
        let si = 0, qi = 0, f = 'JPEG', m = 'Remove location';
        const meta = $('#wvMeta', root), out = $('#wvOut', root);
        const paintMeta = () => {
          meta.className = 'wv-meta' + (m === 'Keep' ? ' loc' : '') + (m === 'Remove all' ? ' gone' : '');
          meta.innerHTML = m === 'Remove all' ? `${ic('eraser')}No metadata · orientation and colour kept` : m === 'Keep' ? `${ic('map-pin')}iPhone 15 Pro · 12 Aug 2026 · Banff, Alberta` : `${ic('map-pin-off')}iPhone 15 Pro · 12 Aug 2026 · no location`;
          if (m === 'Edit') meta.innerHTML = `${ic('pencil')}Title: Lake Louise · Author: You · © 2026`;
          $('[data-cvq]', root).style.visibility = f === 'PNG' || f === '(same)' ? 'hidden' : '';
          $('[data-cvs]', root).style.visibility = f === '(same)' ? 'hidden' : '';
        };
        root.addEventListener('click', e => {
          const b = e.target.closest('button');
          if (!b) return;
          if (b.dataset.cvf) { f = b.dataset.cvf; $$('[data-cvf]', root).forEach(x => x.classList.toggle('on', x === b)); }
          if ('cvs' in b.dataset) { si = (si + 1) % sizes.length; b.textContent = sizes[si]; }
          if ('cvq' in b.dataset) { qi = (qi + 1) % qs.length; b.textContent = qs[qi]; }
          if (b.dataset.cvm) { m = b.dataset.cvm; $$('[data-cvm]', root).forEach(x => x.classList.toggle('on', x === b)); }
          if ('cvgo' in b.dataset) {
            out.className = 'busy'; out.textContent = 'Converting…';
            setTimeout(() => {
              const base = f === '(same)' ? 4.4 : f === 'PNG' ? 7.8 : 4.4 * [.27, .14, .05, .4, .2, .07, .6][si] * [1, .7, .5][qi] * (f === 'WebP' ? .8 : 1);
              const name = f === '(same)' ? 'IMG_4021.HEIC' : `IMG_4021.${{ JPEG: 'jpg', PNG: 'png', WebP: 'webp' }[f]}`;
              out.className = 'done';
              out.innerHTML = `${ic('check')}${name} · ${base.toFixed(1)} MB, ${f === '(same)' ? tx('not re-encoded') : base < 4.4 ? tx('{0}% smaller').replace('{0}', Math.round((1 - base / 4.4) * 100)) : tx('lossless')}`;
            }, reduced ? 0 : 900);
          }
          paintMeta();
        });
        paintMeta();
      }
    }
  ];
  function works() {
    const sec = $('#works'), list = $('#wkList'), stage = $('#wkStage');
    if (!sec) return;
    list.innerHTML = WORKS.map((w, i) => `<button class="wk-item" type="button" role="tab" id="wkTab${i}" aria-controls="wkStage" data-i="${i}" style="--c:${w.c}"><span class="wk-ic">${ic(w.icon)}</span><span class="wk-txt"><b>${tx(w.name)}</b><small>${tx(w.line)}</small></span><i class="wk-prog"></i></button>`).join('');
    let cur = -1, cleanup = null, timer = 0, visible = false, touched = false;
    const DUR = 9000;
    const show = (i, user) => {
      i = (i + WORKS.length) % WORKS.length;
      if (user) { touched = true; sec.classList.add('touched'); }
      if (i !== cur) {
        if (cleanup) cleanup();
        cur = i;
        const w = WORKS[i];
        $$('.wk-item', list).forEach((b, k) => { b.classList.toggle('on', k === i); b.setAttribute('aria-selected', k === i); });
        stage.style.setProperty('--c', w.c);
        stage.setAttribute('aria-labelledby', `wkTab${i}`);
        stage.innerHTML = `<div class="wk-copy"><p class="hl-kicker"><span class="new-pill">NEW IN 4.0</span>${tx(w.kicker)}</p><h3>${txHtml(w.title)}</h3><p>${tx(w.text)}</p>
            <ul class="hl-list">${w.points.map(p => `<li>${tx(p)}</li>`).join('')}</ul>
            <div class="hl-ctas"><button class="btn btn-primary magnetic" type="button" data-open-tab="${w.tab}">Try it in the notch <span>↑</span></button>${w.shot ? `<button class="btn btn-ghost" type="button" data-shot="${w.shot[0]}" data-cap="${esc(tx(w.shot[1]))}">${ic('image')}The real thing</button>` : ''}</div></div>
          <div class="wk-visual" aria-label="${tx('{0}, a demo you can try').replace('{0}', tx(w.name))}">${w.html()}</div>`;
        cleanup = w.mount ? w.mount($('.wk-visual', stage)) || null : null;
        gaugePaint();
        const on = $('.wk-item.on', list);
        if (on && list.scrollWidth > list.clientWidth) list.scrollTo({ left: on.offsetLeft - 16, behavior: reduced ? 'auto' : 'smooth' });
      }
      clearTimeout(timer);
      if (!reduced && visible && !touched) timer = setTimeout(() => show(cur + 1), DUR);
    };
    list.addEventListener('click', e => { const b = e.target.closest('.wk-item'); if (b) show(+b.dataset.i, true); });
    list.addEventListener('keydown', e => {
      if (e.key !== 'ArrowDown' && e.key !== 'ArrowRight' && e.key !== 'ArrowUp' && e.key !== 'ArrowLeft') return;
      e.preventDefault(); show(cur + (e.key === 'ArrowDown' || e.key === 'ArrowRight' ? 1 : -1), true); $('.wk-item.on', list).focus();
    });
    stage.addEventListener('pointerdown', () => { touched = true; sec.classList.add('touched'); clearTimeout(timer); });
    new IntersectionObserver(es => { visible = es[0].isIntersecting; sec.classList.toggle('playing', visible && !touched && !reduced); show(cur < 0 ? 0 : cur); }, { threshold: .25 }).observe(sec);
    show(0);
    // The real screenshots, opened over the page.
    document.addEventListener('click', e => {
      const b = e.target.closest('[data-shot]');
      if (!b) return;
      const lb = $('#lightbox');
      $('#lbImg').src = `assets/screens/${b.dataset.shot}.png`;
      $('#lbImg').alt = tx('{0}, a screenshot of Notcho 4.0').replace('{0}', b.dataset.cap);
      $('#lbCap').textContent = tx('{0}, straight off a MacBook').replace('{0}', b.dataset.cap);
      lb.hidden = false;
      $('#lbClose').focus();
    });
    const lbClose = () => { $('#lightbox').hidden = true; };
    $('#lightbox').addEventListener('click', e => { if (e.target.id === 'lightbox' || e.target.closest('#lbClose')) lbClose(); });
    addEventListener('keydown', e => { if (e.key === 'Escape' && !$('#lightbox').hidden) lbClose(); });
  }
  // The hero's neon: 6.1 for a beat, then both digits flip over to 7.0. Stays 7.0 with reduced motion.
  function neonFlip() {
    const el = $('#neonVer');
    if (!el || reduced) return;
    el.innerHTML = '<span class="flip"><span class="d old">7</span><span class="d new">8</span></span>.<span class="flip"><span class="d old">1</span><span class="d new">0</span></span>';
    setTimeout(() => el.classList.add('flipped'), 1700);
  }

  // ======================================================================
  //  BOOT
  // ======================================================================
  // ======================================================================
  //  NACHO FIESTA: papel picado, drifting chips, and nacho rain from the hat
  // ======================================================================
  const FIESTA = ['#ff5a4e', '#ffc93c', '#8ac926', '#2ec4b6', '#ff7eb6', '#ff9f1c'];
  const CHIP_SVG = '<svg viewBox="0 0 40 40"><path d="M5 34 L20 4 L36 31 Z" fill="#f4b23e" stroke="#9c5a0c" stroke-width="2.6" stroke-linejoin="round"/>'
    + '<path d="M11 27 q4.5 6 9 0 q4 5.5 8.5 .5" fill="none" stroke="#ffd23f" stroke-width="4.5" stroke-linecap="round"/>'
    + '<circle cx="19" cy="17" r="1.6" fill="#b9701a" opacity=".6"/><circle cx="25" cy="22" r="1.2" fill="#b9701a" opacity=".6"/></svg>';
  const PEPPER_SVG = '<svg viewBox="0 0 40 40"><circle cx="20" cy="20" r="15" fill="#2e7d32"/><circle cx="20" cy="20" r="12" fill="#8bc34a"/>'
    + '<circle cx="20" cy="20" r="9" fill="#c5e1a5"/><g fill="#fff6c8"><circle cx="20" cy="14" r="1.8"/><circle cx="25" cy="18" r="1.8"/><circle cx="24" cy="24" r="1.8"/>'
    + '<circle cx="16" cy="24" r="1.8"/><circle cx="15" cy="18" r="1.8"/></g></svg>';
  const SALSA_SVG = '<svg viewBox="0 0 40 40"><rect x="9" y="9" width="22" height="22" rx="6" fill="#e53935"/><rect x="13" y="12" width="7" height="5" rx="2" fill="#ff8a80"/></svg>';

  // More fixins: each a little drawing in the chips' style, outlined in the chip's brown.
  const FIXINS = {
    tomato: '<svg viewBox="0 0 40 40"><rect x="9" y="10" width="22" height="20" rx="5" fill="#e53935" stroke="#7a1a12" stroke-width="2.2"/><path d="M14 16 q4 -3 9 -1" stroke="#ff8a80" stroke-width="3" fill="none" stroke-linecap="round"/><circle cx="22" cy="23" r="2" fill="#ffd0c4" opacity=".8"/></svg>',
    onion: '<svg viewBox="0 0 40 40"><circle cx="20" cy="20" r="13" fill="none" stroke="#7a3f86" stroke-width="5"/><circle cx="20" cy="20" r="13" fill="none" stroke="#f3e6f6" stroke-width="2.6"/><circle cx="20" cy="20" r="7.5" fill="none" stroke="#e9d3ef" stroke-width="2.4"/></svg>',
    cilantro: '<svg viewBox="0 0 40 40"><path d="M20 36 Q19 26 20 18" stroke="#2e7d32" stroke-width="2.4" fill="none" stroke-linecap="round"/><path d="M20 19 c-9 2 -14 -6 -9 -11 c3 -3 6 0 7 2 c0 -5 5 -6 7 -3 c3 -3 8 0 6 4 c4 1 3 7 -1 7 c-2 2 -6 2 -10 1 Z" fill="#43a047" stroke="#1b5e20" stroke-width="1.8" stroke-linejoin="round"/><path d="M20 19 l-4 -7 M20 19 l5 -6" stroke="#1b5e20" stroke-width="1.2" stroke-linecap="round"/></svg>',
    lime: '<svg viewBox="0 0 40 40"><path d="M5 26 A16 16 0 0 1 35 26 Z" fill="#cddc39" stroke="#33691e" stroke-width="2.4" stroke-linejoin="round"/><path d="M9 26 A11.5 11.5 0 0 1 31 26 Z" fill="#e6ee9c"/><path d="M20 26 L20 15 M20 26 L12.5 18.5 M20 26 L27.5 18.5" stroke="#cddc39" stroke-width="1.6"/></svg>',
    avocado: '<svg viewBox="0 0 40 40"><path d="M20 4 C12 4 9 14 8 20 C6 30 12 37 20 37 C28 37 34 30 32 20 C31 14 28 4 20 4 Z" fill="#558b2f" stroke="#1f3d10" stroke-width="2.2"/><path d="M20 8 C14 8 12 16 11.5 21 C10.5 28 14 33 20 33 C26 33 29.5 28 28.5 21 C28 16 26 8 20 8 Z" fill="#d4e157"/><circle cx="20" cy="23" r="6.5" fill="#8d5524" stroke="#4e2a10" stroke-width="1.6"/><circle cx="18" cy="21" r="1.8" fill="#b9774a"/></svg>',
    crema: '<svg viewBox="0 0 40 40"><path d="M7 30 q-2 -6 5 -8 q-1 -7 7 -8 q2 -7 6 -7 q-1 5 3 8 q7 1 5 8 q6 3 2 7 Z" fill="#fff8ec" stroke="#b49a7a" stroke-width="2" stroke-linejoin="round"/><path d="M13 24 q5 -2 9 -1 M17 17 q4 -2 7 0" stroke="#e4d6c2" stroke-width="1.8" fill="none" stroke-linecap="round"/></svg>',
    olive: '<svg viewBox="0 0 40 40"><circle cx="20" cy="20" r="12" fill="#2b2b2b" stroke="#000" stroke-width="2"/><circle cx="20" cy="20" r="4.5" fill="#22110a"/><path d="M13 15 q3 -4 8 -4" stroke="#6e6e6e" stroke-width="2" fill="none" stroke-linecap="round"/></svg>',
    cheese: '<svg viewBox="0 0 40 40"><g fill="none" stroke-linecap="round" stroke-width="4.5" stroke="#ffb300"><path d="M6 14 q8 -6 16 0 t14 2"/><path d="M5 24 q9 -5 17 1 t13 -1"/><path d="M10 33 q7 -4 14 0 t10 -2"/></g><g fill="none" stroke-linecap="round" stroke-width="2.2" stroke="#ffe45c"><path d="M6 14 q8 -6 16 0 t14 2"/><path d="M5 24 q9 -5 17 1 t13 -1"/><path d="M10 33 q7 -4 14 0 t10 -2"/></g></svg>'
  };
  // What scatters about: mostly chips, then every fixin.
  const SCATTER = [CHIP_SVG, FIXINS.tomato, CHIP_SVG, FIXINS.cilantro, PEPPER_SVG, FIXINS.onion, CHIP_SVG, FIXINS.lime,
    FIXINS.avocado, CHIP_SVG, FIXINS.cheese, FIXINS.crema, CHIP_SVG, FIXINS.olive, SALSA_SVG, PEPPER_SVG];

  // Papel picado strung either side of the notch, hanging along a sagging cord
  function bunting() {
    const SAG = 40;
    if (!$('#bunting')) return;
    $('#bunting').innerHTML = ['l', 'r'].map(side =>
      `<div class="str ${side}"><svg class="cord" viewBox="0 0 100 100" preserveAspectRatio="none"><path d="M0 4 Q50 ${4 + 2 * SAG} 100 4" vector-effect="non-scaling-stroke"/></svg></div>`).join('');
    const place = () => $$('.bunting .str').forEach((str, si) => {
      const n = Math.max(2, Math.floor(str.clientWidth / 46)), h = str.clientHeight;
      const flags = Array.from({ length: n }, (_, i) => {
        const t = (i + .5) / n;
        const top = (4 + 2 * SAG * t * (1 - t)) / 100 * h - 2;
        return `<span class="flag" style="left:${t * 100}%;top:${top}px;--c:${FIESTA[(i + si * 3) % FIESTA.length]};animation-delay:${(-(i * .37 + si)).toFixed(2)}s"></span>`;
      }).join('');
      str.querySelectorAll('.flag').forEach(f => f.replaceWith());
      str.insertAdjacentHTML('beforeend', flags);
    });
    place();
    let t;
    addEventListener('resize', () => { clearTimeout(t); t = setTimeout(place, 150); });
  }

  function floaters() {
    // The hero's: the old eight spots and twelve more, every kind in turn.
    const spots = [[6, 30], [14, 72], [86, 26], [92, 64], [24, 50], [76, 82], [52, 90], [68, 40],
      [3, 8], [31, 14], [44, 6], [62, 12], [97, 10], [9, 52], [36, 84], [58, 70], [82, 48], [96, 88], [20, 92], [72, 60]];
    const one = ([x, y], i, faint) => {
      const size = (faint ? 26 : 30) + (i * 13) % 30;
      return `<span class="nacho${faint ? ' faint' : ''}" style="left:${x}%;top:${y}%;width:${size}px;height:${size}px;--d:${16 + (i % 9) * 3}s;--dl:-${i * 2}s;--dx:${(i % 2 ? -1 : 1) * (20 + (i % 7) * 6)}px;--dy:${-(30 + (i % 5) * 5)}px;--r0:${i * 40}deg;--r1:${i * 40 + 140}deg">${SCATTER[i % SCATTER.length]}</span>`;
    };
    if ($('#floaters')) $('#floaters').innerHTML = spots.map((s, i) => one(s, i, false)).join('');

    // And a sprinkling behind the sections further down, out to the sides where the text isn't.
    const sections = $$('#headliners, #plate, #features, #tour, #platforms, #releases, #phone, .order-strip, .closer');
    sections.forEach((sec, si) => {
      const layer = document.createElement('div');
      layer.className = 'floaters';
      layer.setAttribute('aria-hidden', 'true');
      const sideSpots = Array.from({ length: 7 }, (_, k) => {
        const n = si * 7 + k;
        const left = k % 2 === 0;
        const x = left ? 1 + (n * 37) % 11 : 88 + (n * 29) % 10;
        const y = 6 + ((n * 53) % 88);
        return [x, y];
      });
      layer.innerHTML = sideSpots.map((s, k) => one(s, si * 7 + k + 3, true)).join('');
      sec.classList.add('fx-sec');
      sec.prepend(layer);
    });
  }

  let raining = false;
  function nachoRain() {
    const hat = $('#hat img');
    if (hat) hat.animate([
      { transform: 'rotate(0) scale(1)' }, { transform: 'rotate(-18deg) scale(1.15)' },
      { transform: 'rotate(14deg) scale(1.1)' }, { transform: 'rotate(0) scale(1)' }
    ], { duration: 700, easing: 'ease-out' });
    const lines = ['Notcho Notcho Man!', 'We got all the fixins.', 'Extra cheese, coming up.', 'Hold the jalapeños? Never.'];
    toast(tx(lines[Math.floor(Math.random() * lines.length)]), { icon: 'party-popper' });
    if (reduced || raining) return;
    raining = true;
    setTimeout(() => { raining = false; }, 1200);

    const rain = $('#rain');
    const W = innerWidth, H = innerHeight;
    const count = Math.round(Math.min(70, Math.max(30, W / 22)));
    Array.from({ length: count }).forEach(() => {
      const el = document.createElement('span');
      const roll = Math.random();
      const size = 26 + Math.random() * 38;
      el.className = 'nacho';
      el.innerHTML = roll < .55 ? CHIP_SVG : roll < .65 ? PEPPER_SVG : SCATTER[Math.floor(Math.random() * SCATTER.length)];
      el.style.width = el.style.height = size + 'px';
      el.style.left = (Math.random() * (W + 80) - 40) + 'px';
      rain.appendChild(el);
      const drift = (Math.random() - .5) * 240, spin = (Math.random() - .5) * 900;
      el.animate([
        { transform: 'translate(0, 0) rotate(0deg)' },
        { transform: `translate(${drift}px, ${H + 160}px) rotate(${spin}deg)` }
      ], { duration: 1800 + Math.random() * 1800, delay: Math.random() * 900, easing: 'cubic-bezier(.35,.05,.6,1)', fill: 'both' })
        .finished.then(() => el.replaceWith());
    });
  }

  // Pico the parakeet: wanders about the window on a loose figure of eight, says what Notcho does with speech every
  // few seconds, and a click lands on Dictation. Sits still in the corner with reduced motion; rests while the tab is hidden.
  function parakeet() {
    const bird = $('#parakeet'), say = $('#pkSay');
    if (!bird) return;
    const LINES = ['Speech to text!', 'Say it, it\'s typed!', 'Hold right ⌥ and talk', 'Offline, with Parakeet', 'Words as you speak', 'Any app, any text box'];
    let line = 0;
    const talk = () => {
      say.textContent = tx(LINES[line++ % LINES.length]);
      bird.classList.add('talking');
      setTimeout(() => bird.classList.remove('talking'), 2800);
    };
    setTimeout(talk, 2500);
    setInterval(talk, 7000);
    if (reduced) return;

    const seed = Math.random() * 100;
    let last = 0, x = -100, y = 200, t = seed, px = x;
    function frame(now) {
      const dt = Math.min(64, now - (last || now));
      last = now;
      if (!document.hidden) {
        t += dt / 1000;
        const W = innerWidth, H = innerHeight, size = bird.offsetWidth;
        const tx = (W - size) * (0.5 + 0.46 * Math.sin(t * 0.17)) ;
        const ty = (H - size) * (0.42 + 0.3 * Math.sin(t * 0.31 + 1.3)) + Math.sin(t * 5) * 4;
        x += (tx - x) * Math.min(1, dt / 420);
        y += (ty - y) * Math.min(1, dt / 420);
        const vx = x - px;
        px = x;
        if (Math.abs(vx) > 0.15) bird.classList.toggle('left', vx < 0);
        bird.classList.toggle('gliding', ty > y);
        bird.style.transform = `translate(${x.toFixed(1)}px, ${y.toFixed(1)}px) rotate(${Math.max(-12, Math.min(12, vx * 3)).toFixed(1)}deg)`;
      }
      requestAnimationFrame(frame);
    }
    requestAnimationFrame(frame);
  }

  // Pixel Pals' skeleton from Notcho's own party (NotchoScene in the app, the same rows of the same palette), walking
  // along the bottom of the window: it strolls, stops, dances with a note over its head and naps late at night, and a
  // click goes to Pixel Pals. In December it wears the scene's red and white hat, as the site does its Christmas theme.
  // Stands still in the corner with reduced motion; rests while the tab is hidden. Every page, made here.
  function pixelPal() {
    const INK = { k: '#1b1b2a', w: '#f4f1e8', y: '#f5d04a', o: '#ee8a3a', g: '#5bb25b', r: '#d6454b', p: '#f29ab8' };
    let HAT = ['....oyyo....', '...yyyyyy...', '...yygyry...', '..oyyyyyyo..', 'yyyyyyyyyyyy'];
    let SKULL = ['oy.wwwwww.yo', '..wwwrpwww..', '..wkkwwkkw..', '..wkkwwkkw..', '..wwwkkwww..', '...wkwkwk...', '....wwww....'];
    if (xmas) {
      HAT = HAT.map(r => r.replace(/y/g, 'r').replace(/[og]/g, 'w'));
      SKULL = SKULL.map(r => r.replace(/y/g, 'r').replace(/o/g, 'w'));
    }
    const BODY = {
      stand: ['.....ww.....', '...kkkkkk...', '..wkwwwwkw..', '..wkkwwkkw..', '..wkwwwwkw..', '...kkkkkk...', '...ww..ww...', '..kkk..kkk..'],
      step: ['.....ww.....', '...kkkkkk...', '..wkwwwwkw..', '..wkkwwkkw..', '..wkwwwwkw..', '...kkkkkk...', '....wwww....', '...kkkkkk...'],
      up: ['.w...ww...w.', '..wkkkkkkw..', '...kwwwwk...', '...kkwwkk...', '...kwwwwk...', '...kkkkkk...', '..ww....ww..', '.kkk....kkk.'],
      kick: ['.w...ww.....', '..wkkkkkk...', '...kwwwwkw..', '...kkwwkkw..', '...kwwwwk...', '...kkkkkk...', '...ww...www.', '..kkk.....kk'],
    };
    const NOTE = ['..ww', '..w.', '..w.', 'www.', 'ww..'];
    const ZZZ = ['www.....', '..w.....', '.w..ww..', 'www..w..', '....ww..'];
    const SPRITE_W = 12, SPRITE_H = HAT.length + SKULL.length + BODY.stand.length;

    const pal = document.createElement('a');
    pal.className = 'pixel-pal';
    pal.href = $('#pixel-pals') ? '#pixel-pals' : 'index.html#pixel-pals';
    pal.setAttribute('aria-label', tx('Pixel Pals: a little 8-bit world on your desktop, new in 7.0'));
    pal.innerHTML = '<canvas class="pp-bubble" width="8" height="5"></canvas><canvas class="pp-body" width="12" height="20"></canvas>';
    document.body.append(pal);
    const body = pal.querySelector('.pp-body').getContext('2d'), bubble = pal.querySelector('.pp-bubble');
    const bub = bubble.getContext('2d');
    const paint = (ctx, rows, flip, ox = 0) => rows.forEach((row, y) => [...row].forEach((c, x) => {
      if (!INK[c]) return;
      ctx.fillStyle = INK[c];
      ctx.fillRect(flip ? row.length - 1 - x + ox : x + ox, y, 1, 1);
    }));
    let shown = '';
    const draw = (frame, left) => {
      const key = frame + left;
      if (key === shown) return;
      shown = key;
      body.clearRect(0, 0, SPRITE_W, SPRITE_H);
      paint(body, [...HAT, ...SKULL, ...BODY[frame]], left);
    };
    let bubbleShown = '';
    const showBubble = rows => {
      const key = rows ? rows.join() : '';
      if (key === bubbleShown) return;
      bubbleShown = key;
      bub.clearRect(0, 0, 8, 5);
      if (rows) paint(bub, rows, false, rows[0].length < 8 ? 2 : 0);
      pal.classList.toggle('bubbling', !!rows);
    };

    draw('stand', false);
    if (reduced) { pal.classList.add('still'); return; }

    // Its day, act by act: walk somewhere, then dance, look about or (after midnight, by the visitor's clock) nap.
    const scale = () => pal.offsetWidth / SPRITE_W;
    let x = -60, target = 0, act = 'walk', until = 0, left = false, last = 0, clock = 0;
    const room = () => Math.max(0, innerWidth - pal.offsetWidth);
    const next = now => {
      const night = new Date().getHours() < 6;
      const roll = Math.random();
      if (act !== 'walk' && roll < 0.65) {
        act = 'walk';
        target = Math.random() * room();
        return;
      }
      act = night && roll < 0.8 ? 'nap' : roll < 0.55 ? 'dance' : 'look';
      until = now + (act === 'nap' ? rnd(20000, 45000) : act === 'dance' ? rnd(5000, 11000) : rnd(1500, 4000));
    };
    target = rnd(0.15, 0.6) * room();
    function frame(now) {
      const dt = Math.min(64, now - (last || now));
      last = now;
      if (!document.hidden) {
        clock += dt;
        const px = scale();
        if (act === 'walk') {
          const step = 34 * dt / 1000;
          const gap = target - x;
          left = gap < 0;
          x += Math.sign(gap) * Math.min(Math.abs(gap), step);
          if (Math.abs(target - x) < 0.5) next(now);
          draw(Math.floor(clock / 220) % 2 ? 'step' : 'stand', left);
          showBubble(null);
        } else if (act === 'dance') {
          draw(['up', 'kick', 'up', 'stand'][Math.floor(clock / 250) % 4], left);
          showBubble(NOTE);
          if (now > until) next(now);
        } else if (act === 'nap') {
          draw('stand', left);
          showBubble(ZZZ);
          if (now > until) next(now);
        } else {
          if (Math.random() < dt / 1500) left = !left;
          draw('stand', left);
          showBubble(null);
          if (now > until) next(now);
        }
        x = clamp(x, -60, room());
        // Whole sprite pixels only, so it moves as an 8-bit character does; a hop while dancing.
        const hop = act === 'dance' && Math.floor(clock / 250) % 2 ? px : 0;
        pal.style.transform = `translate(${Math.round(x / px) * px}px, ${-hop}px)`;
      }
      requestAnimationFrame(frame);
    }
    requestAnimationFrame(frame);
    pal.addEventListener('pointerenter', () => { if (act !== 'dance') { act = 'dance'; until = performance.now() + 4000; } });
  }

  function fiesta() {
    bunting();
    floaters();
    parakeet();
    $$('#hat, #rainBtn, [data-nacho-rain]').forEach(b => b.addEventListener('click', nachoRain));
  }

  // ======================================================================
  //  CHRISTMAS: lights under the notch, a hat on the neon, and a little snow
  // ======================================================================
  const SANTA_HAT_SVG = '<svg viewBox="0 0 60 60"><path d="M8 46 C10 30 20 12 38 9 C48 8 55 14 54 24 C50 18 44 17 40 22 C36 28 38 38 40 46 Z" fill="#e63946" stroke="#8e1b24" stroke-width="2" stroke-linejoin="round"/>'
    + '<path d="M20 20 C26 14 32 12 38 12" stroke="#ff8a8f" stroke-width="2.4" fill="none" stroke-linecap="round" opacity=".7"/>'
    + '<rect x="4" y="42" width="40" height="11" rx="5.5" fill="#f6f1e7" stroke="#cfc4b2" stroke-width="1.5"/>'
    + '<circle cx="54" cy="25" r="6" fill="#f6f1e7" stroke="#cfc4b2" stroke-width="1.5"/></svg>';
  const LIGHTS = ['#e63946', '#ffc93c', '#2a9d55', '#64d2ff', '#ff7eb6'];

  function christmas() {
    if (!xmas) return;
    // Fairy lights strung under the notch, hanging from a sagging cord; they follow the notch's width as it changes.
    const wrap = $('#notchWrap');
    if (wrap) {
      const n = 9, sag = 7;
      const bulbs = Array.from({ length: n }, (_, i) => {
        const t = (i + .5) / n;
        return `<i style="left:${(t * 100).toFixed(2)}%;top:${(4 * sag * t * (1 - t)).toFixed(1)}px;--c:${LIGHTS[i % LIGHTS.length]};animation-delay:${(-(i * .53) % 2.4).toFixed(2)}s"></i>`;
      }).join('');
      wrap.insertAdjacentHTML('beforeend', `<span class="xmas-lights" aria-hidden="true"><svg viewBox="0 0 100 8" preserveAspectRatio="none"><path d="M0 0 Q50 ${2 * sag} 100 0" vector-effect="non-scaling-stroke"/></svg>${bulbs}</span>`);
    }
    // The hero's neon sign gets a Santa hat (the home page only has the sign).
    const stage = $('.neon-stage');
    if (stage) stage.insertAdjacentHTML('beforeend', `<span class="xmas-hat" aria-hidden="true">${SANTA_HAT_SVG}</span>`);
    snow();
  }

  // A few flakes drifting down on a canvas: none with reduced motion, and none drawn while the tab is hidden.
  function snow() {
    const motion = matchMedia('(prefers-reduced-motion: reduce)');
    const cv = document.createElement('canvas');
    cv.className = 'xmas-snow';
    cv.setAttribute('aria-hidden', 'true');
    document.body.appendChild(cv);
    const ctx = cv.getContext('2d');
    if (!ctx) return;
    let W = 0, H = 0, flakes = [], raf = 0, last = 0;
    // Bigger flakes fall a little faster; a new one starts just above the top once one has gone.
    const flake = top => {
      const r = rnd(.8, 2.6);
      return { x: rnd(0, W), y: top ? rnd(-H * .1, -4) : rnd(0, H), r, vy: 14 + r * 12, sway: rnd(0, 6.3), sw: rnd(.4, 1.1), a: rnd(.3, .75) };
    };
    function size() {
      const dpr = Math.min(2, devicePixelRatio || 1);
      W = innerWidth; H = innerHeight;
      cv.width = Math.round(W * dpr); cv.height = Math.round(H * dpr);
      ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
      const count = Math.round(clamp(W / 26, 16, 60));
      flakes = flakes.slice(0, count).concat(Array.from({ length: Math.max(0, count - flakes.length) }, () => flake(false)));
    }
    function frame(now) {
      const dt = Math.min(.05, (now - (last || now)) / 1000);
      last = now;
      flakes = flakes.map(f => {
        f.sway += dt * f.sw;
        f.y += f.vy * dt;
        f.x += Math.sin(f.sway) * 14 * dt;
        return f.y > H + 4 || f.x < -6 || f.x > W + 6 ? flake(true) : f;
      });
      ctx.clearRect(0, 0, W, H);
      ctx.fillStyle = '#fff';
      flakes.forEach(f => {
        ctx.globalAlpha = f.a;
        ctx.beginPath();
        ctx.arc(f.x, f.y, f.r, 0, 6.2832);
        ctx.fill();
      });
      raf = requestAnimationFrame(frame);
    }
    function run() {
      const go = !document.hidden && !motion.matches;
      if (go && !raf) { last = 0; raf = requestAnimationFrame(frame); }
      if (!go && raf) { cancelAnimationFrame(raf); raf = 0; }
      if (motion.matches) ctx.clearRect(0, 0, W, H);
    }
    size();
    run();
    let t;
    addEventListener('resize', () => { clearTimeout(t); t = setTimeout(size, 150); });
    document.addEventListener('visibilitychange', run);
    if (motion.addEventListener) motion.addEventListener('change', run);
  }

  // For the NotchoDeck section (deck.js): the same notch, pressed from further down the page.
  window.notcho = {
    toast,
    rain: () => nachoRain(),
    act: name => { if (A[name]) { A[name](); if (S.mode === 'panel') refresh(); } },
    volume: () => S.volume,
    setVolume: v => { setVolume(v); renderControls(); }
  };

  // ↑ ↑ ↓ ↓ ← → ← → B A: fiesta mode.
  const KONAMI = ['ArrowUp', 'ArrowUp', 'ArrowDown', 'ArrowDown', 'ArrowLeft', 'ArrowRight', 'ArrowLeft', 'ArrowRight', 'b', 'a'];
  let konami = 0;
  addEventListener('keydown', e => {
    konami = e.key === KONAMI[konami] ? konami + 1 : (e.key === KONAMI[0] ? 1 : 0);
    if (konami < KONAMI.length) return;
    konami = 0;
    document.body.classList.toggle('disco');
    toast(document.body.classList.contains('disco') ? 'FIESTA MODE!' : 'Fiesta over. For now.', { icon: 'party-popper' });
    nachoRain();
  });

  // What's new: the Dictation card's pill writes the words out as they're "said", then they go into the document.
  function whatsNew() {
    const pill = $('#wdPill'), words = $('#wdWords'), typed = $('#wdTyped');
    if (!pill) return;
    const PHRASES = ['Running late, go ahead', 'Pass the guac, please', 'Ship it on Friday'].map(tx);
    if (reduced) { typed.textContent = PHRASES[0]; words.textContent = PHRASES[0]; return; }
    let p = 0;
    const wait = ms => new Promise(r => setTimeout(r, ms));
    (async function loop() {
      for (;;) {
        const phrase = PHRASES[p++ % PHRASES.length];
        pill.classList.remove('done');
        $('.wnd-mic', pill).innerHTML = ic('mic');
        pill.style.opacity = 1;
        words.textContent = tx('Listening…');
        typed.textContent = '';
        await wait(900);
        const ws = phrase.split(' ');
        for (let i = 1; i <= ws.length; i++) { words.textContent = ws.slice(0, i).join(' '); await wait(260); }
        await wait(500);
        pill.classList.add('done');
        $('.wnd-mic', pill).innerHTML = ic('circle-check');
        typed.textContent = phrase;
        await wait(1600);
        pill.style.opacity = 0;
        await wait(1400);
      }
    })();
  }

  // What's new: the Notcho Drop card. Send to… on the Mac, the PC asks, Accept, the files come across, into its tray.
  function whatsNewDrop() {
    const send = $('#wnrSend'), fly = $('#wnrFly'), state = $('#wnrState');
    if (!send) return;
    const ask = `<b>${tx('Allan\'s MacBook wants to send 3 files (24 MB)')}</b><div class="wnr-btns"><span>${tx('Decline')}</span><span class="yes">${tx('Accept')}</span></div>`;
    const done = `<div class="wnr-ok"><span>${ic('circle-check')}</span>${tx('Received, and in the tray')}</div>`;
    if (reduced) { state.innerHTML = done; return; }
    const wait = ms => new Promise(r => setTimeout(r, ms));
    (async function loop() {
      for (;;) {
        state.innerHTML = `<span>${tx('Receiving from everyone')}</span>`;
        await wait(1100);
        send.classList.add('on');
        await wait(700);
        send.classList.remove('on');
        state.innerHTML = ask;
        await wait(1500);
        $('.wnr-btns .yes', state).classList.add('press');
        await wait(250);
        state.innerHTML = `<b>${tx('From Allan\'s MacBook')}</b><div class="wnr-prog"><i></i></div><span>${tx('3 files · 14 MB/s')}</span>`;
        fly.classList.add('go');
        await wait(60);
        $('.wnr-prog i', state).style.width = '100%';
        await wait(1750);
        fly.classList.remove('go');
        state.innerHTML = done;
        await wait(2200);
      }
    })();
  }

  // The menu bar's Menu: every page of the site, for when the links don't fit beside the notch (always, on a phone).
  function siteMenu() {
    const btn = $('#mbMenuBtn'), menu = $('#mbMenu');
    if (!btn || !menu) return;
    const show = on => { menu.hidden = !on; btn.setAttribute('aria-expanded', String(on)); };
    btn.addEventListener('click', e => { e.stopPropagation(); show(menu.hidden); });
    document.addEventListener('click', e => { if (!menu.hidden && !e.target.closest('#mbMenu')) show(false); });
    addEventListener('keydown', e => { if (e.key === 'Escape' && !menu.hidden) { show(false); btn.focus(); } });
    addEventListener('resize', () => { if (!menu.hidden && getComputedStyle(btn).display === 'none') show(false); });
  }

  function boot() {
    fillIcons();
    siteMenu();
    renderDesk();
    setBright(S.bright);
    renderPeek();
    setMode('peek');
    notch.classList.add('attract');
    loadWeather(0);
    setInterval(secondTick, 1000);
    secondTick();
    splitTitle();
    reveals();
    tilt();
    spotlight();
    progress();
    ticker();
    counters();
    timeline();
    gallery();
    works();
    neonFlip();
    whatsNew();
    whatsNewDrop();
    fiesta();
    christmas();
    pixelPal();
  }
  if (window.lucide) boot();
  else addEventListener('load', boot);
})();
