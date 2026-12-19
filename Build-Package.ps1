# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors

# -Version: リリースバージョン (CI ではタグから取得)
# -Portable: データをアプリ内に保存するポータブル版を生成
# -ReuseBuild: 通常版のビルドを再利用 (-Portable 専用、CI 用)
# -Step: Build → Sign → Pack → SignSetup の段階実行 (CI 用)
#   署名用の秘密情報が存在する間は、ビルドしたバイナリを実行しない。
# -ImeArchitectures: 同梱する IME DLL の対象アーキテクチャ
#   配布時は全アーキテクチャ、ローカルインストール時は必要なもののみ。
param(
    [string]$Version = '', [switch]$Portable, [switch]$ReuseBuild, [ValidateSet('All', 'Build', 'Sign', 'Pack', 'SignSetup')][string]$Step = 'All',
    [ValidateSet('x64', 'arm64', 'x86')][string[]]$ImeArchitectures = ('x64', 'arm64', 'x86')
)

$ErrorActionPreference = 'Stop'

# -Version 未指定時はテスト版 (dist\Meltype-test-<日付>-setup.exe) を生成する。
# 通常版はインストーラーと、1.6.0 以前の自動更新用の互換 ZIP を生成する。
# NuGet が利用できないため、自己完結ビルドの代わりに、インストール済みの .NET ランタイムを app\dotnet に同梱する。
# AppHostDotNetSearch=AppRelative (.NET 9 以降) で同梱ランタイムを参照する。

$root = $PSScriptRoot
$dist = Join-Path $root 'dist'
$packageName = if ($Portable) { 'Meltype-portable' } else { 'Meltype' }
$stage = Join-Path $dist $packageName
$app = Join-Path $stage 'app'
$stamp = Get-Date -Format 'yyyyMMdd-HHmm'
# 同梱済みの IME DLL (stub / impl) をアーキテクチャ問わず取得する。
function Get-MeltypeImeDlls {
    $tip = Join-Path $app 'tip'
    if (Test-Path -LiteralPath $tip) { Get-ChildItem -LiteralPath $tip -Recurse -Include 'MeltypeTip.dll', 'MeltypeTipImpl.dll' -File | ForEach-Object { $_.FullName } }
}

# SmartScreen の警告やウイルス対策ソフトの誤検知を軽減するため、証明書がある場合のみコード署名する。
# 環境変数: MELTYPE_SIGN_PFX / MELTYPE_SIGN_PASSWORD
# CI では SIGN_PFX_BASE64 / SIGN_PASSWORD から windows.yml が設定する。
function Invoke-Sign([string[]]$Files) {
    if (-not ($env:MELTYPE_SIGN_PFX -and (Test-Path -LiteralPath $env:MELTYPE_SIGN_PFX))) {
        Write-Host '証明書が無いので署名しません (MELTYPE_SIGN_PFX)。'
        return
    }
    $signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin" -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -like '*\x64\*' } | Sort-Object FullName | Select-Object -Last 1
    if (-not $signtool) { throw 'signtool.exe が見つかりません (Windows SDK が必要です)。' }
    & $signtool.FullName sign /f $env:MELTYPE_SIGN_PFX /p $env:MELTYPE_SIGN_PASSWORD /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 $Files
    if ($LASTEXITCODE -ne 0) { throw "署名に失敗しました (exit code $LASTEXITCODE)。" }
    Write-Host "署名しました: $($Files.Count) 個のファイル"
}

if ($Portable -and $Step -ne 'All') { throw '-Step は通常版だけで使えます。' }
$reuse = $Step -in 'Sign', 'Pack', 'SignSetup'
if (-not $reuse) {
    if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $stage | Out-Null
}
# Pack と SignSetup が同じ setup.exe を参照するよう、Build 時の日時を引き継ぐ。
$stampFile = Join-Path $stage 'stamp.txt'
if ($reuse) { $stamp = Get-Content -LiteralPath $stampFile }
elseif (-not $Portable) { Set-Content -LiteralPath $stampFile -Value $stamp }
$setupVersion = if ($Version) { $Version } else { "test-$stamp" }
$zip = if ($Version) {
    if ($Portable) { Join-Path $dist "Meltype-$Version-windows-portable.zip" }
    else { Join-Path $dist "Meltype-$Version-windows.zip" }
}
elseif ($Portable) { Join-Path $dist "Meltype-test-$stamp-windows-portable.zip" }
else { Join-Path $dist "Meltype-test-$stamp-windows.zip" }

