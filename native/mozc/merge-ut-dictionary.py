#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors
"""Mozc-UT の辞書 (UT_DICTIONARIES に固定したもの) を取ってきて、Mozc の辞書の形で書き出す。

出力は Mozc の data/dictionary_oss/dictionary_ut.txt で、実行するたびに丸ごと書き直す。
ビルドスクリプト (build-mozc.sh / Build-Mozc.ps1) は、このファイルを空にして mozc_server をビルドしてから、
このスクリプトで書いて Mozc のデータ (mozc.data) だけをビルドする (make-meltype-dictionary.py と同じ)。

Mozc-UT の辞書は Mozc の辞書と同じ形 (読み<Tab>lid<Tab>rid<Tab>コスト<Tab>表記) だが、作られたときの Mozc の品詞 ID で
書かれている。すべての語が 1 つの品詞 (名詞,一般) なので、その ID をビルドする Mozc の ID に置き換える。

使い方:
  python3 native/mozc/merge-ut-dictionary.py --mozc-src ~/mozc/src --cache ~/mozc/ut-dictionaries

終了コード: 0 = 成功、1 = 使い方・環境の誤り、2 = 辞書の中身が不正。
"""

import argparse
import bz2
import hashlib
import re
import sys
import time
import urllib.request
from dataclasses import dataclass
from pathlib import Path

# 出力先。ビルドスクリプトが BUILD.bazel の base_dictionary_data に足す名前と揃える。
OUTPUT_RELATIVE = Path("data/dictionary_oss/dictionary_ut.txt")
BUILD_RELATIVE = Path("data/dictionary_oss/BUILD.bazel")
# Mozc の辞書のファイル (重複を調べるのに読む)。
DICTIONARY_FILES = [f"dictionary{i:02d}.txt" for i in range(10)]
ID_DEF_RELATIVE = Path("data/dictionary_oss/id.def")
DICTIONARIES = Path(__file__).resolve().parent / "UT_DICTIONARIES"
# 取ってくる場所。{name}・{commit} を UT_DICTIONARIES の行で置き換える。
SOURCE = "https://raw.githubusercontent.com/utuhiro78/mozcdic-ut-{name}/{commit}/mozcdic-ut-{name}.txt.bz2"
FETCH_ATTEMPTS = 3
# Mozc-UT の辞書の品詞 (merge-ut-dictionaries は、すべての語をこれで書き出す)。
POS = "名詞,一般,*,*,*,*,*"
# UT の辞書のコスト (8000〜9320) に足す値。小さいほど出やすい。0 では UT の語が Mozc の語に勝ち (ばんえつ → 伴悦、
# ごごさんじ → 午後３時)、2000 以上では Mozc が出せない固有名詞が最初の候補になる数が減った (#3092)
COST_OFFSET = 1000
# 読みに使ってよい文字 (ひらがな・長音・繰り返し記号)。Mozc の辞書の読みはひらがな。
HIRAGANA = re.compile(r"^[ぁ-ゖゝゞー]+$")

EXIT_OK = 0
EXIT_ERROR = 1
EXIT_INVALID = 2
# 辞書の誤りのうち、画面に出す件数 (残りは件数だけ出す)
MAX_ERRORS = 20


class MergeError(Exception):
    """使い方・環境の誤り (終了コード 1)。"""


class DictionaryError(Exception):
    """辞書の中身が不正 (終了コード 2)。"""


@dataclass(frozen=True)
class Source:
    """UT_DICTIONARIES の 1 行。"""

    name: str
    commit: str
    sha256: str


@dataclass
class Entry:
    """辞書の 1 行。"""

    reading: str
    lid: int
    rid: int
    cost: int
    word: str

    def line(self) -> str:
        return f"{self.reading}\t{self.lid}\t{self.rid}\t{self.cost}\t{self.word}\n"


def read_sources(path: Path) -> list[Source]:
    sources = []
    for number, raw in enumerate(path.read_text(encoding="utf-8").splitlines(), start=1):
        if not raw or raw.startswith("#"):
            continue
        columns = raw.split("\t")
        if len(columns) != 3 or not re.fullmatch(r"[0-9a-f]{40}", columns[1]) or not re.fullmatch(r"[0-9a-f]{64}", columns[2]):
            raise MergeError(f"{path}:{number}: 「名前<Tab>commit<Tab>SHA-256」の形ではありません: {raw!r}")
        sources.append(Source(*columns))
    if not sources:
        raise MergeError(f"{path} に辞書がありません。")
    return sources


