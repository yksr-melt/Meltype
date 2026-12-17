# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors
#
# Mozc の mozc_server と、Mozc-UT の辞書と Meltype の語の辞書の語を足した Mozc のデータ (mozc.data)。
# nixpkgs の mozc を、native/mozc/MOZC_COMMIT の版に native/mozc/mozc.patch を当てたものにする。
# mozc.data の作り方は native/mozc/build-mozc.sh と同じ (mozc_server は dictionary_ut.txt・dictionary_meltype.txt を空にしてビルドし、語を入れてデータだけをビルドする)。
# 固定出力のハッシュは native/mozc/MOZC_COMMIT.hash.nix。
{
  lib,
  mozc,
  fetchFromGitHub,
  fetchurl,
  linkFarm,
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
  # merge-ut-dictionary.py・make-meltype-dictionary.py が読むもの
  meltypeSrc = lib.fileset.toSource {
    root = ../..;
    fileset = lib.fileset.unions [
      ../../native/mozc/make-meltype-dictionary.py
      ../../native/mozc/merge-ut-dictionary.py
      ../../native/mozc/UT_DICTIONARIES
      ../../native/mozc/MOZC-UT-NOTICE.txt
      ../../dictionaries/words
      ../../special/mozc.txt
    ];
  };
  # sandbox ではネットワークに出られないので、UT_DICTIONARIES に固定した辞書をここで取り、
  # merge-ut-dictionary.py の --cache の名前 (mozcdic-ut-<名前>-<commit>.txt.bz2) で渡す
  utDictionaries = linkFarm "mozc-ut-dictionaries" (
    map
      (
        line:
        let
          fields = lib.splitString "\t" line;
          name = builtins.elemAt fields 0;
          commit = builtins.elemAt fields 1;
        in
        {
          name = "mozcdic-ut-${name}-${commit}.txt.bz2";
          path = fetchurl {
            url = "https://raw.githubusercontent.com/utuhiro78/mozcdic-ut-${name}/${commit}/mozcdic-ut-${name}.txt.bz2";
            sha256 = builtins.elemAt fields 2;
          };
        }
      )
      (
        builtins.filter (line: line != "" && !lib.hasPrefix "#" line) (
          lib.splitString "\n" (builtins.readFile ../../native/mozc/UT_DICTIONARIES)
        )
      )
  );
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
    for name in dictionary_ut.txt dictionary_meltype.txt; do
      sed -i -E "s/^( *)\"dictionary09\\.txt\",\$/&\\n\\1\"$name\",/" data/dictionary_oss/BUILD.bazel
      grep -q "\"$name\"" data/dictionary_oss/BUILD.bazel
      : > data/dictionary_oss/$name
    done
  '';

  buildPhase = ''
    runHook preBuild
    bazel build --action_env=HOME --lockfile_mode=error --vendor_dir=vendor_dir ${lib.escapeShellArgs bazelArgs}
    python3 ${meltypeSrc}/native/mozc/merge-ut-dictionary.py --mozc-src . --cache ${utDictionaries}
    python3 ${meltypeSrc}/native/mozc/make-meltype-dictionary.py --mozc-src . --words ${meltypeSrc}/dictionaries/words ${meltypeSrc}/special/mozc.txt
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
    install -Dm444 ${meltypeSrc}/native/mozc/MOZC-UT-NOTICE.txt $out/MOZC-UT-NOTICE.txt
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