$mozcBin = Join-Path $root 'native\mozc\bin'
$zenzaiBin = Join-Path $root 'native\zenzai\bin'
$dotnetRoot = Split-Path -Parent (Get-Command dotnet).Source
$runtime = Join-Path $app 'dotnet'
$version = $null
# setup.exe と uninstall.exe の元になるインストーラーエンジン (通常版のみ)
$engine = Join-Path $stage 'MeltypeSetup.exe'

# 通常版・ポータブル版の最終配置で、同梱ランタイムを使って自己診断する。
function Invoke-SelfTest([string]$label, [string]$executable) {
    $report = Join-Path $dist 'selftest.txt'
    if (Test-Path -LiteralPath $report) { Remove-Item -LiteralPath $report }
    $env:DOTNET_DISABLE_GUI_ERRORS = '1'
    try {
        $process = Start-Process -FilePath $executable -ArgumentList '--selftest', "`"$report`"" -PassThru
        if (-not $process.WaitForExit(120000)) { $process.Kill(); throw "自己診断 ($label) が終わりませんでした。" }
    } finally {
        Remove-Item Env:\DOTNET_DISABLE_GUI_ERRORS -ErrorAction SilentlyContinue
    }
    $lines = if (Test-Path -LiteralPath $report) { Get-Content -LiteralPath $report -Encoding UTF8 } else { @() }
    Write-Host "--- 自己診断 ($label) ---"
    $lines | Where-Object { $_ -notlike 'LOADED:*' } | Write-Host
    if ($process.ExitCode -ne 0) { throw "自己診断 ($label) に失敗しました (exit code $($process.ExitCode))。ランタイムを削りすぎている可能性があります。" }
    $loaded = $lines | Where-Object { $_ -like 'LOADED:*' } | Select-Object -First 1
    return @(($loaded -replace '^LOADED:\s*', '') -split ' ' | Where-Object { $_ })
}

if ($Portable -and $ReuseBuild) {
    $baseApp = Join-Path $dist 'Meltype\app'
    if (-not (Test-Path -LiteralPath (Join-Path $baseApp 'Meltype.exe'))) {
        throw '再利用できる通常版のビルドがありません。先に Build-Package.ps1 を実行してください。'
    }
    New-Item -ItemType Directory -Force -Path $app | Out-Null
    Copy-Item -Path (Join-Path $baseApp '*') -Destination $app -Recurse -Force
    $runtime = Join-Path $app 'dotnet'
    $installedRuntime = Get-ChildItem (Join-Path $runtime 'shared\Microsoft.NETCore.App') -Directory |
        Sort-Object { [version]$_.Name } | Select-Object -Last 1
    if (-not $installedRuntime) { throw '通常版のビルドに同梱された .NET ランタイムが見つかりません。' }
    $version = $installedRuntime.Name
    # ポータブル版は Meltype キーボード固定とし、IME 登録・更新スクリプトを除外する。
    Remove-Item -LiteralPath (Join-Path $app 'tip') -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath (Join-Path $app 'meltype-ime.ps1'), (Join-Path $app 'setup-ime.ps1'), (Join-Path $app 'update.ps1') -Force -ErrorAction SilentlyContinue
    Write-Host '通常版のビルド済みアプリを再利用し、ポータブル版を作ります。'
}
else {
if ($reuse) {
    # -Step Build で作った app をそのまま使う
    if (-not (Test-Path -LiteralPath (Join-Path $app 'Meltype.exe'))) {
        throw '通常版のビルドがありません。先に Build-Package.ps1 -Step Build を実行してください。'
    }
    $version = (Get-ChildItem (Join-Path $runtime 'shared\Microsoft.NETCore.App') -Directory | Sort-Object { [version]$_.Name } | Select-Object -Last 1).Name
}
else {
dotnet publish (Join-Path $root 'src\Meltype.Windows\Meltype.Windows.csproj') -c Release -o $app -p:DebugType=none `
    -p:AppHostDotNetSearch=AppRelative -p:AppHostRelativeDotNet=dotnet '-warnaserror:NU1903,NU1904'
if ($LASTEXITCODE -ne 0) { throw "ビルドに失敗しました (exit code $LASTEXITCODE)。" }

# -Step Build で生成した app を再利用する。
dotnet publish (Join-Path $root 'src\Meltype.Settings\Meltype.Settings.csproj') -c Release -r win-x64 -o $app -p:DebugType=none '-warnaserror:NU1903,NU1904'
if ($LASTEXITCODE -ne 0) { throw "設定アプリのビルドに失敗しました (exit code $LASTEXITCODE)。" }

if (-not $Portable) {
    dotnet publish (Join-Path $root 'src\Meltype.Setup\Meltype.Setup.csproj') -c Release -r win-x64 -o $stage -p:DebugType=none '-warnaserror:NU1903,NU1904'
    if ($LASTEXITCODE -ne 0) { throw "インストーラーのエンジンのビルドに失敗しました (exit code $LASTEXITCODE)。" }
}

# 設定アプリは NativeAOT でビルドし、同梱ランタイムに依存させない。
# Meltype.portable とデータフォルダーを共有するため、Meltype.exe と同じ場所に配置する。
if (-not (Test-Path -LiteralPath (Join-Path $mozcBin 'mozc_server.exe'))) {
    throw 'Mozc (mozc_server) がありません。native\mozc\Build-Mozc.ps1 で native\mozc\bin\ に作ってください。'
}
# Build-Mozc.ps1 が収集した Visual C++ ランタイムを同梱する。
# 必要な DLL は VC-RUNTIME.txt に記録されている (dumpbin で依存関係を調査)。
# バージョンの不一致を防ぐため、不足時は他の環境から補完せずビルドを中断する。
$runtimeList = Join-Path $mozcBin 'VC-RUNTIME.txt'
$runtimeDlls = if (Test-Path -LiteralPath $runtimeList) { @(Get-Content -LiteralPath $runtimeList | Where-Object { $_.Trim() }) } else { @() }
$missing = $runtimeDlls | Where-Object { -not (Test-Path -LiteralPath (Join-Path $mozcBin $_)) }
if ($runtimeDlls.Count -eq 0 -or $missing) {
    throw "Mozc (mozc_server) と一緒に置く Visual C++ のランタイムがありません ($(if ($missing) { $missing -join ', ' } else { 'VC-RUNTIME.txt' }))。native\mozc\Build-Mozc.ps1 で mozc_server を作り直してください。"
}
New-Item -ItemType Directory -Force -Path (Join-Path $app 'mozc') | Out-Null
Copy-Item -Path (Join-Path $mozcBin '*') -Destination (Join-Path $app 'mozc') -Force
Write-Host 'Mozc (mozc_server) を同梱しました。'

# Zenzai (llama-server / zenz-v3.2-small) を取得して同梱する。
# ハッシュが一致する場合は native\zenzai\cache を再利用する。
# Visual C++ ランタイムの不足は Get-Zenzai.ps1 側で検出する。
& (Join-Path $root 'native\zenzai\Get-Zenzai.ps1') -OutDir $zenzaiBin
New-Item -ItemType Directory -Force -Path (Join-Path $app 'zenzai') | Out-Null
Copy-Item -Path (Join-Path $zenzaiBin '*') -Destination (Join-Path $app 'zenzai') -Force
Write-Host 'Zenzai (llama-server とモデル) を同梱しました。'

# runtimeconfig.json に基づき、対応する .NET ランタイムの最新パッチ版を同梱する。
$config = Get-Content -Raw (Join-Path $app 'Meltype.runtimeconfig.json') | ConvertFrom-Json
$frameworks = @($config.runtimeOptions.frameworks) + @($config.runtimeOptions.framework) | Where-Object { $_ }
$runtime = Join-Path $app 'dotnet'
$version = $null
foreach ($framework in $frameworks) {
    $major = ($framework.version -split '\.')[0..1] -join '.'
    $installed = Get-ChildItem (Join-Path $dotnetRoot "shared\$($framework.name)") -Directory |
        Where-Object { $_.Name -like "$major.*" } | Sort-Object { [version]$_.Name } | Select-Object -Last 1
    if (-not $installed) { throw "$($framework.name) $major がインストールされていません。" }
    Copy-Item -LiteralPath $installed.FullName -Destination (Join-Path $runtime "shared\$($framework.name)\$($installed.Name)") -Recurse
    if ($framework.name -eq 'Microsoft.NETCore.App') { $version = $installed.Name }
}
$fxr = Join-Path $dotnetRoot "host\fxr\$version"
if (-not (Test-Path -LiteralPath $fxr)) { throw "hostfxr $version が見つかりません。" }
Copy-Item -LiteralPath $fxr -Destination (Join-Path $runtime "host\fxr\$version") -Recurse
Copy-Item -LiteralPath (Join-Path $dotnetRoot 'LICENSE.txt') -Destination $runtime -ErrorAction SilentlyContinue
Copy-Item -LiteralPath (Join-Path $dotnetRoot 'ThirdPartyNotices.txt') -Destination $runtime -ErrorAction SilentlyContinue

# 配布サイズを 30MB 未満に抑えるため、未使用のランタイムを 2 段階で削減する。
#   1. --runtime-closure で型の参照関係を解析し、必要なアセンブリのみ残す。
#      デバッグ用・WPF 描画用のネイティブ DLL も除外する。
#   2. 自己診断で読み込まれなかった 512KB 超のアセンブリを除外する。
# 各段階の削減後に自己診断を実行する。
#
# オプション機能の依存関係も自己診断 (SelfCheck.Checks / SelfTest.Run) で読み込ませる。
# 新機能の追加時は自己診断も更新すること。依存関係の誤削除による動作不良を防ぐため (#973)。
# Zenzai はローカルの模擬サーバーで検証する。GitHub の HTTPS 通信は TLS 接続まで検証しない。
#
# .deps.json は残存ファイルに合わせて更新する。
# ファイル自体を削除すると、フレームワークが認識されなくなる。
function Update-DepsJson {
    foreach ($deps in Get-ChildItem (Join-Path $runtime 'shared') -Recurse -Filter '*.deps.json') {
        $json = Get-Content -Raw -LiteralPath $deps.FullName | ConvertFrom-Json
        foreach ($target in $json.targets.PSObject.Properties) {
            foreach ($library in $target.Value.PSObject.Properties) {
                foreach ($section in 'runtime', 'native') {
                    $assets = $library.Value.$section
                    if (-not $assets) { continue }
                    foreach ($asset in @($assets.PSObject.Properties)) {
                        $leaf = Split-Path -Leaf $asset.Name
                        if (-not (Test-Path -LiteralPath (Join-Path $deps.DirectoryName $leaf))) { $assets.PSObject.Properties.Remove($asset.Name) }
                    }
                }
            }
        }
        [System.IO.File]::WriteAllText($deps.FullName, ($json | ConvertTo-Json -Depth 32), (New-Object System.Text.UTF8Encoding $false))
    }
}

function Test-Managed([string]$path) {
    try { [System.Reflection.AssemblyName]::GetAssemblyName($path) | Out-Null; return $true } catch { return $false }
}

# 1. 参照関係に基づくアセンブリの削減
$keep = dotnet run --project (Join-Path $root 'src\Meltype.Windows.DevTools\Meltype.Windows.DevTools.csproj') -c Release -- --runtime-closure $app
if ($LASTEXITCODE -ne 0) { throw "必要なアセンブリの洗い出しに失敗しました。" }
$keep = @($keep | ForEach-Object { $_.Trim() } | Where-Object { $_ -like '*.dll' })
$dropNative = @('Microsoft.DiaSymReader.Native.*', 'mscordaccore*', 'mscordbi.dll', 'createdump.exe', 'D3DCompiler_47_cor3.dll', 'PenImc_cor3.dll')
# WPF 未使用時は描画用のネイティブ DLL も除外する。
if ($keep -notcontains 'PresentationCore.dll') { $dropNative += @('wpfgfx_cor3.dll', 'PresentationNative_cor3.dll', 'vcruntime140_cor3.dll') }
foreach ($file in Get-ChildItem (Join-Path $runtime 'shared') -Recurse -File) {
    $name = $file.Name
    if ($name -notlike '*.dll' -and $name -notlike '*.exe') { continue }
    if (Test-Managed $file.FullName) {
        if ($keep -notcontains $name) { Remove-Item -LiteralPath $file.FullName }
    } elseif ($dropNative | Where-Object { $name -like $_ }) {
        Remove-Item -LiteralPath $file.FullName
    }
}
Update-DepsJson
$loaded = Invoke-SelfTest '参照をたどって削った後' (Join-Path $app 'Meltype.exe')

# 2. 自己診断で未ロードの大容量アセンブリを削減
foreach ($file in Get-ChildItem (Join-Path $runtime 'shared') -Recurse -Filter '*.dll') {
    if ($file.Length -le 512KB -or -not (Test-Managed $file.FullName)) { continue }
    if ($loaded -notcontains $file.BaseName) {
        # System.Reflection.Metadata.dll は Clipboard.SetText() で使用するため残す。
        if ($file.Name -eq 'System.Reflection.Metadata.dll') { continue }
        Write-Host "使わないので削除: $($file.Name) ($([math]::Round($file.Length / 1MB, 1)) MB)"
        Remove-Item -LiteralPath $file.FullName
    }
}
Update-DepsJson
Invoke-SelfTest '読み込まれない部品も削った後' (Join-Path $app 'Meltype.exe') | Out-Null

# Meltype IME (TSF DLL) の同梱。ポータブル版は対象外。
$tip = Join-Path $app 'tip'
if (-not $Portable) {
    # IME DLL の欠けた通常版を生成しないよう、ビルド失敗時は中断する。
    & (Join-Path $root 'native\tip\build.ps1') -Configuration Release -Architectures $ImeArchitectures
    foreach ($arch in $ImeArchitectures) {
        New-Item -ItemType Directory -Force -Path (Join-Path $tip $arch) | Out-Null
        Copy-Item -LiteralPath ('MeltypeTip.dll', 'MeltypeTip.dll.sha256', 'MeltypeTipImpl.dll', 'MeltypeTipImpl.dll.sha256' | ForEach-Object { Join-Path $root "native\tip\bin\$arch\$_" }) -Destination (Join-Path $tip $arch)
    }
    Copy-Item -LiteralPath (Join-Path $root 'native\tip\Register-Tip.ps1') -Destination $tip
    # IME の同梱元バージョンを記録し、「ばーじょん」の変換候補に使用する。
    # バージョン変更だけで DLL の再登録が発生しないよう、DLL には埋め込まない (MeltypeTip.rc)。
    [IO.File]::WriteAllText((Join-Path $tip 'version.txt'), (Get-Item -LiteralPath (Join-Path $app 'Meltype.exe')).VersionInfo.ProductVersion)
    Copy-Item -LiteralPath (Join-Path $root 'packaging\meltype-ime.ps1'), (Join-Path $root 'packaging\setup-ime.ps1') -Destination $app
}
}
if ($Step -eq 'Build') {
    Write-Host "通常版の app を作りました: $app (署名は -Step Sign で行います)"
    return
}

# アプリ本体・設定アプリ・Mozc・IME DLL・インストーラーエンジンに署名する。
if ($Step -in 'All', 'Sign') {
    Invoke-Sign (@(@('Meltype.exe', 'Meltype.dll', 'Meltype.Core.dll', 'MeltypeSettings.exe', 'mozc\mozc_server.exe') | ForEach-Object { Join-Path $app $_ }) +
        @(Get-MeltypeImeDlls) + @($engine) | Where-Object { Test-Path -LiteralPath $_ })
}
if ($Step -eq 'Sign') {
    Write-Host "署名しました (インストーラーは -Step Pack で作ります)"
    return
}
}

