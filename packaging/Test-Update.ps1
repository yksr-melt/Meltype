# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors

$ErrorActionPreference = 'Stop'
$update = Join-Path $PSScriptRoot 'update.ps1'
$directory = Join-Path ([IO.Path]::GetTempPath()) ('meltype-update-test-' + [guid]::NewGuid())
$ready = Join-Path $directory 'ready.txt'
$url = 'https://example.invalid/Meltype-2.0.0-setup.exe'
$asset = @{ name = 'Meltype-2.0.0-setup.exe'; browser_download_url = $url }
$stable = @{ tag_name = 'v2.0.0'; assets = @(@{ name = 'Meltype-2.0.1-setup.exe' }, $asset) }
$previewAsset = @{ name = 'Meltype-2.1.0-pre.1-setup.exe'; browser_download_url = $url }
$preview = @{ tag_name = 'v2.1.0-pre.1'; assets = @($previewAsset) }
$testDownload = @{ count = 0 }

# 更新スクリプトからの通信だけを置き換え、本物のインストーラーはダウンロードも実行もしない。
function Invoke-RestMethod($Uri, $Headers, $TimeoutSec) {
    switch ($Uri) {
        'https://api.github.com/repos/test/Meltype/releases/latest' { return $stable }
        'https://api.github.com/repos/test/Meltype/releases?per_page=30' { return @($preview, $stable) }
        default { throw "想定外の API: $Uri" }
    }
}

function Invoke-WebRequest($Uri, $Headers, $OutFile, [switch]$UseBasicParsing, $TimeoutSec) {
    if ($Uri -cne $url) { throw "想定外のダウンロード URL: $Uri" }
    $testDownload.count++
    [IO.File]::WriteAllText($OutFile, 'test')
}

function Assert-Update($Label, $Expected, $DownloadCount, [switch]$Prerelease) {
    $testDownload.count = 0
    $result = & $update -Repository 'test/Meltype' -CurrentVersion '1.0.0' -Directory $directory -Prerelease:$Prerelease
    if ($result.Count -ne 1 -or $result -notlike $Expected -or $testDownload.count -ne $DownloadCount) {
        throw "${Label}: '$result' (ダウンロード $($testDownload.count) 回)、期待: '$Expected' ($DownloadCount 回)"
    }
    Write-Host "PASS: $Label"
}

try {
    $setup = Join-Path $directory $asset.name
    $asset.name = 'Meltype-2.0.0-Setup.exe'
    Assert-Update 'タグの版と名前が完全一致しない' 'error *インストーラーがありません' 0
    $asset.name = 'Meltype-2.0.0-setup.exe'

    Assert-Update 'タグと同じ版を保存する' 'ready 2.0.0' 1
    if ([IO.File]::ReadAllText($ready) -cne "2.0.0`t$setup") { throw '版とインストーラーの場所が保存されませんでした。' }
    Assert-Update '保存済みの同じ版を再利用する' 'ready 2.0.0' 0
    Assert-Update 'プレリリースを含めると新しい版を選ぶ' 'ready 2.1.0-pre.1' 1 -Prerelease
}
finally {
    if (Test-Path -LiteralPath $directory) { Remove-Item -LiteralPath $directory -Recurse -Force }
}
