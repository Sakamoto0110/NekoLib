#!/usr/bin/env python3
"""Check the generated NekoLib reference in a headless browser.

    python docs/reference/verify.py --phase data   # Data control + release vs. the pilot
    python docs/reference/verify.py                # everything, including all modules and links

The visual baseline is the rendered Data pilot. By default that is the
extracted handoff kit (artifacts/docs/handoff/kit/pilot/rendered-site) or the
original artifacts/data-reference-preview/site. Results go to
artifacts/docs/reference/_qa/.
"""
from __future__ import annotations

import argparse
import difflib
import functools
import json
import re
import shutil
import sys
import threading
import time
from html.parser import HTMLParser
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import unquote, urlsplit

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent / 'tools'))
from cdp import Chrome  # noqa: E402

HERE = Path(__file__).resolve().parent
REPO = HERE.parent.parent
SIZES = {'desktop': (1180, 800, False), 'mobile': (390, 844, True)}
LANDING_SELECTORS = ['body', 'header', 'header .wrap', 'header img', 'header strong', 'header span', 'header small',
                     'aside', 'aside h2', 'aside a', '.intro h1', '.intro p', '#symbols h2', 'label', '#query',
                     '#framework', '#status', '#results li', '#results a', '#results span', '.guide', '.guide a',
                     '.guide p', 'footer', 'footer a']
API_SELECTORS = ['body', 'body>header', '.navbar-brand', '#logo', '#search-query', 'nav.toc', '#toc a', 'article h1',
                 'article h2', 'article h3', 'article p', 'article a.xref', 'article pre', 'article pre code',
                 'article code', '.hljs-keyword', '#affix a', 'footer']
PROPERTIES = ['color', 'background-color', 'font-family', 'font-size', 'font-weight', 'line-height', 'letter-spacing',
              'margin-top', 'margin-bottom', 'padding-top', 'padding-right', 'padding-bottom', 'padding-left',
              'border-top-color', 'border-bottom-color', 'border-left-color', 'border-radius', 'display', 'gap',
              'text-decoration-line', 'width', 'height', 'position', 'max-width', 'outline-color']


class Quiet(SimpleHTTPRequestHandler):
    extensions_map = {**SimpleHTTPRequestHandler.extensions_map, '.js': 'text/javascript', '.mjs': 'text/javascript',
                      '.json': 'application/json', '.css': 'text/css', '.svg': 'image/svg+xml'}

    def log_message(self, *args):
        pass


class QuietServer(ThreadingHTTPServer):
    def handle_error(self, request, client_address):
        pass  # the browser drops keep-alive sockets between pages


def serve(root: Path) -> tuple[ThreadingHTTPServer, str]:
    server = QuietServer(('127.0.0.1', 0), functools.partial(Quiet, directory=str(root)))
    threading.Thread(target=server.serve_forever, daemon=True).start()
    return server, f'http://127.0.0.1:{server.server_port}'


STYLE_JS = '''(()=>{const props=%s,out={};for(const sel of %s){const el=document.querySelector(sel);if(!el){out[sel]=null;continue}
const cs=getComputedStyle(el),r=el.getBoundingClientRect(),v={};for(const p of props)v[p]=cs.getPropertyValue(p);
v['rect']=[Math.round(r.x),Math.round(r.y),Math.round(r.width),Math.round(r.height)].join(',');out[sel]=v}return out})()'''


def styles(browser: Chrome, selectors: list[str]) -> dict:
    return browser.eval(STYLE_JS % (json.dumps(PROPERTIES), json.dumps(selectors)))


