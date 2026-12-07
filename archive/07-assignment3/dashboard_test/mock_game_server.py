#!/usr/bin/env python3
"""
Stand-in for the game's web server, used to test the AutoDirector admin dashboard WITHOUT Unity or a headset.

What is real:   the telemetry numbers come from the pilot sessions recorded in the Karting game (JSONL, 10 Hz):
                player/kart positions, head pose, camera scores/framing/occlusion, events, and the camera the human chose.
                Derived values (speeds, accelerations, bearings...) are computed here with the same formulas as the C# code.
What is not:    the pictures (drawn top-down diagrams labelled MOCK), and every variable the pilot never logged
                (hands, XR input, biometrics, kart speed...) is reported as null, exactly like an unavailable variable on the headset.
It exposes the same URLs as WebStreamer: /admin /feed/*.mjpg|.jpg /api/telemetry /api/export.csv /api/save /api/mark /api/override /api/ping /api/state

Usage: python3 mock_game_server.py [--port 8080] [--admin admin.html] [--key SECRET]
"""
import argparse, glob, io, json, math, os, threading, time, urllib.parse
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from PIL import Image, ImageDraw, ImageFont

CAMS = ["Wide", "Follow", "Orbit", "CloseUp"]
HERE = os.path.dirname(os.path.abspath(__file__))

def load_sessions(folder):
    out = []
    for p in sorted(glob.glob(os.path.join(folder, "session_*.jsonl"))):
        rows = [json.loads(l) for l in open(p) if l.strip()]
        out.append((os.path.basename(p), [r for r in rows if "t" in r]))
    return out

def yaw_deg(q):
    x, y, z, w = q
    return math.degrees(math.atan2(2 * (w * y + x * z), 1 - 2 * (y * y + x * x)))

