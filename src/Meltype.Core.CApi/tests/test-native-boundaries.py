#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors
"""NativeAOT の C ABI を検証する。変換コールバックはスタブ、設定・学習は一時ディレクトリ。

python3 src/Meltype.Core.CApi/tests/test-native-boundaries.py path/to/libMeltypeNative.dylib
Linux の libMeltypeNative.so でも同じテストを実行できる。
"""

import argparse
import ctypes
import json
import os
import tempfile
import unittest
from pathlib import Path


class NativeBoundaryTests(unittest.TestCase):
    library_path = None

    @classmethod
    def setUpClass(cls):
        cls.data = tempfile.TemporaryDirectory(prefix="meltype-native-boundaries-")
        cls.addClassCleanup(cls.data.cleanup)
        # 起動時の旧データ移行も避けるため、既に存在する空のディレクトリを渡す。
        os.environ["MELTYPE_DATA_DIR"] = cls.data.name
        data = Path(cls.data.name)
        (data / "config.json").write_text(
            json.dumps({"SpaceAroundEnglish": True}), encoding="utf-8")
        # 学習データはプロセスで初回だけ読む（#558）。meltype_ime_create より前に置く。
        (data / "languages.json").write_text(
            json.dumps({
                "sushi": {
                    "English": True,
                    "Count": 2,
                    "Explicit": True,
                    "Used": "2026-10-07T00:00:00Z",
                }
            }),
            encoding="utf-8",
        )
        cls.lib = ctypes.CDLL(str(cls.library_path))
        cls.lib.meltype_init.argtypes = [ctypes.c_char_p]
        cls.lib.meltype_init.restype = ctypes.c_int
        cls.lib.meltype_ime_create.restype = ctypes.c_void_p
        cls.lib.meltype_ime_destroy.argtypes = [ctypes.c_void_p]
        cls.lib.meltype_ime_handle.argtypes = [ctypes.c_void_p, ctypes.c_char_p]
        cls.lib.meltype_ime_handle.restype = ctypes.c_void_p
        cls.lib.meltype_free.argtypes = [ctypes.c_void_p]
        cls.lib.meltype_shutdown.restype = None
        cls.lib.meltype_typed_reading.argtypes = [ctypes.c_char_p, ctypes.c_char_p]
        cls.lib.meltype_typed_reading.restype = ctypes.c_void_p
        cls.lib.meltype_user_dictionary.argtypes = [ctypes.c_char_p, ctypes.c_char_p]
        cls.lib.meltype_user_dictionary.restype = ctypes.c_void_p
        # Mozc のヘルパーを置かないフォルダー (変換はかなのまま)
        assert cls.lib.meltype_init(cls.data.name.encode()) == 0
        # 終了するときの解放は、2 回呼ばれても 1 回だけ止める (一時フォルダーを消す前に)
        cls.addClassCleanup(cls.lib.meltype_shutdown)
        cls.addClassCleanup(cls.lib.meltype_shutdown)

    def setUp(self):
        self.host = self.lib.meltype_ime_create()
        self.assertTrue(self.host, "native host creation")
        self.addCleanup(self.lib.meltype_ime_destroy, self.host)
        self.assertFalse((Path(self.data.name) / "config.json.broken").exists(), "synthetic config could not be loaded")

    def send(self, event, host=None):
        """出来事 (ImeEvent) を送り、応答 (ImeOutput) の result を返す。"""
        pointer = self.lib.meltype_ime_handle(host or self.host, json.dumps({"version": 1, "instance": "t", **event}).encode("utf-8"))
        self.assertTrue(pointer, "C ABI returned NULL")
        try:
            return json.loads(ctypes.string_at(pointer).decode("utf-8"))["result"]
        finally:
            self.lib.meltype_free(pointer)

    def key(self, scalar, vk=None, after=None, before=None, host=None):
        # 文字を入力するキーは文字だけを渡す (仮想キーコードは本体が決める)
        key = {"ch": scalar} if vk is None else {"vk": vk, "ch": scalar}
        field = {name: value for name, value in (("before", before), ("after", after)) if value is not None}
        return self.send({"type": "KeyPressed", "field": field, "key": key}, host)

    def type_text(self, text, after=None):
        for char in text:
            self.key(ord(char), after=after)

    @staticmethod
    def commit(text):
        """確定し直さない確定 (本体は項目を毎回すべて出す)"""
        return {"text": text, "removeBefore": None, "currentWord": None, "moveCaretBack": 0, "insertByPaste": False}

    def assert_pass(self, result, text=None):
        self.assertFalse(result["consumed"])
        self.assertEqual([] if text is None else [self.commit(text)], result["commits"])
        self.assertIsNone(result["view"])

    def test_bmp_accent_keeps_raw_base(self):
        self.type_text("e")
        result = self.key(0x0301)
        self.assert_pass(result, "e")
        # アプリが元イベントを 1 回受け取った場合のテキスト。IME は mark を挿入しない。
        self.assertEqual("e\u0301", result["commits"][0]["text"] + chr(0x0301))
        self.assert_pass(self.key(0x0300))

    def test_accent_after_word(self):
        self.type_text("cafe")
        self.assert_pass(self.key(0x0301), "cafe")

    def test_kana_combining_mark_keeps_display(self):
        self.type_text("ka")
        self.assert_pass(self.key(0x3099), "か")

    def test_variation_selector_keeps_display(self):
        self.type_text("ka")
        self.assert_pass(self.key(0xFE0F), "か")

    def test_supplementary_variation_selector_keeps_display(self):
        self.type_text("ka")
        self.assert_pass(self.key(0xE0100), "か")

    def test_explicit_kana_mode_wins(self):
        self.type_text("e")
        self.key(0, vk=0x75)  # F6
        self.assert_pass(self.key(0x0301), "え")

    def test_supplementary_emoji_keeps_japanese(self):
        self.type_text("kyouha")
        self.assert_pass(self.key(0x1F60A), "きょうは")

    def test_supplementary_kanji_keeps_japanese(self):
        self.type_text("kyouha")
        self.assert_pass(self.key(0x20BB7), "きょうは")

    def test_invalid_scalars_do_not_change_state(self):
        initial = self.key(ord("e"))
        for scalar in (-1, 0xD800, 0xDFFF, 0x110000, 0x7FFFFFFF):
            with self.subTest(scalar=scalar):
                result = self.key(scalar)
                self.assertFalse(result["consumed"])
                self.assertEqual([], result["commits"])
                self.assertEqual(initial["view"], result["view"])

    def test_empty_composition_passes_marks_and_emoji(self):
        for scalar in (0x0301, 0x3099, 0xFE0F, 0x1F60A, 0xE0100):
            with self.subTest(scalar=scalar):
                self.assert_pass(self.key(scalar))

    def test_next_word_still_composes_after_pass_through(self):
        self.type_text("e")
        self.assert_pass(self.key(0x0301), "e")
        self.type_text("kyouha")
        enter = self.key(0, vk=0x0D)
        self.assertTrue(enter["consumed"])
        self.assertEqual([self.commit("きょうは")], enter["commits"])
        self.assertIsNone(enter["view"])

    def test_direct_mode_passes_accent_without_commit(self):
        self.send({"type": "AlphanumericModeSelected"})
        self.assert_pass(self.key(ord("e")))
        self.assert_pass(self.key(0x0301))

    def test_kana_combining_mark_before_english(self):
        self.type_text("ka", after="world")
        self.assert_pass(self.key(0x3099), "か")

    def test_variation_selector_before_english(self):
        self.type_text("ka", after="world")
        self.assert_pass(self.key(0xFE0F), "か")

    def test_supplementary_variation_selector_before_english(self):
        self.type_text("ka", after="world")
        self.assert_pass(self.key(0xE0100), "か")

    def test_explicit_kana_accent_before_english(self):
        self.type_text("e", after="world")
        self.key(0, vk=0x75)
        self.assert_pass(self.key(0x0301), "え")

    def test_normal_enter_keeps_english_spacing(self):
        self.type_text("ka", after="world")
        # キャレットの前後は出来事ごとにフロントが送ったものを使う (フロントはキーのたびに送る)
        result = self.key(0, vk=0x0D, after="world")
        self.assertTrue(result["consumed"])
        self.assertEqual([self.commit("か ")], result["commits"])

    def test_name_context_keeps_unknown_name(self):
        for char in "taro":
            self.key(ord(char), before="my name is ")
        self.assertEqual("taro", self.key(0, vk=0x0D, before="my name is ")["commits"][0]["text"])

    def test_english_term_particle_tail(self):
        self.type_text("apinoerror")
        self.assertEqual("api の error", self.key(0, vk=0x0D)["commits"][0]["text"])

    def test_mixed_protection_preserves_tokens_and_japanese(self):
        for token in ("@kuraido", "https://sakura.jp/kana", "taro@example.com", "./shumire-shon", r"C:\tools\kana"):
            for action in (0x0D, 0x20, 0x09):
                with self.subTest(token=token, action=action):
                    self.type_text("kyouha「" + token + "」ashita")
                    result = self.key(0, vk=action)
                    if action == 0x20:
                        result = self.key(0, vk=0x0D)
                    self.assertEqual([self.commit("きょうは「" + token + "」あした")], result["commits"])
                    self.assertIsNone(result["view"])

    def test_backspace_keeps_protected_char_of_crossing_unit(self):
        for raw in ("./z]", "./z[", "@z]", "@z["):
            with self.subTest(raw=raw):
                self.type_text(raw)
                result = self.key(0, vk=0x08)
                self.assertEqual(raw[:-1], result["view"]["text"])
                self.assertEqual(raw[:-1], self.key(0, vk=0x0D)["commits"][0]["text"])

    def test_mixed_protected_typo_is_not_autocorrected(self):
        self.type_text("kyouha「@onegaishimsu」ashita")
        self.assertEqual("きょうは「@onegaishimsu」あした", self.key(0, vk=0x0D)["commits"][0]["text"])

    def test_language_choice_is_shared_across_sessions(self):
        # #558 以降、学習はプロセスで共有される。setUpClass で置いた languages.json が
        # 別の入力欄でも効くことを確かめる（作成後の再読込はしない）。
        other = self.lib.meltype_ime_create()
        self.assertTrue(other)
        try:
            for char in "sushi":
                self.key(ord(char), host=other)
            self.assertEqual("sushi", self.key(0, vk=0x0D, host=other)["commits"][0]["text"])
        finally:
            self.lib.meltype_ime_destroy(other)

    def typed_reading(self, text, directory=None):
        """meltype_typed_reading: Android の設定画面のユーザー辞書の読み。"""
        pointer = self.lib.meltype_typed_reading((directory or self.data.name).encode(), text.encode("utf-8"))
        self.assertTrue(pointer, "C ABI returned NULL")
        try:
            return ctypes.string_at(pointer).decode("utf-8")
        finally:
            self.lib.meltype_free(pointer)

    def test_typed_reading_converts_romaji_like_the_settings_app(self):
        self.assertEqual("しの", self.typed_reading(" Shino "))
        self.assertEqual("きごうとう", self.typed_reading("kigoutou"))
        # かな・英字の無い読みは、前後の空白を除くだけ
        self.assertEqual("しの", self.typed_reading("しの "))

    def test_typed_reading_uses_the_users_romaji_table(self):
        with tempfile.TemporaryDirectory(prefix="meltype-typed-reading-") as directory:
            (Path(directory) / "dictionaries").mkdir()
            (Path(directory) / "dictionaries" / "romaji.txt").write_text("qq\tくぅ\n", encoding="utf-8")
            self.assertEqual("くぅ", self.typed_reading("qq", directory))
        self.assertEqual("しの", self.typed_reading("shino"))

    def user_dictionary(self, directory, **request):
        """meltype_user_dictionary: Android の設定画面のユーザー辞書。答えの (語の一覧, 理由) を返す。"""
        pointer = self.lib.meltype_user_dictionary(str(directory).encode(), json.dumps(request).encode("utf-8"))
        self.assertTrue(pointer, "C ABI returned NULL")
        try:
            response = json.loads(ctypes.string_at(pointer).decode("utf-8"))
        finally:
            self.lib.meltype_free(pointer)
        words = None if response["words"] is None else [(w["reading"], w["word"], w["pos"]) for w in response["words"]]
        return words, response["error"]

    def test_user_dictionary_reads_and_writes_the_core_format(self):
        with tempfile.TemporaryDirectory(prefix="meltype-user-dictionary-") as directory:
            path = Path(directory) / "userdict.txt"
            # BOM・コメント・品詞の列・読めない行 (読みだけ・制御文字) は Core と同じに扱う
            path.write_text("\ufeff# コメント\nはしる\t走る\t動詞ラ行五段\n読みだけ\nえすけーぷ\t\x1b\n", encoding="utf-8")
            self.assertEqual(([("はしる", "走る", "動詞ラ行五段")], None), self.user_dictionary(directory, op="list"))
            words, error = self.user_dictionary(directory, op="add", reading=" めるたいぷ ", word="Meltype")
            self.assertIsNone(error)
            self.assertEqual([("はしる", "走る", "動詞ラ行五段"), ("めるたいぷ", "Meltype", "名詞")], words)
            # 同じ読みと単語は 2 つにしない
            self.assertEqual((words, None), self.user_dictionary(directory, op="add", reading="めるたいぷ", word="Meltype"))
            words, error = self.user_dictionary(
                directory, op="edit", target={"reading": "はしる", "word": "走る", "pos": "動詞ラ行五段"}, reading="はしる", word="奔る")
            self.assertIsNone(error)
            self.assertEqual(("はしる", "奔る", "動詞ラ行五段"), words[0], "品詞と位置はそのまま")
            words, error = self.user_dictionary(directory, op="remove", target={"reading": "めるたいぷ", "word": "Meltype", "pos": "名詞"})
            self.assertEqual(([("はしる", "奔る", "動詞ラ行五段")], None), (words, error))
            self.assertEqual("はしる\t奔る\t動詞ラ行五段", path.read_text(encoding="utf-8-sig").splitlines()[1])

    def test_user_dictionary_refuses_words_that_would_not_survive_a_reload(self):
        with tempfile.TemporaryDirectory(prefix="meltype-user-dictionary-") as directory:
            # # から始まる読みはコメントの行になり、次に読むと消える
            self.assertEqual(([], "読みの先頭に # は使えません。"), self.user_dictionary(directory, op="add", reading="#123", word="番号"))
            self.assertEqual(([], "タブ・改行などの制御文字は使えません。"), self.user_dictionary(directory, op="add", reading="よみ", word="a\tb"))
            self.assertEqual(([], "読みを入力してください。"), self.user_dictionary(directory, op="add", reading=" ", word="空"))
            self.user_dictionary(directory, op="add", reading="めるたいぷ", word="Meltype")
            self.user_dictionary(directory, op="add", reading="めるたいぷ", word="メルタイプ")
            target = {"reading": "めるたいぷ", "word": "メルタイプ", "pos": "名詞"}
            self.assertEqual("同じ読みと単語は、もう登録しています。",
                             self.user_dictionary(directory, op="edit", target=target, reading="めるたいぷ", word="Meltype")[1])
            self.assertEqual("読みの先頭に # は使えません。",
                             self.user_dictionary(directory, op="edit", target=target, reading="#めるたいぷ", word="メルタイプ")[1])
            self.assertEqual(2, len(self.user_dictionary(directory, op="list")[0]))