def pixel_diff(a: Path, b: Path, out: Path) -> dict:
    from PIL import Image, ImageChops
    one, two = Image.open(a).convert('RGB'), Image.open(b).convert('RGB')
    result = {'sizeA': one.size, 'sizeB': two.size}
    if one.size != two.size:
        width, height = max(one.width, two.width), max(one.height, two.height)
        canvas_a, canvas_b = Image.new('RGB', (width, height)), Image.new('RGB', (width, height))
        canvas_a.paste(one)
        canvas_b.paste(two)
        one, two = canvas_a, canvas_b
    delta = ImageChops.difference(one, two)
    mask = delta.convert('L').point(lambda v: 255 if v else 0)
    changed = mask.histogram()[255]
    result.update(changedPixels=changed, totalPixels=one.width * one.height, bbox=mask.getbbox())
    if changed:
        overlay = two.copy()
        overlay.paste((255, 0, 80), mask=mask)
        out.parent.mkdir(parents=True, exist_ok=True)
        overlay.save(out)
        result['diffImage'] = out.relative_to(REPO).as_posix()
    return result


def style_diff(a: dict, b: dict) -> list[str]:
    out = []
    for sel, values in a.items():
        other = b.get(sel)
        if values is None or other is None:
            if (values is None) != (other is None):
                out.append(f'{sel}: present in only one page')
            continue
        for prop, value in values.items():
            if other.get(prop) != value:
                out.append(f'{sel} {prop}: {value} -> {other.get(prop)}')
    return out


def text_diff(a: str, b: str) -> list[str]:
    return [line for line in difflib.unified_diff(a.splitlines(), b.splitlines(), lineterm='', n=0)
            if not line.startswith(('---', '+++', '@@'))]


LANDING_READY = "document.querySelectorAll('#results li').length>0 && document.querySelector('header img').complete"
API_READY = ("document.querySelector('#logo')?.complete && document.querySelectorAll('#toc a').length>0 "
             "&& document.querySelector('article')")


class Report:
    def __init__(self):
        self.checks, self.failures = [], []

    def ok(self, name, detail=None):
        self.checks.append({'check': name, 'status': 'pass', 'detail': detail})
        print(f'  PASS {name}' + (f' - {detail}' if detail else ''), flush=True)

    def fail(self, name, detail):
        self.checks.append({'check': name, 'status': 'fail', 'detail': detail})
        self.failures.append(name)
        print(f'  FAIL {name} - {detail}', flush=True)

    def run(self, name, fn):
        try:
            detail = fn()
            self.ok(name, detail)
        except Exception as error:  # noqa: BLE001 - report every failed check and continue
            self.fail(name, f'{type(error).__name__}: {error}'[:1500])


def visual_compare(browser: Chrome, sites: dict, pages: list[dict], qa: Path, report: Report) -> list[dict]:
    results = []
    for page in pages:
        for size_name, (width, height, mobile) in SIZES.items():
            browser.viewport(width, height, mobile)
            shots, css, texts = {}, {}, {}
            for site, path in page['paths'].items():
                browser.navigate(sites[site] + path, page['ready'], settle=1.0)
                browser.eval('window.scrollTo(0,0)')
                time.sleep(0.2)
                base = qa / 'visual' / f"{page['name']}-{size_name}-{site}"
                shots[site] = (browser.screenshot(base.with_suffix('.png')),
                               browser.screenshot(Path(str(base) + '-full.png'), full=True))
                css[site] = styles(browser, page['selectors'])
                texts[site] = browser.eval('document.body.innerText')
                if size_name == 'mobile':
                    overflow = browser.eval('document.documentElement.scrollWidth')
                    if overflow > width:
                        report.fail(f"{page['name']} {site} mobile overflow", f'scrollWidth {overflow} > {width}')
            for site in [s for s in page['paths'] if s != 'pilot']:
                entry = {'page': page['name'], 'size': size_name, 'site': site,
                         'viewport': pixel_diff(shots['pilot'][0], shots[site][0],
                                                qa / 'visual' / f"{page['name']}-{size_name}-{site}-diff.png"),
                         'fullPage': pixel_diff(shots['pilot'][1], shots[site][1],
                                                qa / 'visual' / f"{page['name']}-{size_name}-{site}-full-diff.png"),
                         'computedStyle': style_diff(css['pilot'], css[site]),
                         'text': text_diff(texts['pilot'], texts[site])}
                results.append(entry)
                print(f"  {page['name']} {size_name} {site}: viewport {entry['viewport']['changedPixels']} px, "
                      f"full page {entry['fullPage']['changedPixels']} px, {len(entry['computedStyle'])} style, "
                      f"{len(entry['text'])} text difference(s)", flush=True)
    return results


