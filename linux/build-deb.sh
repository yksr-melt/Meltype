#!/bin/bash
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors
#
# linux/build.sh で組み立てたもの (または Meltype-<版>-linux.zip を展開したフォルダー) から、
# Debian / Ubuntu の .deb パッケージを作る。apt で入れる・更新する・外すためのもの (#863)。
#   linux/build-deb.sh [版] [組み立てたフォルダー] [出力先]
#   例: linux/build-deb.sh 1.2.2-pre.2 linux/build/Meltype-linux linux/build
#   使う人: sudo apt install ./meltype_1.2.2~pre.2_amd64.deb / sudo apt remove meltype
# 中身の配置は linux/stage.sh が行う。fcitx5 のアドオンは Debian / Ubuntu の multiarch のフォルダーに置く。
# 必要なもの: dpkg-deb (1.19 以降。--root-owner-group を使うので fakeroot は要らない)
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
target=/opt/meltype

src="${2:-$here/build/Meltype-linux}"
out="${3:-$here/build}"
# 版: 指定が無ければ meltype.xml の <version> を使う
version="${1:-}"
if [[ -z "$version" ]]; then
    version="$(sed -n 's|.*<version>\(.*\)</version>.*|\1|p' "$src/meltype.xml" | head -n 1)"
fi
version="${version#v}"
# Debian の版の決まり: 1.2.2-pre.2 は 1.2.2 より前なので「~」にする (1.2.2~pre.2 < 1.2.2)。
# 「-」は Debian ではパッケージの改訂の区切りなので、ほかの「-」も「~」にする
debversion="${version//-/\~}"
if [[ ! "$debversion" =~ ^[0-9][A-Za-z0-9.+~]*$ ]]; then
    echo "版の形が正しくありません: $version" >&2
    exit 1
fi

command -v dpkg-deb > /dev/null || { echo "dpkg-deb がありません (Debian / Ubuntu で実行してください)" >&2; exit 1; }

# CPU と、fcitx5 のアドオンの置き場所 (Debian / Ubuntu の multiarch のフォルダー)。
# libMeltypeNative.so (ELF) の e_machine (18 バイト目から 2 バイト) で見る
# 中身の検査は stage.sh がするが、CPU を見るのはその前なので、ここで本体の有無だけ確かめて同じ案内を出す
if [[ ! -f "$src/libMeltypeNative.so" ]]; then
    echo "必要なファイルがありません: $src/libMeltypeNative.so (先に linux/build.sh を実行してください)" >&2
    exit 1
fi
machine="$(od -An -tx1 -j18 -N2 "$src/libMeltypeNative.so" | tr -d ' \n')"
case "$machine" in
    3e00) arch=amd64; multiarch=x86_64-linux-gnu ;;
    b700) arch=arm64; multiarch=aarch64-linux-gnu ;;
    *) echo "libMeltypeNative.so の CPU が分かりません (e_machine: $machine)" >&2; exit 1 ;;
esac
addondir="${MELTYPE_FCITX5_ADDONDIR:-/usr/lib/$multiarch/fcitx5}"

stage="$(mktemp -d)"
trap 'rm -rf "$stage"' EXIT
root="$stage/root"

echo "== 中身を並べる ($root)"
"$here/stage.sh" --meltype-dir "$target" --fcitx5-addondir "$addondir" "$src" "$root"
if [[ -f "$src/fcitx5/meltype.so" ]]; then with_fcitx5=true; else with_fcitx5=false; fi
mkdir -p "$root/usr/share/doc/meltype" "$root/DEBIAN"
cat > "$root/usr/share/doc/meltype/copyright" << 'EOF'
Format: https://www.debian.org/doc/packaging-manuals/copyright-format/1.0/
Upstream-Name: Meltype
Source: https://github.com/yksr-melt/Meltype

Files: *
Copyright: 2026 Yukishiro
License: GPL-3.0-or-later
 On Debian systems, the full text of the GNU General Public License
 version 3 can be found in /usr/share/common-licenses/GPL-3.
 Third-party components: /opt/meltype/THIRD-PARTY-NOTICES.md
