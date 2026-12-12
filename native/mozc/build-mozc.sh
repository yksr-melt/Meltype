#!/bin/bash
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors
#
# Mozc の変換サーバー (mozc_server) に mozc.patch を当てて、Linux・macOS 用にビルドする (Windows 版は Build-Mozc.ps1)。
#   native/mozc/build-mozc.sh [Mozc を置く場所 (既定: ~/mozc)] [Bazel のディスクキャッシュ]
# 必要なもの: git、Bazelisk (bazel、環境変数 BAZEL で場所を指定できる)、perl、
# Linux は clang と Mozc の Linux のビルドに要るライブラリ (README.md)、macOS は Xcode。
# Mozc-UT の辞書を扱うときは Python 3.10 以降 (PYTHON で場所を指定できる)。
# できたものは native/mozc/bin/linux/ (macOS は bin/mac/) に置く。
#
# Mozc-UT の辞書 (https://github.com/utuhiro78/merge-ut-dictionaries などで作る mozcdic-ut.txt) を
# 変換の候補に足す場合は、環境変数 MELTYPE_UT_DICTIONARY にそのファイルを指定する。
#   MELTYPE_UT_DICTIONARY=~/mozcdic-ut.txt native/mozc/build-mozc.sh
# 指定しなければ、Mozc の辞書だけの mozc_server を作る。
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
# BUILD.bazel は "dictionary09.txt", の行を目印に、その次の行に足す。同じ書き換えを Build-Mozc.ps1 も行い、
# merge-ut-dictionary.py (ensure_registered) が足した行を確かめるので、Mozc の BUILD.bazel の形が変わったら 3 か所を直す。
# Build-Mozc.ps1 は Mozc の版を変える前に、足した dictionary_ut.txt の行を消している。このスクリプトは Mozc が無いときに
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
# 途中で失敗したときに印だけ消すと、前のビルドの mozc_server (Mozc-UT 入りのことがある) が
# 標準の mozc_server に見えてしまうため、ビルドが終わるまでは書かない。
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

# Core (src/Meltype.Core) が使う Mozc の命令と品詞の表の写し (native/mozc/src) が、この版の Mozc と同じか確かめる。
# 違えば Core が Mozc と違う形でやり取りするので止める。
(cd "$here/src" && find . -type f) | while read -r copy; do
    if ! cmp -s "$here/src/$copy" "$src/$copy"; then
        echo "エラー: native/mozc/src/${copy#./} が Mozc ($commit) の src/${copy#./} と違います。Mozc のファイルで置き換えてください。" >&2
        exit 1
    fi
done

# Meltype のプロファイルと IPC を使うパッチ (mozc.patch) を当てる。前に当てたものは戻してから当てる (パッチの変更を反映する)
patched=()
while IFS=$'\t' read -r _ _ file; do patched+=("$file"); done < <(git -C "$mozc" apply --numstat "$here/mozc.patch")
git -C "$mozc" checkout -q HEAD -- "${patched[@]}"
git -C "$mozc" apply "$here/mozc.patch"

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
options=(build //server:mozc_server --config "$bazel_config" --config release_build)
# 最低の macOS を Meltype.app (mac/Resources/Info.plist の LSMinimumSystemVersion) に合わせる (指定しないと、ビルドした Mac の SDK の版になる)
if [[ $platform == mac ]]; then options+=(--macos_minimum_os=14.0); fi
options+=("--downloader_config=$here/bazel-downloader.cfg")
[[ -n "$cache" ]] && options+=("--disk_cache=$cache")
if ! "${BAZEL:-bazel}" "${options[@]}"; then
    # ビルドできなかったので、前の mozc_server とその印はそのまま残す。
    [[ -n "$report" ]] && rm -f "$report"
    exit 1
fi

cp -f bazel-bin/server/mozc_server "$out/"
# Bazel の出力は読み取り専用なので、上書きできるようにする。
chmod u+w,a+x "$out/mozc_server"
# mozc_server を置いたので、この mozc_server に合わせて印を入れ替える (最後に印を動かす)。
rm -f "$out/MOZC-UT.json"
[[ -n "$report" ]] && mv -f "$report" "$out/MOZC-UT.json"
cp -f data/installer/credits_en.html "$out/MOZC-CREDITS.html"
cp -f "$mozc/LICENSE" "$out/MOZC-LICENSE.txt"
echo "作成しました: $out/mozc_server"
if [[ -n "$ut_dictionary" ]]; then
    echo "この mozc_server には Mozc-UT の辞書が入っています ($out/MOZC-UT.json)。"
    echo "再配布するときは、辞書ごとのライセンスに従ってください (native/mozc/README.md)。"
else
    echo "Mozc-UT の辞書は入っていません (MELTYPE_UT_DICTIONARY を指定すると入ります)。"
fi
