# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors

# -Version を付けると、公開するリリースの名前 (dist\Meltype-<版>-setup.exe) にする (GitHub Actions がタグから付ける)。
# -Portable を付けると、アプリ内にデータを保存するポータブル版 zip を作る。
# -ReuseBuild を -Portable と一緒に付けると、直前に作った通常版の app を再利用する (CI 用)。
# -Step は通常版を段階に分けて作る (CI 用)。署名の秘密 (MELTYPE_SIGN_PFX / MELTYPE_SIGN_PASSWORD) がある間に、
# ビルドしたもの (Meltype.exe・mozc_server・インストーラーのエンジン) を実行しないため。
#   Build: app とインストーラーのエンジンを作って自己診断する → Sign: それらに署名する
#   → Pack: エンジンで setup.exe を作る → SignSetup: setup.exe に署名し、互換の zip を作る
# 通常版には、いつも Meltype IME の DLL を入れる (ビルドに失敗したら止める)。-ImeArchitectures は、どのアーキテクチャの DLL を入れるかだけを決める。
# 配布用は 3 つとも。Install-Meltype.ps1 は、その PC に登録するものだけ (x64 の PC に ARM64 のビルドツールを求めない)
param(
    [string]$Version = '', [switch]$Portable, [switch]$ReuseBuild, [ValidateSet('All', 'Build', 'Sign', 'Pack', 'SignSetup')][string]$Step = 'All',
    [ValidateSet('x64', 'arm64', 'x86')][string[]]$ImeArchitectures = ('x64', 'arm64', 'x86')
)

$ErrorActionPreference = 'Stop'

# 版を付けなければ、協力者に渡すテスト版を作る: dist\Meltype-test-<日付>-setup.exe
# 通常版は、ビルド済みの app フォルダー (.NET ランタイム同梱) を、インストーラーのエンジン (src\Meltype.Setup) に付けてインストーラーにする。
# あわせて、1.6.0 以前の Meltype の自動更新用の zip (dist\Meltype-<版>-windows.zip) も作る (下の「互換の zip」)。
#
# .NET の同梱: この環境は NuGet が使えないので自己完結ビルド (--self-contained) の代わりに、
# この PC にインストール済みの .NET ランタイムを app\dotnet にコピーし、Meltype.exe がそこを使うようにする
# (AppHostDotNetSearch=AppRelative: .NET 9 以降の apphost の機能)。協力者の PC に .NET は不要。

$root = $PSScriptRoot
$dist = Join-Path $root 'dist'
$packageName = if ($Portable) { 'Meltype-portable' } else { 'Meltype' }
$stage = Join-Path $dist $packageName
$app = Join-Path $stage 'app'
$stamp = Get-Date -Format 'yyyyMMdd-HHmm'
# app に入れた Meltype IME の DLL (stub と impl。どのアーキテクチャを入れたかは -ImeArchitectures で決まるので、ファイルから読む)
function Get-MeltypeImeDlls {
    $tip = Join-Path $app 'tip'
    if (Test-Path -LiteralPath $tip) { Get-ChildItem -LiteralPath $tip -Recurse -Include 'MeltypeTip.dll', 'MeltypeTipImpl.dll' -File | ForEach-Object { $_.FullName } }
}
# コード署名 (証明書があるときだけ): 環境変数 MELTYPE_SIGN_PFX (証明書の .pfx) と MELTYPE_SIGN_PASSWORD を設定すると署名する
# (SmartScreen の警告とウイルス対策ソフトの誤検知を減らすため)。GitHub Actions では、秘密 SIGN_PFX_BASE64 / SIGN_PASSWORD を登録すると windows.yml が設定する。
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
# 段階に分けて作るときは、テスト版の名前の日時を -Step Build のときのものにそろえる (Pack と SignSetup が同じ setup.exe を指すように)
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
# インストーラーのエンジン。setup.exe と、インストール先の uninstall.exe になる (ポータブル版には無い)
$engine = Join-Path $stage 'MeltypeSetup.exe'

# 同梱したランタイムで自己診断を走らせる。通常版・ポータブル版の両方の最終配置で使う。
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
    # ポータブル版は Meltype キーボード固定。IME 登録・更新スクリプトは持たせない。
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

# 設定アプリ (src\Meltype.Settings)。NativeAOT でビルドし、同梱の .NET ランタイムを使わない (ランタイムは下で Meltype.exe が使うものだけに削るため)。
# Meltype.exe と同じフォルダーに置く (ポータブル版の印 Meltype.portable を同じフォルダーから見て、同じデータフォルダーを使うため)
dotnet publish (Join-Path $root 'src\Meltype.Settings\Meltype.Settings.csproj') -c Release -r win-x64 -o $app -p:DebugType=none '-warnaserror:NU1903,NU1904'
if ($LASTEXITCODE -ne 0) { throw "設定アプリのビルドに失敗しました (exit code $LASTEXITCODE)。" }