if ($Portable) {
    [IO.File]::WriteAllText((Join-Path $app 'Meltype.portable'), 'portable', [Text.Encoding]::ASCII)
    # ポータブル版は ZIP の直下にアプリ一式を配置する。
    Copy-Item -Path (Join-Path $app '*') -Destination $stage -Recurse -Force
    Remove-Item -LiteralPath $app -Recurse -Force
    Copy-Item -LiteralPath (Join-Path $root 'packaging\README-portable.txt') -Destination (Join-Path $stage 'README.txt')
    if (Test-Path -LiteralPath (Join-Path $mozcBin 'mozc_server.exe')) {
        Copy-Item -LiteralPath (Join-Path $mozcBin 'MOZC-LICENSE.txt') -Destination $stage
        Copy-Item -LiteralPath (Join-Path $mozcBin 'MOZC-CREDITS.html') -Destination $stage
        Copy-Item -LiteralPath (Join-Path $mozcBin 'MOZC-UT-NOTICE.txt') -Destination $stage
        Copy-Item -LiteralPath (Join-Path $mozcBin 'VC-RUNTIME.txt') -Destination $stage
    }
    Copy-Item -LiteralPath (Join-Path $dotnetRoot 'LICENSE.txt') -Destination (Join-Path $stage 'DOTNET-LICENSE.txt')
    Copy-Item -LiteralPath (Join-Path $dotnetRoot 'ThirdPartyNotices.txt') -Destination (Join-Path $stage 'DOTNET-THIRD-PARTY-NOTICES.txt')
}
else {
    # 自動更新は通常版のみ。
    Copy-Item -LiteralPath (Join-Path $root 'packaging\update.ps1') -Destination $app
}
Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination (Join-Path $stage 'LICENSE.txt')
Copy-Item -LiteralPath (Join-Path $root 'THIRD-PARTY-NOTICES.md') -Destination (Join-Path $stage 'THIRD-PARTY-NOTICES.txt')
Remove-Item -LiteralPath (Join-Path $dist 'selftest.txt') -ErrorAction SilentlyContinue

