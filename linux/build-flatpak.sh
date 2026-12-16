#!/bin/bash
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors
#
# linux/build.sh で組み立てたもの (または Meltype-<版>-linux.zip を展開したフォルダー) から、
# Flathub の fcitx5 (org.fcitx.Fcitx5) の extension org.fcitx.Fcitx5.Addon.Meltype を linux/flatpak/ のマニフェストと flatpak-builder で作り、
# 単一ファイルの bundle (.flatpak) にする。packages.yml が bundle を linux/build-flatpak-repository.sh で OSTree のリポジトリに取り込む。
#   linux/build-flatpak.sh [版] [組み立てたフォルダー] [出力先]
#   例: linux/build-flatpak.sh 1.2.2-pre.2 linux/build/Meltype-linux linux/build
#   使う人: flatpak install ./meltype-1.2.2-pre.2-x86_64.flatpak / flatpak uninstall org.fcitx.Fcitx5.Addon.Meltype
# fcitx5 のアドオンは、Flathub の org.fcitx.Fcitx5//stable の、実行した時点の版に対してビルドし直す。
# 必要なもの: flatpak・flatpak-builder。org.fcitx.Fcitx5 と SDK は Flathub から利用者のインストール (--user) に入れる
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
id=org.fcitx.Fcitx5.Addon.Meltype

src="$(cd "${2:-$here/build/Meltype-linux}" && pwd)"
out="${3:-$here/build}"
mkdir -p "$out"
out="$(cd "$out" && pwd)"
# 版: 指定が無ければ meltype.xml の <version> を使う。Flatpak は版で更新を判断しないので、ファイル名と commit の subject にだけ使う
version="${1:-}"
if [[ -z "$version" ]]; then
    version="$(sed -n 's|.*<version>\(.*\)</version>.*|\1|p' "$src/meltype.xml" | head -n 1)"
fi
version="${version#v}"
if [[ ! "$version" =~ ^[0-9][A-Za-z0-9.+~-]*$ ]]; then
    echo "版の形が正しくありません: $version" >&2
    exit 1
fi

command -v flatpak-builder > /dev/null || { echo "flatpak-builder がありません" >&2; exit 1; }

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
# マニフェストの sources はマニフェストのフォルダーからのパスなので、マニフェストと入力を同じフォルダーに並べる
ln -s "$here/flatpak/$id.yaml" "$here" "$stage/"
ln -s "$src" "$stage/Meltype-linux"
manifest="$stage/$id.yaml"

flatpak remote-add --user --if-not-exists flathub https://dl.flathub.org/repo/flathub.flatpakrepo
flatpak-builder --user --install-deps-from=flathub --install-deps-only --state-dir="$stage/state" "$stage/build" "$manifest"
# アドオンは org.fcitx.Fcitx5 が使う SDK でビルドする。fcitx5 の Flatpak が KDE の runtime の版を上げたら、マニフェストの sdk も上げる
sdk="$(sed -n 's|^sdk: *||p' "$manifest")"
fcitx5_sdk="$(flatpak info --user -m org.fcitx.Fcitx5//stable | sed -n 's|^sdk=\([^/]*\)/[^/]*/\(.*\)|\1//\2|p')"
if [[ "$sdk" != "$fcitx5_sdk" ]]; then
    echo "マニフェストの sdk ($sdk) が、org.fcitx.Fcitx5//stable の SDK ($fcitx5_sdk) と違います" >&2
    exit 1
fi
flatpak-builder --user --force-clean --state-dir="$stage/state" --repo="$stage/repo" --subject="Meltype $version" "$stage/build" "$manifest"
flatpak build-bundle --runtime "$stage/repo" "$out/meltype-$version-$arch.flatpak" "$id" stable
echo "作成しました: $out/meltype-$version-$arch.flatpak"