if (-not $Portable) {
    dotnet publish (Join-Path $root 'src\Meltype.Setup\Meltype.Setup.csproj') -c Release -r win-x64 -o $stage -p:DebugType=none '-warnaserror:NU1903,NU1904'
    if ($LASTEXITCODE -ne 0) { throw "インストーラーのエンジンのビルドに失敗しました (exit code $LASTEXITCODE)。" }
}

# Mozc (mozc_server) (native\mozc\Build-Mozc.ps1 で作ったもの) を同梱する。無ければ漢字に変換できない (かなのまま)。
if (Test-Path -LiteralPath (Join-Path $mozcBin 'mozc_server.exe')) {
    # mozc_server が使う Visual C++ のランタイム (MSVCP140.dll など) は、Build-Mozc.ps1 がビルドに使った Visual Studio から bin に置いている。
    # 前の版の Build-Mozc.ps1 で作った bin には無い。版がずれないよう、ほかから補わずに止める
    # (無いまま配ると、「Visual C++ 再頒布可能パッケージ」が入っていない PC で mozc_server が起動できない)
    # どれを置いたかは、Build-Mozc.ps1 が VC-RUNTIME.txt に書いている (mozc_server を dumpbin で調べて決めたもの)
    $runtimeList = Join-Path $mozcBin 'VC-RUNTIME.txt'
    $runtimeDlls = if (Test-Path -LiteralPath $runtimeList) { @(Get-Content -LiteralPath $runtimeList | Where-Object { $_.Trim() }) } else { @() }
    $missing = $runtimeDlls | Where-Object { -not (Test-Path -LiteralPath (Join-Path $mozcBin $_)) }
    if ($runtimeDlls.Count -eq 0 -or $missing) {
        throw "Mozc (mozc_server) と一緒に置く Visual C++ のランタイムがありません ($(if ($missing) { $missing -join ', ' } else { 'VC-RUNTIME.txt' }))。native\mozc\Build-Mozc.ps1 で mozc_server を作り直してください。"
    }
    New-Item -ItemType Directory -Force -Path (Join-Path $app 'mozc') | Out-Null
    Copy-Item -Path (Join-Path $mozcBin '*') -Destination (Join-Path $app 'mozc') -Force
    Write-Host 'Mozc (mozc_server) を同梱しました。'
}
else {
    Write-Warning 'Mozc (mozc_server) がありません (native\mozc\Build-Mozc.ps1)。漢字に変換できません (かなのまま確定します)。'
}

# Zenzai (llama.cpp の llama-server と zenz-v3.2-small。native\zenzai\Get-Zenzai.ps1 で取ってきたもの) を同梱する (issue #1120)。
# 「Zenzai を使う」は既定 ON で、場所が空なら app\zenzai のものを使う。無ければ今までの変換エンジンだけで変換する。
if (Test-Path -LiteralPath (Join-Path $zenzaiBin 'llama-server.exe')) {
    # llama-server が使う Visual C++ のランタイム (VCRUNTIME140.dll など) は Get-Zenzai.ps1 が横に置き、VC-RUNTIME.txt に書いている。
    # 無いまま配ると、「Visual C++ 再頒布可能パッケージ」が入っていない PC で llama-server が起動できない
    $zenzaiRuntimeList = Join-Path $zenzaiBin 'VC-RUNTIME.txt'
    $zenzaiRuntimeDlls = if (Test-Path -LiteralPath $zenzaiRuntimeList) { @(Get-Content -LiteralPath $zenzaiRuntimeList | Where-Object { $_.Trim() }) } else { @() }
    $zenzaiMissing = $zenzaiRuntimeDlls | Where-Object { -not (Test-Path -LiteralPath (Join-Path $zenzaiBin $_)) }
    if ($zenzaiRuntimeDlls.Count -eq 0 -or $zenzaiMissing) {
        throw "llama-server と一緒に置く Visual C++ のランタイムがありません ($(if ($zenzaiMissing) { $zenzaiMissing -join ', ' } else { 'VC-RUNTIME.txt' }))。native\zenzai\Get-Zenzai.ps1 を実行し直してください。"
    }
    New-Item -ItemType Directory -Force -Path (Join-Path $app 'zenzai') | Out-Null
    Copy-Item -Path (Join-Path $zenzaiBin '*') -Destination (Join-Path $app 'zenzai') -Force
    Write-Host 'Zenzai (llama-server とモデル) を同梱しました。'
}
elseif ($Version -or $env:GITHUB_REF -like 'refs/tags/v*') {
    # 版番号付き (リリース) のビルドでは、Zenzai の無い配布物を作らない (「Zenzai を使う」は既定 ON なので)
    throw 'Zenzai がありません (native\zenzai\Get-Zenzai.ps1)。リリースのビルドなので止めます。'
}
else {
    Write-Warning 'Zenzai がありません (native\zenzai\Get-Zenzai.ps1)。Zenzai なしで変換します。'
}