def fetch(source: Source, cache: Path, template: str) -> bytes:
    """固定した版の .txt.bz2 を返す。cache に同じ SHA-256 のものがあれば取りに行かない。"""
    path = cache / f"mozcdic-ut-{source.name}-{source.commit}.txt.bz2"
    if path.is_file() and hashlib.sha256(path.read_bytes()).hexdigest() == source.sha256:
        return path.read_bytes()
    url = template.format(name=source.name, commit=source.commit)
    # GitHub の一時的な失敗 (504 など) では取り直す
    for attempt in range(FETCH_ATTEMPTS):
        try:
            with urllib.request.urlopen(url, timeout=120) as response:
                data = response.read()
            break
        except OSError as error:
            if attempt == FETCH_ATTEMPTS - 1:
                raise MergeError(f"Mozc-UT の辞書を取れませんでした: {url}\n  {error}") from error
            time.sleep(5 * (attempt + 1))
    actual = hashlib.sha256(data).hexdigest()
    if actual != source.sha256:
        raise MergeError(f"Mozc-UT の辞書の SHA-256 が UT_DICTIONARIES と違います: {url}\n  {actual}")
    cache.mkdir(parents=True, exist_ok=True)
    path.write_bytes(data)
    return data


def load_id_def(mozc_src: Path) -> dict[str, int]:
    """Mozc の id.def (品詞 → 品詞 ID)。1 行は「ID 品詞」の形 (例: 1851 名詞,一般,*,*,*,*,*)。"""
    path = mozc_src / ID_DEF_RELATIVE
    if not path.is_file():
        raise MergeError(f"Mozc の id.def が見つかりません: {path}\nMozc の取得に失敗している可能性があります。")
    by_pos: dict[str, int] = {}
    for raw in path.read_text(encoding="utf-8").splitlines():
        parts = raw.strip().split(" ", 1)
        if len(parts) == 2 and parts[0].isdigit():
            by_pos.setdefault(parts[1].strip(), int(parts[0]))
    if not by_pos:
        raise MergeError(f"id.def を読めませんでした (1 行も取れません): {path}")
    return by_pos


def parse(name: str, text: str, pos_id: int) -> tuple[list[Entry], list[str]]:
    """Mozc-UT の辞書を読む。品詞 ID は pos_id にし、コストに COST_OFFSET を足す。
    読みがひらがなでない語 (SKK-JISYO の ど、にち → 土、日) は Mozc の辞書に入れられないので除き、除いた語として返す。"""
    entries: list[Entry] = []
    skipped: list[str] = []
    errors: list[str] = []
    for number, raw in enumerate(text.splitlines(), start=1):
        columns = raw.split("\t")
        # Mozc の辞書は 5 列 (読み・lid・rid・コスト・表記)。merge-ut-dictionaries はすべての語を 1 つの品詞で書き出す
        if len(columns) != 5 or not columns[3].isdigit() or columns[0] == "" or columns[4] == "" or columns[1] != columns[2]:
            errors.append(f"{number} 行目: {raw[:80]!r}")
        elif not HIRAGANA.match(columns[0]):
            skipped.append(f"{columns[0]} → {columns[4]}")
        else:
            entries.append(Entry(columns[0], pos_id, pos_id, min(int(columns[3]) + COST_OFFSET, 0xFFFF), columns[4]))
    if errors:
        more = "" if len(errors) <= MAX_ERRORS else f"\n  ...ほか {len(errors) - MAX_ERRORS} 件"
        raise DictionaryError(
            f"{name} に「読み<Tab>品詞 ID<Tab>同じ品詞 ID<Tab>コスト<Tab>表記」でない行があります:\n  "
            + "\n  ".join(errors[:MAX_ERRORS]) + more)
    if not entries:
        raise DictionaryError(f"{name} に語がありません。")
    return entries, skipped


