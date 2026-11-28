#!/usr/bin/env python3
"""Build the NekoLib HTML reference from packaged assemblies with DocFX.

Every API page comes from the DLL and XML in the same package archive and
lib/<TFM> folder. The landing pages reuse the Data pilot's markup and the
DocFX pages reuse its Midnight Purple theme. Run from any directory:

    python docs/reference/build.py                      # whole family
    python docs/reference/build.py --only data          # one module
    python docs/reference/build.py --profile control    # pilot-equivalent Data control
"""
from __future__ import annotations

import argparse
import concurrent.futures
import datetime
import hashlib
import html
import json
import os
import re
import shutil
import subprocess
import sys
import zipfile
from html.parser import HTMLParser
from pathlib import Path

HERE = Path(__file__).resolve().parent
REPO = HERE.parent.parent
ARTIFACTS = REPO / 'artifacts'

# Lib folder preference used to pick a referenced assembly for each view.
FALLBACKS = {
    'net481': ['net481', 'net48', 'net472', 'net471', 'net47', 'net462', 'net461', 'netstandard2.0'],
    'net9.0': ['net9.0', 'net8.0', 'net7.0', 'net6.0', 'netstandard2.1', 'netstandard2.0'],
    'net9.0-windows': ['net9.0-windows7.0', 'net9.0-windows', 'net9.0', 'net8.0', 'net6.0', 'netstandard2.1', 'netstandard2.0'],
}
NUSPEC_GROUP = {'.NETFramework4.8.1': 'net481'}
KINDS = {'M:': 'Method', 'P:': 'Property', 'T:': 'Type', 'F:': 'Field', 'E:': 'Event', 'N:': 'Namespace'}
XREF_BASE = 'https://nekolib-reference.invalid/'
THEME_DEFAULT_OLD = "const theme = localStorage.getItem('theme') || 'auto'"
THEME_DEFAULT_NEW = ("if (!localStorage.getItem('theme')) localStorage.setItem('theme','dark');\n"
                     "        const theme = localStorage.getItem('theme') || 'dark'")
METADATA_LINE = re.compile(r'^\*\*[A-Za-z][A-Za-z ]*:\*\*')


def log(*parts):
    print(*parts, flush=True)


def sha256(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def write_text(path: Path, text: str):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, encoding='utf-8', newline='\n')


def read_text(path: Path) -> str:
    return path.read_text(encoding='utf-8-sig').replace('\r\n', '\n')


def repo_path(value: str) -> Path:
    path = Path(value)
    return path if path.is_absolute() else REPO / path


def safe_rmtree(path: Path):
    resolved = path.resolve()
    if ARTIFACTS.resolve() not in resolved.parents:
        raise SystemExit(f'Refusing to delete {resolved}: generated output must stay under {ARTIFACTS}')
    if resolved.exists():
        shutil.rmtree(resolved)


def git(*args) -> str:
    try:
        return subprocess.run(['git', '-C', str(REPO), *args], capture_output=True, text=True, check=True).stdout.strip()
    except (OSError, subprocess.CalledProcessError):
        return ''


# --------------------------------------------------------------------------- configuration

def load_profile(name_or_path: str) -> dict:
    path = Path(name_or_path)
    if not path.suffix:
        path = HERE / 'config' / f'{name_or_path}.json'
    elif not path.is_absolute():
        path = (Path.cwd() / path) if (Path.cwd() / path).exists() else HERE / 'config' / path
    data = json.loads(path.read_text(encoding='utf-8'))
    if 'extends' in data:
        base = load_profile(str(path.parent / data.pop('extends')))
        base.update(data)
        data = base
    return data


def load_modules(cfg: dict) -> list[dict]:
    data = json.loads((HERE / 'config' / cfg['modules']).read_text(encoding='utf-8'))
    return data['modules']


# --------------------------------------------------------------------------- package inputs

def dependency_section(nuspec: str) -> str:
    # <frameworkReferences> also uses <group targetFramework=...>; read <dependencies> only.
    match = re.search(r'<dependencies>(.*?)</dependencies>', nuspec, re.S)
    return match.group(1) if match else ''


def parse_dependencies(nuspec: str) -> dict:
    groups = {}
    for group in re.finditer(r'<group targetFramework="([^"]+)"\s*(/>|>(.*?)</group>)', dependency_section(nuspec), re.S):
        tfm = NUSPEC_GROUP.get(group.group(1), group.group(1))
        body = group.group(3) or ''
        groups[tfm] = [{'id': m.group(1), 'version': m.group(2)}
                       for m in re.finditer(r'<dependency id="([^"]+)" version="([^"]+)"', body)]
    return groups


def read_family(package_dir: Path, inputs: Path) -> dict:
    if not package_dir.is_dir():
        raise SystemExit(f'Package directory not found: {package_dir}\n'
                         'Pass --packages <folder with the NekoLib .nupkg files>.')
    family = {}
    for nupkg in sorted(package_dir.glob('*.nupkg')):
        data = nupkg.read_bytes()
        with zipfile.ZipFile(nupkg) as archive:
            nuspec_name = next(n for n in archive.namelist() if n.endswith('.nuspec') and '/' not in n)
            nuspec = archive.read(nuspec_name).decode('utf-8-sig')
            package_id = re.search(r'<id>([^<]+)</id>', nuspec).group(1)
            version = re.search(r'<version>([^<]+)</version>', nuspec).group(1)
            commit = re.search(r'<repository [^>]*commit="([0-9a-f]+)"', nuspec)
            libs, other = {}, []
            for name in archive.namelist():
                match = re.match(r'lib/([^/]+)/([^/]+)$', name)
                if match:
                    folder, file_name = match.groups()
                    content = archive.read(name)
                    target = inputs / package_id / folder / file_name
                    target.parent.mkdir(parents=True, exist_ok=True)
                    target.write_bytes(content)
                    libs.setdefault(folder, {})[file_name] = sha256(content)
                elif not name.startswith(('_rels/', 'package/')) and name != '[Content_Types].xml':
                    other.append(name)
        family[package_id] = {
            'id': package_id,
            'version': version,
            'commit': commit.group(1) if commit else None,
            'archive': nupkg.name,
            'sha256': sha256(data),
            'lib': libs,
            'files': sorted(other),
            'dependencies': parse_dependencies(nuspec),
        }
    if not family:
        raise SystemExit(f'No .nupkg files in {package_dir}')
    return family


