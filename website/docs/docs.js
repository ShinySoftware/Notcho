// The user guide's sidebar, filter and next/previous links, from the one list of pages below: a page carries only its
// own article, so adding a page is a file and a line here. Each page's <body> says which it is in data-page.
(function () {
  var groups = [
    { title: 'Getting started', pages: [
      ['index', 'Welcome', 'What Notcho is, and where to start.'],
      ['getting-started', 'Install and first run', 'Download, open, allow, and the tours.'],
      ['today', 'Today', 'Your day in one place: weather, events, tasks and more, and a wrap-up at the end of it.'],
      ['the-notch', 'The notch and its panel', 'Peek, the list, favourites, tabs with parts, Liquid Glass and every display.'],
      ['notcho-plate', 'Notcho Plate', 'Tiles along any edge of the desktop.'],
      ['settings', 'Settings, search and backups', 'Find any setting, choose your tabs, back up and restore.']
    ] },
    { title: 'Presenting', pages: [
      ['presentation', 'Presentation mode', 'One switch to get ready, a mode for a talk, a call or a recording, and live captions.'],
      ['present-a-deck', 'Present a deck', 'Show a PowerPoint deck on one screen or several, with a presenter window.'],
      ['audience', 'Audience view', 'The room follows your slides, asks, upvotes and votes, and reads your captions in its own language.'],
      ['draw', 'Draw, spotlight and magnifier', 'Arrows, highlights, steps, words, a blur, a laser and a lens over everything.'],
      ['on-air', 'On air', 'Your name on screen, a be-right-back card and a camera bubble, for streams.'],
      ['teleprompter', 'Teleprompter', 'Your script under the camera, following your voice, and on a screen of its own.'],
      ['celebrations', 'Celebrations', 'Confetti, nachos or fireworks over everything, slide shows too.']
    ] },
    { title: 'NotchoDeck and phones', pages: [
      ['deck', 'NotchoDeck', 'Keys and dials in the notch, live values on them, jog wheels, and the starting deck.'],
      ['phones', 'Paired devices', 'Settings ▸ Paired Devices, and what each one may do.'],
      ['lights', 'Lights', 'Hue, Govee, Elgato and Litra on the Deck and your phone, key lights for your talk, and lights that follow the music.'],
      ['phone-pages', 'Phone pages', 'Keys, Remote, Draw, Prompter, Music, Sound, Lights, Microphone, Scan and Uptime.'],
      ['game-controllers', 'Game controllers', 'Phones as controllers every game sees.']
    ] },
    { title: 'Your computers', pages: [
      ['notcho-pairing', 'Notcho pairing', 'Pair your computers once, for everything.'],
      ['settings-sync', 'Settings sync', 'The same Notcho on every computer.'],
      ['keyboard-mouse', 'Keyboard and Mouse', 'One keyboard and mouse for all your computers, the clipboard and files going with it.'],
      ['clipboard', 'Clipboard and snippets', 'History, snippets, text expansion and sharing.'],
      ['notcho-drop', 'Notcho Drop', 'Send files to a Notcho nearby.'],
      ['share', 'Share', 'Hand over a folder or your photos, not your whole computer.'],
      ['phone-sync', 'Contacts and calendars on your phone', 'CalendarDAV and ContactDAV.']
    ] },
    { title: 'Screen and windows', pages: [
      ['capture', 'Capture', 'Screenshots, recordings, text and colours.'],
      ['window-snapping', 'Window snapping', 'Halves, thirds, quarters, by key or by drag.'],
      ['clean', 'Clean', 'Block the keyboard and black out the screen to wipe them.'],
      ['display', 'Display', 'Brightness, resolution and virtual displays.'],
      ['mirror-airplay', 'Mirror and AirPlay', 'Your camera, and phone and Mac screens on yours.'],
      ['menu-bar', 'Menu bar', 'Hide the items you don’t need, and dress it up.']
    ] },
    { title: 'Voice', pages: [
      ['dictation', 'Dictation and speech to text', 'Hold a key, speak, and it’s typed.'],
      ['voice-notes', 'Voice notes', 'Record a thought, read it back.'],
      ['translation', 'Translation', 'Type or speak, in any language.'],
      ['episode', 'Episode', 'Recordings and YouTube videos, transcribed and written up.'],
      ['meeting-minutes', 'Meeting minutes', 'Record a meeting, get a transcript, a summary and the action items.']
    ] },
    { title: 'At a glance', pages: [
      ['now-playing', 'Now Playing', 'The music, its artwork, its controls, and the music itself as bars or a wave.'],
      ['weather', 'Weather', 'Where you are and every place you add.'],
      ['calendar', 'Calendar', 'Today, tomorrow, the day by the hour, and Join for meetings.'],
      ['world-clock', 'World Clock', 'Your cities, and a time spoken aloud.'],
      ['timer', 'Timer and focus', 'Countdowns and focus sessions.'],
      ['scores-news', 'Scores, stocks and news', 'Sports, Stocks, News and RSS.'],
      ['system', 'System and processes', 'CPU, memory, disks, network, addresses and speed tests.'],
      ['uptime', 'Uptime', 'Your sites, certificates, ports, names and hosts watched, the notch red when one is down.'],
      ['tidy', 'Tidy', 'Disk space back from build output, caches, temp and the Trash, and your own big old files, on the Clean tab.'],
      ['disk-map', 'Disk map', 'What takes up the space, folder by folder, with a treemap.'],
      ['duplicates', 'Duplicates', 'The same file in more than one place, the extra copies to the Trash.'],
      ['apps', 'Apps', 'Uninstall an app and what it left behind, all to the Trash.'],
      ['in-use', 'In Use', 'Which programs have a file, folder or disk open, and eject it.'],
      ['keep-awake', 'Keep Awake', 'Keep the computer up for as long as you like.'],
      ['pixel-pals', 'Pixel Pals', 'A little 8-bit scene that gets on with its day.'],
      ['decorations', 'Decorations', 'Lights, cheese or snow round the screen for the time of year.']
    ] },
    { title: 'Tools', pages: [
      ['calculator-units', 'Calculator, Units and Converter', 'Sums, units and file conversions.'],
      ['tasks', 'Tasks', 'Lists, My Day, reminders and repeats, on every computer.'],
      ['currency', 'Currency', 'Live and past exchange rates, and their charts.'],
      ['file-tray', 'File tray', 'A shelf for files on their way somewhere.'],
      ['passwords', 'Passwords', 'Make a strong one in a click.'],
      ['hosts', 'Hosts', 'The hosts file without a text editor.'],
      ['ports', 'Ports', 'What’s listening on your computer, which project it’s from, and a watch on it.'],
      ['assistant', 'Assistant', 'Chat with the AI of your choice, let it use the rest of Notcho and do what a Deck key does.'],
      ['post-social', 'Post, Social and Code', 'One post for every network, and your inbox.'],
      ['contacts', 'Contacts', 'Your people, a hover away.']
    ] },
    { title: 'About Notcho', pages: [
      ['technology', 'How it’s made', 'Native, quiet while idle, and the Shiny .NET libraries.']
    ] }
  ];

  var all = [];
  groups.forEach(function (g) { g.pages.forEach(function (p) { all.push({ slug: p[0], title: p[1], blurb: p[2], group: g.title }); }); });
  var here = document.body.getAttribute('data-page') || 'index';
  var at = all.findIndex(function (p) { return p.slug === here; });

  function href(slug) { return slug === 'index' ? 'index.html' : slug + '.html'; }

  // The sidebar: every group, the page shown marked.
  var side = document.getElementById('docs-side');
  if (side) {
    var search = document.createElement('input');
    search.type = 'search';
    search.className = 'd-search';
    search.placeholder = 'Find a feature';
    search.setAttribute('aria-label', 'Find a feature');
    side.appendChild(search);
    var nav = document.createElement('nav');
    nav.setAttribute('aria-label', 'User guide');
    groups.forEach(function (g) {
      var section = document.createElement('div');
      section.className = 'd-group';
      var h = document.createElement('h4');
      h.textContent = g.title;
      section.appendChild(h);
      g.pages.forEach(function (p) {
        var a = document.createElement('a');
        a.href = href(p[0]);
        a.textContent = p[1];
        a.dataset.find = (p[1] + ' ' + p[2] + ' ' + g.title).toLowerCase();
        if (p[0] === here) a.setAttribute('aria-current', 'page');
        section.appendChild(a);
      });
      nav.appendChild(section);
    });
    side.appendChild(nav);
    // Typing narrows the list to the pages whose name or line has every word typed.
    search.addEventListener('input', function () {
      var words = search.value.toLowerCase().split(/\s+/).filter(Boolean);
      nav.querySelectorAll('.d-group').forEach(function (section) {
        var shown = 0;
        section.querySelectorAll('a').forEach(function (a) {
          var match = words.every(function (w) { return a.dataset.find.indexOf(w) >= 0; });
          a.hidden = !match;
          if (match) shown++;
        });
        section.hidden = shown === 0;
      });
    });
    var current = side.querySelector('[aria-current="page"]');
    if (current) current.scrollIntoView({ block: 'center' });
  }

  // The index's cards: each group, each page with its line.
  var cards = document.getElementById('docs-cards');
  if (cards) {
    groups.forEach(function (g) {
      var pages = g.pages.filter(function (p) { return p[0] !== 'index'; });
      if (!pages.length) return;
      var h = document.createElement('h2');
      h.textContent = g.title;
      cards.appendChild(h);
      var grid = document.createElement('div');
      grid.className = 'd-cards';
      pages.forEach(function (p) {
        var a = document.createElement('a');
        a.className = 'd-card';
        a.href = href(p[0]);
        var b = document.createElement('b');
        b.textContent = p[1];
        var s = document.createElement('span');
        s.textContent = p[2];
        a.appendChild(b);
        a.appendChild(s);
        grid.appendChild(a);
      });
      cards.appendChild(grid);
    });
  }

  // Previous and next, in the sidebar's order.
  var pager = document.getElementById('docs-pager');
  if (pager && at >= 0) {
    [[all[at - 1], 'prev', 'Previous'], [all[at + 1], 'next', 'Next']].forEach(function (x) {
      if (!x[0]) return;
      var a = document.createElement('a');
      a.className = x[1];
      a.href = href(x[0].slug);
      var small = document.createElement('small');
      small.textContent = x[2];
      a.appendChild(small);
      a.appendChild(document.createTextNode(x[0].title));
      pager.appendChild(a);
    });
  }

  // The menu button, on a narrow screen.
  var menu = document.getElementById('docs-menu');
  if (menu) menu.addEventListener('click', function () { document.body.classList.toggle('d-open'); });
})();