def landing_checks(browser: Chrome, start: str, module_path: str, report: Report, label: str):
    browser.viewport(1180, 800, False)

    def search_and_switch():
        browser.navigate(start, LANDING_READY)
        common = browser.eval("document.querySelectorAll('#results li').length")
        browser.eval("q=document.getElementById('query');q.value='StreamRaw';q.dispatchEvent(new Event('input'))")
        net9 = browser.eval("document.querySelectorAll('#results li').length")
        if not net9:
            raise AssertionError('StreamRaw missing on .NET 9')
        browser.eval("f=document.getElementById('framework');f.value='net481';f.dispatchEvent(new Event('change'))")
        state = browser.eval("[document.querySelectorAll('#results li').length,document.getElementById('status').textContent]")
        if state[0] or 'No matching' not in state[1]:
            raise AssertionError(f'StreamRaw on net481: {state}')
        return f'{common} common types; StreamRaw: {net9} on net9, none on net481 ("{state[1]}")'
    report.run(f'{label}: StreamRaw framework switch', search_and_switch)

    def where_not_in():
        browser.eval("q=document.getElementById('query');q.value='QueryBuilder.WhereNotIn';q.dispatchEvent(new Event('input'))")
        names = browser.eval("[...document.querySelectorAll('#results a')].map(a=>a.textContent)")
        browser.eval("[...document.querySelectorAll('#results a')].find(a=>/WhereNotIn\\(string, IEnumerable<object>\\)/.test(a.textContent)) .click()")
        browser.until("location.pathname.includes('/net481/api/') && !!document.getElementById(decodeURIComponent(location.hash.slice(1)))")
        info = browser.eval('''(()=>{const el=document.getElementById(decodeURIComponent(location.hash.slice(1)));let n=el.nextElementSibling,t='';
while(n&&!/^H[123]$/.test(n.tagName)){t+=n.innerText+'\\n';n=n.nextElementSibling}
return {uid:el.getAttribute('data-uid'),heading:el.innerText,remarks:t.includes('excludes no rows'),path:location.pathname}})()''')
        if 'WhereNotIn(System.String,System.Collections.Generic.IEnumerable{System.Object})' not in (info['uid'] or '') \
                or not info['remarks']:
            raise AssertionError(info)
        return f"{len(names)} result(s); landed on {info['heading']} with the empty-list remarks"
    report.run(f'{label}: WhereNotIn overload and remarks', where_not_in)


def api_theme(browser: Chrome, url: str, report: Report, label: str, landing_suffix: str):
    browser.viewport(1180, 800, False)

    def check():
        browser.navigate(url, API_READY, settle=0.5)
        theme = browser.eval('''({background:getComputedStyle(document.body).backgroundColor,theme:document.documentElement.getAttribute('data-bs-theme'),
icon:document.querySelector('#logo').naturalWidth,iconBox:[document.querySelector('#logo').getBoundingClientRect().width,document.querySelector('#logo').getBoundingClientRect().height],
link:getComputedStyle(document.querySelector('article a.xref')||document.body).color,favicon:document.querySelector('link[rel*=icon]').getAttribute('href'),
keyword:(()=>{const k=document.querySelector('.hljs-keyword');return k?getComputedStyle(k).color:null})()})''')
        if theme['background'] != 'rgb(21, 19, 34)' or theme['theme'] != 'dark' or theme['icon'] != 838 \
                or not theme['favicon'].endswith('neko-purple-light.png') or theme['iconBox'] != [30, 31]:
            raise AssertionError(theme)
        return json.dumps(theme)
    report.run(f'{label}: dark API theme and logo', check)

    def brand():
        browser.eval("document.querySelector('.navbar-brand').click()")
        browser.until(f"location.pathname.endsWith('{landing_suffix}') && document.querySelectorAll('#results li').length>0")
        return browser.eval('location.pathname')
    report.run(f'{label}: navbar brand returns to the index', brand)

    def docfx_search():
        browser.navigate(url, API_READY)
        browser.until("!document.getElementById('search-query').disabled", 30, 'DocFX search index did not load')
        browser.eval("s=document.getElementById('search-query');s.focus();s.value='WhereNotIn';"
                     "s.dispatchEvent(new Event('input',{bubbles:true}));s.dispatchEvent(new KeyboardEvent('keyup',{bubbles:true}))")
        browser.until("document.querySelectorAll('#search-results a').length>0", 30, 'DocFX search returned nothing')
        first = browser.eval("[...document.querySelectorAll('#search-results a')].slice(0,3).map(a=>a.textContent.trim())")
        return f'DocFX search results: {first}'
    report.run(f'{label}: DocFX search over HTTP', docfx_search)