def lib_folder_for(package: dict, tfm: str) -> str | None:
    for folder in FALLBACKS[tfm]:
        if folder in package['lib']:
            return folder
    return None


def global_packages() -> Path:
    return Path(os.environ.get('NUGET_PACKAGES') or Path.home() / '.nuget' / 'packages')


def external_assembly(dep_id: str, version: str, tfm: str) -> tuple[Path | None, str | None]:
    root = global_packages() / dep_id.lower() / version.lower() / 'lib'
    for folder in FALLBACKS[tfm]:
        candidate = root / folder
        if candidate.is_dir():
            dll = candidate / f'{dep_id}.dll'
            if dll.exists():
                return dll, folder
    return None, None


NUSPEC_PREFERENCE = {
    'net481': ['.NETFramework4.8.1', 'net481', '.NETFramework4.8', 'net48', '.NETFramework4.7.2', 'net472',
               '.NETFramework4.6.2', 'net462', '.NETFramework4.6.1', 'net461', '.NETStandard2.0', 'netstandard2.0'],
    'net9.0': ['net9.0', 'net8.0', 'net7.0', 'net6.0', '.NETStandard2.1', 'netstandard2.1',
               '.NETStandard2.0', 'netstandard2.0'],
}
NUSPEC_PREFERENCE['net9.0-windows'] = ['net9.0-windows7.0', 'net9.0-windows'] + NUSPEC_PREFERENCE['net9.0']


def external_closure(deps: list[dict], tfm: str) -> tuple[list[tuple[dict, Path, str]], list[str]]:
    """NuGet dependencies (transitively) that a view needs beside the documented assemblies."""
    queue, seen, found, missing = list(deps), set(), [], []
    while queue:
        dep = queue.pop(0)
        version = re.search(r'\d+(\.\d+)+', dep['version']).group()
        key = (dep['id'].lower(), version)
        if key in seen:
            continue
        seen.add(key)
        package_root = global_packages() / key[0] / version
        if not package_root.is_dir():
            missing.append(f"{dep['id']} {version}")
            continue
        dll, folder = external_assembly(dep['id'], version, tfm)
        if dll is not None:
            found.append(({'id': dep['id'], 'version': version}, dll, folder))
        nuspec = package_root / f'{key[0]}.nuspec'
        if nuspec.exists():
            text = dependency_section(nuspec.read_text(encoding='utf-8-sig'))
            groups = {g.group(1): g.group(3) or '' for g in
                      re.finditer(r'<group targetFramework="([^"]+)"\s*(/>|>(.*?)</group>)', text, re.S)}
            chosen = next((groups[name] for name in NUSPEC_PREFERENCE[tfm] if name in groups), '')
            queue += [{'id': m.group(1), 'version': m.group(2)}
                      for m in re.finditer(r'<dependency id="([^"]+)" version="([^"]+)"', chosen)]
    return found, missing


def framework_reference_dirs(tfm: str) -> list[Path]:
    """Reference assemblies for framework libraries DocFX does not load by default."""
    if tfm == 'net481':
        root = Path(os.environ.get('ProgramFiles(x86)', r'C:\Program Files (x86)')) / \
            'Reference Assemblies/Microsoft/Framework/.NETFramework/v4.8.1'
        return [root, root / 'Facades']
    if tfm == 'net9.0-windows':
        packs = Path(os.environ.get('DOTNET_ROOT', r'C:\Program Files\dotnet')) / 'packs/Microsoft.WindowsDesktop.App.Ref'
        versions = sorted((p for p in packs.glob('9.*') if (p / 'ref/net9.0').is_dir()),
                          key=lambda p: [int(x) for x in re.findall(r'\d+', p.name)])
        return [versions[-1] / 'ref/net9.0'] if versions else []
    return []


def dependency_closure(family: dict, package_ids: list[str], tfm: str) -> tuple[list[tuple[str, str]], list[dict]]:
    """Family assemblies and external packages needed to resolve the documented packages."""
    family_refs, external, seen = [], [], set(package_ids)
    queue = list(package_ids)
    while queue:
        package = family[queue.pop(0)]
        folder = lib_folder_for(package, tfm)
        group = package['dependencies'].get(folder) or package['dependencies'].get(tfm) or []
        for dep in group:
            if dep['id'] in seen:
                continue
            seen.add(dep['id'])
            if dep['id'] in family:
                dep_folder = lib_folder_for(family[dep['id']], tfm)
                family_refs.append((dep['id'], dep_folder))
                queue.append(dep['id'])
            else:
                external.append(dep)
    return family_refs, external


# --------------------------------------------------------------------------- markdown sources

def strip_metadata(text: str) -> str:
    """Remove the repository's **Field:** classification block from an article."""
    lines, out, in_header = text.split('\n'), [], True
    for line in lines:
        if in_header and (METADATA_LINE.match(line) or (not line.strip() and out and not out[-1].strip())):
            continue
        if in_header and line.strip() and not line.startswith('#') and not METADATA_LINE.match(line):
            in_header = False
        out.append(line)
    return '\n'.join(out)


