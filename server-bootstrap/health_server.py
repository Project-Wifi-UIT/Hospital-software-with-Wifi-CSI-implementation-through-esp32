# Mo trang nho de kiem tra ket noi HTTPS toi Ubuntu.
# Khong xu ly dang nhap va khong doc ho so benh vien.
"""Public connectivity test. This does not serve hospital records or app authentication."""
import json
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer


class HealthHandler(BaseHTTPRequestHandler):
    # Xu ly yeu cau GET: tra JSON cho /health, trang xac nhan cho / va 404 cho duong dan khac.
    def do_GET(self):
        if self.path == "/health":
            body = json.dumps({"status": "ok", "stage": "connectivity-test"}).encode()
            content_type = "application/json; charset=utf-8"
            status = 200
        elif self.path == "/":
            body = b"""<!doctype html><html lang="en"><meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>Server online</title><style>
body{margin:0;background:#eef5ff;color:#153159;font:18px system-ui;
display:grid;place-items:center;min-height:100vh}main{background:white;
border-radius:20px;padding:48px;max-width:560px;margin:24px;box-shadow:0 12px 40px #15315915}
span{color:#18724c}h1{font-size:36px}p{line-height:1.6}a{color:#006cef}
</style><main><span>ONLINE</span><h1>Your Ubuntu server is reachable.</h1>
<p>This page verifies public HTTPS connectivity. The hospital application API
and database are not exposed by this test.</p><a href="/health">Check server health</a></main></html>"""
            content_type = "text/html; charset=utf-8"
            status = 200
        else:
            body = b'{"error":"not_found"}'
            content_type = "application/json; charset=utf-8"
            status = 404
        # Gan cac header bao mat co ban truoc khi gui noi dung phan hoi.
        self.send_response(status)
        self.send_header("Content-Type", content_type)
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "no-store")
        self.send_header("X-Content-Type-Options", "nosniff")
        self.send_header("Content-Security-Policy", "default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; frame-ancestors 'none'")
        self.end_headers()
        self.wfile.write(body)

    # Tat log truy cap mac dinh ra console.
    def log_message(self, format, *args):
        pass


if __name__ == "__main__":
    # Lang nghe noi bo tren cong 18080 de phuc vu kiem tra tunnel HTTPS.
    ThreadingHTTPServer(("127.0.0.1", 18080), HealthHandler).serve_forever()
