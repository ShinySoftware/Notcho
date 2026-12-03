/* NotchoDeck, the browser copy: one deck drawn twice, on a MacBook and on a phone, kept in sync like the
   real thing. Press keys on either, turn the dials, pair the phone, wiggle the keys around, and play with a
   key's three faces. Talks to the notch copy in app.js through window.notcho. */
(() => {
  'use strict';

  const $ = (s, r = document) => r.querySelector(s);
  const $$ = (s, r = document) => Array.from(r.querySelectorAll(s));
  const clamp = (v, a, b) => Math.min(b, Math.max(a, v));
  const reduced = matchMedia('(prefers-reduced-motion: reduce)').matches;
  const app = () => window.notcho || {};
  const toast = (msg, icon = 'sparkles') => (app().toast || (() => { }))(msg, { icon });

  // ---------- icons (lucide's node data, rendered to strings, as app.js does) ----------
  const pascal = n => n.replace(/(^|-)([a-z0-9])/g, (_, __, c) => c.toUpperCase());
  function ic(name) {
    const lib = window.lucide;
    const node = lib && lib.icons && lib.icons[pascal(name)];
    const kids = !node ? [] : node[0] === 'svg' ? node[2] || [] : node;
    const inner = kids.map(([t, a]) => `<${t} ${Object.entries(a).filter(([k]) => k !== 'key').map(([k, v]) => `${k}="${v}"`).join(' ')}/>`).join('');
    return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${inner}</svg>`;
  }

  // ---------- the deck ----------
  // Each key: an icon and label per face, colours, and what it does. Active is the "on" look.
  const KEYS = {
    play: { i: 'play', ai: 'pause', l: 'Play', al: 'Pause', bg: '#1C1C1E', ac: '#30D158', stateful: true },
    next: { i: 'skip-forward', l: 'Next', bg: '#1C1C1E' },
    mute: { i: 'volume-2', ai: 'volume-x', l: 'Mute', al: 'Muted', bg: '#5E5CE6', abg: '#FF453A', stateful: true },
    awake: { i: 'coffee', l: 'Awake', bg: '#1C1C1E', ac: '#FFD60A', stateful: true },
    timer: { i: 'hourglass', l: '1 min', bg: '#1C1C1E', ac: '#FF9F0A', stateful: true },
    fiesta: { i: 'party-popper', l: 'Fiesta', bg: '#FF9F0A', ink: '#1a0d05' },
    taco: { i: 'layers', l: 'Taco Tuesday', bg: '#C62A1F', multi: true },
    web: { i: 'globe', l: 'shinylib.net', bg: '#0A84FF' },
    spotify: { i: 'rocket', l: 'Spotify', bg: '#1DB954', ink: '#06210f' },
    focus: { i: 'zap', l: 'Focus', bg: '#1C1C1E', ac: '#FFD60A' },
    deploy: { i: 'terminal', l: 'deploy.sh', bg: '#1C1C1E', ac: '#FF9F0A', confirm: true },
    rec: { i: 'mic', l: 'Record', al: 'Recording', bg: '#1C1C1E', ac: '#FF453A', stateful: true },
    disco: { i: 'lightbulb', l: 'Disco', bg: '#1C1C1E', ac: '#BF5AF2', stateful: true },
    salsa: { i: 'flame', l: 'Hot sauce', bg: '#7a1410' },
    more: { i: 'folder', l: 'More', bg: '#1C1C1E', folder: 'more' },
    back: { i: 'arrow-left', l: 'Back', bg: '#1C1C1E', back: true },
    guac: { i: 'salad', l: 'Guac', bg: '#4C7F14' },
    cheese: { i: 'cookie', l: 'Extra cheese', bg: '#D99A0B', ink: '#2a1600' },
    chips: { i: 'triangle', l: 'Chips', bg: '#f4b23e', ink: '#2a1600' },
    hat: { i: 'party-popper', l: 'Sombrero', bg: '#2ec4b6', ink: '#06211e' }
  };
  const PAGES = {
    root: ['play', 'next', 'mute', 'awake', 'timer', 'fiesta', 'taco', 'web', 'spotify', 'focus', 'deploy', 'rec', 'disco', 'salsa', 'more'],
    more: ['back', 'guac', 'cheese', 'chips', 'hat', null, null, null, null, null, null, null, null, null, null]
  };
  const D = {
    page: 'root',
    on: { play: true },
    pressing: new Set(),
    armed: null,
    timerLeft: 0,
    timerTo: 0,
    volume: 55,
    heat: 1,
    wiggle: false,
    paired: false,
    pairing: false
  };
  const HEAT = ['Mild', 'Medium', 'Hot', 'Fuego'];

  function face(id, pressed) {
    const k = KEYS[id];
    const active = !!(k.stateful && D.on[id]);
    let bg = active && k.abg ? k.abg : k.bg;
    if (pressed) bg = lighten(bg, .16);
    const ink = active && k.ac ? k.ac : k.ink || '#ffffff';
    let label = active && k.al ? k.al : k.l;
    if (id === 'timer' && D.timerLeft > 0) label = `0:${String(D.timerLeft).padStart(2, '0')}`;
    if (D.armed === id) label = 'Tap again';
    return { icon: active && k.ai ? k.ai : k.i, bg, ink, label, active };
  }
  function lighten(hex, t) {
    const n = parseInt(hex.slice(1), 16);
    const mix = c => Math.round(c + (255 - c) * t);
    return `rgb(${mix(n >> 16 & 255)},${mix(n >> 8 & 255)},${mix(n & 255)})`;
  }

  function keyHTML(id, slot) {
    if (!id) return `<div class="dkk empty" data-slot="${slot}"></div>`;
    const f = face(id, D.pressing.has(id));
    return `<button class="dkk${f.active ? ' active' : ''}${D.pressing.has(id) ? ' pressed' : ''}${D.armed === id ? ' armed' : ''}" type="button" data-key="${id}" data-slot="${slot}" style="--bg:${f.bg};--ink:${f.ink}" aria-label="${KEYS[id].l}">
      <span class="dkk-ic">${ic(f.icon)}</span><span class="dkk-l">${f.label}</span></button>`;
  }
  function dialsHTML(where) {
    return `<div class="dk-dials">
      <label class="dkd"><span class="dkd-h">${ic(D.on.mute ? 'volume-x' : 'volume-2')}<b>Volume</b><em>${D.on.mute ? 'Muted' : D.volume + '%'}</em></span>
        <input type="range" min="0" max="100" value="${D.volume}" data-dial="volume" data-where="${where}" style="--v:${D.volume}%;--c:#0A84FF" aria-label="Volume dial"></label>
      <label class="dkd"><span class="dkd-h">${ic('flame')}<b>Heat</b><em>${HEAT[D.heat]}</em></span>
        <input type="range" min="0" max="3" step="1" value="${D.heat}" data-dial="heat" data-where="${where}" style="--v:${D.heat / 3 * 100}%;--c:#FF453A" aria-label="Heat dial"></label></div>`;
  }
  function render() {
    const keys = PAGES[D.page].map(keyHTML).join('');
    $('#dkMacKeys').innerHTML = keys;
    $('#dkMacDials').innerHTML = dialsHTML('mac');
    if (D.paired) {
      $('#dkPhoneKeys').innerHTML = keys;
      $('#dkPhoneDials').innerHTML = dialsHTML('phone');
      $('#dkPhoneTitle').textContent = D.page === 'root' ? 'MacBook Pro' : 'More';
    }
    $('#dkStage').classList.toggle('wiggle', D.wiggle);
  }

  // ---------- pressing ----------
  function press(id, from) {
    const k = KEYS[id];
    if (!k) return;
    if (D.wiggle) return;
    if (k.folder || k.back) {
      D.page = k.folder || 'root';
      pulse(from);
      render();
      return;
    }
    if (k.confirm && D.armed !== id) {
      D.armed = id;
      render();
      setTimeout(() => { if (D.armed === id) { D.armed = null; render(); } }, 3000);
      return;
    }
    D.armed = null;
    D.pressing.add(id);
    render();
    burst(id, from);
    pulse(from);
    if (navigator.vibrate && from === 'phone') navigator.vibrate(12);
    setTimeout(() => { D.pressing.delete(id); run(id); render(); flash(id); }, 170);
  }

  function run(id) {
    const a = app();
    switch (id) {
      case 'play': D.on.play = !D.on.play; a.act && a.act('mPlay'); break;
      case 'next': a.act && a.act('mNext'); toast('Next track, on the notch up top', 'skip-forward'); break;
      case 'mute': D.on.mute = !D.on.mute; break;
      case 'awake': D.on.awake = !D.on.awake; a.act && a.act('awToggle'); break;
      case 'timer': startTimer(); break;
      case 'fiesta': a.rain && a.rain(); break;
      case 'taco': taco(); break;
      case 'web': toast('On your Mac, this opens shinylib.net', 'globe'); break;
      case 'spotify': toast('On your Mac, this opens Spotify, wearing its own icon', 'rocket'); break;
      case 'focus': toast('Ran your “Focus” Shortcut', 'zap'); break;
      case 'deploy': toast('deploy.sh exited 0. Ship it!', 'terminal'); break;
      case 'rec': D.on.rec = !D.on.rec; break;
      case 'disco': D.on.disco = !D.on.disco; document.body.classList.toggle('disco', !!D.on.disco); break;
      case 'salsa': salsa(); break;
      default: toast(`${KEYS[id].l}, coming right up`, 'utensils');
    }
  }

  function startTimer() {
    if (D.timerLeft > 0) { clearInterval(D.timerTo); D.timerLeft = 0; D.on.timer = false; return; }
    D.timerLeft = 60;
    D.on.timer = true;
    D.timerTo = setInterval(() => {
      D.timerLeft--;
      if (D.timerLeft <= 0) { clearInterval(D.timerTo); D.on.timer = false; toast('Ding! Your nachos are ready', 'bell'); }
      render();
    }, 1000);
  }

  // A multi action: three steps, one after another, with a pause after the first.
  async function taco() {
    const wait = ms => new Promise(r => setTimeout(r, ms));
    toast('Step 1: mute the meeting', 'volume-x');
    D.on.mute = true; render();
    await wait(700);
    toast('Step 2: open the taco truck menu', 'globe');
    await wait(700);
    toast('Step 3: fiesta. Taco Tuesday ran 3 steps', 'party-popper');
    app().rain && app().rain();
    D.on.mute = false; render();
  }

  function salsa() {
    if (reduced) { toast('Hot sauce! (shaking politely, since you prefer less motion)', 'flame'); return; }
    document.body.animate([
      { transform: 'translate(0,0)' }, { transform: 'translate(-6px, 3px)' }, { transform: 'translate(5px,-4px)' },
      { transform: 'translate(-4px,-2px)' }, { transform: 'translate(3px, 4px)' }, { transform: 'translate(0,0)' }
    ], { duration: 420 });
    toast('Too hot? Turn the Heat dial down', 'flame');
  }

  // The key's outcome as a coloured edge: green it ran.
  function flash(id) {
    $$(`.dkk[data-key="${id}"]`).forEach(el => { el.classList.add('ran'); setTimeout(() => el.classList.remove('ran'), 450); });
  }

  // Little nacho bits from the key that was pressed.
  function burst(id, from) {
    if (reduced) return;
    const el = $(`${from === 'phone' ? '#dkPhoneKeys' : '#dkMacKeys'} .dkk[data-key="${id}"]`);
    if (!el) return;
    const r = el.getBoundingClientRect();
    const bits = ['#ff5a4e', '#ffc93c', '#8ac926', '#2ec4b6', '#ff9f1c'];
    for (let n = 0; n < 9; n++) {
      const s = document.createElement('span');
      s.className = 'dk-bit';
      s.style.background = bits[n % bits.length];
      if (n % 3 === 0) s.classList.add('tri');
      s.style.left = (r.left + r.width / 2) + 'px';
      s.style.top = (r.top + r.height / 2) + 'px';
      document.body.appendChild(s);
      const a = Math.random() * Math.PI * 2, d = 40 + Math.random() * 70;
      s.animate([
        { transform: 'translate(-50%,-50%) scale(.6)', opacity: 1 },
        { transform: `translate(calc(-50% + ${Math.cos(a) * d}px), calc(-50% + ${Math.sin(a) * d}px)) scale(1.1) rotate(${(Math.random() - .5) * 240}deg)`, opacity: 0 }
      ], { duration: 650 + Math.random() * 300, easing: 'cubic-bezier(.2,.7,.3,1)' }).finished.then(() => s.remove());
    }
  }

  // A packet along the Wi-Fi link, from whichever device was pressed to the other.
  function pulse(from) {
    if (!D.paired || reduced) return;
    const link = $('#dkLink');
    const p = document.createElement('i');
    p.className = 'dk-packet ' + (from === 'phone' ? 'to-mac' : 'to-phone');
    link.appendChild(p);
    setTimeout(() => p.remove(), 900);
  }

  // ---------- dials ----------
  function onDial(input) {
    const v = +input.value;
    if (input.dataset.dial === 'volume') {
      D.volume = v;
      if (v > 0) D.on.mute = false;
      app().setVolume && app().setVolume(v);
    } else {
      const was = D.heat;
      D.heat = v;
      if (v === 3 && was !== 3) { toast('FUEGO!', 'flame'); app().rain && app().rain(); }
    }
    pulse(input.dataset.where);
    // Only the other device's copy, and the readouts: the one being dragged keeps its own value.
    const other = input.dataset.where === 'mac' ? '#dkPhoneDials' : '#dkMacDials';
    const copy = $(`${other} input[data-dial="${input.dataset.dial}"]`);
    if (copy) { copy.value = v; copy.style.setProperty('--v', copy.dataset.dial === 'heat' ? v / 3 * 100 + '%' : v + '%'); }
    input.style.setProperty('--v', input.dataset.dial === 'heat' ? v / 3 * 100 + '%' : v + '%');
    $$('.dkd em').forEach((em, i) => { em.textContent = i % 2 === 0 ? (D.on.mute ? 'Muted' : D.volume + '%') : HEAT[D.heat]; });
  }

  // ---------- wiggle mode: drag a key onto another slot to swap ----------
  let drag = null;
  function startDrag(e, el) {
    const slot = +el.dataset.slot;
    if (!D.wiggle || !el.dataset.key || KEYS[el.dataset.key].back) return;
    e.preventDefault();
    const r = el.getBoundingClientRect();
    const ghost = el.cloneNode(true);
    ghost.classList.add('dk-ghost');
    ghost.style.width = r.width + 'px';
    ghost.style.height = r.height + 'px';
    document.body.appendChild(ghost);
    drag = { slot, ghost, dx: e.clientX - r.left, dy: e.clientY - r.top, over: null };
    el.classList.add('lifted');
    moveDrag(e);
  }
  function moveDrag(e) {
    if (!drag) return;
    drag.ghost.style.left = (e.clientX - drag.dx) + 'px';
    drag.ghost.style.top = (e.clientY - drag.dy) + 'px';
    drag.ghost.style.display = 'none';
    const under = document.elementFromPoint(e.clientX, e.clientY);
    drag.ghost.style.display = '';
    const target = under && under.closest('#dkMacKeys [data-slot]');
    $$('#dkMacKeys .over').forEach(x => x.classList.remove('over'));
    drag.over = target ? +target.dataset.slot : null;
    if (target && drag.over !== drag.slot) target.classList.add('over');
  }
  function endDrag() {
    if (!drag) return;
    const { slot, over, ghost } = drag;
    ghost.remove();
    drag = null;
    const page = PAGES[D.page];
    const fixed = s => page[s] && KEYS[page[s]].back;
    if (over !== null && over !== slot && !fixed(over)) {
      [page[slot], page[over]] = [page[over], page[slot]];
      toast('Swapped. On the phone too.', 'move');
      pulse('mac');
    }
    render();
  }

  // ---------- pairing: the QR, the code, the phone joining ----------
  function qrSVG() {
    // A pretend QR: finder squares in three corners, a seeded scatter between. It's for show.
    const n = 25, cells = [];
    let seed = 7;
    const rand = () => (seed = (seed * 16807) % 2147483647) / 2147483647;
    const finder = (x, y) => x < 7 && y < 7 || x >= n - 7 && y < 7 || x < 7 && y >= n - 7;
    for (let y = 0; y < n; y++) for (let x = 0; x < n; x++) if (!finder(x, y) && rand() > .52) cells.push(`<rect x="${x}" y="${y}" width="1" height="1"/>`);
    const fp = (x, y) => `<rect x="${x}" y="${y}" width="7" height="7"/><rect x="${x + 1}" y="${y + 1}" width="5" height="5" fill="#fff"/><rect x="${x + 2}" y="${y + 2}" width="3" height="3"/>`;
    return `<svg viewBox="-1 -1 ${n + 2} ${n + 2}" shape-rendering="crispEdges" aria-hidden="true"><rect x="-1" y="-1" width="${n + 2}" height="${n + 2}" fill="#fff"/><g fill="#140a05">${fp(0, 0)}${fp(n - 7, 0)}${fp(0, n - 7)}${cells.join('')}</g></svg>`;
  }
  function newCode() { return String(Math.floor(Math.random() * 1e6)).padStart(6, '0'); }
  async function pair() {
    if (D.pairing) return;
    D.pairing = true;
    D.paired = false;
    const wait = ms => new Promise(r => setTimeout(r, reduced ? 0 : ms));
    const code = newCode();
    const stage = $('#dkStage');
    stage.classList.remove('paired');
    $('#dkCode').textContent = `${code.slice(0, 3)} ${code.slice(3)}`;
    $('#dkPhoneScreen').innerHTML = `<div class="dkp-pair"><span class="dkp-logo"></span><b>NotchoDeck</b><p>Enter the code on the notch</p><div class="dkp-pin">${'<i></i>'.repeat(6)}</div></div>`;
    $('#dkQr').classList.add('scanning');
    await wait(1100);
    const cells = $$('#dkPhoneScreen .dkp-pin i');
    for (let n = 0; n < 6; n++) { cells[n].textContent = code[n]; cells[n].classList.add('on'); await wait(140); }
    await wait(350);
    $('#dkQr').classList.remove('scanning');
    $('#dkPhoneScreen').innerHTML = `<div class="dkp-bar"><b id="dkPhoneTitle">MacBook Pro</b><span class="dkp-on">Connected</span></div>
      <div class="dk-bezel dk-small"><div class="dk-keys" id="dkPhoneKeys"></div><div id="dkPhoneDials"></div></div>`;
    D.paired = true;
    D.pairing = false;
    stage.classList.add('paired');
    render();
    toast('iPhone paired. Press a key on either one.', 'smartphone');
  }

  // ---------- the faces playground ----------
  const F = { state: 'inactive', faces: { inactive: { bg: '#5E5CE6', ink: '#FFFFFF' }, active: {}, pressed: {} } };
  const SWATCHES = ['#1C1C1E', '#FFFFFF', '#FF453A', '#FF9F0A', '#FFD60A', '#30D158', '#64D2FF', '#0A84FF', '#5E5CE6', '#BF5AF2', '#FF375F', '#4C7F14', '#D99A0B'];
  function resolved(state) {
    const i = F.faces.inactive, a = F.faces.active, p = F.faces.pressed;
    const rest = { icon: 'volume-2', label: 'Mute', bg: i.bg, ink: i.ink };
    const on = { icon: 'volume-x', label: 'Muted', bg: a.bg || rest.bg, ink: a.ink || '#FF453A' };
    if (state === 'inactive') return rest;
    if (state === 'active') return on;
    const from = D.on.mute ? on : rest;
    return { icon: from.icon, label: from.label, bg: p.bg || lighten(from.bg, .16), ink: p.ink || from.ink };
  }
  function renderFaces() {
    const f = resolved(F.state);
    const big = $('#dkFaceKey');
    big.style.setProperty('--bg', f.bg);
    big.style.setProperty('--ink', f.ink);
    big.classList.toggle('pressed', F.state === 'pressed');
    big.innerHTML = `<span class="dkk-ic">${ic(f.icon)}</span><span class="dkk-l">${f.label}</span>`;
    $$('#dkFaceStates button').forEach(b => b.classList.toggle('on', b.dataset.state === F.state));
    const cur = F.faces[F.state];
    const sw = (what, c) => `<button type="button" class="dk-sw${cur[what] === c ? ' on' : ''}" data-what="${what}" data-c="${c}" style="--c:${c}" aria-label="${what} ${c}"></button>`;
    $('#dkFaceBg').innerHTML = SWATCHES.map(c => sw('bg', c)).join('');
    $('#dkFaceInk').innerHTML = SWATCHES.map(c => sw('ink', c)).join('');
    const note = {
      inactive: 'Its resting look.',
      active: cur.bg || cur.ink ? 'While it\'s on. Yours.' : 'While it\'s on. Left unset, it borrows the resting look with the action\'s own "on" icon and colour.',
      pressed: cur.bg || cur.ink ? 'While it\'s pressed. Yours.' : 'While it\'s pressed. Left unset, it\'s the look it was pressed from, a little lighter.'
    }[F.state];
    $('#dkFaceNote').textContent = note;
  }

  // ---------- wiring ----------
  function boot() {
    $('#dkQr').innerHTML = qrSVG();
    render();
    renderFaces();

    const keysClick = (sel, from) => $(sel).addEventListener('click', e => {
      const k = e.target.closest('.dkk[data-key]');
      if (k && !D.wiggle) press(k.dataset.key, from);
    });
    keysClick('#dkMac', 'mac');
    $('#dkPhone').addEventListener('click', e => {
      const k = e.target.closest('.dkk[data-key]');
      if (k && D.paired) press(k.dataset.key, 'phone');
    });
    $('#dkStage').addEventListener('input', e => { if (e.target.matches('input[data-dial]')) onDial(e.target); });

    $('#dkMac').addEventListener('pointerdown', e => { const k = e.target.closest('.dkk'); if (k) startDrag(e, k); });
    addEventListener('pointermove', moveDrag);
    addEventListener('pointerup', endDrag);
    addEventListener('pointercancel', endDrag);

    $('#dkWiggle').addEventListener('click', e => {
      D.wiggle = !D.wiggle;
      e.currentTarget.classList.toggle('on', D.wiggle);
      e.currentTarget.lastChild.textContent = D.wiggle ? ' Done' : ' Wiggle mode';
      if (D.wiggle) toast('Drag a key onto another to swap them', 'move');
      render();
    });
    $('#dkPair').addEventListener('click', pair);
    $('#dkSurprise').addEventListener('click', () => {
      const pick = () => SWATCHES[Math.floor(Math.random() * SWATCHES.length)];
      Object.keys(KEYS).forEach(id => { if (!KEYS[id].back && !KEYS[id].folder) KEYS[id].bg = pick(); });
      render();
      toast('New paint job. Every face, every key.', 'palette');
    });

    $('#dkFaceStates').addEventListener('click', e => { const b = e.target.closest('button'); if (b) { F.state = b.dataset.state; renderFaces(); } });
    $('#dkFaces').addEventListener('click', e => {
      const b = e.target.closest('.dk-sw');
      if (!b) return;
      F.faces[F.state][b.dataset.what] = b.dataset.c;
      renderFaces();
    });
    $('#dkFaceReset').addEventListener('click', () => { F.faces[F.state] = F.state === 'inactive' ? { bg: '#5E5CE6', ink: '#FFFFFF' } : {}; renderFaces(); });

    // The phone pairs by itself the first time the section comes into view.
    const io = new IntersectionObserver(entries => {
      if (entries.some(x => x.isIntersecting)) { io.disconnect(); setTimeout(pair, 400); }
    }, { threshold: .35 });
    io.observe($('#dkStage'));

    // Keep the volume dial with the notch copy's volume keys.
    setInterval(() => {
      const v = app().volume ? app().volume() : D.volume;
      if (v !== D.volume && !drag && document.activeElement?.dataset?.dial !== 'volume') { D.volume = v; render(); }
    }, 800);
  }

  if (window.lucide) boot();
  else addEventListener('load', boot);
})();
