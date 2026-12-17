#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors
"""Meltype の語の辞書 (dictionaries/words/ と special/mozc.txt) から、Mozc の辞書に無い語を Mozc の辞書の形で書き出す。

出力は Mozc の data/dictionary_oss/dictionary_meltype.txt で、実行するたびに丸ごと書き直す。
ビルドスクリプト (build-mozc.sh / Build-Mozc.ps1) は、このファイルを空にして mozc_server をビルドしてから、
このスクリプトで書いて Mozc のデータ (mozc.data) だけをビルドする。Meltype は mozc_server を起動したら
mozc.data を読ませる (MozcServer.cs)。辞書を変えても mozc_server は変わらない。

Mozc に渡す語は、語の性質で決める (#3048):
- 活用しない日本語の語 (POS_OF_CLASS)。活用する語は Mozc の辞書に活用した形を 1 つずつ書く必要があるので、
  Mozc のユーザー辞書に渡す (UserDictionary.cs)
- 英字の語・VARIANT と SHORTENED と MISSPELLED の読みは渡さない (かなで打っても最初の候補にしない。Meltype が候補に足す)
- 読みと表記の組が Mozc の辞書にある語は渡さない (Mozc が知っていて最初の候補に出ない語は、Zenzai・文脈のスコアリングの役割)

コストは、RARE の読みが RARE_COST、ほかの読みが COST。同じ読みの語とどちらが先に出るかは、
Zenzai・文脈のスコアリングで決める。

使い方:
  python3 native/mozc/make-meltype-dictionary.py --mozc-src ~/mozc/src --words dictionaries/words special/mozc.txt
"""

import argparse
import importlib.util
import re
import sys
from pathlib import Path

OUTPUT_RELATIVE = Path("data/dictionary_oss/dictionary_meltype.txt")
# 小さいほど出やすい。Mozc の辞書の名詞はおよそ 6000〜9000。Mozc は短い語をつないで変換する (いちがっき → 一楽器、
# おどろきや → 驚き + や) ので、それに勝つ値にする。6000 では 一学期 が 一楽器 に負け、5000 で勝った (#3048)
COST = 5000
# RARE の読み (分野の辞書の語) は、同じ読みの Mozc の語より後ろに出す。
# 5000 では 神土駅 (ごうどえき。今の駅名は 神戸駅) が Mozc の 神戸駅 に、花留 (かる) が 穫る に勝った。
# 7000 で、分野の辞書の語は読み全体の変換の 77% で最初の候補になり、9000 では最初の候補にも候補の一覧にも出ない語が 5% から 10% に増えた
RARE_COST = 7000
# 活用しない語の CLASS と、Mozc の品詞 (id.def)。活用する語 (動詞・形容詞) は UserDictionary.cs が Mozc のユーザー辞書に渡す。
# CLASS SYMBOL は Mozc に渡さない
POS_OF_CLASS = {
    "NOUN": "名詞,一般,*,*,*,*,*",
    "PROPER_NOUN": "名詞,固有名詞,一般,*,*,*,*",
    "SURU_NOUN": "名詞,サ変接続,*,*,*,*,*",
    "NUMBER": "名詞,数,*,*,*,*,*",
    "INTERJECTION": "感動詞,*,*,*,*,*,*",
}
HIRAGANA = re.compile(r"^[ぁ-ゖゝゞー]+$")
ASCII_LETTER = re.compile(r"[A-Za-z]")


def load_merge_ut():
    """merge-ut-dictionary.py (id.def と Mozc の辞書を読む関数) を読み込む。"""
    path = Path(__file__).resolve().parent / "merge-ut-dictionary.py"
    spec = importlib.util.spec_from_file_location("merge_ut_dictionary", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def is_comment(line: str) -> bool:
    # 表記が # で始まる語 (#⃣) があるので、コメントは # だけの行と「# 」で始まる行 (WordDictionary.cs と同じ)
    return line in ("", "#") or line.startswith("# ")


def dictionary_files(sources: list[Path]) -> list[Path]:
    """語の辞書のファイル (sources のファイルと、sources のディレクトリの *.txt)。"""
    paths = []
    for source in sources:
        found = sorted(source.glob("*.txt")) if source.is_dir() else [source] if source.is_file() else []
        # パスを取り違えると、Meltype の語の無い mozc.data が黙ってできる
        if not found:
            raise SystemExit(f"エラー: 語の辞書 (*.txt) がありません: {source}")
        paths += found
    return paths


def words_for_mozc(sources: list[Path]) -> list[tuple[str, str, str, int]]:
    """Mozc に渡す (読み, 表記, CLASS, コスト)。読みと表記の組が同じなら 1 つだけ。"""
    result: dict[tuple[str, str], tuple[str, int]] = {}
    for path in dictionary_files(sources):
        for line in path.read_text(encoding="utf-8").splitlines():
            if is_comment(line):
                continue
            surface, *fields = line.split("\t")
            word_class = next((f[len("CLASS "):] for f in fields if f.startswith("CLASS ")), None)
            if word_class not in POS_OF_CLASS or "VARIANT" in fields or ASCII_LETTER.search(surface):
                continue
            for field in fields:
                if not field.startswith("READING "):
                    continue
                reading, *flags = field[len("READING "):].split(" ")
                if "SHORTENED" in flags or "MISSPELLED" in flags or not HIRAGANA.match(reading):
                    continue
                cost = RARE_COST if "RARE" in flags else COST
                # 2 つの辞書にある語は、安いほうのコストにする
                if (reading, surface) not in result or cost < result[(reading, surface)][1]:
                    result[(reading, surface)] = (word_class, cost)
    return [(reading, surface, word_class, cost) for (reading, surface), (word_class, cost) in result.items()]


def main(argv: list[str]) -> int:
    parser = argparse.ArgumentParser(description="Meltype の語の辞書から、Mozc の辞書に無い語を書き出す。")
    parser.add_argument("--mozc-src", required=True, type=Path, help="Mozc の src ディレクトリ (例: ~/mozc/src)")
    parser.add_argument("--words", required=True, type=Path, nargs="+", help="Meltype の語の辞書のディレクトリかファイル (dictionaries/words special/mozc.txt)")
    args = parser.parse_args(argv)

    merge_ut = load_merge_ut()
    mozc_src = args.mozc_src.expanduser().resolve()
    by_pos = merge_ut.load_id_def(mozc_src)
    pos_ids = {}
    for word_class, pos in POS_OF_CLASS.items():
        if pos not in by_pos:
            print(f"エラー: Mozc の id.def に「{pos}」がありません (Mozc の品詞の名前が変わった可能性があります)。", file=sys.stderr)
            return 1
        pos_ids[word_class] = by_pos[pos]
    existing = merge_ut.read_mozc_entries(mozc_src)
    words = words_for_mozc(args.words)
    kept = [w for w in words if (w[0], w[1]) not in existing]
    output = mozc_src / OUTPUT_RELATIVE
    with open(output, "w", encoding="utf-8", newline="\n") as stream:
        for reading, surface, word_class, cost in kept:
            pos_id = pos_ids[word_class]
            stream.write(f"{reading}\t{pos_id}\t{pos_id}\t{cost}\t{surface}\n")
    print(f"{output} に {len(kept)} 語を書きました (Mozc の辞書にある {len(words) - len(kept)} 語を除いた)。")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
