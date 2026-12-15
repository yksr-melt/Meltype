#!/bin/bash
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors
#
# linux/build.sh で組み立てたもの (または Meltype-<版>-linux.zip を展開したフォルダー) から、
# Arch Linux の pacman のパッケージ (.pkg.tar.zst) を linux/pacman/PKGBUILD と makepkg で作る。
#   linux/build-pacman.sh [版] [組み立てたフォルダー] [出力先]
#   例: linux/build-pacman.sh 1.2.2-pre.2 linux/build/Meltype-linux linux/build
#   使う人: sudo pacman -U ./meltype-1.2.2pre.2-1-x86_64.pkg.tar.zst / sudo pacman -R meltype
# fcitx5 のアドオンは、PKGBUILD が実行している Arch の fcitx5 に対してビルドし直す (Arch はローリングリリースで fcitx5 が更新される)。
# 必要なもの: makepkg (root では実行できない。PKGBUILD の依存は makepkg --syncdeps が sudo pacman で入れる)
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"

src="$(cd "${2:-$here/build/Meltype-linux}" && pwd)"
out="${3:-$here/build}"
mkdir -p "$out"
out="$(cd "$out" && pwd)"
# 版: 指定が無ければ meltype.xml の <version> を使う
version="${1:-}"
if [[ -z "$version" ]]; then
    version="$(sed -n 's|.*<version>\(.*\)</version>.*|\1|p' "$src/meltype.xml" | head -n 1)"
fi
version="${version#v}"
# pacman の版には「-」を使えない。「-」と build-deb.sh の形の「~」を除く (pacman では 1.2.2pre.2 < 1.2.2、1.8.0test.20261214 < 1.8.0)。
# 「.」や「_」に置き換えると、pacman では 1.2.2.pre.2 > 1.2.2 になる
pkgver="${version//[-~]/}"
if [[ ! "$pkgver" =~ ^[0-9][A-Za-z0-9.+_]*$ ]]; then
    echo "版の形が正しくありません: $version" >&2
    exit 1
fi

command -v makepkg > /dev/null || { echo "makepkg がありません (Arch Linux で実行してください)" >&2; exit 1; }

# fcitx5 のアドオンはこのマシンでビルドするので、組み立てたものの CPU がこのマシンと同じでないと、パッケージの中身の CPU が混ざる。
# libMeltypeNative.so (ELF) の e_machine (18 バイト目から 2 バイト) で見る
# 中身の検査は stage.sh がするが、CPU を見るのはその前なので、ここで本体の有無だけ確かめて同じ案内を出す
if [[ ! -f "$src/libMeltypeNative.so" ]]; then
    echo "必要なファイルがありません: $src/libMeltypeNative.so (先に linux/build.sh を実行してください)" >&2
    exit 1
fi
machine="$(od -An -tx1 -j18 -N2 "$src/libMeltypeNative.so" | tr -d ' \n')"
case "$machine" in
    3e00) arch=x86_64 ;;
    b700) arch=aarch64 ;;
    *) echo "libMeltypeNative.so の CPU が分かりません (e_machine: $machine)" >&2; exit 1 ;;
esac
if [[ "$arch" != "$(uname -m)" ]]; then
    echo "組み立てたものの CPU ($arch) が、このマシン ($(uname -m)) と違います" >&2
    exit 1
fi

stage="$(mktemp -d)"
trap 'rm -rf "$stage"' EXIT

# -f: 同じ版のパッケージが出力先にあっても作り直す。SRCDEST: makepkg は既定でここ (PKGBUILD のフォルダー) に書けることを求める
(
    cd "$here/pacman"
    MELTYPE_PKGVER="$pkgver" MELTYPE_SRC="$src" MELTYPE_LINUX="$here" BUILDDIR="$stage" SRCDEST="$stage" PKGDEST="$out" \
        makepkg --syncdeps --noconfirm -f
)
echo "作成しました: $out/meltype-$pkgver-1-$arch.pkg.tar.zst"