# Meltype が使うランタイムの版 (runtimeconfig.json に書かれている) と同じものを、インストール済みの .NET から探してコピーする。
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

# スマホからも受け取れる大きさ (30MB 未満) にするため、ランタイムから Meltype が使わないものを 2 段階で削る。
#   1. 参照をたどって削る: Meltype.dll が実際に使う型からたどって必要なアセンブリだけ残す (Meltype.Windows.DevTools の --runtime-closure)。
#      ネイティブの DLL は、デバッグ用 (mscordaccore, mscordbi, DiaSymReader, createdump) と WPF の描画用を削る。
#   2. 実際に読み込まれたかで削る: 1 の状態で自己診断を走らせ、読み込まれなかった大きなアセンブリ (512KB 超) を削る
#      (XML・ネットワーク・暗号などは WinForms から参照されているが、Meltype の使い方では読み込まれない)。
#      設定で ON にしたときだけ使う部品 (Zenzai・GitHub の題名の HTTP など) は、自己診断 (Core の部品は Meltype.Core の SelfCheck.Checks、画面などは SelfTest.Run) の中で一度使って読み込ませる。
#      読み込まれないと、ここで削られ、ON にしたとたん動かなくなる (#973)。機能を足すときは、自己診断にも足す。
#      (Zenzai は loopback の偽の llama-server に変換を頼む。GitHub の題名の HTTPS は型に触るだけで、TLS の接続そのものは自己診断では確かめていない)
#   どちらの後も自己診断を走らせ、削りすぎていないことを確かめる。
# フレームワークの .deps.json は、一覧にあるファイルが無いと起動できないので、残したファイルだけの一覧に書き直す
# (.deps.json 自体を消すと、そのフレームワークが無いものとして扱われる)。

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

# 1. 参照をたどって削る
$keep = dotnet run --project (Join-Path $root 'src\Meltype.Windows.DevTools\Meltype.Windows.DevTools.csproj') -c Release -- --runtime-closure $app
if ($LASTEXITCODE -ne 0) { throw "必要なアセンブリの洗い出しに失敗しました。" }
$keep = @($keep | ForEach-Object { $_.Trim() } | Where-Object { $_ -like '*.dll' })
$dropNative = @('Microsoft.DiaSymReader.Native.*', 'mscordaccore*', 'mscordbi.dll', 'createdump.exe', 'D3DCompiler_47_cor3.dll', 'PenImc_cor3.dll')
# WPF (PresentationCore) を使わないなら、WPF の描画用のネイティブ DLL も要らない。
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

# 2. 読み込まれなかった大きなアセンブリを削る
foreach ($file in Get-ChildItem (Join-Path $runtime 'shared') -Recurse -Filter '*.dll') {
    if ($file.Length -le 512KB -or -not (Test-Managed $file.FullName)) { continue }
    if ($loaded -notcontains $file.BaseName) {
        # System.Reflection.Metadata.dll は ClipBoard.SetText() で使われるため continue する
        if ($file.Name -eq 'System.Reflection.Metadata.dll') { continue }
        Write-Host "使わないので削除: $($file.Name) ($([math]::Round($file.Length / 1MB, 1)) MB)"
        Remove-Item -LiteralPath $file.FullName
    }
}
Update-DepsJson
Invoke-SelfTest '読み込まれない部品も削った後' (Join-Path $app 'Meltype.exe') | Out-Null

# Meltype IME (入力欄に直接入力する TSF の DLL)。ポータブル版は登録を行わないので含めない。
$tip = Join-Path $app 'tip'
if (-not $Portable) {
    # 1 つでもビルドに失敗したら止める (Meltype IME の欠けた通常版を作らない)
    & (Join-Path $root 'native\tip\build.ps1') -Configuration Release -Architectures $ImeArchitectures
    foreach ($arch in $ImeArchitectures) {
        New-Item -ItemType Directory -Force -Path (Join-Path $tip $arch) | Out-Null
        Copy-Item -LiteralPath ('MeltypeTip.dll', 'MeltypeTip.dll.sha256', 'MeltypeTipImpl.dll', 'MeltypeTipImpl.dll.sha256' | ForEach-Object { Join-Path $root "native\tip\bin\$arch\$_" }) -Destination (Join-Path $tip $arch)
    }
    Copy-Item -LiteralPath (Join-Path $root 'native\tip\Register-Tip.ps1') -Destination $tip
    # この Meltype IME を同梱した Meltype の版 (タグの無いビルドはコミット ID 付き)。Register-Tip.ps1 が登録先に置き、
    # 別の版の Meltype の Meltype.exe が「ばーじょん」の候補に出す。DLL には埋め込まない (DLL が同じなら登録し直さないため。MeltypeTip.rc)
    [IO.File]::WriteAllText((Join-Path $tip 'version.txt'), (Get-Item -LiteralPath (Join-Path $app 'Meltype.exe')).VersionInfo.ProductVersion)
    Copy-Item -LiteralPath (Join-Path $root 'packaging\meltype-ime.ps1'), (Join-Path $root 'packaging\setup-ime.ps1') -Destination $app
}
}
if ($Step -eq 'Build') {
    Write-Host "通常版の app を作りました: $app (署名は -Step Sign で行います)"
    return
}