class Replay:
    def __init__(self, sessions, columns):
        self.sessions, self.columns = sessions, columns
        self.lock = threading.Lock()
        self.si, self.ri, self.seq = 0, 0, 0
        self.auto, self.brain = True, "Rule"
        self.forced = None            # camera index when manual
        self.override_count, self.last_override, self.marker = 0, "", ""
        self.t_shot = 0.0
        self.live = 0
        self.prev = {}                # previous subject state
        self.counts = {}
        self.frame = {}
        self.rows = []                # ring buffer of dicts
        self.csv_dir = os.path.join(HERE, "mock_saved"); os.makedirs(self.csv_dir, exist_ok=True)
        self.t_start = time.time()

    def step(self):
        with self.lock:
            name, rows = self.sessions[self.si]
            r = rows[self.ri]
            dt = 0.1
            v = {c: None for c in self.columns}
            now = time.time()
            v["sys.time_s"] = round(now - self.t_start, 2); v["sys.unix_ms"] = int(now * 1000)
            v["sys.frame"] = self.seq; v["sys.scene"] = "MOCK replay " + name[8:-6]; v["sys.game"] = "Karting (replay of pilot data)"
            v["sys.player_name"] = "player"; v["sys.platform"] = "mock server (not a headset)"
            chosen = CAMS.index(r["chosen"]) if r.get("chosen") in CAMS else 0
            new_live = self.forced if (not self.auto and self.forced is not None) else chosen
            if new_live != self.live: self.t_shot = 0.0
            self.live = new_live; self.t_shot += dt
            src = "manual" if not self.auto else ("learned" if self.brain == "Learned" else "rule")
            v.update({"dir.live": CAMS[self.live], "dir.live_index": self.live, "dir.auto": 1 if self.auto else 0, "dir.brain": self.brain,
                      "dir.source": src, "dir.time_on_shot_s": round(self.t_shot, 2)})
            for k, cam in enumerate(r["cams"]):
                n = f"cam{k}_{cam['kind']}."
                v[f"dir.score_{cam['kind']}"] = cam["score"]
                v[n + "live"] = 1 if k == self.live else 0
                v[n + "in_frustum"] = cam["inFrustum"]; v[n + "framing"] = cam["framing"]; v[n + "occluded"] = cam["occluded"]
                v[n + "dist"] = cam["dist"]; v[n + "subjects_in_view"] = cam["subjectsInView"]; v[n + "speed"] = cam["speed"]
                v[n + "since_live_s"] = cam["sinceLive"]; v[n + "rule_score"] = cam["score"]
            ev = r.get("events") or []
            ctx = r["ctx"]
            for e in ev:
                key = "ev.count_" + e["type"]; self.counts[key] = self.counts.get(key, 0) + 1
                self.last_ev = (e["type"], e["subject"], e["strength"], now)
            for c in self.columns:
                if c.startswith("ev.count_"): v[c] = self.counts.get(c, 0)
            le = getattr(self, "last_ev", None)
            if le: v["ev.last_type"], v["ev.last_subject"], v["ev.last_strength"], v["ev.age_s"] = le[0], le[1], le[2], round(now - le[3], 2)
            hp, hq = r["head"]["p"], r["head"]["r"]
            v.update({"head.x": hp[0], "head.y": hp[1], "head.z": hp[2], "head.qx": hq[0], "head.qy": hq[1], "head.qz": hq[2], "head.qw": hq[3], "head.yaw_deg": round(yaw_deg(hq), 2)})
            ph = self.prev.get("head")
            if ph:
                vel = [(hp[i] - ph[i]) / dt for i in range(3)]
                v.update({"head.vx": vel[0], "head.vy": vel[1], "head.vz": vel[2], "head.speed": math.sqrt(sum(a * a for a in vel))})
            self.prev["head"] = hp
            subs = sorted(r["subjects"], key=lambda s: (s["id"] != "player", s["id"]))
            player = next((s for s in subs if s["id"] == "player"), subs[0])
            v["subj.count"] = len(subs)
            others = [math.dist(a["pos"], b["pos"]) for a in subs for b in subs if a is not b]
            if others: v["subj.nearest_other_dist"] = round(min(others), 3)
            for i, s in enumerate(subs[:8]):
                p, n = s["pos"], f"subj{i}."
                v[n + "id"], v[n + "tag"] = s["id"], s["tag"]; v[n + "x"], v[n + "y"], v[n + "z"] = p
                pp = self.prev.get(s["id"])
                if pp:
                    vel = [(p[j] - pp[0][j]) / dt for j in range(3)]; spd = math.sqrt(sum(a * a for a in vel))
                    v[n + "vx"], v[n + "vy"], v[n + "vz"] = vel; v[n + "speed"] = round(spd, 3)
                    v[n + "accel"] = round((spd - pp[1]) / dt, 3)
                    v[n + "yaw_deg"] = round(math.degrees(math.atan2(vel[0], vel[2])), 1) if spd > 0.3 else None
                    self.prev[s["id"]] = (p, spd)
                else: self.prev[s["id"]] = (p, 0.0)
                v[n + "dist_to_player"] = round(math.dist(p, player["pos"]), 3)
                v[n + "bearing_deg"] = round(math.degrees(math.atan2(p[0] - player["pos"][0], p[2] - player["pos"][2])), 1)
            v["game.racer_count"] = len(subs)
            v["admin.marker"] = self.marker; v["admin.override_count"] = self.override_count; v["admin.last_override"] = self.last_override
            v["sys.stream_running"] = 1; v["sys.stream_viewers"] = server_state["viewers"]
            v["sys.fps"] = None
            self.marker = ""
            self.frame = {"r": r, "subs": subs, "live": self.live}
            self.seq += 1
            v["_seq"] = self.seq
            self.cur = v
            self.rows.append(v); self.rows = self.rows[-6000:]
            self.ri += 1
            if self.ri >= len(rows): self.ri, self.si = 0, (self.si + 1) % len(self.sessions)

    def telemetry_json(self):
        with self.lock:
            v = dict(self.cur); seq = v.pop("_seq")
            return json.dumps({"t": v["sys.time_s"], "seq": seq, "cols": len(v), "vars": v})

    def csv(self):
        with self.lock:
            out = [",".join(self.columns)]
            for r in self.rows:
                out.append(",".join("" if r.get(c) is None else ('"%s"' % str(r[c]).replace('"', '""') if isinstance(r[c], str) else str(r[c])) for c in self.columns))
            return "\n".join(out) + "\n"