def keyboard_focus(browser: Chrome, url: str, report: Report, label: str):
    def check():
        browser.viewport(1180, 800, False)
        browser.navigate(url, LANDING_READY)
        seen = []
        for _ in range(6):
            browser.key('Tab', 'Tab', 9)
            seen.append(browser.eval('''(()=>{const e=document.activeElement,c=getComputedStyle(e);
return [e.tagName+(e.id?'#'+e.id:'')+' '+(e.textContent||'').trim().slice(0,24),c.outlineStyle,c.outlineWidth,c.outlineColor]})()'''))
        visible = [s for s in seen if s[1] != 'none' and s[2] not in ('0px', '')]
        if len(visible) < 4:
            raise AssertionError(seen)
        return '; '.join(f'{s[0]} ({s[1]} {s[2]} {s[3]})' for s in seen[:4])
    report.run(f'{label}: keyboard focus rings', check)


class Links(HTMLParser):
    def __init__(self):
        super().__init__()
        self.ids, self.refs = set(), []

    def handle_starttag(self, tag, attrs):
        attrs = dict(attrs)
        if 'id' in attrs:
            self.ids.add(attrs['id'])
        if 'name' in attrs and tag == 'a':
            self.ids.add(attrs['name'])
        for key in ('href', 'src'):
            if attrs.get(key) and tag in ('a', 'img', 'script', 'link'):
                self.refs.append(attrs[key])