def rewrite_links(text: str, source: Path, site_links: dict, repository: str, revision: str) -> str:
    """Point repository-relative links at a site article or at GitHub at the documented revision."""
    out, fence = [], False
    for line in text.split('\n'):
        if re.match(r'^\s*(`{3,}|~{3,})', line):
            fence = not fence
        if fence:
            out.append(line)
            continue

        def replace(match):
            target = match.group(1).strip()
            if re.match(r'^[a-zA-Z][a-zA-Z0-9+.-]*:', target) or target.startswith(('#', '/')):
                return match.group(0)
            path, sep, anchor = target.partition('#')
            resolved = (source.parent / path).resolve()
            try:
                relative = resolved.relative_to(REPO.resolve()).as_posix()
            except ValueError:
                raise SystemExit(f'{source}: link escapes the repository: {target}')
            if relative in site_links:
                return f']({site_links[relative]}{sep}{anchor})'
            if not resolved.exists():
                raise SystemExit(f'{source}: broken link {target}')
            return f']({repository}/blob/{revision}/{relative}{sep}{anchor})'

        out.append(re.sub(r'\]\(([^)\s]+)\)', replace, line))
    return '\n'.join(out)


def prepare_article(spec: dict, site_links: dict, cfg: dict, revision: str) -> str:
    source = repo_path(spec['source'])
    text = strip_metadata(read_text(source))
    if spec.get('title'):
        text = re.sub(r'^# .*$', '# ' + spec['title'], text, count=1, flags=re.M)
    for prefix in spec.get('dropParagraphsStartingWith', []):
        paragraphs = text.split('\n\n')
        text = '\n\n'.join(p for p in paragraphs if not p.startswith(prefix))
    text = re.sub(r'\n{3,}', '\n\n', text)
    return rewrite_links(text, source, site_links, cfg['repository'], revision)


def filter_targets(text: str, slug: str) -> str:
    """Keep <!-- targets: a b --> ... <!-- /targets --> blocks only in the listed views."""
    def keep(match):
        return match.group(2) if slug in match.group(1).split() else ''
    return re.sub(r'<!-- targets: ([^>]*?) -->\n(.*?)<!-- /targets -->\n?', keep, text, flags=re.S)


def prepare_content(path: Path, target: dict, site_links: dict, cfg: dict, revision: str) -> str:
    text = filter_targets(strip_metadata(read_text(path)), target['slug']).replace('{{target}}', target['label'])
    text = re.sub(r'\n{3,}', '\n\n', text)
    module_intro = (path.parent / 'index.md').relative_to(REPO).as_posix()
    return rewrite_links(text, path, {**site_links, module_intro: 'index.md'}, cfg['repository'], revision)


# --------------------------------------------------------------------------- DocFX projects

def module_site(cfg: dict, module: dict) -> Path:
    output = repo_path(cfg['output'])
    return output if cfg['layout'] == 'single' else output / module['id']


def target_packages(module: dict, target: dict) -> list[str]:
    return target.get('packages') or [p['id'] for p in module['packages']]


def package_anchor(package_id: str) -> str:
    return 'pkg-' + package_id.lower().replace('.', '-')


def write_topic_index(view: dict):
    """Only link to declarations emitted by DocFX for this package view."""
    topics = view['topics']
    available = set()
    for page in (view['path'] / 'api').glob('*.yml'):
        items = read_text(page).partition('\nreferences:')[0]
        available.update(re.findall(r'^- uid: (.+)$', items, re.M))
    lines = [f"# {view['title']} API reference", '', f"Browse by task for {view['targetLabel']}.", '']
    for package, groups in topics.items():
        lines += [f'<a id="{package_anchor(package)}"></a>', '']
        if len(topics) > 1:
            lines += [f'## {package}', '']
        heading = '###' if len(topics) > 1 else '##'
        count = 0
        for group in groups:
            members = [uid for uid in group['symbols'] if uid in available]
            if members:
                lines += [f"{heading} {group['title']}", '', group['description'], '',
                          ' · '.join(f'<xref:{uid}>' for uid in members), '']
                count += 1
        if not count:
            raise ValueError(f"No topic links for {package} on {view['tfm']}")
    api_toc = view['path'] / 'api/toc.yml'
    toc_text = read_text(api_toc)
    first_namespace = re.search(r'^- uid: (.+)$', toc_text, re.M)
    if first_namespace:
        lines += ['## Browse all namespaces', '',
                  f'Open <xref:{first_namespace[1]}> to explore the complete namespace tree for this framework.', '']
    write_text(view['path'] / 'reference.md', '\n'.join(lines))
    # A nested DocFX TOC opens its first item and supplies the sidebar for that page.
    write_text(api_toc, toc_text.replace('items:\n', 'items:\n- name: Browse by subject\n  href: ../reference.md\n', 1))


def docfx_config(module: dict, target: dict, files: list[str], references: list[str], output: str, footer: str,
                 overwrite: bool, content: list[str], noindex: bool, xref: list[str]) -> dict:
    metadata = {'src': [{'files': files}], 'dest': 'api', 'disableGitFeatures': True}
    if references:
        metadata['references'] = [{'files': references}]
    title = f"{module['title']} · {target['label']}"
    build = {
        'content': [{'files': ['api/**.yml', 'toc.yml', *content]}],
        'template': ['default', 'modern', 'theme'],
        'output': output,
        'globalMetadata': {
            '_appTitle': title,
            '_appName': title,
            '_enableSearch': True,
            '_disableContribution': True,
            '_lang': 'en',
            '_appFooter': footer,
            '_noindex': noindex,
            '_appLogoPath': 'assets/neko-purple-light.png',
            '_appFaviconPath': 'assets/neko-purple-light.png',
        },
    }
    if xref:
        build['xref'] = xref
    if not noindex:
        # DocFX reads _noindex as "leave this page out of the site search index" (meta searchOption=noindex).
        del build['globalMetadata']['_noindex']
    if overwrite:
        build['overwrite'] = [{'files': ['supplements/*.md']}]
    build['resource'] = [{'files': ['assets/neko-purple-light.png']}]
    return {'metadata': [metadata], 'build': build} if files else {'build': build}


