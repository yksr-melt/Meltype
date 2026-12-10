#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors
"""NativeAOT でビルドしたプラグインの子プロセスが、プラグインを動かして答え、制限で止めるかを確かめる。

python3 src/Meltype.Plugins/tests/test-plugin-host.py path/to/meltype-plugins
Core のテスト (PluginTests) は子プロセスを JIT で動かすので、Jint と fetch・localStorage が NativeAOT で動くかはここで確かめる。
"""

import argparse
import json
import subprocess
import tempfile
import threading
import unittest
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

PLUGINS = {
    "omikuji.js": 'function convert(input) { return input.reading === "おみくじ" ? ["大吉"] : null; }',
    "outside.js": """function convert(input) {
  if (input.reading !== "そと") return null;
  return [[typeof require, typeof process, typeof System, typeof importNamespace].join(",")];
}""",
    "counter.js": """console.log("よみこみ");
let calls = 0;
function convert(input) {
  if (input.reading !== "かず") return null;
  calls++;
  const saved = Number(localStorage.getItem("saved") ?? 0) + 1;
  localStorage.setItem("saved", String(saved));
  console.log("かず", { calls, saved });
  return [`${calls}/${saved}`];
}""",
    "lan.js": """async function convert(input) {
  if (input.reading !== "らん") return null;
  try { await fetch("http://192.168.0.1/"); return ["つながった"]; } catch (e) { return [e.message.includes("LAN") ? "LAN" : e.message]; }
}""",
    # しっぱい で制限に当たり、あと で同じプラグインがまだ動くか
    "async.js": 'async function convert(input) { if (input.reading === "しっぱい") throw new Error("あとで"); return null; }',
    "loop.js": 'function convert(input) { if (input.reading === "しっぱい") while (true) {} return input.reading === "あと" ? ["loop"] : null; }',
    "memory.js": """function convert(input) {
  if (input.reading === "しっぱい") { const a = []; while (true) a.push("x".repeat(100000) + a.length); }
  return input.reading === "あと" ? ["memory"] : null;
}""",
    "pending.js": 'async function convert(input) { if (input.reading === "しっぱい") await new Promise(() => {}); return null; }',
    "recursion.js": """function f() { return f(); }
function convert(input) { return input.reading === "しっぱい" ? [String(f())] : input.reading === "あと" ? ["recursion"] : null; }""",
    "regex.js": 'function convert(input) { return input.reading === "しっぱい" ? [String(/^(a+)+$/.test("a".repeat(40) + "b"))] : null; }',
    "throw.js": 'function convert(input) {\n  if (input.reading === "しっぱい") throw new Error("だめ");\n  return null;\n}',
}

READINGS = ["おみくじ", "そと", "かず", "かず", "てんき", "らん", "しっぱい", "あと"]


class WordHandler(BaseHTTPRequestHandler):
    def do_GET(self):
        self.server.requests.append((self.path, self.headers.get("X-Meltype")))
        body = json.dumps({"word": "天気"}, ensure_ascii=False).encode()
        self.send_response(200)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def log_message(self, format, *args):
        pass


class PluginHostTests(unittest.TestCase):
    host_path = None

    @classmethod
    def setUpClass(cls):
        server = ThreadingHTTPServer(("127.0.0.1", 0), WordHandler)
        server.requests = []
        threading.Thread(target=server.serve_forever, daemon=True).start()
        cls.addClassCleanup(server.shutdown)
        cls.server = server
        directory = tempfile.TemporaryDirectory(prefix="meltype-plugins-")
        cls.addClassCleanup(directory.cleanup)
        cls.directory = Path(directory.name)
        plugins = dict(PLUGINS, **{"net.js": """async function convert(input) {
  if (input.reading !== "てんき") return null;
  const response = await fetch("http://127.0.0.1:%d/word?q=" + encodeURIComponent(input.reading), { headers: { "X-Meltype": "1" } });
  return [response.status + " " + response.headers.get("Content-Type") + " " + (await response.json()).word];
}""" % server.server_address[1]})
        for name, source in plugins.items():
            (cls.directory / name).write_text(source, encoding="utf-8")
        cls.ready, *cls.responses = cls.run_host(READINGS)
        # 起動し直しても localStorage は残り、グローバルの値は残らない
        cls.again = cls.run_host(["かず"])

    @classmethod
    def run_host(cls, readings):
        # 標準入力を閉じると子プロセスは終わる
        result = subprocess.run(
            [str(cls.host_path), str(cls.directory)],
            input="".join(json.dumps({"reading": r}, ensure_ascii=False) + "\n" for r in readings),
            capture_output=True, encoding="utf-8", timeout=120, check=True)
        # 1 行目は起動したときの応答 (読めなかったプラグインと、読み込みで書いたログ)、続いて要求ごとに 1 行
        return [json.loads(line) for line in result.stdout.splitlines()]

    def answer(self, reading):
        return self.responses[READINGS.index(reading)]

    def test_loads_every_plugin(self):
        self.assertEqual({"candidates": [], "errors": [], "logs": [{"plugin": "counter.js", "message": "よみこみ"}]}, self.ready)
        self.assertEqual(len(READINGS), len(self.responses))

    def test_answers_with_the_plugins_candidates(self):
        self.assertEqual(["大吉"], self.answer("おみくじ")["candidates"])

    def test_plugin_cannot_run_programs_or_use_dotnet(self):
        self.assertEqual(["undefined,undefined,undefined,undefined"], self.answer("そと")["candidates"])

    def test_plugin_keeps_its_state_and_local_storage(self):
        self.assertEqual(["1/1"], self.responses[2]["candidates"])
        self.assertEqual([{"plugin": "counter.js", "message": 'かず {"calls":1,"saved":1}'}], self.responses[2]["logs"])
        self.assertEqual(["2/2"], self.responses[3]["candidates"])
        self.assertEqual(["1/3"], self.again[1]["candidates"])
        self.assertEqual({"saved": "3"}, json.loads((self.directory / "storage" / "counter.json").read_text(encoding="utf-8")))

    def test_plugin_can_fetch(self):
        self.assertEqual(["200 application/json; charset=utf-8 天気"], self.answer("てんき")["candidates"])
        self.assertEqual([("/word?q=%E3%81%A6%E3%82%93%E3%81%8D", "1")], self.server.requests)

    def test_plugin_cannot_fetch_the_local_network(self):
        self.assertEqual(["LAN"], self.answer("らん")["candidates"])

    def test_stops_plugins_by_the_limits(self):
        reasons = {e["plugin"]: e["reason"] for e in self.answer("しっぱい")["errors"]}
        self.assertEqual({"async.js", "loop.js", "memory.js", "pending.js", "recursion.js", "regex.js", "throw.js"}, set(reasons))
        self.assertEqual("例外 (async)", reasons["async.js"])
        self.assertEqual("5 秒を超えたので止めました", reasons["loop.js"])
        self.assertIn("メモリ", reasons["memory.js"])
        self.assertEqual("5 秒を超えたので止めました", reasons["pending.js"])
        self.assertEqual("再帰が深すぎるので止めました", reasons["recursion.js"])
        self.assertIn("正規表現", reasons["regex.js"])
        self.assertEqual("例外 (2 行目)", reasons["throw.js"])

    def test_stopped_plugins_still_answer(self):
        self.assertEqual({"candidates": ["loop", "memory", "recursion"], "errors": [], "logs": []}, self.answer("あと"))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("host", type=Path)
    args = parser.parse_args()
    PluginHostTests.host_path = args.host.resolve(strict=True)
    unittest.main(argv=[__file__], verbosity=2)
