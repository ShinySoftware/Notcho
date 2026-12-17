#!/usr/bin/env python3
"""
Settings ▸ General ▸ Open source licenses: writes src/Notcho.Core/Services/OpenSourceLicenses.cs, the list of every
library Notcho ships, from the packages the app's projects reference and each package's own .nuspec.

  python3 scripts/licenses.py          writes the file (run it after `dotnet restore`, so every .nuspec is there)
  python3 scripts/licenses.py --check  says whether the file is out of date, and changes nothing

A package ships when a project under src/ (or a Directory.Build.props/.targets) references it, except where it's
build-only (PrivateAssets="all": the strings generator, the WebAssembly dev server) or debug-only (an ItemGroup that's
only for Debug: DevFlow). Tests' packages never count. Versions come from Directory.Packages.props; the license and
repository from ~/.nuget/packages/<id>/<version>/<id>.nuspec: the license expression (or the license file's first
line), and the repository if it's on GitHub, else the project page, else nuget.org. A few pieces aren't packages of
their own (whisper.cpp, Skia, ffmpeg, the Converter's libraries, playfair): they're BUNDLED below, with what the
README says of them.
"""
import os, re, sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / 'src/Notcho.Core/Services/OpenSourceLicenses.cs'
NUGET = Path(os.environ.get('NUGET_PACKAGES', Path.home() / '.nuget/packages'))

# Where a package's .nuspec names no GitHub repository of its own (SkiaSharp points at a fwlink).
REPOSITORIES = {
    'SkiaSharp': 'https://github.com/mono/SkiaSharp',
    'SkiaSharp.NativeAssets.Linux': 'https://github.com/mono/SkiaSharp',
    'SkiaSharp.Views.Maui.Controls': 'https://github.com/mono/SkiaSharp',
}


def group_of(package):
    if package.startswith('Shiny.'):
        return 'Shiny'
    if package.startswith(('Microsoft.', 'System.', 'SkiaSharp')):
        return 'Microsoft'
    return 'Others'


def strip_ns(tag):
    return tag.split('}', 1)[-1]


def versions():
    """Every package's version in Directory.Packages.props, with its properties filled in."""
    tree = ET.parse(ROOT / 'Directory.Packages.props').getroot()
    props = {strip_ns(e.tag): (e.text or '').strip() for g in tree if strip_ns(g.tag) == 'PropertyGroup' for e in g}
    found = {}
    for e in tree.iter():
        if strip_ns(e.tag) == 'PackageVersion':
            found[e.get('Include')] = re.sub(r'\$\((\w+)\)', lambda m: props.get(m.group(1), ''), e.get('Version'))
    return found


def project_files():
    """The app's projects and the props and targets every project takes, never the tests'."""
    files = [ROOT / 'Directory.Build.props', ROOT / 'Directory.Build.targets']
    files += sorted(ROOT.glob('src/**/*.csproj'))
    files += sorted(ROOT.glob('src/**/Directory.Build.props'))
    files += sorted(ROOT.glob('src/**/Directory.Build.targets'))
    return [f for f in files if f.exists() and '/obj/' not in str(f) and '/bin/' not in str(f)]


def shipped():
    """Every package the app ships: referenced by a project, and neither build-only nor for debug builds only."""
    names = set()
    for path in project_files():
        root = ET.parse(path).getroot()
        groups = [g for g in root.iter() if strip_ns(g.tag) == 'ItemGroup' and 'Debug' not in (g.get('Condition') or '')]
        refs = [r for g in groups for r in g if strip_ns(r.tag) == 'PackageReference' and r.get('Include')]
        names.update(r.get('Include') for r in refs if (r.get('PrivateAssets') or '').lower() != 'all')
    return names


def nuspec(package, version):
    folder = NUGET / package.lower() / version.lower()
    path = folder / f'{package.lower()}.nuspec'
    if not path.exists():
        sys.exit(f'No {path}: run `dotnet restore Notcho.slnx` first.')
    return folder, ET.parse(path).getroot()


def meta(root, name):
    for e in root.iter():
        if strip_ns(e.tag) == name:
            return e
    return None


def license_of(folder, root):
    element = meta(root, 'license')
    if element is not None and element.get('type') == 'expression':
        return element.text.strip()
    if element is not None and element.get('type') == 'file':
        first = (folder / element.text.strip()).read_text(errors='ignore').strip().splitlines()[0]
        known = {'MIT License': 'MIT', 'The MIT License (MIT)': 'MIT', 'Apache License': 'Apache-2.0'}
        if first.strip() in known:
            return known[first.strip()]
        sys.exit(f'Unknown license file starting "{first}" in {folder}')
    url = (meta(root, 'licenseUrl').text or '') if meta(root, 'licenseUrl') is not None else ''
    if 'licenses.nuget.org/' in url:
        return url.rsplit('/', 1)[-1]
    sys.exit(f'No license found in {folder}')