def theme_css() -> str:
    return read_text(REPO / 'docs/assets/midnight-purple.css') + read_text(HERE / 'theme/docfx-overrides.css')


def prepare_view(cfg: dict, module: dict, target: dict, family: dict, inputs: Path, work: Path,
                 revision: str, site_links: dict) -> dict:
    view = work / module['id'] / target['slug']
    safe_rmtree(view)
    (view / 'input').mkdir(parents=True)
    files, references, missing, used = [], [], [], []
    package_ids = target_packages(module, target) if module.get('api', True) else []
    for package_id in package_ids:
        package = family[package_id]
        folder = lib_folder_for(package, target['tfm'])
        if folder is None:
            raise SystemExit(f'{package_id} has no lib folder for {target["tfm"]}')
        for name in package['lib'][folder]:
            shutil.copy2(inputs / package_id / folder / name, view / 'input' / name)
        files.append(f'input/{package_id}.dll')
        used.append({'package': package_id, 'folder': folder,
                     'dll': package['lib'][folder].get(f'{package_id}.dll'),
                     'xml': package['lib'][folder].get(f'{package_id}.xml')})
    if package_ids:
        # DocFX resolves references from the input assembly's folder. An explicit "references"
        # list replaces its default framework set, so dependencies sit beside the inputs instead.
        family_refs, external = dependency_closure(family, package_ids, target['tfm'])
        for package_id, folder in family_refs:
            for name in family[package_id]['lib'][folder]:
                shutil.copy2(inputs / package_id / folder / name, view / 'input' / name)
            used.append({'package': package_id, 'folder': folder, 'reference': True,
                         'dll': family[package_id]['lib'][folder].get(f'{package_id}.dll')})
        found, missing = external_closure(external, target['tfm'])
        for dep, dll, folder in found:
            shutil.copy2(dll, view / 'input' / dll.name)
            if dll.with_suffix('.xml').exists():
                shutil.copy2(dll.with_suffix('.xml'), view / 'input' / dll.with_suffix('.xml').name)
            used.append({'package': dep['id'], 'version': dep['version'], 'folder': folder, 'reference': True,
                         'dll': sha256(dll.read_bytes())})

    content_dir = HERE / module['content']
    toc = ['- name: Getting started', '  href: index.md']
    content = ['index.md']
    write_text(view / 'index.md', prepare_content(content_dir / 'index.md', target, site_links, cfg, revision))
    for article in module.get('articles', []):
        if article.get('source'):
            text = prepare_article(article, site_links, cfg, revision)
        else:
            text = prepare_content(content_dir / article['file'], target, site_links, cfg, revision)
        write_text(view / article['file'], text)
        toc += [f"- name: {article['toc']}", f"  href: {article['file']}"]
        content.append(article['file'])
    topic_index = cfg['layout'] == 'family'
    if topic_index:
        content.append('reference.md')
        if package_ids:
            toc += ['- name: API reference', '  href: api/']
        else:
            write_text(view / 'reference.md', prepare_content(content_dir / 'reference.md', target, site_links, cfg, revision))
            toc += ['- name: Deployment reference', '  href: reference.md']
    elif package_ids:
        toc += ['- name: API reference', '  href: api/']
    write_text(view / 'toc.yml', '\n'.join(toc) + '\n')

    for supplement in module.get('supplements', []):
        note = re.search(supplement['pattern'], read_text(repo_path(supplement['source']))).group()
        write_text(view / 'supplements' / supplement['file'],
                   f"---\nuid: {supplement['uid']}\n{supplement['property']}: *content\n---\n\n{note}\n")

    css = theme_css()
    if topic_index and package_ids:
        css += read_text(HERE / 'theme/api-status.css')
    write_text(view / 'theme/public/main.css', css)
    (view / 'assets').mkdir()
    shutil.copy2(REPO / 'docs/assets/neko-purple-light.png', view / 'assets/neko-purple-light.png')

    output = module_site(cfg, module) / target['slug']
    commit = next((family[p]['commit'] for p in package_ids if family[p].get('commit')), None) \
        or next(iter(family.values())).get('commit') or 'unknown'
    footer = cfg['appFooter'].format(title=module['title'], commit=commit[:7])
    config = docfx_config(module, target, files, references, os.path.relpath(output, view).replace('\\', '/'),
                          footer, bool(module.get('supplements')), content, bool(cfg.get('noindex')),
                          [f'xref-{slug}.yml' for slug in target.get('xrefFrom', [])])
    write_text(view / 'docfx.json', json.dumps(config, indent=2))
    return {'module': module['id'], 'target': target['slug'], 'tfm': target['tfm'], 'path': view,
            'after': [f"{module['id']}/{slug}" for slug in target.get('xrefFrom', [])],
            'xrefSources': [(slug, module_site(cfg, module) / slug / 'xrefmap.yml',
                             XREF_BASE + (module_site(cfg, module) / slug).relative_to(repo_path(cfg['output'])).as_posix() + '/')
                            for slug in target.get('xrefFrom', [])],
            'output': output, 'inputs': used, 'missingReferences': missing, 'api': bool(package_ids),
            'topics': {pkg: cfg['topics'][pkg] for pkg in package_ids} if topic_index else {},
            'title': module['title'], 'targetLabel': target['label']}


def run(docfx: str, args: list[str], cwd: Path) -> tuple[int, str]:
    proc = subprocess.run([docfx, *args], cwd=cwd, capture_output=True, text=True, encoding='utf-8', errors='replace')
    return proc.returncode, proc.stdout + proc.stderr