class ClipboardNativeTests(unittest.TestCase):
    library_path = None

    @classmethod
    def setUpClass(cls):
        # このクラスは IME や Mozc を初期化せず、履歴の C ABI だけを呼び出す。
        cls.lib = ctypes.CDLL(str(cls.library_path))
        cls.lib.meltype_clipboard.argtypes = [ctypes.c_char_p, ctypes.c_char_p]
        cls.lib.meltype_clipboard.restype = ctypes.c_void_p
        cls.lib.meltype_free.argtypes = [ctypes.c_void_p]
        cls.lib.meltype_free.restype = None

    def setUp(self):
        self.directory = tempfile.TemporaryDirectory(prefix="meltype-clipboard-")
        self.addCleanup(self.directory.cleanup)
        self.now = 1_800_000_000_000

    def clipboard(self, op, **request):
        payload = {"op": op, "nowMs": self.now, **request}
        pointer = self.lib.meltype_clipboard(
            os.fsencode(self.directory.name), json.dumps(payload, ensure_ascii=False).encode("utf-8"))
        self.assertTrue(pointer, "C ABI returned NULL")
        try:
            return json.loads(ctypes.string_at(pointer).decode("utf-8"))
        finally:
            self.lib.meltype_free(pointer)

    def test_clipboard_utf8_flow(self):
        self.assertIsNone(self.clipboard("getState")["state"]["enabled"])
        generation = self.clipboard("setEnabled", enabled=True)["state"]["generation"]
        text = "日本語 🌸\0終端の後ろ"
        result = self.clipboard("capture", observedGeneration=generation, observedEnabled=True, items=[{"text": text}])
        self.assertTrue(result["saved"])
        clip, = result["clips"]
        self.assertEqual((text, "text"), (clip["text"], clip["kind"]))
        self.assertEqual([clip], self.clipboard("list", filter="text")["clips"])
        self.assertEqual(clip, self.clipboard("get", id=clip["id"])["clip"])
        cleaned = self.clipboard("edit", id=clip["id"], text="新しいメモ 🐈", observedGeneration=generation)
        self.assertEqual("新しいメモ 🐈", cleaned["clip"]["text"])
        self.assertTrue(self.clipboard("delete", id=clip["id"], observedGeneration=generation)["ok"])
        self.assertEqual([], self.clipboard("list")["clips"])

    def test_clipboard_rejects_old_generation_after_reenable(self):
        old = self.clipboard("setEnabled", enabled=True)["state"]["generation"]
        self.clipboard("setEnabled", enabled=False)
        self.now += 1
        current = self.clipboard("setEnabled", enabled=True)["state"]["generation"]
        request = {"observedEnabled": True, "items": [{"text": "再許可"}]}
        self.assertFalse(self.clipboard("capture", observedGeneration=old, **request)["saved"])
        self.assertEqual([], self.clipboard("list")["clips"])
        self.assertTrue(self.clipboard("capture", observedGeneration=current, **request)["saved"])

    def test_clipboard_preview_validates_all_dns_answers(self):
        self.assertTrue(self.clipboard("checkLinkAddresses", addresses=["1.1.1.1", "2606:4700:4700::1111"])["safe"])
        self.assertFalse(self.clipboard("checkLinkAddresses", addresses=["1.1.1.1", "100.64.0.1"])["safe"])
        self.assertFalse(self.clipboard("checkLinkAddresses", addresses=[])["safe"])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("library", type=Path)
    args = parser.parse_args()
    NativeBoundaryTests.library_path = ClipboardNativeTests.library_path = args.library.resolve(strict=True)
    unittest.main(argv=[__file__], verbosity=2)
