#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors
"""native/mozc/make-meltype-dictionary.py のテスト。

Mozc の代わりに、id.def と辞書だけを持つ小さな偽の Mozc を作って試す。本物の Mozc は要らない。

python3 native/mozc/tests/test_make_meltype_dictionary.py
"""

import importlib.util
import tempfile
import unittest
from pathlib import Path

SCRIPT = Path(__file__).resolve().parents[1] / "make-meltype-dictionary.py"

ID_DEF = "\n".join([
    "1841 名詞,サ変接続,*,*,*,*,*",
    "1851 名詞,一般,*,*,*,*,*",
    "1920 名詞,固有名詞,一般,*,*,*,*",
    "2043 名詞,数,*,*,*,*,*",
    "2591 感動詞,*,*,*,*,*,*",
]) + "\n"


def load_module():
    spec = importlib.util.spec_from_file_location("make_meltype_dictionary", SCRIPT)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class MakeMeltypeDictionaryTest(unittest.TestCase):
    def setUp(self):
        self.module = load_module()
        self.temp = tempfile.TemporaryDirectory()
        root = Path(self.temp.name)
        self.mozc = root / "mozc" / "src"
        dictionary = self.mozc / "data" / "dictionary_oss"
        dictionary.mkdir(parents=True)
        (dictionary / "id.def").write_text(ID_DEF, encoding="utf-8")
        # Mozc の辞書にある語 (はたけ → 畑)
        (dictionary / "dictionary00.txt").write_text("はたけ\t1851\t1851\t5000\t畑\n", encoding="utf-8")
        self.words = root / "words"
        self.words.mkdir()
        (self.words / "general.txt").touch()
        # special/ の Mozc に渡す辞書 (mozc.txt) と、渡さない辞書 (zenzai.txt など)
        self.special = root / "special"
        self.special.mkdir()
        (self.special / "mozc.txt").touch()

    def tearDown(self):
        self.temp.cleanup()

    def write_words(self, folder: Path, name: str, *lines: str) -> None:
        (folder / name).write_text("\n".join(lines) + "\n", encoding="utf-8")

    def run_script(self) -> list[str]:
        self.assertEqual(self.module.main(["--mozc-src", str(self.mozc), "--words", str(self.words), str(self.special / "mozc.txt")]), 0)
        return (self.mozc / "data" / "dictionary_oss" / "dictionary_meltype.txt").read_text(encoding="utf-8").splitlines()

    def test_writes_words_that_mozc_does_not_have(self):
        self.write_words(
            self.special,
            "mozc.txt",
            "# コメント",
            "#",
            "競プロ\tCLASS NOUN\tREADING きょうぷろ",
            "ブルアカ\tCLASS PROPER_NOUN\tREADING ぶるあか",
            "一学期\tCLASS NUMBER\tREADING いちがっき",
            "やないの\tCLASS INTERJECTION\tREADING やないの",
            "畑\tCLASS NOUN\tREADING はたけ",
            "歯たけ\tCLASS NOUN\tREADING はたけ",
        )
        self.assertEqual(self.run_script(), [
            "きょうぷろ\t1851\t1851\t5000\t競プロ",
            "ぶるあか\t1920\t1920\t5000\tブルアカ",
            "いちがっき\t2043\t2043\t5000\t一学期",
            "やないの\t2591\t2591\t5000\tやないの",
            "はたけ\t1851\t1851\t5000\t歯たけ",
        ])

    def test_skips_words_meltype_adds_as_candidates_or_gives_to_the_user_dictionary(self):
        self.write_words(
            self.special,
            "mozc.txt",
            "Union-Find\tCLASS NOUN\tSPELLING union-find\tREADING ゆにおんふぁいんど",
            "氣\tCLASS NOUN\tVARIANT\tREADING き",
            "競技プログラミング\tCLASS NOUN\tREADING きょうぷろ SHORTENED",
            "価格\tCLASS NOUN\tREADING かがく MISSPELLED",
            "・\tCLASS SYMBOL\tREADING なかてん",
            "誤解生む\tCLASS VERB_GODAN_M\tREADING ごかいうむ",
            "#⃣\tCLASS SYMBOL\tREADING しゃーぷ",
            "ー＞\tCLASS NOUN\tREADING ー＞",
        )
        self.write_words(self.special, "zenzai.txt", "鯖主\tCLASS NOUN\tREADING さばぬし")
        self.write_words(self.special, "cheap-zenzai-clone.txt", "したので\tCLASS NOUN\tREADING したので")
        self.assertEqual(self.run_script(), [])

    def test_writes_rare_readings_after_mozc_words(self):
        self.write_words(self.words, "names.txt", "愛旭\tCLASS PROPER_NOUN\tREADING あいあき RARE")
        self.assertEqual(self.run_script(), ["あいあき\t1920\t1920\t7000\t愛旭"])

    def test_writes_the_same_word_once_with_the_lower_cost(self):
        self.write_words(self.words, "it.txt", "競プロ\tCLASS NOUN\tREADING きょうぷろ RARE")
        self.write_words(self.special, "mozc.txt", "競プロ\tCLASS NOUN\tREADING きょうぷろ")
        self.assertEqual(self.run_script(), ["きょうぷろ\t1851\t1851\t5000\t競プロ"])


if __name__ == "__main__":
    unittest.main()