if ($Portable) {
    # 配布時の配置で自己診断し、ポータブル版のデータ保存先も確認する。
    Invoke-SelfTest 'ポータブル版の最終配置' (Join-Path $stage 'Meltype.exe') | Out-Null
    # 自己診断で生成されたデータを配布物から除外する。
    Remove-Item -LiteralPath (Join-Path $stage 'data') -Recurse -Force -ErrorAction SilentlyContinue
    Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip -Force
    $size = [math]::Round((Get-Item $zip).Length / 1MB, 1)
    Write-Host "パッケージを作成しました: $zip ($size MB, .NET $version 同梱)"
    return
}

$setup = Join-Path $dist "Meltype-$setupVersion-setup.exe"
if ($Step -ne 'SignSetup') {
    # エンジンにアプリとライセンスを格納し、setup.exe を生成する (Payload.cs)。
    # GUI アプリのため、プロセスの終了を待つ。
    $errors = Join-Path $dist 'pack-errors.txt'
    $pack = Start-Process -FilePath $engine -ArgumentList @('pack', "`"$setup`"", "`"$app`"", "`"$(Join-Path $stage 'LICENSE.txt')`"", "`"$(Join-Path $stage 'THIRD-PARTY-NOTICES.txt')`"") `
        -Wait -PassThru -NoNewWindow -RedirectStandardError $errors
    if ($pack.ExitCode -ne 0) { throw "インストーラーを作れませんでした (exit code $($pack.ExitCode)): $(Get-Content -Raw -LiteralPath $errors)" }
    Remove-Item -LiteralPath $errors
    if ($Step -eq 'Pack') {
        Write-Host "インストーラーを作りました: $setup (署名と互換の zip は -Step SignSetup で行います)"
        return
    }
}
Invoke-Sign @($setup)

# 1.6.0 以前の自動更新との互換性を維持するため、
# インストーラーと起動用の install.ps1 を含む互換 ZIP を生成する。
$bridge = Join-Path $dist 'Meltype-update'
if (Test-Path -LiteralPath $bridge) { Remove-Item -LiteralPath $bridge -Recurse -Force }
New-Item -ItemType Directory -Force -Path $bridge | Out-Null
Copy-Item -LiteralPath $setup, (Join-Path $root 'packaging\install.ps1') -Destination $bridge
Compress-Archive -Path (Join-Path $bridge '*') -DestinationPath $zip -Force
Remove-Item -LiteralPath $bridge -Recurse -Force
$size = [math]::Round((Get-Item $setup).Length / 1MB, 1)
Write-Host "インストーラーを作成しました: $setup ($size MB, .NET $version 同梱)"
