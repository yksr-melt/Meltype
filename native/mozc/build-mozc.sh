#!/bin/bash
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors
#
# Mozc の変換サーバー (mozc_server) に mozc.patch を当てて、Linux・macOS 用にビルドする (Windows 版は Build-Mozc.ps1)。
# Meltype の語の辞書の語と Mozc-UT の辞書 (UT_DICTIONARIES に固定したもの) を足した Mozc のデータ (mozc.data) もビルドする。
# Core は mozc_server を起動したら mozc.data を読ませる。取ってきた Mozc-UT の辞書は、Mozc を置く場所の ut-dictionaries/ に置いて使い回す。
#   native/mozc/build-mozc.sh [Mozc を置く場所 (既定: ~/mozc)] [Bazel のディスクキャッシュ]
# 必要なもの: git、Bazelisk (bazel、環境変数 BAZEL で場所を指定できる)、perl、Python 3.10 以降 (PYTHON で場所を指定できる)、
# Linux は clang と Mozc の Linux のビルドに要るライブラリ (README.md)、macOS は Xcode。
# できたもの (mozc_server・mozc.data) は native/mozc/bin/linux/ (macOS は bin/mac/) に置く。
# 環境変数 MELTYPE_SOURCE に辞書を読む Meltype のチェックアウト、MELTYPE_MOZC_OUT に置く場所を指定できる
# (「精度の比較」が main の語の辞書で main の側の mozc.data を作る。core.yml)。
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
out="${MELTYPE_MOZC_OUT:-$here/bin/$platform}"
# 後で Mozc のソースに cd するので、相対パスを今のフォルダーから解決しておく (無いフォルダーならここで止まる)
source="$(cd "${MELTYPE_SOURCE:-$here/../..}" && pwd)"
words=("$source/dictionaries/words")
# ワークアラウンド: special/ の無い Meltype (special/ を作った PR の前の main) は、mozc.txt を dictionaries/words/ に置いている。
# 精度の比較のベースが special/ のある main になったら消す
if [[ -f "$source/special/mozc.txt" ]]; then words+=("$source/special/mozc.txt"); fi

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
out="$(cd "$out" && pwd)"

# Mozc-UT の語 (merge-ut-dictionary.py が書く dictionary_ut.txt) と Meltype の語の辞書の語 (make-meltype-dictionary.py が書く
# dictionary_meltype.txt) は、Mozc の辞書とは別のファイルに置き、ビルドのたびに作り直す (Mozc の辞書は書き換えない)。
# mozc_server はどちらも空にしてビルドし、語は mozc.data にだけ入れる (語を変えても mozc_server は変わらない)。
# BUILD.bazel は "dictionary09.txt", の行を目印に、その次の行に足す。同じ書き換えを Build-Mozc.ps1 も行い、
# merge-ut-dictionary.py (ensure_registered) が足した行を確かめるので、Mozc の BUILD.bazel の形が変わったら 3 か所を直す。
# Build-Mozc.ps1 は Mozc の版を変える前に、足した行を消している。このスクリプトは Mozc が無いときに
# 取るだけで版を変えないので要らないが、版を合わせる処理を足すときは同じ手当てが要る。
# Android の mozc.data を作る android/tools/build-mozc.sh も、dictionary_meltype.txt を同じように BUILD.bazel に足す。
dictionary_build="$src/data/dictionary_oss/BUILD.bazel"
for name in dictionary_ut.txt dictionary_meltype.txt; do
    if ! grep -q "\"$name\"" "$dictionary_build"; then
        NAME="$name" perl -pi -e 's/^( *)"dictionary09\.txt",$/$&\n$1"$ENV{NAME}",/' "$dictionary_build"
        if ! grep -q "\"$name\"" "$dictionary_build"; then
            echo "エラー: $dictionary_build に $name を足せませんでした (Mozc の BUILD.bazel の形が変わった可能性があります)。" >&2
            exit 1
        fi
    fi
done
: > "$src/data/dictionary_oss/dictionary_ut.txt"
: > "$src/data/dictionary_oss/dictionary_meltype.txt"

python="${PYTHON:-python3}"
if ! command -v "$python" >/dev/null 2>&1; then
    echo "エラー: Python 3.10 以降が見つかりません ($python)。Meltype の語の辞書と Mozc-UT の辞書を Mozc の辞書の形にするのに使います。" >&2
    exit 1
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
"${BAZEL:-bazel}" "${options[@]}"

# Mozc-UT の辞書と Meltype の語の辞書の語を足した Mozc のデータ (mozc.data)。mozc_server と同じ Mozc から作る
# (Mozc は版の違うデータを読まない)。mozc_server の options から、ターゲットだけを替える。
# どちらもビルドできてから置くので、失敗したら前の mozc_server と mozc.data の組が残る
"$python" "$here/merge-ut-dictionary.py" --mozc-src "$src" --cache "$mozc/ut-dictionaries"
"$python" "$here/make-meltype-dictionary.py" --mozc-src "$src" --words "${words[@]}"
data_options=("${options[@]}")
data_options[1]=//data_manager/oss:mozc_dataset_for_oss
"${BAZEL:-bazel}" "${data_options[@]}"

cp -f bazel-bin/server/mozc_server bazel-bin/data_manager/oss/mozc.data "$out/"
# Bazel の出力は読み取り専用なので、上書きできるようにする。
chmod u+w,a+x "$out/mozc_server"
chmod u+w "$out/mozc.data"
cp -f data/installer/credits_en.html "$out/MOZC-CREDITS.html"
cp -f "$mozc/LICENSE" "$out/MOZC-LICENSE.txt"
cp -f "$here/MOZC-UT-NOTICE.txt" "$out/"
echo "作成しました: $out/mozc_server・$out/mozc.data"