def read_mozc_entries(mozc_src: Path) -> set[tuple[str, str]]:
    """ビルドする Mozc の辞書にある語 (読み, 表記)。"""
    entries: set[tuple[str, str]] = set()
    for name in DICTIONARY_FILES:
        path = mozc_src / OUTPUT_RELATIVE.parent / name
        if not path.is_file():
            continue
        for line in path.read_text(encoding="utf-8", errors="replace").splitlines():
            columns = line.split("\t")
            if len(columns) >= 5:
                entries.add((columns[0], columns[4]))
    return entries


def ensure_registered(mozc_src: Path) -> None:
    """出力先が Mozc のビルドに含まれるか確かめる。含まれないと、書いた語が黙って捨てられる。

    出力先の行は、ビルドスクリプト (build-mozc.sh の perl と Build-Mozc.ps1 の正規表現) が
    BUILD.bazel の "dictionary09.txt", の行を目印に足す。Mozc の BUILD.bazel の形が変わったら 3 か所を直す。
    """
    build = mozc_src / BUILD_RELATIVE
    text = build.read_text(encoding="utf-8") if build.is_file() else ""
    if f'"{OUTPUT_RELATIVE.name}"' not in text:
        raise MergeError(
            f"{build} に {OUTPUT_RELATIVE.name} がありません (このままでは UT の語がビルドに入りません)。\n"
            "build-mozc.sh / Build-Mozc.ps1 から実行してください。")


def main(argv: list[str]) -> int:
    parser = argparse.ArgumentParser(description="固定した Mozc-UT の辞書を取ってきて、Mozc の辞書の形で書き出す。")
    parser.add_argument("--mozc-src", required=True, type=Path, help="Mozc の src ディレクトリ (例: ~/mozc/src)")
    parser.add_argument("--cache", required=True, type=Path, help="取ってきた辞書を置くディレクトリ (次のビルドで使い回す)")
    parser.add_argument("--source", default=SOURCE, help=argparse.SUPPRESS)  # テストが file:// の辞書を渡す
    parser.add_argument("--dictionaries", type=Path, default=DICTIONARIES, help=argparse.SUPPRESS)
    args = parser.parse_args(argv)

    mozc_src = args.mozc_src.expanduser().resolve()
    output = mozc_src / OUTPUT_RELATIVE
    ensure_registered(mozc_src)
    by_pos = load_id_def(mozc_src)
    if POS not in by_pos:
        raise MergeError(f"ビルドする Mozc の id.def に「{POS}」がありません。")

    # 同じ (読み, 表記) は、いちばん低いコスト (いちばん出やすい) だけを残す
    best: dict[tuple[str, str], Entry] = {}
    counts = []
    for source in read_sources(args.dictionaries):
        text = bz2.decompress(fetch(source, args.cache.expanduser(), args.source)).decode("utf-8")
        entries, skipped = parse(source.name, text, by_pos[POS])
        counts.append(f"{source.name} {len(entries)}")
        if skipped:
            print(f"{source.name} の、読みがひらがなでない {len(skipped)} 語を除きました: {'、'.join(skipped[:MAX_ERRORS])}")
        for entry in entries:
            key = (entry.reading, entry.word)
            if key not in best or entry.cost < best[key].cost:
                best[key] = entry
    existing = read_mozc_entries(mozc_src)
    kept = sorted((e for key, e in best.items() if key not in existing), key=lambda e: (e.reading, e.word))
    with open(output, "w", encoding="utf-8", newline="\n") as stream:
        stream.writelines(entry.line() for entry in kept)
    print(f"{output} に Mozc-UT の辞書の {len(kept)} 語を書きました ({'・'.join(counts)}。重複と Mozc の辞書にある語を除いた)。")
    return EXIT_OK


def entry_point() -> int:
    # Windows のコンソールが UTF-8 でない (cp932・cp1252 など) とき、表せない文字で print が止まらないようにする
    for stream in (sys.stdout, sys.stderr):
        stream.reconfigure(errors="backslashreplace")
    try:
        return main(sys.argv[1:])
    except MergeError as error:
        print(f"エラー: {error}", file=sys.stderr)
        return EXIT_ERROR
    except DictionaryError as error:
        print(f"辞書のエラー: {error}", file=sys.stderr)
        return EXIT_INVALID


if __name__ == "__main__":
    sys.exit(entry_point())
