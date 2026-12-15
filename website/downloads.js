/*
 * The Download buttons. Each primary button marked data-download becomes a split button: the button downloads the
 * newest release's file for the visitor's computer (macOS, Windows or Linux and, where the browser says, x64 or Arm64),
 * and the arrow beside it opens a menu with every other file of that release and a list of every earlier release.
 * The platform cards (data-download-os) point at their platform's file the same way.
 *
 * The releases come from downloads.json, which scripts/website-downloads.py writes from GitHub when the site is
 * deployed, so a release needs no edit here. Without it (a local copy, or the fetch failing) every button keeps the
 * link it was written with, to the latest release on GitHub.
 *
 * Loaded after NotchoI18n.apply() and before app.js: the split is built at once, so app.js's magnetic hover moves the
 * whole button, and filled in when the list arrives.
 */
(() => {
  'use strict';

  const tx = s => (window.NotchoI18n ? window.NotchoI18n.t(s) : s);
  const say = (s, ...args) => tx(s).replace(/\{(\d)\}/g, (_, i) => args[i]);
  const esc = s => String(s).replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const OS_NAMES = { mac: 'macOS', windows: 'Windows', linux: 'Linux' };
  const ARCH_NAMES = { x64: 'x64', arm64: 'Arm64' };
  const ARROW = '<svg viewBox="0 0 24 24" width="18" height="18" aria-hidden="true"><path d="M12 3v12m0 0-5-5m5 5 5-5M5 21h14" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"/></svg>';
  const CARET = '<svg viewBox="0 0 24 24" width="16" height="16" aria-hidden="true"><path d="m6 9 6 6 6-6" fill="none" stroke="currentColor" stroke-width="2.4" stroke-linecap="round" stroke-linejoin="round"/></svg>';

  const buttons = Array.from(document.querySelectorAll('a[data-download]'));
  const cards = Array.from(document.querySelectorAll('a[data-download-os]'));
  if (!buttons.length && !cards.length) return;

  // ---- The visitor's computer -------------------------------------------------------------------------------------
  // What the user agent string says straight away; sure is whether it named the processor, since most browsers say x64
  // whatever they run on. A phone or tablet gets the Mac's file, Notcho's main one, and picks from the menu.
  function guess() {
    const ua = navigator.userAgent || '';
    const platform = (navigator.userAgentData && navigator.userAgentData.platform) || navigator.platform || '';
    const both = ua + ' ' + platform;
    const touchMac = /Macintosh/.test(ua) && navigator.maxTouchPoints > 1;
    if (/Android|iPhone|iPad|iPod/i.test(both) || touchMac) return { os: null, arch: null, sure: false, ext: null };
    if (/Windows|Win32|Win64/i.test(both)) {
      const arm = /ARM64|aarch64/i.test(ua);
      return { os: 'windows', arch: arm ? 'arm64' : 'x64', sure: arm, ext: 'exe' };
    }
    if (/Mac/i.test(both)) return { os: 'mac', arch: 'arm64', sure: true, ext: 'zip' };
    if (/Linux|X11|CrOS/i.test(both)) {
      const arm = /aarch64|arm64|armv8/i.test(both);
      const rpm = /Fedora|Red Hat|CentOS|Rocky|AlmaLinux|SUSE|Mageia/i.test(ua);
      return { os: 'linux', arch: arm ? 'arm64' : 'x64', sure: arm || /x86_64|amd64/i.test(both), ext: rpm ? 'rpm' : 'deb' };
    }
    return { os: null, arch: null, sure: false, ext: null };
  }

  // Chromium browsers say the processor when asked (user agent client hints, on https only), which the user agent
  // string no longer does: an Arm laptop running Edge reports x64 there.
  async function refine(found) {
    const hints = navigator.userAgentData;
    if (!hints || !hints.getHighEntropyValues || (found.os !== 'windows' && found.os !== 'linux')) return found;
    try {
      const values = await hints.getHighEntropyValues(['architecture', 'bitness']);
      if (values.architecture === 'arm') return { ...found, arch: 'arm64', sure: true };
      if (values.architecture === 'x86') return { ...found, arch: 'x64', sure: true };
    } catch (e) { /* not allowed here: the user agent string's guess stands */ }
    return found;
  }

  // ---- The split buttons, built at once ------------------------------------------------------------------------------
  let open = null;
  // The repository the list came from, for the menu's link to every release.
  let dataRepo = 'ShinySoftware/Notcho';

  const splits = buttons.map(main => {
    const split = document.createElement('div');
    split.className = 'dl-split';
    // The magnetic hover (app.js) moves the whole button, arrow and all, not the half under the pointer.
    if (main.classList.contains('magnetic')) {
      main.classList.remove('magnetic');
      split.classList.add('magnetic');
    }
    main.parentNode.insertBefore(split, main);
    split.appendChild(main);
    main.classList.add('dl-main');
    const more = document.createElement('button');
    more.type = 'button';
    more.className = 'btn btn-primary dl-more';
    more.hidden = true;
    more.innerHTML = CARET;
    more.setAttribute('aria-haspopup', 'true');
    more.setAttribute('aria-expanded', 'false');
    more.setAttribute('aria-label', tx('Other downloads'));
    more.title = tx('Other downloads');
    const menu = document.createElement('div');
    menu.className = 'dl-menu';
    menu.hidden = true;
    menu.setAttribute('role', 'dialog');
    menu.setAttribute('aria-label', tx('Downloads'));
    split.append(more, menu);
    return { split, main, more, menu, style: main.dataset.download };
  });

  function close() {
    if (!open) return;
    open.menu.hidden = true;
    open.more.setAttribute('aria-expanded', 'false');
    open.split.classList.remove('dl-open');
    open = null;
  }

  document.addEventListener('pointerdown', e => {
    if (open && !open.split.contains(e.target)) close();
  });
  document.addEventListener('keydown', e => {
    if (e.key !== 'Escape' || !open) return;
    const more = open.more;
    close();
    more.focus();
  });

  // ---- Filled in from downloads.json ---------------------------------------------------------------------------------
  const size = bytes => {
    const mb = bytes / 1e6;
    return mb >= 100 ? `${Math.round(mb)} MB` : `${mb.toFixed(1)} MB`;
  };

  // The file for this computer in a release: its system and processor, its kind of package, then any of its system's.
  function pick(release, found) {
    const mine = release.files.filter(f => f.os === found.os);
    const exact = mine.find(f => f.arch === found.arch && f.ext === found.ext);
    const sameArch = mine.find(f => f.arch === found.arch);
    return exact || sameArch || mine[0] || null;
  }

  const fileLabel = f => {
    if (f.os === 'mac') return tx('Apple silicon · .zip');
    if (f.os === 'windows') return say('{0} installer', ARCH_NAMES[f.arch]);
    return `${ARCH_NAMES[f.arch]} · .${f.ext}`;
  };

  function label(s, release, file, found) {
    const osName = OS_NAMES[file.os];
    const short = release.version.replace(/\.0$/, '');
    const title = s.style === 'version' ? say('Download Notcho {0}', short) : say('Download for {0}', osName);
    const archNote = file.os === 'mac' ? tx('Apple silicon') : ARCH_NAMES[file.arch] + (file.os === 'linux' ? ` .${file.ext}` : '');
    const sub = s.style === 'version' ? `${osName} · ${archNote}` : `${release.version} · ${archNote}`;
    s.main.innerHTML = `${ARROW}<span class="dl-words"><span class="dl-title">${esc(title)}</span><span class="dl-sub">${esc(sub)}</span></span>`;
    s.main.href = file.url;
    s.main.removeAttribute('target');
    s.main.title = file.name + (found.os && !found.sure && file.os === found.os ? ` · ${tx('Not sure? Most PCs are x64.')}` : '');
  }

  function menuHtml(list, index, found) {
    const release = list[index];
    const options = list.map((r, i) =>
      `<option value="${i}"${i === index ? ' selected' : ''}>${esc(r.version)}${i === 0 ? ` · ${esc(tx('Latest'))}` : ''}</option>`).join('');
    const yours = pick(release, found);
    const groups = ['mac', 'windows', 'linux']
      .map(os => ({ os, files: release.files.filter(f => f.os === os) }))
      .filter(g => g.files.length)
      .map(g => `<div class="dl-group"><p class="dl-os">${esc(OS_NAMES[g.os])}</p>${g.files.map(f =>
        `<a class="dl-file${found.os && f === yours ? ' dl-yours' : ''}" href="${esc(f.url)}">
          <span class="dl-what">${esc(fileLabel(f))}${found.os && f === yours ? `<em>${esc(tx('Your computer'))}</em>` : ''}</span>
          <span class="dl-size">${esc(size(f.size))}</span></a>`).join('')}</div>`).join('');
    const sums = release.sums ? `<a href="${esc(release.sums)}">SHA256SUMS.txt</a>` : '';
    const hint = found.os && found.os !== 'mac' && !found.sure ? `<p class="dl-hint">${esc(tx('Not sure? Most PCs are x64.'))}</p>` : '';
    return `<div class="dl-head"><label class="dl-ver">${esc(tx('Version'))}<select>${options}</select></label>
        ${release.title ? `<p class="dl-name">${esc(release.title)}</p>` : ''}</div>
      ${groups}${hint}
      <div class="dl-foot"><a href="${esc(release.page)}" target="_blank" rel="noopener">${esc(say('What’s in {0}', release.version))}</a>${sums}
        <a href="https://github.com/${esc(dataRepo)}/releases" target="_blank" rel="noopener">${esc(tx('All releases'))}</a></div>`;
  }


  function wire(s, list, found) {
    const show = index => {
      s.menu.innerHTML = menuHtml(list, index, found);
      s.menu.querySelector('select').addEventListener('change', e => {
        show(Number(e.target.value));
        s.menu.querySelector('select').focus();
      });
    };
    s.more.hidden = false;
    s.split.classList.add('dl-ready');
    s.more.addEventListener('click', () => {
      if (open === s) { close(); return; }
      close();
      show(0);
      s.menu.hidden = false;
      s.more.setAttribute('aria-expanded', 'true');
      s.split.classList.add('dl-open');
      open = s;
      // Opened near the bottom of the window, the menu goes up instead.
      const below = window.innerHeight - s.split.getBoundingClientRect().bottom;
      s.menu.classList.toggle('dl-up', below < Math.min(s.menu.offsetHeight + 16, 420));
      s.menu.querySelector('select').focus();
    });
  }

  function fillCard(card, release, found) {
    const os = card.dataset.downloadOs;
    const file = pick(release, os === found.os ? found : { os, arch: os === 'mac' ? 'arm64' : 'x64', ext: os === 'linux' ? 'deb' : null });
    if (!file) return;
    card.href = file.url;
    card.removeAttribute('target');
    const code = card.querySelector('code');
    if (code) code.textContent = file.name;
  }

  async function start() {
    let data;
    try {
      const response = await fetch('downloads.json', { cache: 'no-cache' });
      if (!response.ok) return;
      data = await response.json();
    } catch (e) { return; /* no list: the buttons keep their links to GitHub */ }
    const list = (data.releases || []).filter(r => r.files && r.files.length);
    if (!list.length) return;
    dataRepo = data.repo || dataRepo;
    const found = await refine(guess());
    const newest = list[0];
    const fallback = { os: 'mac', arch: 'arm64', ext: 'zip' };
    const file = pick(newest, found.os ? found : fallback) || pick(newest, fallback);
    if (!file) return;
    splits.forEach(s => {
      label(s, newest, file, found);
      wire(s, list, found);
    });
    cards.forEach(card => fillCard(card, newest, found));
  }

  start();
})();
