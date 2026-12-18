# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors
#
# 設定アプリ (src/Meltype.Settings を NativeAOT でビルドした MeltypeSettings と、描画に使う libSkiaSharp.so・libHarfBuzzSharp.so)。
# deps.json は NuGet のパッケージの lock。Core・Settings・Setup.Core の PackageReference を変えたら作り直す:
#   nix build .#meltype-settings.fetch-deps && ./result nix/meltype-settings/deps.json
{
  lib,
  buildDotnetModule,
  dotnetCorePackages,
  autoPatchelfHook,
  clang,
  zlib,
  icu,
  fontconfig,
  libx11,
  libice,
  libsm,
  libxcursor,
  libxext,
  libxi,
  libxrandr,
  meltypeVersion,
}:
buildDotnetModule {
  pname = "meltype-settings";
  version = meltypeVersion;

  src = lib.fileset.toSource {
    root = ../..;
    fileset = lib.fileset.unions [
      ../../.editorconfig
      ../../global.json
      ../../nuget.config
      ../../src/Directory.Build.props
      ../../src/Meltype.Core
      ../../src/Meltype.Settings
      ../../src/Meltype.Setup.Core
      ../../dictionaries/words
      ../../dictionaries/tables
      ../../dictionaries/special
      ../../native/mozc/src
      ../../native/tip/meltype.ico
      ../../docs/images/logo.png
      ../../docs/release-notes
    ];
  };

  projectFile = "src/Meltype.Settings/Meltype.Settings.csproj";
  nugetDeps = ./deps.json;
  dotnet-sdk = dotnetCorePackages.sdk_11_0;
  selfContainedBuild = true;
  # 起動用のラッパーを作らない。linux/stage.sh が実行ファイルを本体の隣に置き、ほかのライブラリは RUNPATH で探す
  executables = [ ];

  # clang は NativeAOT のリンクに使う
  nativeBuildInputs = [
    clang
    autoPatchelfHook
  ];
  buildInputs = [
    zlib
    fontconfig
  ];
  # NEEDED に無く dlopen で読むもの: ICU (InvariantGlobalization=false)・Avalonia の X11 と fontconfig
  runtimeDependencies = map lib.getLib [
    icu
    fontconfig
    libx11
    libice
    libsm
    libxcursor
    libxext
    libxi
    libxrandr
  ];

  # publish の出力のうち、要るのは実行ファイルと隣に置くライブラリだけ (ほかはデバッグ情報)
  postInstall = ''
    find $out/lib/meltype-settings -type f ! -name MeltypeSettings ! -name libSkiaSharp.so ! -name libHarfBuzzSharp.so -delete
  '';

  meta = {
    description = "Meltype の設定アプリ";
    homepage = "https://github.com/meltype/Meltype";
    license = lib.licenses.gpl3Plus;
    platforms = [
      "x86_64-linux"
      "aarch64-linux"
    ];
  };
}
