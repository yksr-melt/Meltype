#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors
"""native/mozc/merge-ut-dictionary.py のテスト。

Mozc の代わりに、id.def と辞書だけを持つ小さな偽の Mozc を作り、file:// に置いた偽の Mozc-UT の辞書を統合する。
本物の Mozc も Mozc-UT の辞書も、ネットワークも要らない。

python3 native/mozc/tests/test_merge_ut_dictionary.py
"""

import bz2
import contextlib
import hashlib
import importlib.util
import io
import tempfile
import unittest
from pathlib import Path

SCRIPT = Path(__file__).resolve().parents[1] / "merge-ut-dictionary.py"
COMMIT = "0123456789abcdef0123456789abcdef01234567"
# 偽の Mozc の 名詞,一般 の品詞 ID。Mozc-UT の辞書は作ったときの ID (1843) で書かれている
ID_DEF = "1841 名詞,一般,*,*,*,*,*\n1851 名詞,固有名詞,一般,*,*,*,*\n"


def load_module():
    spec = importlib.util.spec_from_file_location("merge_ut_dictionary", SCRIPT)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


merge_ut = load_module()


class MergeUtDictionaryTest(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        root = Path(self.temp.name)
        self.mozc = root / "mozc" / "src"
        dictionary = self.mozc / "data" / "dictionary_oss"
        dictionary.mkdir(parents=True)
        (dictionary / "id.def").write_text(ID_DEF, encoding="utf-8")
        (dictionary / "BUILD.bazel").write_text('        "dictionary09.txt",\n        "dictionary_ut.txt",\n', encoding="utf-8")
        (dictionary / "dictionary00.txt").write_text("はたけ\t1841\t1841\t5000\t畑\n", encoding="utf-8")
        self.output = dictionary / "dictionary_ut.txt"
        self.served = root / "served"
        self.served.mkdir()
        self.cache = root / "cache"
        self.list = root / "UT_DICTIONARIES"
        self.sources: list[str] = []

    def tearDown(self):
        self.temp.cleanup()

    def serve(self, name: str, *lines: str, sha256: str | None = None) -> None:
        data = bz2.compress(("\n".join(lines) + "\n").encode("utf-8"))
        (self.served / f"{name}.txt.bz2").write_bytes(data)
        self.sources.append(f"{name}\t{COMMIT}\t{sha256 or hashlib.sha256(data).hexdigest()}")
        self.list.write_text("# コメント\n" + "\n".join(self.sources) + "\n", encoding="utf-8")

    def run_script(self) -> int:
        with contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(io.StringIO()):
            try:
                return merge_ut.main(["--mozc-src", str(self.mozc), "--cache", str(self.cache),
                                      "--source", self.served.as_uri() + "/{name}.txt.bz2", "--dictionaries", str(self.list)])
            except merge_ut.MergeError:
                return merge_ut.EXIT_ERROR
            except merge_ut.DictionaryError:
                return merge_ut.EXIT_INVALID

    def lines(self) -> list[str]:
        return self.output.read_text(encoding="utf-8").splitlines()

    def test_writes_words_with_the_current_pos_id_and_the_cost_offset(self):
        self.serve("place-names", "ほげ\t1843\t1843\t8500\tホゲ", "あいう\t1843\t1843\t9000\t阿伊宇")
        self.assertEqual(self.run_script(), merge_ut.EXIT_OK)
        self.assertEqual(self.lines(), ["あいう\t1841\t1841\t10000\t阿伊宇", "ほげ\t1841\t1841\t9500\tホゲ"])

    def test_keeps_the_lowest_cost_and_skips_words_mozc_has(self):
        self.serve("place-names", "ほげ\t1843\t1843\t9000\tホゲ", "はたけ\t1843\t1843\t8000\t畑")
        self.serve("sudachidict", "ほげ\t1843\t1843\t8200\tホゲ")
        self.assertEqual(self.run_script(), merge_ut.EXIT_OK)
        self.assertEqual(self.lines(), ["ほげ\t1841\t1841\t9200\tホゲ"])

    def test_uses_the_cached_dictionary_without_fetching(self):
        self.serve("place-names", "ほげ\t1843\t1843\t8500\tホゲ")
        self.assertEqual(self.run_script(), merge_ut.EXIT_OK)
        (self.served / "place-names.txt.bz2").unlink()
        self.assertEqual(self.run_script(), merge_ut.EXIT_OK)
        self.assertEqual(self.lines(), ["ほげ\t1841\t1841\t9500\tホゲ"])

    def test_stops_when_the_sha256_differs(self):
        self.serve("place-names", "ほげ\t1843\t1843\t8500\tホゲ", sha256="0" * 64)
        self.assertEqual(self.run_script(), merge_ut.EXIT_ERROR)
        self.assertFalse(self.output.exists())

    def test_stops_on_a_line_that_is_not_a_mozc_ut_entry(self):
        for line in ["ほげ\t1843\t1843\t8500", "ほげ\t1843\t1851\t8500\tホゲ", "ほげ\t1843\t1843\tx\tホゲ"]:
            with self.subTest(line=line):
                self.sources.clear()
                self.serve(f"broken-{len(line)}", line)
                self.assertEqual(self.run_script(), merge_ut.EXIT_INVALID)

    def test_skips_words_whose_reading_is_not_hiragana(self):
        self.serve("skk-jisyo", "ど、にち\t1843\t1843\t8000\t土、日", "ほげ\t1843\t1843\t8500\tホゲ")
        self.assertEqual(self.run_script(), merge_ut.EXIT_OK)
        self.assertEqual(self.lines(), ["ほげ\t1841\t1841\t9500\tホゲ"])

    def test_stops_when_build_bazel_does_not_include_the_output(self):
        (self.mozc / "data" / "dictionary_oss" / "BUILD.bazel").write_text('        "dictionary09.txt",\n', encoding="utf-8")
        self.serve("place-names", "ほげ\t1843\t1843\t8500\tホゲ")
        self.assertEqual(self.run_script(), merge_ut.EXIT_ERROR)

    def test_pinned_dictionaries_are_well_formed(self):
        names = [source.name for source in merge_ut.read_sources(merge_ut.DICTIONARIES)]
        self.assertNotIn("jawiki", names)
        self.assertNotIn("alt-cannadic", names)


if __name__ == "__main__":
    unittest.main()
