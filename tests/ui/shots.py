import sys, threading, http.server, functools, os
from playwright.sync_api import sync_playwright
root=os.path.join(os.path.dirname(__file__),'../../ui'); out='/home/claude/t/shots'; os.makedirs(out,exist_ok=True)
class H(http.server.SimpleHTTPRequestHandler):
    def log_message(s,*a): pass
srv=http.server.ThreadingHTTPServer(('127.0.0.1',8123),functools.partial(H,directory=root)); threading.Thread(target=srv.serve_forever,daemon=True).start()
want=sys.argv[1:]
with sync_playwright() as p:
    b=p.chromium.launch(args=['--use-gl=angle','--use-angle=swiftshader','--enable-unsafe-swiftshader','--ignore-gpu-blocklist'])
    errs=[]
    def page(w=1440,h=860,hash='scanned'):
        pg=b.new_page(viewport={'width':w,'height':h}); pg.add_init_script(path=os.path.join(os.path.dirname(__file__),'mock.js')); pg.on('console',lambda m: errs.append(m.text) if m.type=='error' else None); pg.on('pageerror',lambda e: errs.append('PAGEERR '+str(e))); pg.goto('http://127.0.0.1:8123/index.html#'+hash); pg.wait_for_timeout(2500); return pg
    def go(pg,id): pg.click(f'nav button[data-id={id}]'); pg.wait_for_timeout(1300)
    def shot(pg,n): pg.screenshot(path=f'{out}/{n}.png')
    pg=page()
    if not want or 'dash' in want:
        shot(pg,'dash'); bb=pg.locator('.node[data-id=gpu] .n').bounding_box(); pg.mouse.click(bb['x']+10,bb['y']+8); pg.wait_for_timeout(1500); shot(pg,'dash-gpu'); pg.click('.go'); pg.wait_for_timeout(3000); shot(pg,'scan'); pg.wait_for_selector('dialog[open]',timeout=20000); pg.wait_for_timeout(400); shot(pg,'review'); pg.click('dialog .df .btn.main'); pg.wait_for_timeout(700); shot(pg,'applying'); pg.wait_for_selector('.ba',timeout=15000); pg.wait_for_timeout(300); shot(pg,'report'); pg.click('dialog .df .btn.main')
    if not want or 'pages' in want:
        for id in ['performance','games','debloat','control','network','automation','settings']:
            go(pg,id); tabs=pg.query_selector_all('.tabs button')
            shot(pg,id)
            for i in range(1,len(tabs)): pg.query_selector_all('.tabs button')[i].click(); pg.wait_for_timeout(700); shot(pg,f'{id}-{i}')
    if 'small' in want:
        q=page(1040,680); shot(q,'small'); go(q,'debloat'); shot(q,'small-debloat'); r=page(1920,1000,'welcome'); shot(r,'welcome')
    if 'chat' in want:
        q=page(); q.wait_for_timeout(900); shot(q,'chat-caption'); q.click('.her'); q.wait_for_timeout(600)
        for t in ['gpu temp?','what did you just change?']: q.fill('#chat input',t); q.keyboard.press('Enter'); q.wait_for_timeout(1100)
        shot(q,'chat-dash'); q.fill('#chat input','evil'); q.keyboard.press('Enter'); q.wait_for_timeout(700); print('injected:',q.evaluate('window.__pwned||null'),q.evaluate("document.querySelectorAll('#chat .log img,#chat .log b').length")); q.click('#chat .msg .row button'); q.wait_for_timeout(600); shot(q,'chat-history'); q.click('#chat .ch .btn:last-child'); q.click('.tabs button[data-id=assistant]'); q.wait_for_timeout(800); shot(q,'assistant')
        n=page(1200,740); n.click('.her'); n.wait_for_timeout(900); shot(n,'chat-small'); print('nav overflow', n.evaluate("(()=>{const a=document.querySelector('nav button:last-child').getBoundingClientRect(),b=document.querySelector('.hstat').getBoundingClientRect();return [a.right,b.left]})()"))
    if 'upd' in want:
        q=page(); go(q,'settings'); q.click('.tabs button[data-id=prefs]'); q.wait_for_timeout(500); shot(q,'updates'); w=page(1440,860,'welcome'); shot(w,'welcome')
    if 'voice' in want:
        q=page(1440,860,'scanned'); go(q,'settings'); q.click('.tabs button[data-id=assistant]'); q.wait_for_timeout(700); shot(q,'v1'); q.click('.item .btn.main'); q.wait_for_timeout(1500); shot(q,'v2'); q=page(1440,860,'nat'); go(q,'settings'); q.click('.tabs button[data-id=assistant]'); q.wait_for_timeout(700); shot(q,'v3'); go(q,'games'); q.click('.tabs button[data-id=library]'); q.wait_for_timeout(600); shot(q,'v4')
    if 'tiny' in want:
        q=page(984,640); shot(q,'tiny'); q=page(1100,700); q.click('.her'); q.wait_for_timeout(900); shot(q,'tiny-chat')
    print('ERRORS',errs)