def url_of(package, root):
    if package in REPOSITORIES:
        return REPOSITORIES[package]
    repo = meta(root, 'repository')
    repo_url = repo.get('url', '') if repo is not None else ''
    project = meta(root, 'projectUrl')
    project_url = (project.text or '').strip() if project is not None else ''
    github = [re.sub(r'\.git$', '', c.rstrip('/')) for c in (repo_url, project_url) if c.startswith('https://github.com/')]
    # .NET's own packages name the virtual monolithic repository they're built in; send people to the one they're from.
    if github and github[0] == 'https://github.com/dotnet/dotnet':
        return 'https://github.com/dotnet/aspnetcore' if package.startswith(('Microsoft.AspNetCore.', 'Microsoft.Extensions.Localization')) else 'https://github.com/dotnet/runtime'
    if github:
        return github[0]
    return project_url or f'https://www.nuget.org/packages/{package}'


def dependency_version(package, version, dependency):
    _, root = nuspec(package, version)
    for e in root.iter():
        if strip_ns(e.tag) == 'dependency' and e.get('id') == dependency:
            return e.get('version').strip('[]()').split(',')[0]
    sys.exit(f'{package} {version} no longer depends on {dependency}: update BUNDLED in scripts/licenses.py')


def bundled(pinned):
    """The pieces inside or beside the packages, with their versions where a package says them."""
    whisper_net = dependency_version('Shiny.Speech.Whisper', pinned['Shiny.Speech.Whisper'], 'Whisper.net')
    sherpa = dependency_version('Shiny.Speech.Parakeet', pinned['Shiny.Speech.Parakeet'], 'org.k2fsa.sherpa.onnx')
    entries = []
    for package, version in (('Whisper.net', whisper_net), ('org.k2fsa.sherpa.onnx', sherpa)):
        folder, root = nuspec(package, version)
        name = 'sherpa-onnx' if package == 'org.k2fsa.sherpa.onnx' else package
        via = 'Shiny.Speech.Whisper' if package == 'Whisper.net' else 'Shiny.Speech.Parakeet'
        entries.append((name, version, license_of(folder, root), url_of(package, root), 'Through', via))
    entries += [
        ('whisper.cpp', '', 'MIT', 'https://github.com/ggml-org/whisper.cpp', 'Through', 'Whisper.net'),
        ('Skia', '', 'BSD-3-Clause', 'https://github.com/google/skia', 'Through', 'SkiaSharp'),
        ('Shiny conversions', '', 'MIT', 'https://github.com/shinyorg/conversions', 'CopiedIn', None),
        ('playfair (UxPlay)', '', 'GPL-3.0-or-later', 'https://github.com/FDH2/UxPlay', 'Helper', None),
        ('FFmpeg', '', 'LGPL-2.1-or-later', 'https://github.com/FFmpeg/FFmpeg', 'IfInstalled', None),
        # Windows only: beside the app, installed when someone first adds a virtual display. Its version is the
        # release workflow's VDD_VERSION.
        ('Virtual Display Driver', '26.12.3', 'MIT', 'https://github.com/VirtualDrivers/Virtual-Display-Driver', 'Helper', None),
    ]
    return entries


def cs(text):
    return 'null' if text is None else '"' + text.replace('\\', '\\\\').replace('"', '\\"') + '"'


def generate():
    pinned = versions()
    rows = []
    for package in sorted(shipped(), key=str.lower):
        version = pinned[package]
        folder, root = nuspec(package, version)
        rows.append((group_of(package), package, version, license_of(folder, root), url_of(package, root), 'None', None))
    order = {'Shiny': 0, 'Microsoft': 1, 'Others': 2}
    rows.sort(key=lambda r: (order[r[0]], r[1].lower()))
    rows += [('Bundled',) + entry[:4] + entry[4:] for entry in bundled(pinned)]

    lines = [
        '// <auto-generated>',
        '// Written by scripts/licenses.py from Directory.Packages.props and each package\'s .nuspec. Don\'t edit it by hand:',
        '// run `python3 scripts/licenses.py` after changing a package (each release does).',
        '// </auto-generated>',
        '',
        'namespace Notcho.Services;',
        '',
        '/// <summary>Every library Notcho ships, for Settings ▸ General ▸ Open source licenses, in the order shown.</summary>',
        'public static class OpenSourceLicenses',
        '{',
        '    /// <summary>The packages the app references (Shiny\'s first), then the pieces inside or beside them.</summary>',
        '    public static IReadOnlyList<OpenSourceLibrary> All { get; } =',
        '    [',
    ]
    for group, name, version, license, url, note, via in rows:
        lines.append(f'        new({cs(name)}, {cs(version)}, {cs(license)}, {cs(url)}, OpenSourceGroup.{group}, OpenSourceNote.{note}, {cs(via)}),')
    lines += ['    ];', '}', '']
    return '\n'.join(lines)


if __name__ == '__main__':
    text = generate()
    if '--check' in sys.argv:
        current = OUT.read_text() if OUT.exists() else ''
        print('up to date' if current == text else f'{OUT.relative_to(ROOT)} is out of date: run scripts/licenses.py')
        sys.exit(0 if current == text else 1)
    OUT.write_text(text)
    print(f'{OUT.relative_to(ROOT)}: {text.count("        new(")} libraries')
