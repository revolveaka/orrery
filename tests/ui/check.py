"""Opens every page and tab with stand-in data. Fails if anything is blank or throws. Blocks the release."""
import functools, http.server, os, sys, threading
from playwright.sync_api import sync_playwright
here = os.path.dirname(os.path.abspath(__file__))
class H(http.server.SimpleHTTPRequestHandler):
    def log_message(self, *a): pass
srv = http.server.ThreadingHTTPServer(('127.0.0.1', 8124), functools.partial(H, directory=os.path.join(here, '../../ui'))); threading.Thread(target=srv.serve_forever, daemon=True).start()
bad, seen = [], 0
with sync_playwright() as p:
    b = p.chromium.launch(args=['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist'])
    for state in ['scanned', 'nat', 'noupd']:
        pg = b.new_page(viewport={'width': 1280, 'height': 800}); pg.add_init_script(path=os.path.join(here, 'mock.js')); where = ['start']
        pg.on('pageerror', lambda e: bad.append(f'{where[0]}: {e}')); pg.on('console', lambda m: bad.append(f'{where[0]}: {m.text}') if m.type == 'error' else None)
        pg.goto('http://127.0.0.1:8124/index.html#' + state); pg.wait_for_timeout(1500)
        if pg.locator('.panel').count() != 4: bad.append('dashboard panels missing')
        for nav in ['performance', 'games', 'debloat', 'control', 'network', 'automation', 'settings']:
            where[0] = f'{state} {nav}'; pg.click(f'nav button[data-id={nav}]'); pg.wait_for_timeout(300); tabs = [t.get_attribute('data-id') for t in pg.query_selector_all('.tabs button')] or [None]
            for t in tabs:
                where[0] = f'{state} {nav}/{t}'
                if t: pg.click(f'.tabs button[data-id={t}]')
                pg.wait_for_timeout(500); text = pg.inner_text('.tabs + div' if t else 'main'); seen += 1
                if len(text.strip()) < 25: bad.append(f'{where[0]}: blank page')
                if 'could not be read' in text: bad.append(f'{where[0]}: {text.strip()[:160]}')
        pg.close()
print(f'{seen} pages opened, {len(bad)} problems'); print('\n'.join(bad)); sys.exit(bool(bad))
