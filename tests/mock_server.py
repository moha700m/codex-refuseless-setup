#!/usr/bin/env python3
"""Mock Refuseless API: GET /v1/models, POST /v1/responses (json + SSE)."""
import json, os, sys, time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

KEY = os.environ.get("MOCK_KEY", "sk-test-123")
MODE = os.environ.get("MOCK_MODE", "ok")  # ok | cf403 | nomodels
LOG = os.environ.get("MOCK_LOG", "/tmp/mock_requests.log")
MODELS = ["glm-5.3-abliterated", "glm-5.3-flash-abliterated", "deepseek-v4.1-flash-abliterated",
          "deepseek-v4.1-flash-fast", "minimax-m3.1-flash", "new-model-x.1"]

def summ(b):
    try:
        j = json.loads(b); return {"model": j.get("model"), "reasoning": j.get("reasoning"), "stream": j.get("stream"), "store": j.get("store")}
    except Exception:
        return None

class H(BaseHTTPRequestHandler):
    def log(self, body=""):
        with open(LOG, "a") as f:
            f.write(json.dumps({"m": self.command, "p": self.path, "auth_ok": self.headers.get("Authorization") == f"Bearer {KEY}",
                                "auth_raw_len": len(self.headers.get("Authorization") or ""),
                                "ua": self.headers.get("User-Agent"), "body": body[:300], "summary": summ(body)}) + "\n")
    def send(self, code, obj, ctype="application/json"):
        data = obj if isinstance(obj, bytes) else json.dumps(obj).encode()
        self.send_response(code); self.send_header("Content-Type", ctype)
        self.send_header("Content-Length", str(len(data))); self.end_headers(); self.wfile.write(data)
    def cf(self):
        self.send(403, b"<!DOCTYPE html><html><title>Attention Required! | Cloudflare</title><body>Sorry, you have been blocked</body></html>", "text/html")
    def authed(self):
        if self.headers.get("Authorization") != f"Bearer {KEY}":
            self.send(401, {"error": {"message": "Invalid API key", "type": "invalid_request_error", "code": "invalid_api_key"}})
            return False
        return True
    def do_GET(self):
        self.log()
        if MODE == "cf403": return self.cf()
        if self.path.rstrip("/") == "/v1/models":
            if not self.authed(): return
            if MODE == "nomodels": return self.send(500, {"error": {"message": "boom"}})
            return self.send(200, {"object": "list", "data": [{"id": m, "object": "model", "owned_by": "refuseless", "context_length": 200000 if m == "new-model-x.1" else None} for m in MODELS]})
        self.send(404, {"error": {"message": "not found"}})
    def do_POST(self):
        n = int(self.headers.get("Content-Length") or 0)
        raw = self.rfile.read(n).decode("utf-8", "replace")
        self.log(raw)
        if MODE == "cf403": return self.cf()
        if self.path.rstrip("/") != "/v1/responses":
            return self.send(404, {"error": {"message": "not found"}})
        if not self.authed(): return
        try: body = json.loads(raw)
        except Exception: return self.send(400, {"error": {"message": "bad json"}})
        model = body.get("model")
        if model not in MODELS:
            return self.send(404, {"error": {"message": f"model {model} not found", "code": "model_not_found"}})
        eff = (body.get("reasoning") or {}).get("effort")
        if eff not in (None, "low", "high", "max"):
            return self.send(400, {"error": {"message": f"unsupported reasoning effort {eff}"}})
        rid = f"resp_{int(time.time()*1000)}"
        msg = {"type": "message", "id": "msg_1", "role": "assistant", "status": "completed",
               "content": [{"type": "output_text", "text": "OK", "annotations": []}]}
        usage = {"input_tokens": 10, "input_tokens_details": {"cached_tokens": 0}, "output_tokens": 1,
                 "output_tokens_details": {"reasoning_tokens": 0}, "total_tokens": 11}
        if not body.get("stream"):
            return self.send(200, {"id": rid, "object": "response", "status": "completed", "model": model, "output": [msg], "usage": usage})
        self.send_response(200); self.send_header("Content-Type", "text/event-stream"); self.end_headers()
        def ev(t, d):
            d["type"] = t
            self.wfile.write(f"event: {t}\ndata: {json.dumps(d)}\n\n".encode()); self.wfile.flush()
        ev("response.created", {"response": {"id": rid, "status": "in_progress", "model": model}})
        ev("response.output_item.added", {"output_index": 0, "item": {**msg, "status": "in_progress", "content": []}})
        ev("response.output_text.delta", {"item_id": "msg_1", "output_index": 0, "content_index": 0, "delta": "OK"})
        ev("response.output_item.done", {"output_index": 0, "item": msg})
        ev("response.completed", {"response": {"id": rid, "status": "completed", "model": model, "output": [msg], "usage": usage}})
    def log_message(self, *a): pass

if __name__ == "__main__":
    port = int(sys.argv[1]) if len(sys.argv) > 1 else 18080
    ThreadingHTTPServer(("127.0.0.1", port), H).serve_forever()
