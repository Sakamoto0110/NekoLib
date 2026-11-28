#!/usr/bin/env python3
"""Preview the generated NekoLib reference over local HTTP.

    python docs/reference/serve.py              # http://127.0.0.1:8090/2.0.0/
    python docs/reference/serve.py --port 0     # pick a free port

The site is served from a subpath (/2.0.0/) on purpose: every link is relative,
so the same files work under a project subpath when hosted. DocFX's own search
needs HTTP; the module landing pages also work when opened from disk.
"""
import argparse
import functools
import sys
import webbrowser
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]


class Handler(SimpleHTTPRequestHandler):
    extensions_map = {**SimpleHTTPRequestHandler.extensions_map, '.js': 'text/javascript',
                      '.mjs': 'text/javascript', '.json': 'application/json', '.css': 'text/css',
                      '.svg': 'image/svg+xml'}

    def log_message(self, *args):
        pass


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('--site', default='artifacts/docs/reference/2.0.0')
    parser.add_argument('--port', type=int, default=8090)
    parser.add_argument('--open', action='store_true', help='open the index in the default browser')
    args = parser.parse_args()
    site = (REPO / args.site).resolve()
    if not (site / 'index.html').exists():
        sys.exit(f'{site} has no index.html. Build it first: python docs/reference/build.py')
    handler = functools.partial(Handler, directory=str(site.parent))
    with ThreadingHTTPServer(('127.0.0.1', args.port), handler) as server:
        url = f'http://127.0.0.1:{server.server_port}/{site.name}/'
        print(f'Serving {site} at {url} (Ctrl+C to stop)', flush=True)
        if args.open:
            webbrowser.open(url)
        try:
            server.serve_forever()
        except KeyboardInterrupt:
            pass


if __name__ == '__main__':
    main()