def build_view(docfx: str, view: dict) -> dict:
    safe_rmtree(view['output'])
    for slug, source, base in view.get('xrefSources', []):
        # A sibling view's map, anchored at a sentinel base that post-processing makes relative.
        text = source.read_text(encoding='utf-8-sig')
        text = text.replace('### YamlMime:XRefMap\n', f'### YamlMime:XRefMap\nbaseUrl: {base}\n', 1)
        write_text(view['path'] / f'xref-{slug}.yml', text)
    logs = []
    view['frameworkReferences'], view['unresolved'] = [], []
    if view['api']:
        for _ in range(4):
            code, out = run(docfx, ['metadata', 'docfx.json'], view['path'])
            unresolved = sorted(set(re.findall(r'Unable to resolve assembly reference ([^,\s]+),', out)))
            copied = []
            for name in unresolved:
                for folder in framework_reference_dirs(view['tfm']):
                    candidate = folder / f'{name}.dll'
                    if candidate.exists():
                        shutil.copy2(candidate, view['path'] / 'input' / candidate.name)
                        copied.append(name)
                        break
            view['frameworkReferences'] += copied
            if not copied:
                break
        logs.append(out)
        view['unresolved'] = unresolved
        if code:
            raise RuntimeError(f"docfx metadata failed for {view['module']}/{view['target']}:\n{out[-4000:]}")
        if view['topics']:
            write_topic_index(view)
    code, out = run(docfx, ['build', 'docfx.json', '--warningsAsErrors'], view['path'])
    logs.append(out)
    write_text(view['path'] / 'docfx.log', '\n'.join(logs))
    if code:
        raise RuntimeError(f"docfx build failed for {view['module']}/{view['target']}:\n{out[-4000:]}")
    warnings = [line.strip() for text in logs for line in text.splitlines() if 'warning' in line.lower()
                and not re.search(r'\b0 warning', line)]
    view['warnings'] = warnings
    return view


# --------------------------------------------------------------------------- post-processing

class Anchors(HTMLParser):
    def __init__(self):
        super().__init__()
        self.items = set()

    def handle_starttag(self, tag, attrs):
        for key, value in attrs:
            if key == 'id':
                self.items.add(value)


def yaml_scalar(text: str) -> str:
    if text.startswith("'") and text.endswith("'"):
        return text[1:-1].replace("''", "'")
    if text.startswith('"') and text.endswith('"'):
        return json.loads(text)
    return text


def postprocess_view(cfg: dict, module: dict, view: dict):
    landing = module_site(cfg, module)
    site_root = repo_path(cfg['output'])
    for page in view['output'].rglob('*.html'):
        text = page.read_text(encoding='utf-8-sig')
        new = text.replace(THEME_DEFAULT_OLD, THEME_DEFAULT_NEW)
        new = new.replace(XREF_BASE, '../' * (len(page.relative_to(site_root).parts) - 1))
        relative = '../' * (len(page.relative_to(landing).parts) - 1) + 'index.html'
        new = re.sub(r'(<a class="navbar-brand" href=")[^"]*(")', lambda m: m[1] + relative + m[2], new, count=1)
        if new != text:
            page.write_text(new, encoding='utf-8')
    for junk in list(view['output'].rglob('*.map')) + [view['output'] / 'manifest.json']:
        if junk.exists():
            junk.unlink()


def catalog_for(module: dict, views: list[dict]) -> list[dict]:
    symbols = {}
    for view in views:
        if not view['api']:
            continue
        base, slug = view['output'], view['target']
        fragments = {}
        for page in (base / 'api').glob('*.html'):
            parser = Anchors()
            parser.feed(page.read_text(encoding='utf-8-sig'))
            fragments[page.name] = parser.items
        blocks = (base / 'xrefmap.yml').read_text(encoding='utf-8-sig').split('\n- uid: ')[1:]
        for block in blocks:
            uid = block.splitlines()[0]
            values = {k: yaml_scalar(v) for k, v in re.findall(r'^  (href|nameWithType|name|commentId): (.*)$', block, re.M)}
            kind = values.get('commentId', '')[:2]
            if kind not in KINDS:
                continue
            href = values['href']
            page, sep, anchor = href.partition('#')
            if not (base / page).is_file() or (sep and anchor not in fragments[Path(page).name]):
                raise SystemExit(f'{module["id"]}/{slug}: {uid} links to a missing page or anchor: {href}')
            symbol = symbols.setdefault(uid, {'name': values.get('nameWithType') or values['name'],
                                              'kind': KINDS[kind], 'paths': {}})
            symbol['paths'][slug] = f'{slug}/{href}'
            symbol['group'] = page.split('/')[-1][:-5]
    rows = sorted(symbols.values(), key=lambda value: value['name'].lower())
    for check in module.get('checks', []):
        hits = [row for row in rows if check['nameContains'] in row['name']]
        if not hits:
            raise SystemExit(f"{module['id']}: no entry contains {check['nameContains']!r}")
        for row in hits:
            if set(row['paths']) - set(check['onlyTargets']):
                raise SystemExit(f"{module['id']}: {row['name']} appears outside {check['onlyTargets']}")
    return rows, symbols


def js_list(values: list[str]) -> str:
    return '[' + ','.join("'" + v.replace('\\', '\\\\').replace("'", "\\'") + "'" for v in values) + ']'


def esc(text: str) -> str:
    return html.escape(text, quote=False)


def contract_url(cfg: dict, module: dict, revision: str) -> str:
    return f"{cfg['repository']}/blob/{revision}/{module['contract']}"


