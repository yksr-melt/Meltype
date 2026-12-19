# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors

# ソースから配布用と同じインストーラーをビルドし、Meltype をインストールする。
# インストーラーの構成: Build-Package.ps1 → src\Meltype.Setup
# アンインストールは Meltype の設定画面、または Windows の「設定」→「アプリ」から行う。
# -NoIme: Meltype IME を新規登録せず、変換ボックスのみを使う (管理者権限不要)。
# 登録済みの IME は通常どおり更新する。
param([switch]$NoIme)

$ErrorActionPreference = 'Stop'

# この PC に必要なアーキテクチャの IME DLL のみをビルドする。
# -NoIme 指定時も、登録済み IME の更新・アンインストールに必要なためビルドする。
. (Join-Path $PSScriptRoot 'packaging\meltype-ime.ps1')
& (Join-Path $PSScriptRoot 'Build-Package.ps1') -ImeArchitectures (Get-MeltypeImeArchitectures)
$setup = Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'dist') -Filter 'Meltype-test-*-setup.exe' -File | Sort-Object LastWriteTime | Select-Object -Last 1
$arguments = @('/SILENT', '/SUPPRESSMSGBOXES', '/NORESTART')
if ($NoIme) { $arguments += '/MERGETASKS="!meltypeime"' }
# Start-Process -Wait は子孫プロセスも待機するため、インストーラーの終了のみを待つ。
$process = Start-Process -FilePath $setup.FullName -ArgumentList $arguments -PassThru
$null = $process.Handle # Windows PowerShell 5.1 で終了後の ExitCode を取得するために必要
$process.WaitForExit()
if ($process.ExitCode -ne 0) { throw "インストールに失敗しました (exit code $($process.ExitCode))。記録: $env:TEMP\Meltype-setup.log" }
Write-Host 'Meltype をインストールして起動しました。タスクトレイのアイコンから設定・ログ・一時停止 (Ctrl+半角/全角) ができます。'
