# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors

# GitHub Actions の署名の step (windows.yml の Sign・Sign setup) 用。秘密 SIGN_PFX_BASE64 (コード署名の .pfx を Base64 にしたもの) があれば
# .pfx をファイルに書いて MELTYPE_SIGN_PFX に設定し、Script (Build-Package.ps1) を実行する。.pfx は終わったらすぐ消す。
# 秘密が無ければそのまま実行する (Build-Package.ps1 は署名せずに進む)。
param([Parameter(Mandatory)][scriptblock]$Script)

$ErrorActionPreference = 'Stop'
$pfx = Join-Path $env:RUNNER_TEMP 'meltype-sign.pfx'
try {
    if ($env:SIGN_PFX_BASE64) {
        [IO.File]::WriteAllBytes($pfx, [Convert]::FromBase64String($env:SIGN_PFX_BASE64))
        $env:MELTYPE_SIGN_PFX = $pfx
    }
    & $Script
}
finally {
    Remove-Item -LiteralPath $pfx -Force -ErrorAction SilentlyContinue
}