def render_landing(cfg: dict, module: dict, views: list[dict], rows: list[dict], symbols: dict, revision: str,
                   family: dict):
    template = read_text(HERE / 'templates/module-home.html')
    single = cfg['layout'] == 'single'
    assets = 'assets/' if single else '../assets/'
    brand = f'<img src="{assets}neko-purple-light.png" alt="" width="31" height="32"><strong>NekoLib</strong>'
    if not single:
        brand = f'<a class="home" href="../index.html">{brand}</a>'
    targets = module['targets']
    api_targets = [t for t in targets if any(v['api'] and v['target'] == t['slug'] for v in views)]
    page_links = []
    common_names, common_links = [], []
    for uid in module.get('commonTypes', []):
        if uid not in symbols:
            raise SystemExit(f"{module['id']}: common type {uid} is not in the generated catalog")
        symbol = symbols[uid]
        own = [t['slug'] for t in api_targets if t['slug'] in symbol['paths']]
        first = symbol['paths'][own[0]]
        extra = '' if len(own) == len(api_targets) else f' data-targets="{" ".join(own)}"'
        common_links.append(f'<a data-sync{extra} href="{first}">{esc(symbol["name"])}</a>')
        common_names.append(symbol['name'])
    if api_targets:
        page_links.append('<a href="#symbols">API index</a>')
        options = ''.join(f'<option value="{t["slug"]}" data-example="{html.escape(t.get("placeholder", module["placeholder"]), quote=True)}">{esc(t["label"])}</option>'
                          for t in api_targets)
        noscript_links = []
        for target in api_targets:
            page = target.get('noscriptPage', module.get('noscriptPage')) if single else 'reference.html'
            noscript_links.append(f'<a href="{target["slug"]}/{page}">{esc(target["noscript"])}</a>')
        noscript = ' · '.join(noscript_links)
        symbols_html = read_text(HERE / 'templates/symbols-section.html').strip()
        symbols_html = (symbols_html.replace('{{PLACEHOLDER}}', esc(module['placeholder']))
                        .replace('{{FRAMEWORK_OPTIONS}}', options).replace('{{NOSCRIPT_LINKS}}', noscript))
    else:
        symbols_html = ''
    page_links.append('<a href="#guides">Guides</a>')
    guides = []
    first_slug = targets[0]['slug']
    if not single:
        title = 'API reference by subject' if api_targets else 'Deployment reference'
        description = 'Find types and members by task.' if api_targets else 'Browse installation, payload selection and version compatibility.'
        guides.append(f'<div class="guide"><a href="{first_slug}/reference.html" data-sync>{title}</a><p>{description}</p></div>')
    for guide in module.get('guides', []):
        if cfg['profile'] not in guide.get('profiles', [cfg['profile']]):
            continue
        if guide.get('contract'):
            anchor = '#' + guide['anchor'] if guide.get('anchor') else ''
            guides.append(f'<div class="guide"><a href="{contract_url(cfg, module, revision)}{anchor}">{esc(guide["title"])}</a>'
                          f'<p>{esc(guide["text"])}</p></div>')
        elif guide.get('url'):
            guides.append(f'<div class="guide"><a href="{guide["url"]}">{esc(guide["title"])}</a>'
                          f'<p>{esc(guide["text"])}</p></div>')
        else:
            guides.append(f'<div class="guide"><a href="{first_slug}/{guide["href"]}" data-sync>{esc(guide["title"])}</a>'
                          f'<p>{esc(guide["text"])}</p></div>')
    extra_sections = ''
    if len(module['packages']) > 1 or module.get('packageSection'):
        rows_html = []
        for package in module['packages']:
            pkg = family[package['id']]
            tfms = ', '.join(t['tfm'] for t in targets if package['id'] in target_packages(module, t)) \
                if module.get('api', True) else ', '.join(package.get('tfms', []))
            supported = [t['slug'] for t in api_targets if package['id'] in target_packages(module, t)]
            if supported:
                destination = f"{supported[0]}/reference.html#{package_anchor(package['id'])}"
                link = (f'<a href="{destination}" data-sync data-targets="{" ".join(supported)}">{esc(package["id"])}</a>'
                        '<span data-fallback hidden></span>')
            else:
                link = f'<strong>{esc(package["id"])}</strong>'
            payload = sorted({f.rsplit('/', 1)[0] + '/' for f in pkg['files'] if f.startswith(('tools/', 'build/'))})
            detail = f' Payload: {", ".join(payload)}.' if payload and not pkg['lib'] else ''
            rows_html.append(f'<div class="guide">{link}<p>{esc(package["description"])} '
                             f'Version {esc(pkg["version"])} · {esc(tfms)}.{esc(detail)}</p></div>')
        extra_sections = '<section id="packages"><h2>Packages</h2>' + ''.join(rows_html) + '</section>'
        page_links.append('<a href="#packages">Packages</a>')
    catalog = json.dumps(rows, ensure_ascii=True, separators=(',', ':')).replace('<', chr(92) + 'u003c')  # keep '</script>' out of the embedded JSON
    prefix = '/' + '|'.join('^' + t['slug'] + r'\/' for t in targets) + '/'
    common_block = ('<h2>Common types</h2>' + ''.join(common_links)) if common_links else ''
    values = {
        'TITLE': esc(module['title']), 'SUMMARY': esc(module['summary']), 'ASSETS': assets, 'BRAND': brand,
        'RELEASE_LABEL': esc(cfg['releaseLabel']), 'PAGE_LINKS': ''.join(page_links), 'COMMON_BLOCK': common_block,
        'SYMBOLS_SECTION': symbols_html, 'GUIDES': ''.join(guides), 'EXTRA_SECTIONS': extra_sections,
        'COMMON_NAMES': js_list(common_names), 'TARGET_PREFIX_RE': prefix, 'CATALOG_JSON': catalog,
    }
    page = template
    for key, value in values.items():
        page = page.replace('{{' + key + '}}', value)
    if not api_targets:
        page = re.sub(r'<script type="application/json" id="catalog">.*?</script>\n<script>.*?</script>', '',
                      page, flags=re.S)
    leftover = re.findall(r'\{\{[A-Z_]+\}\}', page)
    if leftover:
        raise SystemExit(f'{module["id"]}: unfilled template fields {leftover}')
    write_text(module_site(cfg, module) / 'index.html', page)