# Meltype.exe・Meltype.dll・設定アプリ・Mozc (mozc_server)・Meltype IME の DLL と、インストーラーのエンジン (uninstall.exe にもなる) に署名する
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
    # ZIP 内で Meltype.exe を見つけやすくし、ランタイムや辞書を含むフォルダーごと持ち運べるようにする。
    Copy-Item -Path (Join-Path $app '*') -Destination $stage -Recurse -Force
    Remove-Item -LiteralPath $app -Recurse -Force
    Copy-Item -LiteralPath (Join-Path $root 'packaging\README-portable.txt') -Destination (Join-Path $stage 'README.txt')
    if (Test-Path -LiteralPath (Join-Path $mozcBin 'mozc_server.exe')) {
        Copy-Item -LiteralPath (Join-Path $mozcBin 'MOZC-LICENSE.txt') -Destination $stage
        Copy-Item -LiteralPath (Join-Path $mozcBin 'MOZC-CREDITS.html') -Destination $stage
        Copy-Item -LiteralPath (Join-Path $mozcBin 'VC-RUNTIME.txt') -Destination $stage
    }
    Copy-Item -LiteralPath (Join-Path $dotnetRoot 'LICENSE.txt') -Destination (Join-Path $stage 'DOTNET-LICENSE.txt')
    Copy-Item -LiteralPath (Join-Path $dotnetRoot 'ThirdPartyNotices.txt') -Destination (Join-Path $stage 'DOTNET-THIRD-PARTY-NOTICES.txt')
}
else {
    # 自動更新は通常版だけ。
    Copy-Item -LiteralPath (Join-Path $root 'packaging\update.ps1') -Destination $app
}
Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination (Join-Path $stage 'LICENSE.txt')
Copy-Item -LiteralPath (Join-Path $root 'THIRD-PARTY-NOTICES.md') -Destination (Join-Path $stage 'THIRD-PARTY-NOTICES.txt')
Remove-Item -LiteralPath (Join-Path $dist 'selftest.txt') -ErrorAction SilentlyContinue

if ($Portable) {
    # 配布時と同じ配置 (exe とマーカーが同じフォルダー) で起動し、data の保存先を含めて確認する。
    Invoke-SelfTest 'ポータブル版の最終配置' (Join-Path $stage 'Meltype.exe') | Out-Null
    # 自己診断が作ったデータは配布物に含めない。
    Remove-Item -LiteralPath (Join-Path $stage 'data') -Recurse -Force -ErrorAction SilentlyContinue
    Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip -Force
    $size = [math]::Round((Get-Item $zip).Length / 1MB, 1)
    Write-Host "パッケージを作成しました: $zip ($size MB, .NET $version 同梱)"
    return
}

$setup = Join-Path $dist "Meltype-$setupVersion-setup.exe"
if ($Step -ne 'SignSetup') {
    # setup.exe = エンジン + app とライセンス (src\Meltype.Setup.Core\Payload.cs)。エンジンは画面の exe なので、終わるのを待つ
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

# 互換の zip: 1.6.0 以前の Meltype の自動更新は、リリースの Meltype-<版>-windows.zip を展開して install.ps1 を実行する。
# 更新を強制できない前の版のために、インストーラーと、それを実行するだけの install.ps1 を入れる。
$bridge = Join-Path $dist 'Meltype-update'
if (Test-Path -LiteralPath $bridge) { Remove-Item -LiteralPath $bridge -Recurse -Force }
New-Item -ItemType Directory -Force -Path $bridge | Out-Null
Copy-Item -LiteralPath $setup, (Join-Path $root 'packaging\install.ps1') -Destination $bridge
Compress-Archive -Path (Join-Path $bridge '*') -DestinationPath $zip -Force
Remove-Item -LiteralPath $bridge -Recurse -Force
$size = [math]::Round((Get-Item $setup).Length / 1MB, 1)
Write-Host "インストーラーを作成しました: $setup ($size MB, .NET $version 同梱)"
