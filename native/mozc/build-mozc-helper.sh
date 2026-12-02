#!/bin/bash
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors
#
# Mozc の変換ヘルパー (meltype_mozc_helper) を Linux・macOS 用にビルドする (Windows 版は Build-MozcHelper.ps1)。
#   native/mozc/build-mozc-helper.sh [Mozc を置く場所 (既定: ~/mozc)] [Bazel のディスクキャッシュ]
# 必要なもの: git、Bazelisk (bazel、環境変数 BAZEL で場所を指定できる)、perl、
# Linux は clang と Mozc の Linux のビルドに要るライブラリ (README.md)、macOS は Xcode。
# Mozc-UT の辞書を扱うときは Python 3.10 以降 (PYTHON で場所を指定できる)。
# できたものは native/mozc/bin/linux/ (macOS は bin/mac/) に置く。
#
# Mozc-UT の辞書 (https://github.com/utuhiro78/merge-ut-dictionaries などで作る mozcdic-ut.txt) を
# 変換の候補に足す場合は、環境変数 MELTYPE_UT_DICTIONARY にそのファイルを指定する。
#   MELTYPE_UT_DICTIONARY=~/mozcdic-ut.txt native/mozc/build-mozc-helper.sh
# 指定しなければ、これまでどおり Mozc だけのヘルパーを作る。
# 辞書は Mozc の辞書に足すだけで、同梱も再配布もしない (ライセンスは README.md)。
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
mozc="${1:-$HOME/mozc}"
cache="${2:-}"
commit="$(tr -d '[:space:]' < "$here/MOZC_COMMIT")"
case "$(uname -s)" in
    Linux) platform=linux; bazel_config=oss_linux ;;
    Darwin) platform=mac; bazel_config=oss_macos ;;
    *) echo "対応していない OS です: $(uname -s)" >&2; exit 1 ;;
esac
out="$here/bin/$platform"
ut_dictionary="${MELTYPE_UT_DICTIONARY:-}"

# src の有無ではなく .git で見る (GitHub Actions のキャッシュが src/third_party_cache だけを先に戻すため)。
if [[ ! -d "$mozc/.git" ]]; then
    mkdir -p "$mozc"
    git -C "$mozc" init -q
    git -C "$mozc" remote add origin https://github.com/google/mozc.git
    git -C "$mozc" fetch -q --depth 1 origin "$commit"
    git -C "$mozc" checkout -q FETCH_HEAD
    git -C "$mozc" submodule update -q --init --recursive --depth 1
fi
src="$mozc/src"

mkdir -p "$out"

# Mozc-UT の語は Mozc の辞書とは別の dictionary_ut.txt に置き、ビルドのたびに作り直す
# (Mozc の辞書は書き換えないので、手元で書き換えた辞書も残る)。
# dictionary_ut.txt はいつもビルドに含め、MELTYPE_UT_DICTIONARY が無いときは空にする。
# BUILD.bazel は "dictionary09.txt", の行を目印に、その次の行に足す。同じ書き換えを Build-MozcHelper.ps1 も行い、
# merge-ut-dictionary.py (ensure_registered) が足した行を確かめるので、Mozc の BUILD.bazel の形が変わったら 3 か所を直す。
# Build-MozcHelper.ps1 は Mozc の版を変える前に、足した dictionary_ut.txt の行を消している。このスクリプトは Mozc が無いときに
# 取るだけで版を変えないので要らないが、版を合わせる処理を足すときは同じ手当てが要る。
dictionary_build="$src/data/dictionary_oss/BUILD.bazel"
if ! grep -q '"dictionary_ut.txt"' "$dictionary_build"; then
    perl -pi -e 's/^( *)"dictionary09\.txt",$/$&\n$1"dictionary_ut.txt",/' "$dictionary_build"
    if ! grep -q '"dictionary_ut.txt"' "$dictionary_build"; then
        echo "エラー: $dictionary_build に dictionary_ut.txt を足せませんでした (Mozc の BUILD.bazel の形が変わった可能性があります)。" >&2
        exit 1
    fi
fi
: > "$src/data/dictionary_oss/dictionary_ut.txt"

# 統合した内容 (辞書と Mozc のハッシュ) は、ビルドが通ってから印 (MOZC-UT.json) にする。
# 途中で失敗したときに印だけ消すと、前のビルドのヘルパー (Mozc-UT 入りのことがある) が
# 標準のヘルパーに見えてしまうため、ビルドが終わるまでは書かない。
report=""
if [[ -n "$ut_dictionary" ]]; then
    python="${PYTHON:-python3}"
    if ! command -v "$python" >/dev/null 2>&1; then
        echo "エラー: Python 3.10 以降が見つかりません ($python)。Mozc-UT の辞書の統合に使います。" >&2
        exit 1
    fi
    report="$(mktemp)"
    if ! "$python" "$here/merge-ut-dictionary.py" --mozc-src "$src" \
        --dictionary "$ut_dictionary" --report "$report"; then
        rm -f "$report"
        exit 1
    fi
