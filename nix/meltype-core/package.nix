# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors
#
# 本体 libMeltypeNative.so (src/Meltype.Core.CApi を NativeAOT の共有ライブラリにしたもの)。
# deps.json は NuGet のパッケージの lock。Core・CApi の PackageReference を変えたら作り直す:
#   nix build .#meltype-core.fetch-deps && ./result nix/meltype-core/deps.json
{
  lib,
  buildDotnetModule,
  dotnetCorePackages,
  patchelf,
  clang,
  zlib,
  icu,
  meltypeVersion,
}:
buildDotnetModule {
  pname = "meltype-core";
  version = meltypeVersion;

  src = lib.fileset.toSource {
    root = ../..;
    fileset = lib.fileset.unions [
      ../../.editorconfig
      ../../global.json
      ../../nuget.config
      ../../src/Directory.Build.props
      ../../src/Meltype.Core
      ../../src/Meltype.Core.CApi
      ../../dictionaries/words
      ../../dictionaries/tables
      ../../dictionaries/special
      ../../native/mozc/src
    ];
  };

  projectFile = "src/Meltype.Core.CApi/Meltype.Core.CApi.csproj";
  nugetDeps = ./deps.json;
  dotnet-sdk = dotnetCorePackages.sdk_11_0;
  selfContainedBuild = true;
  # restore にも渡す (PublishAot=true のときだけ ILCompiler のパッケージを restore する)
  dotnetFlags = [
    "-p:PublishAot=true"
    "-p:NativeLib=Shared"
    "-p:TreatWarningsAsErrors=true"
  ];
  # 共有ライブラリなので、$out/bin に起動用のラッパーを作らない
  executables = [ ];

  # clang は NativeAOT のリンクに使う
  nativeBuildInputs = [
    clang
    patchelf
  ];
  buildInputs = [ zlib ];

  # publish の出力のうち、要るのは本体だけ (ほかはデバッグ情報)
  postInstall = ''
    find $out/lib/meltype-core -type f ! -name libMeltypeNative.so -delete
  '';

  # 本体は ICU を NEEDED に持たず dlopen で読む (InvariantGlobalization=false) ので RUNPATH に足す。
  # fixupPhase の shrink-rpath は NEEDED に無い場所を消すので、その後の postFixup で足す
  # (autoPatchelfHook の runtimeDependencies は実行ファイルにしか足さない)
  postFixup = ''
    patchelf --add-rpath ${lib.getLib icu}/lib $out/lib/meltype-core/libMeltypeNative.so
  '';

  meta = {
    description = "Meltype の本体 (libMeltypeNative.so)";
    homepage = "https://github.com/meltype/Meltype";
    license = lib.licenses.gpl3Plus;
    platforms = [
      "x86_64-linux"
      "aarch64-linux"
    ];
  };
}
