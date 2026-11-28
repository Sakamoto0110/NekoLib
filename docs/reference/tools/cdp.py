"""Minimal Chrome DevTools Protocol client (standard library only).

Starts a headless Chrome or Edge with a throwaway profile and drives one page
over the DevTools WebSocket. Used by docs/reference/verify.py in place of the
pilot's Node scripts, so the checks run with Python alone.
"""
from __future__ import annotations

import base64
import json
import os
import shutil
import socket
import struct
import subprocess
import tempfile
import time
import urllib.request
from pathlib import Path

BROWSERS = [
    os.environ.get('NEKOLIB_BROWSER', ''),
    r'C:\Program Files\Google\Chrome\Application\chrome.exe',
    r'C:\Program Files (x86)\Google\Chrome\Application\chrome.exe',
    r'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe',
    r'C:\Program Files\Microsoft\Edge\Application\msedge.exe',
    shutil.which('chrome') or '', shutil.which('msedge') or '', shutil.which('chromium') or '',
]


def find_browser(explicit: str | None = None) -> str:
    for candidate in [explicit or '', *BROWSERS]:
        if candidate and Path(candidate).exists():
            return candidate
    raise SystemExit('No Chrome or Edge found. Pass --browser <path> or set NEKOLIB_BROWSER.')


class WebSocket:
    def __init__(self, url: str):
        if not url.startswith('ws://'):
            raise ValueError(url)
        hostport, path = url[5:].split('/', 1)
        host, port = hostport.rsplit(':', 1)
        self.sock = socket.create_connection((host, int(port)), timeout=60)
        key = base64.b64encode(os.urandom(16)).decode()
        request = (f'GET /{path} HTTP/1.1\r\nHost: {hostport}\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n'
                   f'Sec-WebSocket-Key: {key}\r\nSec-WebSocket-Version: 13\r\n\r\n')
        self.sock.sendall(request.encode())
        response = b''
        while b'\r\n\r\n' not in response:
            response += self.sock.recv(4096)
        head, rest = response.split(b'\r\n\r\n', 1)
        if b' 101 ' not in head.split(b'\r\n')[0]:
            raise RuntimeError(head.decode(errors='replace'))
        self.buffer = bytearray(rest)

    def send(self, text: str):
        payload, mask = text.encode(), os.urandom(4)
        header = bytearray([0x81])
        size = len(payload)
        if size < 126:
            header.append(0x80 | size)
        elif size < 65536:
            header.append(0x80 | 126)
            header += struct.pack('>H', size)
        else:
            header.append(0x80 | 127)
            header += struct.pack('>Q', size)
        masked = bytes(byte ^ mask[i % 4] for i, byte in enumerate(payload))
        self.sock.sendall(bytes(header) + mask + masked)

    def _read(self, size: int) -> bytes:
        while len(self.buffer) < size:
            chunk = self.sock.recv(1 << 20)
            if not chunk:
                raise ConnectionError('DevTools socket closed')
            self.buffer += chunk
        data = bytes(self.buffer[:size])
        del self.buffer[:size]
        return data

    def recv(self) -> str:
        message = bytearray()
        while True:
            first, second = self._read(2)
            opcode, size = first & 0x0F, second & 0x7F
            if size == 126:
                size = struct.unpack('>H', self._read(2))[0]
            elif size == 127:
                size = struct.unpack('>Q', self._read(8))[0]
            mask = self._read(4) if second & 0x80 else None
            data = self._read(size)
            if mask:
                data = bytes(byte ^ mask[i % 4] for i, byte in enumerate(data))
            if opcode == 8:
                raise ConnectionError('DevTools socket closed')
            if opcode in (9, 10):
                continue
            message += data
            if first & 0x80:
                return message.decode('utf-8')

    def close(self):
        try:
            self.sock.close()
        except OSError:
            pass


