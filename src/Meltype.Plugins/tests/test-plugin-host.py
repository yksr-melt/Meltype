#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors
"""NativeAOT でビルドしたプラグインの子プロセスが、プラグインを動かして答え、制限で止めるかを確かめる。

python3 src/Meltype.Plugins/tests/test-plugin-host.py path/to/meltype-plugins
Core のテスト (PluginTests) は子プロセスを JIT で動かすので、Jint が NativeAOT で動くかはここで確かめる。
"""

import argparse
import json
import subprocess
import tempfile
import unittest
from pathlib import Path

PLUGINS = {
    "omikuji.js": 'function convert(input) { return input.reading === "おみくじ" ? ["大吉"] : null; }',
    "outside.js": """function convert(input) {
  if (input.reading !== "そと") return null;
  return [[typeof require, typeof fetch, typeof process, typeof System, typeof importNamespace].join(",")];
}""",
    "loop.js": "function convert(input) { while (true) {} }",
    "throw.js": 'function convert(input) {\n  throw new Error("だめ");\n}',
    "recursion.js": "function f() { return f(); }\nfunction convert(input) { return [String(f())]; }",
    "regex.js": 'function convert(input) { return [String(/^(a+)+$/.test("a".repeat(40) + "b"))]; }',
}


class PluginHostTests(unittest.TestCase):
    host_path = None

    @classmethod
    def setUpClass(cls):
        directory = tempfile.TemporaryDirectory(prefix="meltype-plugins-")
        cls.addClassCleanup(directory.cleanup)
        for name, source in PLUGINS.items():
            (Path(directory.name) / name).write_text(source, encoding="utf-8")
        requests = [{"reading": "おみくじ"}, {"reading": "そと"}]
        # 標準入力を閉じると子プロセスは終わる
        result = subprocess.run(
            [str(cls.host_path), directory.name],
            input="".join(json.dumps(r, ensure_ascii=False) + "\n" for r in requests),
            capture_output=True, encoding="utf-8", timeout=60, check=True)
        # 1 行目は起動したときの応答 (読めなかったプラグイン)、続いて要求ごとに 1 行
        cls.ready, *cls.responses = (json.loads(line) for line in result.stdout.splitlines())

    def test_loads_every_plugin(self):
        self.assertEqual({"candidates": [], "errors": []}, self.ready)
        self.assertEqual(2, len(self.responses))

    def test_answers_with_the_plugins_candidates(self):
        self.assertEqual(["大吉"], self.responses[0]["candidates"])

    def test_plugin_cannot_reach_outside(self):
        self.assertEqual(["undefined,undefined,undefined,undefined,undefined"], self.responses[1]["candidates"])

    def test_stops_plugins_by_the_limits(self):
        for response in self.responses:
            reasons = {e["plugin"]: e["reason"] for e in response["errors"]}
            self.assertEqual({"loop.js", "throw.js", "recursion.js", "regex.js"}, set(reasons))
            self.assertIn("ms を超えたので止めました", reasons["loop.js"])
            self.assertEqual("例外 (2 行目)", reasons["throw.js"])
            self.assertEqual("再帰が深すぎるので止めました", reasons["recursion.js"])
            self.assertIn("正規表現", reasons["regex.js"])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("host", type=Path)
    args = parser.parse_args()
    PluginHostTests.host_path = args.host.resolve(strict=True)
    unittest.main(argv=[__file__], verbosity=2)