def render_family(cfg: dict, modules: list[dict], family: dict, provenance: dict):
    template = read_text(HERE / 'templates/family-home.html')
    module_rows, package_rows = [], []
    for module in modules:
        module_rows.append(f'<div class="guide"><a href="{module["id"]}/index.html">{esc(module["title"])}</a>'
                           f'<p>{esc(module["summary"])}</p></div>')
        for package in module['packages']:
            pkg = family[package['id']]
            folders = ', '.join(sorted(pkg['lib'])) if pkg['lib'] else ', '.join(
                sorted({f.split('/')[1] for f in pkg['files'] if f.startswith('tools/')}))
            package_rows.append(f'<li><a href="{module["id"]}/index.html">{esc(package["id"])}</a>'
                                f'<span>{esc(folders)}</span></li>')
    commits = sorted({p['commit'][:7] for p in family.values() if p.get('commit')})
    values = {
        'RELEASE_LABEL': esc(cfg['releaseLabel']),
        'MODULE_COUNT': str(len(modules)),
        'MODULE_ROWS': ''.join(module_rows),
        'PACKAGE_ROWS': ''.join(package_rows),
        'PACKAGE_COUNT': str(sum(len(m['packages']) for m in modules)),
        'VERSION': esc(cfg['version']),
        'COMMITS': esc(', '.join(commits) or 'unknown'),
        'DOCS_REVISION': esc(provenance['documentation']['revision'] + (' with uncommitted changes'
                                                                        if provenance['documentation']['dirty'] else '')),
        'RELEASE_NOTES': f"{cfg['repository']}/blob/{provenance['documentation']['revision']}/docs/release-notes-2.0.0.md",
    }
    page = template
    for key, value in values.items():
        page = page.replace('{{' + key + '}}', value)
    leftover = re.findall(r'\{\{[A-Z_]+\}\}', page)
    if leftover:
        raise SystemExit(f'family index: unfilled template fields {leftover}')
    write_text(repo_path(cfg['output']) / 'index.html', page)


# --------------------------------------------------------------------------- public API comparison

def compare_public_api(cfg: dict, family: dict, inputs: Path, work: Path, modules: list[dict]) -> list[dict]:
    tool_root = REPO / 'src/Tools/NekoLib.PublicApiTool/bin/Release'
    runners = {'net481': tool_root / 'net481/NekoLib.PublicApiTool.exe',
               'modern': tool_root / 'net9.0-windows/NekoLib.PublicApiTool.exe'}
    if not all(path.exists() for path in runners.values()):
        return [{'status': 'skipped', 'reason': f'PublicApiTool binaries not found under {tool_root}'}]
    results = []
    baseline_root = repo_path(cfg['publicApiBaselines'])
    wanted = {p['id'] for m in modules if m.get('api', True) for p in m['packages']}
    for package_id in sorted(wanted):
        package = family[package_id]
        for folder in sorted(package['lib']):
            tfm = 'net9.0-windows' if folder.startswith('net9.0-windows') else folder
            stage = work / 'public-api' / package_id / folder
            safe_rmtree(stage)
            stage.mkdir(parents=True)
            for name in package['lib'][folder]:
                shutil.copy2(inputs / package_id / folder / name, stage / name)
            family_refs, external = dependency_closure(family, [package_id], tfm)
            for dep_id, dep_folder in family_refs:
                for name in family[dep_id]['lib'][dep_folder]:
                    shutil.copy2(inputs / dep_id / dep_folder / name, stage / name)
            for _, dll, _ in external_closure(external, tfm)[0]:
                shutil.copy2(dll, stage / dll.name)
            received = stage / 'received.txt'
            runner = runners['net481' if folder == 'net481' else 'modern']
            proc = subprocess.run([str(runner), str(stage / f'{package_id}.dll'), str(received)],
                                  capture_output=True, text=True)
            baseline = baseline_root / package_id / f'{tfm}.approved.txt'
            entry = {'package': package_id, 'folder': folder, 'baseline': baseline.relative_to(REPO).as_posix()}
            if proc.returncode or not received.exists():
                entry.update(status='error', detail=(proc.stdout + proc.stderr)[-800:])
            elif not baseline.exists():
                entry.update(status='no-baseline')
            else:
                actual = received.read_text(encoding='utf-8').replace('\r\n', '\n')
                expected = baseline.read_text(encoding='utf-8').replace('\r\n', '\n')
                if actual == expected:
                    entry['status'] = 'match'
                else:
                    a, e = set(actual.split('\n')), set(expected.split('\n'))
                    entry.update(status='mismatch',
                                 onlyInPackage=sorted(x.strip() for x in a - e if x.strip()),
                                 onlyInBaseline=sorted(x.strip() for x in e - a if x.strip()))
            results.append(entry)
    return results


# --------------------------------------------------------------------------- entry point