server_state = {"viewers": 0}

def font(sz):
    for p in ("/usr/share/fonts/truetype/dejavu/DejaVuSansMono-Bold.ttf", "/usr/share/fonts/dejavu/DejaVuSansMono-Bold.ttf"):
        if os.path.exists(p): return ImageFont.truetype(p, sz)
    return ImageFont.load_default()

def render(rp, cam, w, h):
    """Top-down diagram of the replayed scene, framed like the camera would frame it. Clearly labelled MOCK."""
    f = rp.frame
    img = Image.new("RGB", (w, h), (14, 30, 38)); d = ImageDraw.Draw(img)
    if not f: return img
    subs = f["subs"]; pl = next((s for s in subs if s["id"] == "player"), subs[0])["pos"]
    span = {0: 70, 1: 22, 2: 34, 3: 9}[cam]
    cx, cz = (pl[0], pl[2])
    if cam == 0: cx, cz = sum(s["pos"][0] for s in subs) / len(subs), sum(s["pos"][2] for s in subs) / len(subs)
    sc = w / span
    for gx in range(-200, 200, 10):
        X = (gx - cx) * sc + w / 2; d.line([(X, 0), (X, h)], fill=(24, 48, 58))
    for gz in range(-200, 200, 10):
        Z = h / 2 - (gz - cz) * sc; d.line([(0, Z), (w, Z)], fill=(24, 48, 58))
    for s in subs:
        x, z = (s["pos"][0] - cx) * sc + w / 2, h / 2 - (s["pos"][2] - cz) * sc
        col = (53, 224, 138) if s["id"] == "player" else (92, 184, 255)
        r = max(5, w * (0.02 if cam != 3 else 0.06)); d.ellipse([x - r, z - r, x + r, z + r], fill=col)
        d.text((x + r + 3, z - 6), s["id"], fill=(230, 240, 245), font=font(max(10, h // 24)))
    d.rectangle([0, 0, w - 1, h - 1], outline=(255, 59, 71) if f["live"] == cam else (60, 80, 90), width=3 if f["live"] == cam else 1)
    d.text((w - 8 - 9 * max(12, h // 14), h - max(16, h // 12) * 2), f"{CAMS[cam]}", fill=(255, 255, 255), font=font(max(12, h // 14)))
    d.text((8, h - max(16, h // 12)), "MOCK picture (diagram, not Unity)", fill=(255, 194, 71), font=font(max(10, h // 28)))
    return img

def jpeg(img, q=70):
    b = io.BytesIO(); img.save(b, "JPEG", quality=q); return b.getvalue()

class H(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    rp = None; admin_html = b""; key = ""
    def log_message(self, *a): pass
    def _send(self, code, ctype, body, extra=None):
        self.send_response(code); self.send_header("Content-Type", ctype); self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "no-store"); self.send_header("Access-Control-Allow-Origin", "*")
        for k, v in (extra or {}).items(): self.send_header(k, v)
        self.end_headers(); self.wfile.write(body)
    def do_GET(self):
        u = urllib.parse.urlparse(self.path); q = {k: v[0] for k, v in urllib.parse.parse_qs(u.query).items()}; p = u.path
        if self.key and q.get("key") != self.key and p not in ("/api/ping",):
            return self._send(401, "application/json", b'{"ok":false,"error":"access key required"}')
        rp = self.rp
        if p in ("/", "/admin", "/admin.html"): return self._send(200, "text/html; charset=utf-8", self.admin_html)
        if p == "/api/ping": return self._send(200, "application/json", b'{"ok":true}')
        if p == "/api/state": return self._send(200, "application/json", json.dumps({"live": CAMS[rp.live], "auto": rp.auto}).encode())
        if p == "/api/telemetry": return self._send(200, "application/json", rp.telemetry_json().encode())
        if p == "/api/export.csv":
            return self._send(200, "text/csv; charset=utf-8", rp.csv().encode(), {"Content-Disposition": 'attachment; filename="session_mock.csv"'})
        if p == "/api/save":
            fn = os.path.join(rp.csv_dir, "snapshot_%d.csv" % int(time.time())); open(fn, "w").write(rp.csv())
            return self._send(200, "application/json", json.dumps({"ok": True, "path": fn}).encode())
        if p == "/api/mark":
            rp.marker = q.get("label", "marker"); return self._send(200, "application/json", b'{"ok":true}')
        if p == "/api/override":
            done = []
            with rp.lock:
                if q.get("cam", "") != "":
                    c = q["cam"].lower(); idx = int(c) if c.isdigit() else {"wide": 0, "follow": 1, "orbit": 2, "closeup": 3}.get(c, -1)
                    if idx < 0 or idx > 3: return self._send(400, "application/json", b'{"ok":false,"error":"cam must be 0-3"}')
                    rp.forced, rp.auto = idx, False; done.append("cam=" + CAMS[idx]); rp.last_override = done[-1]
                if q.get("auto", "") != "":
                    rp.auto = q["auto"] in ("1", "true"); done.append("auto=%d" % rp.auto); rp.last_override = done[-1]
                    if not rp.auto and rp.forced is None: rp.forced = rp.live
                if q.get("brain", "") != "":
                    if q["brain"] not in ("rule", "learned"): return self._send(400, "application/json", b'{"ok":false,"error":"brain must be rule or learned"}')
                    rp.brain = q["brain"].capitalize(); done.append("brain=" + rp.brain); rp.last_override = done[-1]
                if not done: return self._send(400, "application/json", b'{"ok":false,"error":"give cam=, auto= or brain="}')
                rp.override_count += len(done)
            return self._send(200, "application/json", json.dumps({"ok": True, "queued": ",".join(done)}).encode())
        if p.startswith("/feed/"):
            name = p[6:]; single = name.endswith(".jpg"); stem = name.rsplit(".", 1)[0]
            def frame():
                if stem == "program": return render(rp, rp.live, 1280, 720)
                if stem == "panel":
                    im = Image.new("RGB", (1280, 720))
                    for i in range(4): im.paste(render(rp, i, 640, 360), ((i % 2) * 640, (i // 2) * 360))
                    return im
                if stem.startswith("cam") and stem[3:].isdigit() and int(stem[3:]) < 4: return render(rp, int(stem[3:]), 640, 360)
                return None
            if frame() is None: return self._send(404, "text/plain", b"no such feed")
            if single: return self._send(200, "image/jpeg", jpeg(frame()))
            self.send_response(200); self.send_header("Content-Type", "multipart/x-mixed-replace; boundary=frame"); self.send_header("Cache-Control", "no-store")
            self.send_header("Access-Control-Allow-Origin", "*"); self.send_header("Connection", "close"); self.end_headers()
            server_state["viewers"] += 1
            try:
                while True:
                    b = jpeg(frame(), 72)
                    self.wfile.write(b"--frame\r\nContent-Type: image/jpeg\r\nContent-Length: %d\r\n\r\n" % len(b) + b + b"\r\n"); self.wfile.flush()
                    time.sleep(1 / 15)
            except Exception: pass
            finally: server_state["viewers"] -= 1
            return
        self._send(404, "text/plain", b"not found")

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--port", type=int, default=8080); ap.add_argument("--admin", default=os.path.join(HERE, "admin.html"))
    ap.add_argument("--data", default=os.path.join(HERE, "pilot_data")); ap.add_argument("--columns", default=os.path.join(HERE, "columns.txt"))
    ap.add_argument("--key", default="")
    a = ap.parse_args()
    cols = open(a.columns).read().strip().split(",")
    rp = Replay(load_sessions(a.data), cols); rp.step()
    H.rp, H.admin_html, H.key = rp, open(a.admin, "rb").read(), a.key
    def loop():
        while True: time.sleep(0.1); rp.step()
    threading.Thread(target=loop, daemon=True).start()
    ThreadingHTTPServer.daemon_threads = True
    print("mock game server on http://127.0.0.1:%d/admin  (%d columns, %d sessions)" % (a.port, len(cols), len(rp.sessions)), flush=True)
    ThreadingHTTPServer(("0.0.0.0", a.port), H).serve_forever()

if __name__ == "__main__":
    main()
