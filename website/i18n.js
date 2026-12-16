/*
 * The site in English, French or Spanish, on every page that loads this (PAGES in scripts/website-i18n.py). English is
 * the page itself; a translation (i18n/fr.js, i18n/es.js) maps a block's English text to its HTML in that language. A
 * block is the outermost element with text of its own (a heading, a paragraph, a list item, a button), found here as
 * scripts/website-i18n.py finds it, so the page carries no keys and a block whose English changes stays English until
 * it's translated again, never an old translation. SVG is skipped, except a <text> marked data-i18n-svg (the neon
 * sign's words), looked up the same way and swapped as plain text.
 *
 * Loaded in <head>: picks the language (?lang=, then the one picked before, then the browser's) and loads its table.
 * NotchoI18n.apply() runs just before app.js, so app.js finds the page already translated; after that, what app.js
 * draws (the working notch) is translated as it appears, text by text, from the same table.
 */
(function () {
  'use strict';
  var LANGS = ['en', 'fr', 'es'];
  var SKIP = { SCRIPT: 1, STYLE: 1, SVG: 1, NOSCRIPT: 1, TEMPLATE: 1, CODE: 1, PRE: 1 };
  var ATTRS = ['aria-label', 'title', 'placeholder', 'alt'];

  function stored() { try { return localStorage.getItem('notcho.lang'); } catch (e) { return null; } }
  function store(lang) { try { localStorage.setItem('notcho.lang', lang); } catch (e) { /* storage unavailable */ } }

  function pick() {
    var asked = (new URLSearchParams(location.search).get('lang') || '').toLowerCase();
    if (LANGS.indexOf(asked) >= 0) {
      store(asked);
      return asked;
    }
    var kept = stored();
    if (LANGS.indexOf(kept) >= 0)
      return kept;
    var browser = (navigator.languages && navigator.languages.length ? navigator.languages : [navigator.language || 'en'])
      .map(function (l) { return String(l).slice(0, 2).toLowerCase(); })
      .filter(function (l) { return LANGS.indexOf(l) >= 0; });
    return browser[0] || 'en';
  }

  var lang = pick();
  document.documentElement.lang = lang;
  if (lang !== 'en')
    document.write('<script src="i18n/' + lang + '.js?v=7.0.1"><\/script>');

  var table = null;
  function dictionary() {
    if (!table)
      table = new Map(Object.entries((window.NOTCHO_I18N && window.NOTCHO_I18N[lang]) || {}));
    return table;
  }
  var collapse = function (text) { return text.replace(/\s+/g, ' ').trim(); };

  function ownText(el) {
    for (var n = el.firstChild; n; n = n.nextSibling) {
      if (n.nodeType === 3 && n.data.trim())
        return true;
    }
    return false;
  }

  /** The page's blocks: each one's HTML swapped for the translation of its text. */
  function blocks(el, words) {
    for (var child = el.firstElementChild; child; child = child.nextElementSibling) {
      if (!SKIP[child.tagName.toUpperCase()]) {
        if (ownText(child)) {
          var said = words.get(collapse(child.textContent));
          if (said !== undefined && said !== child.innerHTML)
            child.innerHTML = said;
        } else {
          blocks(child, words);
        }
      }
    }
  }

  function attributes(root, words) {
    var found = root.querySelectorAll ? root.querySelectorAll('[aria-label],[title],[placeholder],[alt]') : [];
    var all = root.nodeType === 1 ? [root].concat(Array.prototype.slice.call(found)) : Array.prototype.slice.call(found);
    all.forEach(function (el) {
      ATTRS.forEach(function (name) {
        var value = el.getAttribute(name);
        var said = value && words.get(collapse(value));
        if (said && said.indexOf('<') < 0 && said !== value)
          el.setAttribute(name, said);
      });
    });
  }

  /** Text drawn in SVG (the neon sign over the notch), which the walk skips: only <text> marked data-i18n-svg, as plain text. */
  function svgTexts(words) {
    Array.prototype.forEach.call(document.querySelectorAll('svg [data-i18n-svg]'), function (el) {
      var key = collapse(el.textContent);
      var said = words.get(key);
      if (said && said.indexOf('<') < 0 && said !== key)
        el.textContent = said;
    });
  }

  function meta(words) {
    var tags = document.querySelectorAll('meta[name="description"],meta[property="og:title"],meta[property="og:description"],meta[name="twitter:title"],meta[name="twitter:description"]');
    Array.prototype.forEach.call(tags, function (tag) {
      var said = words.get(collapse(tag.getAttribute('content') || ''));
      if (said)
        tag.setAttribute('content', said);
    });
  }

  /** Text app.js draws later: each text node whose words have a translation, and those attributes. */
  function drawn(node, words) {
    if (node.nodeType === 3) {
      var key = collapse(node.data);
      var said = key && words.get(key);
      if (said && said.indexOf('<') < 0 && said !== key)
        node.data = node.data.replace(key, said);
      return;
    }
    if (node.nodeType !== 1 || SKIP[node.tagName.toUpperCase()])
      return;
    var walker = document.createTreeWalker(node, NodeFilter.SHOW_TEXT, {
      acceptNode: function (n) {
        for (var p = n.parentElement; p && p !== node.parentElement; p = p.parentElement) {
          if (SKIP[p.tagName.toUpperCase()])
            return NodeFilter.FILTER_REJECT;
        }
        return NodeFilter.FILTER_ACCEPT;
      }
    });
    var texts = [];
    while (walker.nextNode())
      texts.push(walker.currentNode);
    texts.forEach(function (t) { drawn(t, words); });
    attributes(node, words);
  }

  /** The language chips in the menu bar: the one showing marked, and a pick remembered. */
  function switcher() {
    Array.prototype.forEach.call(document.querySelectorAll('[data-lang]'), function (a) {
      var code = a.getAttribute('data-lang');
      if (code === lang)
        a.setAttribute('aria-current', 'true');
      a.addEventListener('click', function () { store(code); });
    });
  }

  function apply() {
    switcher();
    if (lang === 'en')
      return;
    var words = dictionary();
    blocks(document.body, words);
    attributes(document.body, words);
    svgTexts(words);
    meta(words);
    var title = words.get(collapse(document.title));
    if (title)
      document.title = title;
    new MutationObserver(function (changes) {
      changes.forEach(function (change) {
        if (change.type === 'characterData')
          drawn(change.target, words);
        else
          Array.prototype.forEach.call(change.addedNodes, function (n) { drawn(n, words); });
      });
    }).observe(document.body, { childList: true, subtree: true, characterData: true });
  }

  /** A word or phrase in the language showing, for app.js where it builds text itself. */
  function t(english) {
    if (lang === 'en')
      return english;
    var said = dictionary().get(english);
    return said === undefined ? english : said;
  }

  window.NotchoI18n = { lang: lang, langs: LANGS, apply: apply, t: t };
})();
