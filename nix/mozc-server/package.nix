# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors
#
# Mozc の mozc_server と、Meltype の語の辞書の語を足した Mozc のデータ (mozc.data)。
# nixpkgs の mozc を、native/mozc/MOZC_COMMIT の版に native/mozc/mozc.patch を当てたものにする。
# mozc.data の作り方は native/mozc/build-mozc.sh と同じ (mozc_server は dictionary_meltype.txt を空にしてビルドし、語を入れてデータだけをビルドする)。
# 固定出力のハッシュは native/mozc/MOZC_COMMIT.hash.nix。
{
  lib,
  mozc,
  fetchFromGitHub,
  pkg-config,
  python3,
  writableTmpDirAsHomeHook,
}:
let
  commit = lib.trim (builtins.readFile ../../native/mozc/MOZC_COMMIT);
  hashes = import ../../native/mozc/MOZC_COMMIT.hash.nix;
  src = fetchFromGitHub {
    owner = "google";
    repo = "mozc";
    rev = commit;
    hash = hashes.src;
    fetchSubmodules = true;
  };
  # nixpkgs の mozc は mozc_tool (Qt) もビルドする。Meltype が使うのは mozc_server だけ
  bazelArgs = mozc.passthru.bazelCommonArgs ++ [ "server:mozc_server" ];
  dataBazelArgs = mozc.passthru.bazelCommonArgs ++ [ "data_manager/oss:mozc_dataset_for_oss" ];
  # make-meltype-dictionary.py が読むもの (merge-ut-dictionary.py は id.def と Mozc の辞書を読む関数)
  meltypeSrc = lib.fileset.toSource {
    root = ../..;
    fileset = lib.fileset.unions [
      ../../native/mozc/make-meltype-dictionary.py
      ../../native/mozc/merge-ut-dictionary.py
      ../../dictionaries/words
    ];
  };
  nativeBuildInputs = [
    mozc.passthru.bazel
    pkg-config
    python3
    writableTmpDirAsHomeHook
  ];
  vendorDeps = mozc.passthru.mkVendorDeps {
    pname = "mozc-server";
    version = commit;
    inherit src nativeBuildInputs;
    bazelArgs = bazelArgs ++ [ "data_manager/oss:mozc_dataset_for_oss" ];
    buildInputs = [ ];
    hash = hashes.vendor;
  };
in
mozc.overrideAttrs (old: {
  version = "0-unstable-${lib.substring 0 12 commit}";
  inherit src nativeBuildInputs;
  buildInputs = [ ];
  # パッチのパスは Mozc のリポジトリのルートから (src/...)
  patches = [ ../../native/mozc/mozc.patch ];

  # BUILD.bazel への足し方は native/mozc/build-mozc.sh と同じ
  postPatch = ''
    cd src
    ${mozc.passthru.setupBazelVendor vendorDeps}
    sed -i -E 's/^( *)"dictionary09\.txt",$/&\n\1"dictionary_meltype.txt",/' data/dictionary_oss/BUILD.bazel
    grep -q '"dictionary_meltype.txt"' data/dictionary_oss/BUILD.bazel
    : > data/dictionary_oss/dictionary_meltype.txt
  '';

  buildPhase = ''
    runHook preBuild
    bazel build --action_env=HOME --lockfile_mode=error --vendor_dir=vendor_dir ${lib.escapeShellArgs bazelArgs}
    python3 ${meltypeSrc}/native/mozc/make-meltype-dictionary.py --mozc-src . --words ${meltypeSrc}/dictionaries/words
    bazel build --action_env=HOME --lockfile_mode=error --vendor_dir=vendor_dir ${lib.escapeShellArgs dataBazelArgs}
    runHook postBuild
  '';

  # linux/stage.sh が mozc/ に置くもの (native/build-core-linux.sh と同じ名前)
  installPhase = ''
    runHook preInstall
    install -Dm555 bazel-bin/server/mozc_server $out/mozc_server
    install -Dm444 bazel-bin/data_manager/oss/mozc.data $out/mozc.data
    install -Dm444 data/installer/credits_en.html $out/MOZC-CREDITS.html
    install -Dm444 ../LICENSE $out/MOZC-LICENSE.txt
    runHook postInstall
  '';

  passthru = old.passthru // {
    inherit vendorDeps;
  };

  meta = old.meta // {
    description = "Meltype が漢字変換に使う Mozc の mozc_server (native/mozc/mozc.patch を当てたもの)";
    license = lib.licenses.bsd3;
    platforms = [
      "x86_64-linux"
      "aarch64-linux"
    ];
  };
})
