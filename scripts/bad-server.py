#!/usr/bin/env python3
"""A web server that misbehaves the way real file hosts do, for testing download engines.

GET /s/<scenario>/file.bin   the file, served according to <scenario>
GET /page                    an HTML page (what an expired link sends you to)
GET /reset                   forget all counters
GET /payload/<version>       the expected bytes (for checking)
Every scenario serves the same deterministic payload (version 1) unless it says otherwise.
"""
import hashlib, http.server, json, random, socketserver, sys, threading, time

SIZE = 6 * 1024 * 1024 + 12345
_cache = {}
def payload(version=1, size=SIZE):
    key = (version, size)
    if key not in _cache:
        r = random.Random(version * 7919 + size)
        _cache[key] = bytes(r.getrandbits(8) for _ in range(size)) if size < 65536 else (
            b"".join(hashlib.sha256(f"{version}:{i}".encode()).digest() for i in range(size // 32 + 1))[:size])
    return _cache[key]

lock = threading.Lock()
state = {}          # per scenario counters
def bump(name, key, by=1):
    with lock:
        s = state.setdefault(name, {})
        s[key] = s.get(key, 0) + by
        return s[key]
def get(name, key):
    with lock: return state.get(name, {}).get(key, 0)
def setv(name, key, v):
    with lock: state.setdefault(name, {})[key] = v

class H(http.server.BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    def log_message(self, *a): pass

    def parse_range(self, size):
        h = self.headers.get("Range")
        if not h or not h.startswith("bytes="): return None
        a, _, b = h[6:].split(",")[0].partition("-")
        if a == "": n = int(b); return (max(0, size - n), size - 1)
        start = int(a); end = int(b) if b else size - 1
        return (start, min(end, size - 1))

    def send_body(self, data, status=200, headers=(), chunked=False, length=True, drip=0, cut=None, hang_after=None, count=None):
        self.send_response(status)
        for k, v in headers: self.send_header(k, v)
        if chunked: self.send_header("Transfer-Encoding", "chunked")
        elif length: self.send_header("Content-Length", str(len(data)))
        else: self.send_header("Connection", "close"); self.close_connection = True
        self.end_headers()
        if self.command == "HEAD": return
        sent = 0
        step = 64 * 1024
        try:
            while sent < len(data):
                if cut is not None and sent >= cut:
                    self.close_connection = True; self.connection.shutdown(2); return
                if hang_after is not None and sent >= hang_after:
                    time.sleep(3600); return
                part = data[sent:sent + step]
                if chunked: self.wfile.write(b"%x\r\n" % len(part) + part + b"\r\n")
                else: self.wfile.write(part)
                sent += len(part)
                if count and bump(count, "bytes", len(part)) >= 3 * 1024 * 1024:  # bytes that really went out
                    # The link dies now: connections still sending are cut too, like a real expiring link.
                    setv(count, "dead", 1); self.close_connection = True; self.connection.shutdown(2); return
                if drip: time.sleep(drip)
            if chunked: self.wfile.write(b"0\r\n\r\n")
        except (BrokenPipeError, ConnectionResetError, OSError):
            self.close_connection = True

    def file(self, name, data, etag='"v1"', ranges=True, extra=()):
        size = len(data)
        r = self.parse_range(size) if ranges else None
        headers = [("Content-Type", "application/octet-stream"), ("ETag", etag), ("Last-Modified", "Tue, 01 Dec 2026 10:00:00 GMT"),
                   ("Content-Disposition", 'attachment; filename="file.bin"')] + list(extra)
        if ranges: headers.append(("Accept-Ranges", "bytes"))
        ir = self.headers.get("If-Range")
        if r and ir and ir != etag: r = None
        if r is None:
            return headers, 200, data
        a, b = r
        if a >= size:
            return [("Content-Range", f"bytes */{size}")], 416, b""
        return headers + [("Content-Range", f"bytes {a}-{b}/{size}")], 206, data[a:b + 1]

    def do_HEAD(self): self.do_GET()

    def do_GET(self):
        p = self.path.split("?")[0]
        if p == "/reset":
            with lock: state.clear()
            return self.send_body(b"ok")
        if p == "/page":
            return self.send_body(b"<html><body>Download page. <a href='#'>Download</a></body></html>" * 20, headers=[("Content-Type", "text/html; charset=utf-8")])
        if p.startswith("/payload/"):
            v = int(p.split("/")[2])
            return self.send_body(payload(v, 120 * 1024 * 1024) if v == 9 else payload(v))
        if p == "/stats":
            with lock: return self.send_body(json.dumps(state).encode(), headers=[("Content-Type", "application/json")])
        parts = p.split("/")
        if len(parts) < 3 or parts[1] != "s": return self.send_body(b"no", 404)
        name = parts[2]
        n = bump(name, "requests")
        ranged = self.headers.get("Range") is not None
        rn = bump(name, "ranged") if ranged else 0
        data = payload(1)
        S = name

        if S == "ok":
            h, st, body = self.file(S, data); return self.send_body(body, st, h)
        if S == "noranges":
            h, st, body = self.file(S, data, ranges=False); return self.send_body(body, st, h)
        if S == "chunked":   # no length, no ranges
            return self.send_body(data, 200, [("Content-Type", "application/octet-stream")], chunked=True)
        if S == "closeend":  # no length, ends by closing the connection
            return self.send_body(data, 200, [("Content-Type", "application/octet-stream")], length=False)
        if S == "small":
            d = payload(1, 1000); h, st, body = self.file(S, d); return self.send_body(body, st, h)
        if S == "empty":
            h, st, body = self.file(S, b""); return self.send_body(body, st, h)
        if S in ("expire403", "expire404", "expire410", "expirehtml"):
            # works until 3 MB have been served, then the link is dead for good
            if get(S, "bytes") >= 3 * 1024 * 1024 or get(S, "dead"):
                setv(S, "dead", 1)
                if S == "expirehtml":
                    self.send_response(302); self.send_header("Location", "/page"); self.send_header("Content-Length", "0"); self.end_headers(); return
                return self.send_body(b"expired", int(S[-3:]), [("Content-Type", "text/plain")])
            h, st, body = self.file(S, data); return self.send_body(body, st, h, count=S)
        if S == "hangheaders":   # the 3rd ranged request is accepted and never answered
            if ranged and rn == 3: time.sleep(3600); return
            h, st, body = self.file(S, data); return self.send_body(body, st, h)
        if S == "hangbody":      # the 3rd ranged request stops after 100 KB and never sends more
            h, st, body = self.file(S, data)
            return self.send_body(body, st, h, hang_after=100 * 1024 if ranged and rn == 3 else None)
        if S == "ignorerange":   # every 3rd ranged request gets the whole file with 200
            if ranged and rn % 3 == 0:
                h, st, body = self.file(S, data, extra=()); h = [x for x in h if x[0] != "Content-Range"]
                return self.send_body(data, 200, h)
            h, st, body = self.file(S, data); return self.send_body(body, st, h)
        if S == "wrongrange":    # the 4th ranged request gets a different part than asked for
            if ranged and rn == 4:
                a, b = self.parse_range(len(data)); a2 = max(0, a - 1000)
                body = data[a2:a2 + (b - a + 1)]
                return self.send_body(body, 206, [("Content-Range", f"bytes {a2}-{a2 + len(body) - 1}/{len(data)}"), ("ETag", '"v1"'), ("Accept-Ranges", "bytes")])
            h, st, body = self.file(S, data); return self.send_body(body, st, h)
        if S == "earlyclose":    # ranged requests 2..5 close after 300 KB
            h, st, body = self.file(S, data)
            return self.send_body(body, st, h, cut=300 * 1024 if ranged and 2 <= rn <= 5 else None)
        if S == "shortlength":   # says the full length, sends 1 MB less, closes (first 2 tries)
            h, st, body = self.file(S, data, ranges=False)
            return self.send_body(body, st, h, cut=len(body) - 1024 * 1024 if n <= 2 else None)
        if S in ("busy429", "busy503", "busy403"):  # only 2 connections at a time
            with lock:
                active = state.setdefault(S, {}).setdefault("active", 0)
                if ranged and active >= 2:
                    refuse = True
                else:
                    refuse = False; state[S]["active"] = active + 1
            if refuse:
                code = int(S[-3:]); hd = [("Retry-After", "1")] if code != 403 else []
                return self.send_body(b"busy", code, hd + [("Content-Type", "text/plain")])
            try:
                h, st, body = self.file(S, data); return self.send_body(body, st, h, drip=0.01)
            finally:
                with lock: state[S]["active"] -= 1
        if S == "flaky500":      # every 4th request fails with 500
            if n % 4 == 0: return self.send_body(b"oops", 500)
            h, st, body = self.file(S, data); return self.send_body(body, st, h)
        if S == "redirect":      # every request goes through a redirect to a signed address
            if not p.endswith("/signed"):
                self.send_response(302); self.send_header("Location", "/s/redirect/signed"); self.send_header("Content-Length", "0"); self.end_headers(); return
            h, st, body = self.file(S, data); return self.send_body(body, st, h)
        if S == "changed":       # version 2 (new ETag, same size) once "flip" was hit
            v = 2 if get(S, "flipped") else 1
            h, st, body = self.file(S, payload(v), etag=f'"v{v}"'); return self.send_body(body, st, h, drip=0.02)
        if S == "resized":       # a bigger version 2 once flipped
            v = 2 if get(S, "flipped") else 1
            d = payload(v, SIZE + (100000 if v == 2 else 0))
            h, st, body = self.file(S, d, etag=f'"v{v}"'); return self.send_body(body, st, h, drip=0.02)
        if S == "slow":          # steady but slow: 64 KB every 0.25 s per connection
            h, st, body = self.file(S, data); return self.send_body(body, st, h, drip=0.25)
        if S == "noetag":        # ranges but no ETag / Last-Modified
            h, st, body = self.file(S, data); h = [x for x in h if x[0] not in ("ETag", "Last-Modified")]
            return self.send_body(body, st, h)
        if S in ("capped", "capdrop"):   # a big file, each connection capped at ~1.3 MB/s; capdrop also cuts each connection after 15 MB
            big = payload(9, 120 * 1024 * 1024)
            h, st, body = self.file(S, big)
            bump(S, "conns")
            with lock:
                st_ = state.setdefault(S, {}); st_["active"] = st_.get("active", 0) + 1; st_["peak"] = max(st_.get("peak", 0), st_["active"])
            try:
                return self.send_body(body, st, h, drip=0.05, cut=15 * 1024 * 1024 if S == "capdrop" else None)
            finally:
                with lock: state[S]["active"] -= 1
        if p == "/stats":
            pass
        if S == "flipnow":       # helper: /s/flipnow/<scenario> flips that scenario to version 2
            setv(parts[3], "flipped", 1); return self.send_body(b"flipped")
        if S == "gzip":          # sends a gzip-encoded body although identity was asked
            import gzip
            h, st, body = self.file(S, data, ranges=False)
            z = gzip.compress(body)
            h = [x for x in h if x[0] != "Accept-Ranges"] + [("Content-Encoding", "gzip")]
            return self.send_body(z, 200, h)
        if S == "headerhtml":    # an expired link whose web page comes straight back with 200 (no redirect)
            if get(S, "bytes") >= 3 * 1024 * 1024 or get(S, "dead"):
                setv(S, "dead", 1)
                return self.send_body(b"<html>please log in</html>" * 50, 200, [("Content-Type", "text/html")])
            h, st, body = self.file(S, data); return self.send_body(body, st, h, count=S)
        return self.send_body(b"unknown scenario", 404)

class Server(socketserver.ThreadingMixIn, http.server.HTTPServer):
    daemon_threads = True
    allow_reuse_address = True

if __name__ == "__main__":
    # Port 0 picks a free port; the chosen one is printed as the first line so tests can read it.
    server = Server(("127.0.0.1", int(sys.argv[1]) if len(sys.argv) > 1 else 0), H)
    print(server.server_address[1], flush=True)
    server.serve_forever()