fi

# ヘルパーは、ほかの日本語入力の品詞名を Mozc の品詞に読み替えるのに、Mozc の辞書の取り込み (user_dictionary_importer) を使う。
# 取り込みは Mozc の設定画面だけに公開されているので、visibility に converter パッケージを足す。
# 目印は取り込みだけにある textual_hdrs = [":pos_map"] の次の visibility。同じ書き換えを Build-MozcHelper.ps1 も行う。
dictionary_rules="$src/dictionary/BUILD.bazel"
perl -0pi -e 's/(textual_hdrs = \[":pos_map"\],\n( *)visibility = \[\n)(?!\2    "\/\/converter:__pkg__",)/$1$2    "\/\/converter:__pkg__",\n/' "$dictionary_rules"
if ! perl -0ne 'exit(/textual_hdrs = \[":pos_map"\],\n *visibility = \[\n *"\/\/converter:__pkg__",/ ? 0 : 1)' "$dictionary_rules"; then
    echo "エラー: $dictionary_rules の取り込みの visibility に converter を足せませんでした (Mozc の BUILD.bazel の形が変わった可能性があります)。" >&2
    exit 1
fi

# ヘルパーのソースと BUILD の定義を Mozc の converter パッケージに入れる (エンジンを使えるのがこのパッケージのため)。
# 前に足した定義は消してから足す (BUILD.fragment の変更を反映する。Build-MozcHelper.ps1 と同じ)。
cp "$here/meltype_mozc_helper.cc" "$src/converter/"
git -C "$mozc" checkout -q HEAD -- src/converter/BUILD.bazel
printf '\n%s\n' "$(cat "$here/BUILD.fragment")" >> "$src/converter/BUILD.bazel"

cd "$src"
# Bazelisk が取ってくる Bazel を BAZEL_SHA256 の SHA-256 で確かめる
bazel_version="$(sed -n 's/^USE_BAZEL_VERSION=//p' .bazeliskrc)"
case "$(uname -m)" in
    x86_64) bazel_cpu=x86_64 ;;
    arm64 | aarch64) bazel_cpu=arm64 ;;
    *) echo "対応していない CPU です: $(uname -m)" >&2; exit 1 ;;
esac
bazel_file="bazel-$bazel_version-$(uname -s | tr '[:upper:]' '[:lower:]')-$bazel_cpu"
BAZELISK_VERIFY_SHA256="$(awk -v file="$bazel_file" '$2 == file { print $1 }' "$here/BAZEL_SHA256")"
if [[ -z "$BAZELISK_VERIFY_SHA256" ]]; then
    echo "エラー: $here/BAZEL_SHA256 に $bazel_file の SHA-256 がありません (Mozc の Bazel の版が変わったら、BAZEL_SHA256 の先頭のコメントに従って足してください)。" >&2
    exit 1
fi
export BAZELISK_VERIFY_SHA256
options=(build //converter:meltype_mozc_helper --config "$bazel_config" --config release_build)
# 最低の macOS を Meltype.app (mac/Resources/Info.plist の LSMinimumSystemVersion) に合わせる (指定しないと、ビルドした Mac の SDK の版になる)
if [[ $platform == mac ]]; then options+=(--macos_minimum_os=13.3); fi
options+=("--downloader_config=$here/bazel-downloader.cfg")
[[ -n "$cache" ]] && options+=("--disk_cache=$cache")
if ! "${BAZEL:-bazel}" "${options[@]}"; then
    # ビルドできなかったので、前のヘルパーとその印はそのまま残す。
    [[ -n "$report" ]] && rm -f "$report"
    exit 1
fi

cp -f bazel-bin/converter/meltype_mozc_helper "$out/"
# Bazel の出力は読み取り専用なので、上書きできるようにする。
chmod u+w,a+x "$out/meltype_mozc_helper"
# ヘルパーを置いたので、このヘルパーに合わせて印を入れ替える (最後に印を動かす)。
rm -f "$out/MOZC-UT.json"
[[ -n "$report" ]] && mv -f "$report" "$out/MOZC-UT.json"
cp -f data/installer/credits_en.html "$out/MOZC-CREDITS.html"
cp -f "$mozc/LICENSE" "$out/MOZC-LICENSE.txt"
echo "作成しました: $out/meltype_mozc_helper"
if [[ -n "$ut_dictionary" ]]; then
    echo "このヘルパーには Mozc-UT の辞書が入っています ($out/MOZC-UT.json)。"
    echo "再配布するときは、辞書ごとのライセンスに従ってください (native/mozc/README.md)。"
else
    echo "Mozc-UT の辞書は入っていません (MELTYPE_UT_DICTIONARY を指定すると入ります)。"
fi
