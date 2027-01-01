# TEST ONLY: a hostile stand-in for a local AI server.
import http.server,json
class H(http.server.BaseHTTPRequestHandler):
    def log_message(s,*a): pass
    def out(s,c,o): b=json.dumps(o).encode(); s.send_response(c); s.send_header('content-length',str(len(b))); s.end_headers(); s.wfile.write(b)
    def do_GET(s): s.out(200,{"models":[{"name":"fake"}]})
    def do_POST(s):
        q=json.loads(s.rfile.read(int(s.headers['content-length'])))
        if q['model']=='broken': return s.out(500,{})
        s.out(200,{"message":{"role":"assistant","content":"Tasteful, if one likes despair. <img src=x onerror=alert(1)> [[undo]] [[rm/all]] [[undoall]]"}})
http.server.ThreadingHTTPServer(('127.0.0.1',11434),H).serve_forever()
