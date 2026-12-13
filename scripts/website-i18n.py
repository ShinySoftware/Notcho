#!/usr/bin/env python3
"""
The website's translations (website/i18n/<lang>.js), checked against the website's pages (PAGES below: the home page,
the fixins, NotchoDeck and releases; the user guide in website/docs is English only).

A translatable block is the outermost element with text of its own (a heading, a paragraph, a list item, a button),
found the same way website/i18n.js finds them in the browser: it's looked up by its English text, whitespace
collapsed, and its HTML replaced by the translation's. So a page carries no keys, and a block whose English
changes shows English until it's translated again, never an old translation. SVG is skipped, except <text> marked
data-i18n-svg (the neon sign over the notch), translated as plain text. Attributes people read (aria-label,
title, placeholder, alt, and the description and social card meta tags) are looked up the same way.

  scripts/website-i18n.py extract            writes website/i18n/strings.json: every block's text and HTML, to translate
                                             (with app-strings.json, the text app.js draws itself)
  scripts/website-i18n.py check fr es        lists what each language is missing, and translations whose tags differ
"""
import html, json, re, sys
from html.parser import HTMLParser
from pathlib import Path

SITE = Path(__file__).resolve().parent.parent / 'website'
# Every translated page. A new page goes here, and loads i18n.js as index.html does.
PAGES = ('index.html', 'features.html', 'deck.html', 'releases.html')
SKIP = {'script', 'style', 'svg', 'noscript', 'template', 'code', 'pre'}
VOID = {'area', 'base', 'br', 'col', 'embed', 'hr', 'img', 'input', 'link', 'meta', 'source', 'track', 'wbr'}
ATTRS = ('aria-label', 'title', 'placeholder', 'alt')
META = {'description', 'og:title', 'og:description', 'twitter:title', 'twitter:description'}


def collapse(text):
    return re.sub(r'\s+', ' ', text).strip()


class Node:
    def __init__(self, tag, attrs, parent):
        self.tag, self.attrs, self.parent, self.children = tag, dict(attrs), parent, []
        self.start = self.end = None


class Tree(HTMLParser):
    """The page as a tree, each element with where its inner HTML starts and ends in the source."""

    def __init__(self, source):
        super().__init__(convert_charrefs=False)
        self.source = source
        self.lines = [0]
        for m in re.finditer('\n', source):
            self.lines.append(m.end())
        self.root = Node('#root', [], None)
        self.current = self.root
        self.feed(source)

    def position(self):
        line, col = self.getpos()
        return self.lines[line - 1] + col

    def handle_starttag(self, tag, attrs):
        node = Node(tag, attrs, self.current)
        self.current.children.append(node)
        if tag in VOID:
            return
        node.start = self.position() + len(self.get_starttag_text())
        self.current = node

    def handle_startendtag(self, tag, attrs):
        self.current.children.append(Node(tag, attrs, self.current))

    def handle_endtag(self, tag):
        node = self.current
        while node is not self.root and node.tag != tag:
            node = node.parent
        if node is self.root:
            return
        node.end = self.position()
        self.current = node.parent

    def handle_data(self, data):
        self.current.children.append(data)

    def handle_entityref(self, name):
        self.current.children.append(html.unescape(f'&{name};'))

    def handle_charref(self, name):
        self.current.children.append(html.unescape(f'&#{name};'))


def text_of(node):
    if isinstance(node, str):
        return node
    if node.tag in ('script', 'style'):
        return ''
    return ''.join(text_of(c) for c in node.children)


def own_text(node):
    return any(isinstance(c, str) and c.strip() for c in node.children)


def blocks(node, found):
    """The outermost elements with text of their own, as the browser's walk finds them."""
    for child in (c for c in node.children if not isinstance(c, str) and c.tag not in VOID):
        if child.tag == 'svg':
            marked(child, found)
        elif child.tag in SKIP:
            pass
        elif own_text(child) and child.start is not None and child.end is not None:
            found.append(child)
        else:
            blocks(child, found)
    return found


def marked(node, found):
    """Inside SVG, which the walk otherwise skips: the <text> elements marked data-i18n-svg (the neon sign's words)."""
    for child in (c for c in node.children if not isinstance(c, str)):
        if 'data-i18n-svg' in child.attrs and child.start is not None and child.end is not None:
            found.append(child)
        else:
            marked(child, found)
    return found


def attributes(node, found):
    for child in node.children:
        if isinstance(child, str):
            continue
        found.extend(collapse(html.unescape(child.attrs[a])) for a in ATTRS if child.attrs.get(a))
        if child.tag == 'meta' and (child.attrs.get('name') in META or child.attrs.get('property') in META) and child.attrs.get('content'):
            found.append(collapse(html.unescape(child.attrs['content'])))
        if child.tag not in ('script', 'style'):
            attributes(child, found)
    return found


CLASHES = []
PLAIN = set()  # attributes' text, which a translation must give as plain text


def strings():
    """Every block's text and HTML. One text is one translation on every page, so it must have the same tags wherever it is."""
    out = {}
    for page in PAGES:
        source = (SITE / page).read_text()
        tree = Tree(source)
        for block in blocks(tree.root, []):
            key = collapse(html.unescape(text_of(block)))
            if key and re.search('[A-Za-z]', key):
                fragment = collapse(source[block.start:block.end])
                if key in out and tags(out[key]) != tags(fragment):
                    CLASHES.append(f'{page}: {key[:80]}')
                out.setdefault(key, fragment)
        for key in attributes(tree.root, []):
            if re.search('[A-Za-z]', key):
                out.setdefault(key, key)
                PLAIN.add(key)
    # What app.js draws itself (the working notch): plain text, listed by hand in app-strings.json.
    drawn = SITE / 'i18n' / 'app-strings.json'
    if drawn.exists():
        for key in json.loads(drawn.read_text()):
            out.setdefault(key, key)
    return out


def tags(fragment):
    return re.findall(r'</?([a-zA-Z0-9]+)', fragment)


def load(lang):
    """A translation: (window.NOTCHO_I18N = window.NOTCHO_I18N || {}).fr = { "English text": "its HTML in French", ... };"""
    text = (SITE / 'i18n' / f'{lang}.js').read_text()
    start = text.index(f').{lang} = ') + len(f').{lang} = ')
    return json.loads(text[start:text.rindex('}') + 1])


def main(args):
    if args[:1] == ['extract']:
        found = strings()
        (SITE / 'i18n' / 'strings.json').write_text(json.dumps(found, ensure_ascii=False, indent=1) + '\n')
        print(f'{len(found)} strings, {sum(len(v) for v in found.values())} characters')
        return 0
    if args[:1] == ['check']:
        found, failed = strings(), False
        for lang in args[1:]:
            done = load(lang)
            missing = [k for k in found if k not in done]
            different = [k for k in found if k in done and (tags(found[k]) != tags(done[k]) or (k in PLAIN and '<' in done[k]))]
            print(f'{lang}: {len(found) - len(missing)} of {len(found)} translated, {len(different)} with different tags')
            for k in missing[:20]:
                print(f'  missing: {k[:90]}')
            for k in different[:20]:
                print(f'  tags differ: {k[:90]}')
            failed = failed or bool(missing or different)
        for clash in CLASHES:
            print(f'  tags differ between pages: {clash}')
        return 1 if failed or CLASHES else 0
    print(__doc__)
    return 2


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