def static_links(site: Path) -> dict:
    pages, broken, checked, external = {}, [], 0, set()
    for page in site.rglob('*.html'):
        parser = Links()
        parser.feed(page.read_text(encoding='utf-8-sig'))
        pages[page.resolve()] = parser
    for page, parser in pages.items():
        for ref in parser.refs:
            if re.match(r'^[a-z][a-z0-9+.-]*:', ref, re.I) or ref.startswith('//'):
                if ref.startswith(('http:', 'https:')):
                    external.add(urlsplit(ref).netloc)
                continue
            parts = urlsplit(ref)
            target = page if not parts.path else (page.parent / unquote(parts.path)).resolve()
            if target.is_dir():
                target = target / 'index.html'
            checked += 1
            if not target.exists():
                broken.append(f'{page.relative_to(site)} -> {ref}')
                continue
            if parts.fragment and target.suffix == '.html':
                ids = pages[target].ids if target in pages else set()
                if unquote(parts.fragment) not in ids:
                    broken.append(f'{page.relative_to(site)} -> {ref} (missing anchor)')
    return {'pages': len(pages), 'links': checked, 'broken': broken, 'externalHosts': sorted(external)}


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('--phase', choices=['data', 'full'], default='full')
    parser.add_argument('--site', default='artifacts/docs/reference/2.0.0')
    parser.add_argument('--control', default='artifacts/docs/reference/_control/site')
    parser.add_argument('--baseline', help='rendered pilot site folder')
    parser.add_argument('--browser', help='path to chrome.exe or msedge.exe')
    parser.add_argument('--qa', default='artifacts/docs/reference/_qa')
    args = parser.parse_args()

    site, control = REPO / args.site, REPO / args.control
    baseline = Path(args.baseline) if args.baseline else next(
        (p for p in [REPO / 'artifacts/docs/handoff/kit/pilot/rendered-site', REPO / 'artifacts/data-reference-preview/site']
         if (p / 'index.html').exists()), None)
    if baseline is None:
        raise SystemExit('Pilot baseline not found; pass --baseline <rendered-site folder>.')
    qa = REPO / args.qa
    if qa.exists():
        shutil.rmtree(qa)
    qa.mkdir(parents=True)

    servers = {}
    roots = {'pilot': baseline, 'release': site.parent}  # the release site is served from a subpath
    if (control / 'index.html').exists():
        roots['control'] = control
    for name, root in roots.items():
        servers[name] = serve(root)
    sites = {name: url for name, (_, url) in servers.items()}
    sites['release'] += '/' + site.name
    report = Report()
    browser = Chrome(args.browser)
    print(f'Browser: {browser.version}; baseline: {baseline}', flush=True)
    data_paths = {'pilot': '/', 'release': '/data/'}
    api_paths = {'pilot': '/net9/api/NekoLib.Data.Query.QueryModel.html',
                 'release': '/data/net9/api/NekoLib.Data.Query.QueryModel.html'}
    if 'control' in sites:
        data_paths['control'] = '/'
        api_paths['control'] = '/net9/api/NekoLib.Data.Query.QueryModel.html'
    try:
        print('Visual comparison against the pilot', flush=True)
        visual = visual_compare(browser, sites, [
            {'name': 'data-landing', 'paths': data_paths, 'ready': LANDING_READY, 'selectors': LANDING_SELECTORS},
            {'name': 'querymodel', 'paths': api_paths, 'ready': API_READY, 'selectors': API_SELECTORS},
        ], qa, report)
        print('Reader tasks', flush=True)
        landing_checks(browser, sites['release'] + '/data/', '/data/', report, 'Data over HTTP')
        landing_checks(browser, (site / 'data/index.html').resolve().as_uri(), '/data/', report, 'Data from file')
        api_theme(browser, sites['release'] + api_paths['release'], report, 'QueryModel', '/data/index.html')
        keyboard_focus(browser, sites['release'] + '/data/', report, 'Data landing')

        def migration():
            browser.viewport(390, 844, True)
            browser.navigate(sites['release'] + '/data/', LANDING_READY)
            browser.eval("document.querySelector('a[href=\"net9/migration.html\"]').click()")
            browser.until("location.pathname.endsWith('/data/net9/migration.html') && document.querySelector('article')?.textContent.includes('IS NULL')")
            width = browser.eval('document.documentElement.scrollWidth')
            if width > 390:
                raise AssertionError(f'migration page overflows: {width}')
            return 'mobile landing -> migration guide (IS NULL section present), no horizontal overflow'
        report.run('Data migration guide link', migration)

        extra = []
        if args.phase == 'full':
            extra = full_checks(browser, sites, site, qa, report)
    finally:
        browser.close()
        for server, _ in servers.values():
            server.shutdown()

    links = static_links(site)
    if links['broken']:
        report.fail('local links and anchors', f"{len(links['broken'])} broken of {links['links']}: {links['broken'][:10]}")
    else:
        report.ok('local links and anchors', f"{links['links']} links across {links['pages']} pages; "
                  f"external hosts: {', '.join(links['externalHosts'])}")
    summary = {'browser': browser.version, 'baseline': str(baseline), 'visual': visual, 'checks': report.checks,
               'links': links, 'modules': extra}
    (qa / 'report.json').write_text(json.dumps(summary, indent=2, default=str), encoding='utf-8')
    print(f"{len(report.checks) - len(report.failures)} passed, {len(report.failures)} failed; report: {qa / 'report.json'}")
    return 1 if report.failures else 0