class Chrome:
    def __init__(self, executable: str | None = None):
        self.executable = find_browser(executable)
        self.profile = tempfile.mkdtemp(prefix='nekolib-reference-qa-')
        self.proc = subprocess.Popen(
            [self.executable, '--headless=new', '--disable-gpu', '--disable-extensions', '--no-first-run',
             '--no-default-browser-check', '--hide-scrollbars', '--force-color-profile=srgb',
             '--remote-debugging-port=0', '--user-data-dir=' + self.profile, 'about:blank'],
            stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        port_file = Path(self.profile) / 'DevToolsActivePort'
        deadline = time.time() + 30
        port = ''
        while not port:
            try:
                port = port_file.read_text().split('\n')[0].strip()
            except OSError:
                port = ''  # not written yet, or still locked by the browser
            if not port:
                if time.time() > deadline:
                    raise TimeoutError('Browser did not open a DevTools port')
                time.sleep(0.1)
        page = None
        while page is None:
            try:
                tabs = json.load(urllib.request.urlopen(f'http://127.0.0.1:{port}/json/list', timeout=5))
                page = next((t for t in tabs if t.get('type') == 'page'), None)
            except OSError:
                pass
            if page is None:
                if time.time() > deadline:
                    raise TimeoutError('No DevTools page target')
                time.sleep(0.1)
        self.version = json.load(urllib.request.urlopen(f'http://127.0.0.1:{port}/json/version')).get('Browser')
        self.ws = WebSocket(page['webSocketDebuggerUrl'])
        self.seq = 0
        self.call('Page.enable')
        self.call('Runtime.enable')

    def call(self, method: str, **params):
        self.seq += 1
        self.ws.send(json.dumps({'id': self.seq, 'method': method, 'params': params}))
        while True:
            message = json.loads(self.ws.recv())
            if message.get('id') == self.seq:
                if 'error' in message:
                    raise RuntimeError(f'{method}: {message["error"]}')
                return message.get('result', {})

    def eval(self, expression: str):
        result = self.call('Runtime.evaluate', expression=expression, returnByValue=True, awaitPromise=True)
        if 'exceptionDetails' in result:
            raise RuntimeError(json.dumps(result['exceptionDetails'])[:2000])
        return result['result'].get('value')

    def until(self, expression: str, timeout: float = 30, message: str | None = None):
        deadline = time.time() + timeout
        while True:
            try:
                value = self.eval(expression)
            except RuntimeError:
                value = None
            if value:
                return value
            if time.time() > deadline:
                raise TimeoutError(message or f'Timed out waiting for: {expression}')
            time.sleep(0.1)

    def navigate(self, url: str, ready: str = 'true', settle: float = 0.0):
        self.call('Page.navigate', url=url)
        self.until("document.readyState==='complete' && location.href!=='about:blank'", message=f'load {url}')
        self.until(f'!!({ready})', message=f'ready condition on {url}: {ready}')
        self.eval('document.fonts.ready.then(()=>true)')
        if settle:
            time.sleep(settle)

    def viewport(self, width: int, height: int, mobile: bool = False):
        self.call('Emulation.setDeviceMetricsOverride', width=width, height=height, deviceScaleFactor=1, mobile=mobile)

    def key(self, key: str, code: str, keycode: int, shift: bool = False):
        modifiers = 8 if shift else 0
        for kind in ('rawKeyDown', 'keyUp'):
            self.call('Input.dispatchKeyEvent', type=kind, key=key, code=code, windowsVirtualKeyCode=keycode,
                      modifiers=modifiers)

    def screenshot(self, path: Path, full: bool = False):
        params = {'format': 'png'}
        if full:
            metrics = self.call('Page.getLayoutMetrics')['cssContentSize']
            params.update(captureBeyondViewport=True,
                          clip={'x': 0, 'y': 0, 'width': metrics['width'], 'height': metrics['height'], 'scale': 1})
        data = self.call('Page.captureScreenshot', **params)['data']
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(base64.b64decode(data))
        return path

    def close(self):
        self.ws.close()
        self.proc.kill()
        try:
            self.proc.wait(timeout=10)
        except subprocess.TimeoutExpired:
            pass
        shutil.rmtree(self.profile, ignore_errors=True)
