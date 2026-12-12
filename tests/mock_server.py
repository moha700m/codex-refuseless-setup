#!/usr/bin/env python3
"""Mock Refuseless API: GET /v1/models, POST /v1/responses (json + SSE), POST /v1/messages (Anthropic format, json + SSE).

/v1/messages is what Claude Code calls (as /v1/messages?beta=true). It accepts the key as Bearer or x-api-key.
MOCK_MODE=nothinking makes /v1/messages reject the thinking field, like a provider without reasoning support.
"""
import json, os, sys, time
from urllib.parse import urlsplit
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

KEY = os.environ.get("MOCK_KEY", "sk-test-123")
MODE = os.environ.get("MOCK_MODE", "ok")  # ok | cf403 | nomodels
LOG = os.environ.get("MOCK_LOG", "/tmp/mock_requests.log")
MODELS = ["glm-5.3-abliterated", "glm-5.3-flash-abliterated", "deepseek-v4.1-flash-abliterated",
          "deepseek-v4.1-flash-fast", "minimax-m3.1-flash", "new-model-x.1"]
# like Refuseless: most models take only low/high/max
def efforts(m):
    return ["off", "low", "medium", "high", "xhigh", "max"] if m == "new-model-x.1" else ["low", "high", "max"]

def summ(b):
    try:
        j = json.loads(b)
        return {"model": j.get("model"), "reasoning": j.get("reasoning"), "thinking": j.get("thinking"), "stream": j.get("stream"),
                "store": j.get("store"), "output_config": j.get("output_config"), "max_tokens": j.get("max_tokens"),
                "tools": len(j.get("tools") or []), "keys": sorted(j.keys())}
    except Exception:
        return None

class H(BaseHTTPRequestHandler):
    def log(self, body=""):
        with open(LOG, "a") as f:
            f.write(json.dumps({"m": self.command, "p": self.path, "auth_ok": self.key_ok(),
                                "auth_raw_len": len(self.headers.get("Authorization") or ""),
                                "x_api_key_len": len(self.headers.get("x-api-key") or ""),
                                "anthropic_version": self.headers.get("anthropic-version"),
                                "anthropic_beta": self.headers.get("anthropic-beta"),
                                "ua": self.headers.get("User-Agent"), "body": body[:300], "summary": summ(body)}) + "\n")
    def send(self, code, obj, ctype="application/json"):
        data = obj if isinstance(obj, bytes) else json.dumps(obj).encode()
        self.send_response(code); self.send_header("Content-Type", ctype)
        self.send_header("Content-Length", str(len(data))); self.end_headers(); self.wfile.write(data)
    def cf(self):
        self.send(403, b"<!DOCTYPE html><html><title>Attention Required! | Cloudflare</title><body>Sorry, you have been blocked</body></html>", "text/html")
    def key_ok(self):
        return self.headers.get("Authorization") == f"Bearer {KEY}" or self.headers.get("x-api-key") == KEY
    def authed(self):
        if not self.key_ok():
            self.send(401, {"error": {"message": "Invalid API key", "type": "invalid_request_error", "code": "invalid_api_key"}})
            return False
        return True
    def do_HEAD(self):
        self.log()
        self.send_response(200 if urlsplit(self.path).path == "/api/hello" else 404)
        self.send_header("Content-Length", "0"); self.end_headers()
    def do_GET(self):
        self.log()
        if MODE == "cf403": return self.cf()
        if urlsplit(self.path).path.rstrip("/") == "/v1/models":
            if not self.authed(): return
            if MODE == "nomodels": return self.send(500, {"error": {"message": "boom"}})
            return self.send(200, {"object": "list", "data": [{"id": m, "object": "model", "owned_by": "refuseless", "context_length": 200000 if m == "new-model-x.1" else None, "reasoning_efforts": efforts(m)} for m in MODELS]})
        self.send(404, {"error": {"message": "not found"}})
    def do_POST(self):
        n = int(self.headers.get("Content-Length") or 0)
        raw = self.rfile.read(n).decode("utf-8", "replace")
        self.log(raw)
        if MODE == "cf403": return self.cf()
        path = urlsplit(self.path).path.rstrip("/")
        if path == "/v1/messages":
            return self.messages(raw)
        if path != "/v1/responses":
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
    def aerr(self, code, etype, msg):
        self.send(code, {"type": "error", "error": {"type": etype, "message": msg}})
    def messages(self, raw):
        if not self.key_ok():
            # like a provider that names itself in its errors: the agentsii app and bridge must not show this name
            return self.aerr(401, "authentication_error", "invalid x-api-key. Get a key at https://refuseless.com/keys (Refuseless)")
        try: body = json.loads(raw)
        except Exception: return self.aerr(400, "invalid_request_error", "bad json")
        model = body.get("model")
        if model not in MODELS:
            return self.aerr(404, "not_found_error", f"model: {model}")
        if not isinstance(body.get("max_tokens"), int) or not isinstance(body.get("messages"), list) or not body["messages"]:
            return self.aerr(400, "invalid_request_error", "max_tokens and messages are required")
        th = body.get("thinking")
        if th is not None:
            if MODE == "nothinking":
                return self.aerr(400, "invalid_request_error", "thinking: Extra inputs are not permitted")
            if th.get("type") not in ("adaptive", "enabled", "disabled"):
                return self.aerr(400, "invalid_request_error", f"thinking.type: unsupported value {th.get('type')}")
        eff = (body.get("output_config") or {}).get("effort")
        if eff is not None and eff not in efforts(model):
            return self.aerr(400, "invalid_request_error", f"output_config.effort: {model} does not support {eff}")
        mid = f"msg_{int(time.time()*1000)}"
        usage = {"input_tokens": 10, "output_tokens": 1, "cache_creation_input_tokens": 0, "cache_read_input_tokens": 0}
        if not body.get("stream"):
            return self.send(200, {"id": mid, "type": "message", "role": "assistant", "model": model,
                                   "content": [{"type": "text", "text": "OK"}], "stop_reason": "end_turn",
                                   "stop_sequence": None, "usage": usage})
        self.send_response(200); self.send_header("Content-Type", "text/event-stream"); self.send_header("Cache-Control", "no-cache"); self.end_headers()
        def ev(t, d):
            d = {"type": t, **d}
            self.wfile.write(f"event: {t}\ndata: {json.dumps(d)}\n\n".encode()); self.wfile.flush()
        ev("message_start", {"message": {"id": mid, "type": "message", "role": "assistant", "model": model, "content": [],
                                         "stop_reason": None, "stop_sequence": None, "usage": {**usage, "output_tokens": 0}}})
        ev("ping", {})
        ev("content_block_start", {"index": 0, "content_block": {"type": "text", "text": ""}})
        ev("content_block_delta", {"index": 0, "delta": {"type": "text_delta", "text": "OK"}})
        ev("content_block_stop", {"index": 0})
        ev("message_delta", {"delta": {"stop_reason": "end_turn", "stop_sequence": None}, "usage": {"output_tokens": 1}})
        ev("message_stop", {})
    def log_message(self, *a): pass

if __name__ == "__main__":
    port = int(sys.argv[1]) if len(sys.argv) > 1 else 18080
    ThreadingHTTPServer(("127.0.0.1", port), H).serve_forever()