def check_topic_routes(browser: Chrome, base: str, site: Path, views: list[dict], qa: Path, report: Report):
    browser.viewport(1180, 800, False)

    def select_framework(slug):
        browser.eval(f"""(() => {{
            const framework = document.querySelector('#framework');
            framework.value = {json.dumps(slug)};
            framework.dispatchEvent(new Event('change'));
        }})()""")

    for view in views:
        module, target = view['module'], view['target']
        index = site / module / target / 'reference.html'
        def check_index(index=index, module=module, target=target):
            if not index.is_file():
                raise AssertionError(f'Missing subject index: {index.relative_to(site)}')
            toc = json.loads((index.parent / 'toc.json').read_text(encoding='utf-8-sig'))
            label = 'Deployment reference' if module == 'watchdoghost' else 'API reference'
            if not any(item['name'] == label and item['href'] == 'reference.html' for item in toc['items']):
                raise AssertionError(f'{label} must open the subject index')
            ready = "document.querySelector('article h2')"
            if module != 'watchdoghost':
                ready += " && document.querySelector('#toc a')"
            browser.navigate(f'{base}/{module}/{target}/reference.html', ready)
            if not browser.eval("document.querySelector('article a[href]') && !document.querySelector('article xref')"):
                raise AssertionError('Missing links or unresolved documentation symbols')
        report.run(f'{module}/{target} subject index', check_index)

    def windows_packages(module, packages):
        browser.navigate(f'{base}/{module}/', LANDING_READY)
        for selection in ['net9', 'net9-windows', 'net481', 'net9']:
            for package in packages:
                select_framework(selection)
                target = 'net481' if selection == 'net481' else 'net9-windows'
                fragment = '#pkg-' + package.lower().replace('.', '-')
                suffix = f'/{module}/{target}/reference.html{fragment}'
                link = f"[...document.querySelectorAll('#packages a')].find(a=>a.textContent==={json.dumps(package)})"
                if not browser.eval(f"{link}?.href.endsWith({json.dumps(suffix)})"):
                    raise AssertionError(f'{package} with {selection}: expected {suffix}')
                if browser.eval(f"{link}.nextElementSibling.hidden") != (target == selection):
                    raise AssertionError(f'{package} with {selection}: incorrect fallback label')
                browser.eval(f'{link}.click()')
                browser.until(f"location.href.endsWith({json.dumps(suffix)}) && !!document.getElementById(location.hash.slice(1))")
                if package not in browser.eval('document.title') and module not in browser.eval('document.title').lower():
                    raise AssertionError(f'Unexpected title for {package}')
                browser.eval('history.back()')
                browser.until("!!document.querySelector('#framework') && !!document.querySelector('#packages a')")
        return ', '.join(packages)
    report.run('Windows package links after framework changes', lambda: windows_packages('navigation', [
        'NekoLib.Navigation.WinForms', 'NekoLib.Navigation.Wpf']))
    report.run('Diagnostics package link after framework changes', lambda: windows_packages('diagnostics', [
        'NekoLib.Diagnostics.Windows']))

    def search_example():
        browser.navigate(f'{base}/diagnostics/', LANDING_READY)
        for slug in ['net9', 'net9-windows', 'net481', 'net9']:
            select_framework(slug)
            example = browser.eval("document.querySelector('#query').placeholder.replace(/^e\\.g\\. /,'')")
            browser.eval(f"(() => {{const input=document.querySelector('#query'); input.value={json.dumps(example)}; input.dispatchEvent(new Event('input'))}})()")
            if not example or not browser.eval("document.querySelectorAll('#results li').length"):
                raise AssertionError(f'{slug}: no matches for {example}')
    report.run('Diagnostics search suggestion matches the selected target', search_example)

    for module, symbol in [('navigation', 'IGuard'), ('data', 'QueryBuilder')]:
        def round_trip(module=module, symbol=symbol):
            home = f'{base}/{module}/net9'
            browser.navigate(f'{home}/index.html', "document.querySelector('header a[href]')")
            navbar = "[...document.querySelectorAll('header a')].find(a=>a.textContent.trim()==='API reference')"
            browser.until(f'!!({navbar})')
            browser.eval(f'{navbar}.click()')
            member = f"[...document.querySelectorAll('article a.xref')].find(a=>a.textContent==={json.dumps(symbol)})"
            browser.until(f"location.pathname.endsWith('/reference.html') && !!({member})")
            browser.eval(f'{member}.click()')
            browser.until(f"location.pathname.includes('/api/') && document.querySelector('article h1')?.innerText.includes({json.dumps(symbol)})")
            browser.until(f'!!({navbar})')
            browser.eval(f'{navbar}.click()')
            browser.until(f"location.href === {json.dumps(home + '/reference.html')} && !!document.querySelector('article h2')")
        report.run(f'{module} navbar, subject, type and return', round_trip)

    for size_name, (width, height, mobile) in SIZES.items():
        browser.viewport(width, height, mobile)
        browser.navigate(f'{base}/navigation/net9/reference.html', "document.querySelector('article a.xref')", settle=0.5)
        browser.screenshot(qa / 'visual' / f'navigation-topics-{size_name}.png')
        if browser.eval('document.documentElement.scrollWidth') > width:
            report.fail(f'Navigation topics {size_name}', 'Horizontal overflow')


