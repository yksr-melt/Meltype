# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors
#
# Zenzai の llama.cpp (llama-server を使う)。nixpkgs の llama-cpp を、native/zenzai/zenzai.env の LLAMA_BUILD の版のソースにする。
{
  lib,
  llama-cpp,
  fetchurl,
  nodejs_latest,
  npmHooks,
  zenzaiEnv,
}:
llama-cpp.overrideAttrs (old: {
  version = zenzaiEnv.LLAMA_BUILD;
  src = fetchurl {
    url = "https://github.com/ggml-org/llama.cpp/archive/refs/tags/${zenzaiEnv.LLAMA_BUILD}.tar.gz";
    hash = builtins.convertHash {
      hash = zenzaiEnv.LLAMA_SOURCE_SHA256;
      hashAlgo = "sha256";
      toHashFormat = "sri";
    };
  };

  # nixpkgs は Web UI を npm でビルドする。Meltype は Web UI を使わないので作らない
  npmDeps = null;
  preConfigure = "";
  nativeBuildInputs = lib.subtractLists [
    nodejs_latest
    npmHooks.npmConfigHook
  ] old.nativeBuildInputs;
  # cmake は同じ変数の -D を後のもので上書きする
  cmakeFlags = old.cmakeFlags ++ [
    (lib.cmakeBool "LLAMA_BUILD_UI" false)
    # 既定の ON は、ビルドの中でネットからビルド済みの Web UI を取る
    (lib.cmakeBool "LLAMA_USE_PREBUILT_UI" false)
    (lib.cmakeFeature "LLAMA_BUILD_NUMBER" (lib.removePrefix "b" zenzaiEnv.LLAMA_BUILD))
    (lib.cmakeFeature "LLAMA_BUILD_COMMIT" zenzaiEnv.LLAMA_BUILD)
  ];

  # nixpkgs のテストの除外 (disabledTests) は nixpkgs の版に合わせたものなので、この版では走らせない
  doCheck = false;
})
