# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors
#
# Zenzai のモデル (zenz の .gguf)。版とハッシュは native/zenzai/zenzai.env。
{
  lib,
  fetchurl,
  zenzaiEnv,
}:
fetchurl {
  name = zenzaiEnv.ZENZ_NAME;
  url = "https://huggingface.co/Miwa-Keita/zenz-v3.2-small-gguf/resolve/${zenzaiEnv.ZENZ_COMMIT}/ggml-model-Q5_K_M.gguf";
  hash = builtins.convertHash {
    hash = zenzaiEnv.ZENZ_SHA256;
    hashAlgo = "sha256";
    toHashFormat = "sri";
  };
  meta = {
    description = "Zenzai が使う zenz のモデル";
    homepage = "https://huggingface.co/Miwa-Keita/zenz-v3.2-small-gguf";
    license = lib.licenses.asl20;
  };
}