def find_docfx(explicit: str | None, version: str) -> str:
    candidates = [explicit, os.environ.get('NEKOLIB_DOCFX'),
                  str(ARTIFACTS / 'docs/reference/_tools/docfx.exe'),
                  str(Path(os.environ.get('TEMP', '')) / 'nekolib-docfx-preview-tools/docfx.exe'),
                  shutil.which('docfx')]
    for candidate in candidates:
        if candidate and Path(candidate).exists():
            out = subprocess.run([candidate, '--version'], capture_output=True, text=True).stdout.strip()
            if out.startswith(version):
                return candidate
            log(f'Skipping {candidate}: version {out or "unknown"} is not {version}')
    raise SystemExit(f'DocFX {version} not found. Install it with:\n'
                     f'  dotnet tool install docfx --version {version} --tool-path artifacts/docs/reference/_tools\n'
                     'or pass --docfx <path to docfx.exe>.')


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('--profile', default='site', help='config profile in docs/reference/config (site or control)')
    parser.add_argument('--packages', help='folder containing the NekoLib .nupkg files')
    parser.add_argument('--only', nargs='*', help='module ids to build (default: all, or the profile list)')
    parser.add_argument('--docfx', help='path to docfx.exe 2.81.0')
    parser.add_argument('--jobs', type=int, default=4)
    parser.add_argument('--skip-api-check', action='store_true')
    args = parser.parse_args()

    cfg = load_profile(args.profile)
    cfg['topics'] = json.loads(read_text(HERE / 'config/topics.json'))
    if args.packages:
        cfg['packageDirectory'] = args.packages
    modules = load_modules(cfg)
    only = args.only or cfg.get('only')
    if only:
        unknown = set(only) - {m['id'] for m in modules}
        if unknown:
            raise SystemExit(f'Unknown module ids: {sorted(unknown)}')
        selected = [m for m in modules if m['id'] in only]
    else:
        selected = modules
    if cfg['layout'] == 'single' and len(selected) != 1:
        raise SystemExit('The single layout builds exactly one module.')

    docfx = find_docfx(args.docfx, cfg['docfxVersion'])
    output, work = repo_path(cfg['output']), repo_path(cfg['work'])
    inputs = work / 'inputs'
    started = datetime.datetime.now(datetime.timezone.utc)
    log(f'DocFX: {docfx}')
    log(f'Packages: {repo_path(cfg["packageDirectory"])}')
    safe_rmtree(inputs)
    family = read_family(repo_path(cfg['packageDirectory']), inputs)
    versions = {p['version'] for p in family.values()}
    if versions != {cfg['version']}:
        raise SystemExit(f'Expected every package at {cfg["version"]}, found {sorted(versions)}')

    revision = git('rev-parse', '--short', 'HEAD') or 'master'
    dirty = bool(git('status', '--porcelain', '--', 'docs', 'src'))
    site_links = {}
    for module in selected:
        for article in module.get('articles', []):
            if article.get('source'):
                prefix = '' if cfg['layout'] == 'single' else ''
                site_links[article['source']] = prefix + article['file']

    if only and cfg['layout'] == 'family':
        for module in selected:
            safe_rmtree(output / module['id'])
    else:
        safe_rmtree(output)
    output.mkdir(parents=True, exist_ok=True)
    (output / 'assets').mkdir(exist_ok=True)
    for name in ['midnight-purple.css', 'neko-purple-light.png']:
        shutil.copy2(REPO / 'docs/assets' / name, output / 'assets' / name)

    views = [prepare_view(cfg, module, target, family, inputs, work, revision, site_links)
             for module in selected for target in module['targets']]
    log(f'Building {len(views)} DocFX view(s) with {args.jobs} worker(s)...')
    for wave in ([v for v in views if not v['after']], [v for v in views if v['after']]):
        with concurrent.futures.ThreadPoolExecutor(max_workers=args.jobs) as pool:
            futures = {pool.submit(build_view, docfx, view): view for view in wave}
            for future in concurrent.futures.as_completed(futures):
                view = future.result()
                log(f"  {view['module']}/{view['target']}: ok"
                    + (f" ({len(view['warnings'])} warning line(s))" if view['warnings'] else ''))

    catalogs = {}
    for module in selected:
        module_views = [v for v in views if v['module'] == module['id']]
        for view in module_views:
            postprocess_view(cfg, module, view)
        rows, symbols = catalog_for(module, module_views) if any(v['api'] for v in module_views) else ([], {})
        render_landing(cfg, module, module_views, rows, symbols, revision, family)
        catalogs[module['id']] = {slug: sum(slug in r['paths'] for r in rows) for slug in [t['slug'] for t in module['targets']]}
        log(f"  {module['id']}: {len(rows)} catalog entries {catalogs[module['id']]}")

    api = [] if args.skip_api_check else compare_public_api(cfg, family, inputs, work, selected)
    provenance = {
        'generated': started.isoformat(timespec='seconds'),
        'profile': cfg['profile'],
        'label': cfg['releaseLabel'],
        'docfx': {'path': docfx, 'version': cfg['docfxVersion']},
        'packageDirectory': repo_path(cfg['packageDirectory']).relative_to(REPO).as_posix()
        if REPO in repo_path(cfg['packageDirectory']).resolve().parents else str(repo_path(cfg['packageDirectory'])),
        'documentation': {'revision': revision, 'dirty': dirty, 'commit': git('rev-parse', 'HEAD')},
        'packages': family,
        'views': [{k: v for k, v in view.items() if k not in ('path', 'output', 'topics', 'title', 'targetLabel')} for view in views],
        'catalog': catalogs,
        'publicApi': api,
    }
    if cfg['layout'] == 'family':
        render_family(cfg, [m for m in modules if (output / m['id'] / 'index.html').exists()], family, provenance)
    write_text(output / 'provenance.json', json.dumps(provenance, indent=2, default=str))

    mismatches = [r for r in api if r.get('status') not in ('match', None)]
    log(f'Public API: {sum(r.get("status") == "match" for r in api)} match, {len(mismatches)} other')
    for r in mismatches:
        log(f"  {r.get('package')} {r.get('folder')}: {r.get('status')}"
            + (f" (+{len(r.get('onlyInPackage', []))} / -{len(r.get('onlyInBaseline', []))})" if r.get('status') == 'mismatch' else '')
            + (f" {r.get('reason', '')}" if r.get('reason') else ''))
    missing = sorted({m for v in views for m in v['missingReferences']})
    if missing:
        log('NuGet dependencies not in the global packages folder: ' + ', '.join(missing))
    for view in views:
        if view.get('unresolved') or view.get('frameworkReferences'):
            log(f"  {view['module']}/{view['target']}: framework references {view.get('frameworkReferences')}; "
                f"unresolved {view.get('unresolved')}")
    log(f'Site: {output / "index.html"}')


if __name__ == '__main__':
    sys.exit(main())