EOF
find "$root" -type d -exec chmod 755 {} +

# 依存: 本体 (NativeAOT)・Mozc (mozc_server)・Zenzai の llama-server が使う C / C++ のライブラリと zlib、IBus のエンジン (Python)、
# 設定アプリ (Avalonia) が使う fontconfig (日本語のフォントを fc-match で探す) と、dlopen で読む X11 のライブラリ。
# ICU は .NET が実行時に dlopen する (InvariantGlobalization=false)。無いと設定アプリは起動直後に abort する (#2415 の調査で確認)。
# ICU のパッケージ名は版を含み、どの版でも満たす仮想パッケージが無いので、対応する Debian 12 (72)・Ubuntu 24.04 (74) 以降の版を並べる
# IBus は fcitx5 だけで使う人もいるので Recommends にする
installed_size="$(du -sk --exclude=DEBIAN "$root" | cut -f1)"
{
    echo "Package: meltype"
    echo "Version: $debversion"
    echo "Architecture: $arch"
    echo "Maintainer: Yukishiro <https://github.com/yksr-melt/Meltype>"
    echo "Installed-Size: $installed_size"
    echo "Depends: libc6, libstdc++6, libgcc-s1, zlib1g, libicu78 | libicu77 | libicu76 | libicu75 | libicu74 | libicu72, python3 (>= 3.9), python3-gi, libfontconfig1, fontconfig, libx11-6, libice6, libsm6, libxcursor1, libxext6, libxfixes3, libxi6, libxrandr2"
    echo "Recommends: ibus, gir1.2-ibus-1.0"
    if $with_fcitx5; then echo "Suggests: fcitx5"; fi
    echo "Section: utils"
    echo "Priority: optional"
    echo "Homepage: https://github.com/yksr-melt/Meltype"
    echo "Description: Japanese input method without the Hankaku/Zenkaku key"
    echo " Meltype is a Japanese input method (IBus engine and fcitx5 addon)."
    echo " English words typed while writing Japanese stay as English,"
    echo " and romaji becomes Japanese, without switching the input mode."
} > "$root/DEBIAN/control"

# 入れたあと: IBus の一覧 (システムのキャッシュ) を作り直す。使っている人の IBus・fcitx5 は、
# ログインし直したとき (または ibus restart / fcitx5 -r) に読み込まれる
cat > "$root/DEBIAN/postinst" << 'EOF'
#!/bin/sh
set -e
if [ "$1" = configure ]; then
    if command -v ibus > /dev/null 2>&1; then ibus write-cache --system > /dev/null 2>&1 || true; fi
    echo "Meltype を入れました。ログアウトしてログインし直してから、入力ソース (IBus) か fcitx5 の設定で Meltype を追加してください。"
fi
exit 0
EOF
# 外す前・更新の前: 動いている IBus のエンジンを止める (IBus は次に使うときに新しいものを起動する)
cat > "$root/DEBIAN/prerm" << 'EOF'
#!/bin/sh
set -e
case "$1" in
    remove|upgrade|deconfigure)
        pkill -f /opt/meltype/ibus-engine-meltype > /dev/null 2>&1 || true
        ;;
esac
exit 0
EOF
# 外したあと: IBus の一覧から消す。設定と学習データ (~/.local/share/Meltype) は人ごとのものなので、purge でも消さない
cat > "$root/DEBIAN/postrm" << 'EOF'
#!/bin/sh
set -e
case "$1" in
    remove|purge)
        if command -v ibus > /dev/null 2>&1; then ibus write-cache --system > /dev/null 2>&1 || true; fi
        ;;
esac
exit 0
EOF
chmod 755 "$root/DEBIAN/postinst" "$root/DEBIAN/prerm" "$root/DEBIAN/postrm"

mkdir -p "$out"
deb="$out/meltype_${debversion}_${arch}.deb"
dpkg-deb --root-owner-group -Zxz --build "$root" "$deb"
echo "作成しました: $deb"