def full_checks(browser: Chrome, sites: dict, site: Path, qa: Path, report: Report) -> list[dict]:
    provenance = json.loads((site / 'provenance.json').read_text(encoding='utf-8'))
    modules = []
    check_topic_routes(browser, sites['release'], site, provenance['views'], qa, report)
    for target in ('net481', 'net9', 'net9-windows'):
        def navigation_contracts(target=target):
            guide = f"{sites['release']}/navigation/{target}/index.html"
            core_target = 'net481' if target == 'net481' else 'net9'
            expected = {
                'UseIdleTimeout(TimeSpan)': 'NekoLib.Navigation.Bootstrap.PageNavBootstrap.UseIdleTimeout(System.TimeSpan)',
                'UseSessionTimeout(TimeSpan)': 'NekoLib.Navigation.Bootstrap.PageNavBootstrap.UseSessionTimeout(System.TimeSpan)',
                'NavigationService.NotifyUserInteraction()': 'NekoLib.Navigation.NavigationService.NotifyUserInteraction',
                'IPromptDraftState': 'NekoLib.Navigation.Contracts.Pages.IPromptDraftState',
            }
            for label, uid in expected.items():
                browser.navigate(guide, "document.querySelector('article h1')")
                link = f"[...document.querySelectorAll('article a')].find(a=>a.textContent==={json.dumps(label)})"
                if not browser.eval(f"!!({link})"):
                    raise AssertionError(f'Missing guide link for {label}')
                browser.eval(f'{link}.click()')
                browser.until(f"location.pathname.includes('/{core_target}/api/') && "
                              f"!!document.querySelector('[data-uid={json.dumps(uid)}]') && "
                              "(!location.hash || document.getElementById(location.hash.slice(1))?.dataset.uid === "
                              f"{json.dumps(uid)})")
            for member in ('CaptureDraft', 'RestoreDraft(System.Object)'):
                uid = expected['IPromptDraftState'] + '.' + member
                if not browser.eval(f"!!document.querySelector('[data-uid={json.dumps(uid)}]')"):
                    raise AssertionError(f'Missing prompt draft member: {uid}')
        report.run(f'Navigation {target} guide links to timeout, interaction and draft contracts', navigation_contracts)
    for landing in sorted(site.glob('*/index.html')):
        module = landing.parent.name
        browser.viewport(1180, 800, False)

        def check(module=module):
            has_api = 'id="catalog"' in (site / module / 'index.html').read_text(encoding='utf-8')
            browser.navigate(f"{sites['release']}/{module}/", "document.querySelector('header img').complete" +
                             (" && document.querySelectorAll('#results li').length>0" if has_api else ''))
            info = browser.eval('''({title:document.querySelector('h1').textContent,results:document.querySelectorAll('#results li').length,
options:[...document.querySelectorAll('#framework option')].map(o=>o.value),guides:document.querySelectorAll('.guide').length,
overflow:document.documentElement.scrollWidth})''')
            browser.viewport(390, 844, True)
            browser.navigate(f"{sites['release']}/{module}/", "document.querySelector('header img').complete")
            mobile = browser.eval('document.documentElement.scrollWidth')
            if mobile > 390:
                raise AssertionError(f'mobile overflow {mobile}')
            modules.append({'module': module, **info, 'mobileWidth': mobile})
            return f"{info['title']}: {info['results']} common types, targets {info['options']}, {info['guides']} guide rows"
        report.run(f'{module} landing', check)

    for page in [
        ('navigation', 'net9-windows', 'NekoLib.Navigation.WinForms.Adapters.WinFormsPlatformAdapter'),
        ('navigation', 'net481', 'NekoLib.Navigation.Wpf.Adapters.WpfPlatformAdapter'),
        ('diagnostics', 'net9-windows', 'NekoLib.Diagnostics.Windows.WindowsCrash'),
    ]:
        def adapter(page=page):
            module, slug, uid = page
            path = site / module / slug / 'api' / f'{uid}.html'
            if not path.exists():
                raise AssertionError(f'missing {path.relative_to(site)}')
            browser.viewport(1180, 800, False)
            browser.navigate(f"{sites['release']}/{module}/{slug}/api/{uid}.html", API_READY)
            title = browser.eval("document.querySelector('article h1').innerText")
            core = browser.eval("[...document.querySelectorAll('article a.xref')].find(a=>a.textContent.trim()==='IPlatformAdapter')?.getAttribute('href')")
            if core:
                browser.eval("[...document.querySelectorAll('article a.xref')].find(a=>a.textContent.trim()==='IPlatformAdapter').click()")
                browser.until("location.pathname.endsWith('/navigation/net9/api/NekoLib.Navigation.Contracts.Platform.IPlatformAdapter.html') || location.pathname.endsWith('/navigation/net481/api/NekoLib.Navigation.Contracts.Platform.IPlatformAdapter.html')")
                return f'{module}/{slug}: {title}; IPlatformAdapter link -> {core}'
            return f'{module}/{slug}: {title}'
        report.run(f'Windows adapter page {page[2]}', adapter)

    def host():
        browser.viewport(1180, 800, False)
        browser.navigate(f"{sites['release']}/watchdoghost/", "document.querySelector('header img').complete")
        link = browser.eval("[...document.querySelectorAll('.guide a')].find(a=>/deploy/i.test(a.textContent))?.getAttribute('href')")
        browser.navigate(f"{sites['release']}/watchdoghost/{link}", "document.querySelector('article h1')")
        text = browser.eval("document.querySelector('article').innerText")
        if 'NekoLib.Watchdog.Host' not in text:
            raise AssertionError(text[:300])
        return f"{link}: {browser.eval('document.querySelector(\"article h1\").innerText')}"
    report.run('WatchdogHost deployment page', host)

    for name, paths in [('navigation-landing', '/navigation/'),
                        ('navigation-api', '/navigation/net9/api/NekoLib.Navigation.NavigationService.html')]:
        for size_name, (width, height, mobile) in SIZES.items():
            browser.viewport(width, height, mobile)
            ready = LANDING_READY if paths.endswith('/') else API_READY
            browser.navigate(sites['release'] + paths, ready, settle=1.0)
            browser.screenshot(qa / 'visual' / f'{name}-{size_name}.png')
    report.ok('representative module screenshots', 'navigation landing and NavigationService at 1180x800 and 390x844')
    return modules


if __name__ == '__main__':
    sys.exit(main())
