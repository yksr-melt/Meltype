#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors
"""実際の virtual_key と定数だけを読み込み、IBus・共有ライブラリなしで文字写像を検証する。"""

import ast
import unittest
from pathlib import Path


class FakeIBus:
    def __init__(self):
        self.constants = {}

    def __getattr__(self, name):
        if not name.startswith("KEY_"):
            raise AttributeError(name)
        return self.constants.setdefault(name, 0x200000 + len(self.constants))

    @staticmethod
    def keyval_to_unicode(keyval):
        return keyval if isinstance(keyval, str) else chr(keyval)


class VirtualKeyTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        source = Path(__file__).resolve().parents[1] / "ibus-engine-meltype"
        parsed = ast.parse(source.read_text(encoding="utf-8"), filename=str(source))
        constants = {"SPECIAL_KEYS", "KEYPAD_KEYS"}
        nodes = [node for node in parsed.body if
                 isinstance(node, ast.FunctionDef) and node.name == "virtual_key" or
                 isinstance(node, ast.Assign) and any(isinstance(target, ast.Name) and target.id in constants
                                                      for target in node.targets)]
        namespace = {"IBus": FakeIBus()}
        exec(compile(ast.Module(body=nodes, type_ignores=[]), str(source), "exec"), namespace)
        cls.virtual_key = staticmethod(namespace["virtual_key"])
        cls.ibus = namespace["IBus"]
        cls.special = namespace["SPECIAL_KEYS"]

    def test_characters_have_no_virtual_key(self):
        # 文字を入力するキーは文字だけを渡す (仮想キーコードは本体が決める)
        for c in ("a", "Z", "9", ".", "@", "İ", "É", "😊"):
            self.assertEqual((0, ord(c)), self.virtual_key(c), c)

    def test_empty(self):
        self.assertEqual((None, 0), self.virtual_key(""))

    def test_multiple_scalars(self):
        self.assertEqual((None, 0), self.virtual_key("e\u0301"))

    def test_control(self):
        self.assertEqual((None, 0), self.virtual_key("\x01"))

    def test_special_keys(self):
        for keyval, vk in self.special.items():
            self.assertEqual((vk, 0x20 if keyval == self.ibus.KEY_space else 0), self.virtual_key(keyval))

    def test_caps_lock(self):
        # 切り替えキーに登録できる CapsLock を本体に渡す
        self.assertEqual((0x14, 0), self.virtual_key(self.ibus.KEY_Caps_Lock))

    def test_f13_to_f24(self):
        # 切り替えキーに登録できる F13〜F24 を本体に渡す
        self.assertEqual((0x7C, 0), self.virtual_key(self.ibus.KEY_F13))
        self.assertEqual((0x87, 0), self.virtual_key(self.ibus.KEY_F24))


if __name__ == "__main__":
    unittest.main(verbosity=2)
