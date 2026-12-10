#!/bin/bash
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors
#
# 同梱した Zenzai の変換ヘルパーが、隣のライブラリとモデルで起動して変換できるかを確かめる (CI が配布物に対して実行する)。
#   native/zenzai/check-zenzai-helper.sh <zenzai のフォルダー>
# 文脈「。」で キョウ を変換し、今日 と答えれば成功。Windows では Git Bash で実行する。
set -euo pipefail
folder="$1"
helper="$folder/meltype_zenzai_helper"
if [[ -f "$helper.exe" ]]; then helper="$helper.exe"; fi
models=("$folder"/*.gguf)
# 要求は U+EE02 。 U+EE00 キョウ U+EE01 US (下書きなし)
answer="$(printf '\xee\xb8\x82\xe3\x80\x82\xee\xb8\x80\xe3\x82\xad\xe3\x83\xa7\xe3\x82\xa6\xee\xb8\x81\x1f\nQ\n' | "$helper" "${models[0]}" | tr -d '\r')"
if [[ "$answer" != "$(printf 'READY\n今日')" ]]; then
    echo "Zenzai の変換ヘルパーの答えが違います: $answer" >&2
    exit 1
fi
echo "Zenzai の変換ヘルパーが変換できました: ${models[0]}"
