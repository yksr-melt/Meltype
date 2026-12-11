#!/bin/bash
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors
#
# linux/build.sh で組み立てたもの (または Meltype-<版>-linux.zip を展開したフォルダー) から、
# Fedora・RHEL 9 系の .rpm パッケージ (meltype と、fcitx5 のアドオンがあれば meltype-fcitx5) を作る。
# dnf で入れる・更新する・外すためのもの。中身は build-deb.sh と同じ。
#   linux/build-rpm.sh [版] [組み立てたフォルダー] [出力先]
#   例: linux/build-rpm.sh 1.2.2-pre.2 linux/build/Meltype-linux linux/build
#   使う人: sudo dnf install ./meltype-1.2.2~pre.2-1.x86_64.rpm / sudo dnf remove meltype
# fcitx5 のアドオン (fcitx5/meltype.so) は、入れる先のディストリビューションの fcitx5 に対してビルドしたものを置いておく
# (Ubuntu でビルドしたものは fcitx5 の版が違う)。CI は Fedora のコンテナでビルドし直してから、これを実行する。
# 必要なもの: rpmbuild (Fedora なら rpm-build)
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"

src="$(cd "${2:-$here/build/Meltype-linux}" && pwd)"
out="${3:-$here/build}"
# 版: 指定が無ければ meltype.xml の <version> を使う
version="${1:-}"
if [[ -z "$version" ]]; then
    version="$(sed -n 's|.*<version>\(.*\)</version>.*|\1|p' "$src/meltype.xml" | head -n 1)"
fi
version="${version#v}"
# rpm の版には「-」を使えない。build-deb.sh と同じく「~」にする (rpm でも 1.2.2~pre.2 < 1.2.2)
rpmversion="${version//-/\~}"
if [[ ! "$rpmversion" =~ ^[0-9][A-Za-z0-9.+~]*$ ]]; then
    echo "版の形が正しくありません: $version" >&2
    exit 1
fi

for f in libMeltypeNative.so meltype-plugins ibus-engine-meltype meltype-settings libSkiaSharp.so libHarfBuzzSharp.so ibus-setup-meltype.desktop meltype.xml icon.png LICENSE THIRD-PARTY-NOTICES.md mozc/mozc_server zenzai/llama-server; do
    [[ -e "$src/$f" ]] || { echo "必要なファイルがありません: $src/$f (先に linux/build.sh を実行してください)" >&2; exit 1; }
done
command -v rpmbuild > /dev/null || { echo "rpmbuild がありません (Fedora なら sudo dnf install rpm-build)" >&2; exit 1; }

# libMeltypeNative.so (ELF) の e_machine (18 バイト目から 2 バイト) で CPU を見る
machine="$(od -An -tx1 -j18 -N2 "$src/libMeltypeNative.so" | tr -d ' \n')"
case "$machine" in
    3e00) arch=x86_64 ;;
    b700) arch=aarch64 ;;
    *) echo "libMeltypeNative.so の CPU が分かりません (e_machine: $machine)" >&2; exit 1 ;;
esac
if [[ -f "$src/fcitx5/meltype.so" ]]; then
    with_fcitx5=1
else
    echo "fcitx5 のアドオンが無いので、IBus だけのパッケージにします。"
    with_fcitx5=0
fi

stage="$(mktemp -d)"
trap 'rm -rf "$stage"' EXIT

# 依存: C / C++ のライブラリは rpmbuild が ELF から自動で足す。
# 同梱した llama.cpp のライブラリは、ほかのパッケージに提供するものではないので、自動の Provides・Requires から外す。
# 自動では足されないもの: ICU (.NET が実行時に dlopen する。InvariantGlobalization=false) と、
# python3 (IBus のエンジンの #! は /usr/bin/env python3 なので、自動では /usr/bin/env しか足されない)。
# fcitx5 のアドオンは Fedora の glibc を要求するので、サブパッケージ meltype-fcitx5 に分け、meltype は RHEL 9 系でも入るようにする。
# meltype-fcitx5 は、fcitx5 が入っていれば dnf が meltype と一緒に入れる (Supplements)。
# IBus の一覧 (ibus write-cache) は Fedora の ibus パッケージのファイルトリガーが作り直すので、ここでは実行しない
# 設定アプリ (Avalonia) は X11 のライブラリを dlopen で読み、日本語のフォントを fc-match で探すので、自動の Requires に出ない。名前で書く
cat > "$stage/meltype.spec" << 'EOF'
%global debug_package %{nil}
%global _build_id_links none
# 本体とアドオンはビルド済み。rpmbuild の strip や #! の書き換えはしない
%global __os_install_post %{nil}
%global target /opt/meltype
%global __provides_exclude_from ^%{target}/zenzai/.*$
%global __requires_exclude ^lib(llama|llama-common|llama-server-impl|mtmd|ggml|ggml-base|ggml-cpu-.*)\\.so

