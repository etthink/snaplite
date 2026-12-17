# -*- coding: utf-8 -*-
"""SnapLite 本地 OCR 服务：常驻 127.0.0.1:57321，RapidOCR / PP-OCRv6，返回带坐标的识别结果。"""
import json
import socket
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

import cv2
import numpy as np

PORT = 57321
_init_lock = threading.Lock()
_engine = None


def get_engine():
    global _engine
    if _engine is None:
        with _init_lock:
            if _engine is None:
                from rapidocr import RapidOCR
                _engine = RapidOCR(params={"EngineConfig.onnxruntime.intra_op_num_threads": 8})
    return _engine


def do_ocr(img):
    t0 = time.time()
    res = get_engine()(img)
    ms = int((time.time() - t0) * 1000)
    lines = []
    txts = getattr(res, "txts", None)
    boxes = getattr(res, "boxes", None)
    scores = getattr(res, "scores", None)
    if txts is not None and boxes is not None:
        if scores is None:
            scores = [1.0] * len(txts)
        for txt, box, sc in zip(txts, boxes, scores):
            pts = [[float(p[0]), float(p[1])] for p in box]
            lines.append({"t": str(txt), "b": pts, "s": float(sc)})
    return ms, lines


class Handler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def _send(self, obj, code=200):
        body = json.dumps(obj, ensure_ascii=False).encode("utf-8")
        self.send_response(code)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_GET(self):
        if self.path.startswith("/ping"):
            self._send({"ok": True, "ready": _engine is not None})
        elif self.path.startswith("/shutdown"):
            self._send({"ok": True})
            threading.Thread(target=self.server.shutdown, daemon=True).start()
        else:
            self._send({"ok": False, "err": "not found"}, 404)

    def do_POST(self):
        if not self.path.startswith("/ocr"):
            self._send({"ok": False, "err": "not found"}, 404)
            return
        try:
            n = int(self.headers.get("Content-Length", "0"))
            data = self.rfile.read(n) if n > 0 else b""
            if not data:
                self._send({"ok": False, "err": "empty body"})
                return
            arr = np.frombuffer(data, dtype=np.uint8)
            img = cv2.imdecode(arr, cv2.IMREAD_COLOR)
            if img is None:
                self._send({"ok": False, "err": "image decode failed"})
                return
            ms, lines = do_ocr(img)
            self._send({"ok": True, "ms": ms, "lines": lines})
        except Exception as e:
            self._send({"ok": False, "err": "%s: %s" % (type(e).__name__, e)})

    def log_message(self, *args):
        pass


def main():
    # 单实例：端口已被占用说明已有服务在跑，直接退出
    try:
        with socket.create_connection(("127.0.0.1", PORT), timeout=1.0):
            return
    except Exception:
        pass
    threading.Thread(target=get_engine, daemon=True).start()
    srv = ThreadingHTTPServer(("127.0.0.1", PORT), Handler)
    srv.daemon_threads = True
    srv.serve_forever()


if __name__ == "__main__":
    main()
