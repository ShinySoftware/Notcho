#!/usr/bin/env python3
"""
The website's downloads (website/downloads.json): the newest published release on the repository's GitHub releases,
with the file each platform downloads. website/downloads.js reads it to point the Download buttons at the visitor's
own file (their system and, where the browser says, their processor) and to offer that release's other files in the
button's menu. Only the newest release is written: the site never offers an older one.

The Website workflow (.github/workflows/pages.yml) runs this before it uploads the site, and the release workflow runs
that once a release is published, so the file always names the release that's just gone out, with no edit for a
release. The file isn't committed; run this to try the buttons on a local copy of the site.

  scripts/website-downloads.py               writes website/downloads.json
  scripts/website-downloads.py --check       lists what it would write, and fails if the newest release has no files

A GitHub token (GH_TOKEN or GITHUB_TOKEN) is used when there is one, for the higher rate limit; the releases are public,
so it isn't needed. Previews (prereleases, and any version with a label such as 7.1.0-beta1) and drafts are left
out: a preview is offered only to people who asked for them, by Notcho's own updater.

The names are the release workflow's (release.yml): Notcho-<version>.zip for macOS (Apple silicon), the same zip again
as ShinyNotch-<version>.zip for copies from before the rename, Notcho-<version>-windows-<arch>-setup.exe and
Notcho-<version>-linux-<arch>.deb / .rpm, and ShinyNotch-… for all of them up to 1.3.0.
"""
import json, os, re, sys, urllib.request
from datetime import datetime, timezone
from pathlib import Path

REPO = 'ShinySoftware/Notcho'
OUT = Path(__file__).resolve().parent.parent / 'website' / 'downloads.json'

# Each kind of file by what follows the product name and version in its name. The order is the menu's.
KINDS = (
    ('mac', 'arm64', 'zip', '.zip'),
    ('windows', 'x64', 'exe', '-windows-x64-setup.exe'),
    ('windows', 'arm64', 'exe', '-windows-arm64-setup.exe'),
    ('linux', 'x64', 'deb', '-linux-x64.deb'),
    ('linux', 'x64', 'rpm', '-linux-x64.rpm'),
    ('linux', 'arm64', 'deb', '-linux-arm64.deb'),
    ('linux', 'arm64', 'rpm', '-linux-arm64.rpm'),
)


def fetch(url):
    request = urllib.request.Request(url, headers={'Accept': 'application/vnd.github+json', 'User-Agent': 'notcho-website'})
    token = os.environ.get('GH_TOKEN') or os.environ.get('GITHUB_TOKEN')
    if token:
        request.add_header('Authorization', f'Bearer {token}')
    with urllib.request.urlopen(request, timeout=30) as response:
        return json.load(response)


def releases():
    page, out = 1, []
    while True:
        batch = fetch(f'https://api.github.com/repos/{REPO}/releases?per_page=100&page={page}')
        out.extend(batch)
        if len(batch) < 100:
            return out
        page += 1


def files(release, version):
    """The release's files by kind, Notcho-… taking the place of ShinyNotch-… where a release has both."""
    by_name = {a['name']: a for a in release['assets']}
    found = []
    for os_, arch, ext, suffix in KINDS:
        named = [by_name[n] for n in (f'Notcho-{version}{suffix}', f'ShinyNotch-{version}{suffix}') if n in by_name]
        found.extend({'os': os_, 'arch': arch, 'ext': ext, 'name': a['name'], 'url': a['browser_download_url'],
                      'size': a['size']} for a in named[:1])
    return found


def listing():
    out = []
    for release in releases():
        tag = release['tag_name']
        version = tag[1:] if tag.startswith('v') else tag
        preview = release['draft'] or release['prerelease'] or '-' in version
        made = files(release, version) if not preview else []
        if made:
            sums = next((a['browser_download_url'] for a in release['assets'] if a['name'] == 'SHA256SUMS.txt'), None)
            title = re.sub(r'^(Shiny)?Notcho\s+v?[\d.]+\S*\s*:\s*', '', release.get('name') or '').strip()
            out.append({'version': version, 'title': title, 'date': (release.get('published_at') or '')[:10],
                        'page': release['html_url'], 'sums': sums, 'files': made})
    out.sort(key=lambda r: [int(p) if p.isdigit() else 0 for p in re.split(r'[.-]', r['version'])], reverse=True)
    return out


def main(args):
    found = listing()
    if not found:
        print('No published release has any files.', file=sys.stderr)
        return 1
    newest = found[0]
    platforms = sorted({f['os'] for f in newest['files']})
    print(f'The newest of {len(found)} releases, {newest["version"]}, has {len(newest["files"])} files for {", ".join(platforms)}')
    if args[:1] == ['--check']:
        for f in newest['files']:
            print(f'  {f["os"]:8} {f["arch"]:6} {f["name"]}')
        return 0 if len(platforms) == 3 else 1
    document = {'repo': REPO, 'made': datetime.now(timezone.utc).strftime('%Y-%m-%dT%H:%M:%SZ'), 'release': newest}
    OUT.write_text(json.dumps(document, ensure_ascii=False, separators=(',', ':')) + '\n')
    print(f'wrote {OUT.relative_to(OUT.parent.parent)}')
    return 0


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