Name: meltype
Version: %{meltype_version}
Release: 1
Summary: Japanese input method without the Hankaku/Zenkaku key
License: GPL-3.0-or-later
URL: https://github.com/yksr-melt/Meltype
Requires: libicu, python3 >= 3.9, python3-gobject, fontconfig, libX11, libICE, libSM, libXcursor, libXext, libXfixes, libXi, libXrandr
Recommends: ibus

%description
Meltype is a Japanese input method (IBus engine and fcitx5 addon).
English words typed while writing Japanese stay as English,
and romaji becomes Japanese, without switching the input mode.

%if %{with_fcitx5}
%package fcitx5
Summary: fcitx5 addon for Meltype
Requires: meltype%{?_isa} = %{version}-%{release}
Supplements: (meltype and fcitx5)

%description fcitx5
The fcitx5 addon of Meltype.
%endif

%install
mkdir -p %{buildroot}%{target} %{buildroot}%{_datadir}/ibus/component %{buildroot}%{_bindir} %{buildroot}%{_datadir}/applications
cp -R %{meltype_src}/libMeltypeNative.so %{meltype_src}/meltype-plugins %{meltype_src}/ibus-engine-meltype %{meltype_src}/meltype-settings %{meltype_src}/libSkiaSharp.so %{meltype_src}/libHarfBuzzSharp.so %{meltype_src}/icon.png %{meltype_src}/mozc %{meltype_src}/zenzai %{meltype_src}/LICENSE %{meltype_src}/THIRD-PARTY-NOTICES.md %{buildroot}%{target}/
chmod 644 %{buildroot}%{target}/libMeltypeNative.so %{buildroot}%{target}/libSkiaSharp.so %{buildroot}%{target}/libHarfBuzzSharp.so %{buildroot}%{target}/icon.png %{buildroot}%{target}/LICENSE %{buildroot}%{target}/THIRD-PARTY-NOTICES.md
find %{buildroot}%{target}/zenzai -type f -exec chmod 644 {} +
chmod 755 %{buildroot}%{target}/meltype-plugins %{buildroot}%{target}/ibus-engine-meltype %{buildroot}%{target}/meltype-settings %{buildroot}%{target}/mozc/mozc_server %{buildroot}%{target}/zenzai/llama-server
sed "s|@DIR@|%{target}|g" %{meltype_src}/meltype.xml > %{buildroot}%{_datadir}/ibus/component/meltype.xml
ln -s %{target}/meltype-settings %{buildroot}%{_bindir}/meltype-settings
sed "s|@DIR@|%{target}|g" %{meltype_src}/ibus-setup-meltype.desktop > %{buildroot}%{_datadir}/applications/ibus-setup-meltype.desktop
%if %{with_fcitx5}
install -D -m 644 %{meltype_src}/fcitx5/meltype.so %{buildroot}%{_libdir}/fcitx5/meltype.so
install -D -m 644 %{meltype_src}/fcitx5/meltype-addon.conf %{buildroot}%{_datadir}/fcitx5/addon/meltype.conf
mkdir -p %{buildroot}%{_datadir}/fcitx5/inputmethod
sed "s|@DIR@|%{target}|g" %{meltype_src}/fcitx5/meltype.conf > %{buildroot}%{_datadir}/fcitx5/inputmethod/meltype.conf
%endif

%post
echo "Meltype を入れました。ログアウトしてログインし直してから、入力ソース (IBus) か fcitx5 の設定で Meltype を追加してください。"

# 外す前・更新の前: 動いている IBus のエンジンを止める (IBus は次に使うときに新しいものを起動する)
%preun
pkill -f %{target}/ibus-engine-meltype > /dev/null 2>&1 || :

# 設定と学習データ (~/.local/share/Meltype) は人ごとのものなので消さない
%files
%dir %{target}
%{target}/libMeltypeNative.so
%{target}/meltype-plugins
%{target}/ibus-engine-meltype
%{target}/meltype-settings
%{target}/libSkiaSharp.so
%{target}/libHarfBuzzSharp.so
%{target}/icon.png
%{target}/mozc
%{target}/zenzai
%{target}/THIRD-PARTY-NOTICES.md
%license %{target}/LICENSE
%{_datadir}/ibus/component/meltype.xml
%{_bindir}/meltype-settings
%{_datadir}/applications/ibus-setup-meltype.desktop

%if %{with_fcitx5}
%files fcitx5
%{_libdir}/fcitx5/meltype.so
%{_datadir}/fcitx5/addon/meltype.conf
%{_datadir}/fcitx5/inputmethod/meltype.conf
%endif
EOF

mkdir -p "$out"
rpmbuild -bb --target "$arch" \
    --define "_topdir $stage/rpmbuild" \
    --define "_rpmdir $stage/out" \
    --define "meltype_version $rpmversion" \
    --define "meltype_src $src" \
    --define "with_fcitx5 $with_fcitx5" \
    "$stage/meltype.spec"
find "$stage/out" -name '*.rpm' -exec cp -t "$out/" {} +
echo "作成しました:"
find "$stage/out" -name '*.rpm' -printf "  $out/%f\n"
