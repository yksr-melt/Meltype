# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors
#
# Meltype IME (TSF の DLL) をビルドする。Visual Studio Build Tools (C++) と rustup が要る (Rust の版は impl\rust-toolchain.toml で固定し、rustup が入れる)。
#   powershell -ExecutionPolicy Bypass -File native\tip\build.ps1 [-Configuration Release|Debug]
#   PowerShell の中から: .\native\tip\build.ps1 -Architectures x64,x86 (-File 経由では、カンマ区切りが配列にならない)
# -Architectures を省くと、配布用に 3 つともビルドし、1 つでも失敗したら止める
# 出力: native\tip\bin\x64・native\tip\bin\arm64・native\tip\bin\x86 (32bit のアプリ用) に、MeltypeTip.dll (stub・C++) と MeltypeTipImpl.dll (impl・Rust)
# arm64 は ARM64X (ARM64 と ARM64EC のコードを 1 つの DLL に入れたもの)。ARM64 の Windows では、ARM64 のアプリと x64 のアプリが
# 64 ビットの同じレジストリ (InprocServer32) を見るので、どちらのプロセスにも読み込める DLL を 1 つ登録する。
# impl は cargo で ARM64 と ARM64EC の静的ライブラリを 1 つずつ作り、stub と同じく MSVC の link でまとめる

param(
    [ValidateSet('Release', 'Debug')][string]$Configuration = 'Release',
    [ValidateSet('x64', 'arm64', 'x86')][string[]]$Architectures = ('x64', 'arm64', 'x86')
)

$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$crate = Join-Path $here 'impl'
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (-not (Test-Path -LiteralPath $vswhere)) { throw 'Visual Studio (Build Tools) の C++ ビルドツールが見つかりません。Meltype IME をビルドするには、Visual Studio Build Tools の「C++ によるデスクトップ開発」(arm64 もビルドするなら「MSVC ARM64 ビルド ツール」も) を入れてください。' }
if (-not (Get-Command cargo -ErrorAction SilentlyContinue)) { throw 'cargo が見つかりません。Meltype IME をビルドするには、rustup (https://rustup.rs) を入れてください。' }
# ARM64 のビルドツールは、arm64 をビルドするときだけ求める (x64 の PC でソースから入れるときは要らない)
$components = @('Microsoft.VisualStudio.Component.VC.Tools.x86.x64') + @(if ($Architectures -contains 'arm64') { 'Microsoft.VisualStudio.Component.VC.Tools.ARM64' })
$vs = & $vswhere -latest -products * -requires $components -property installationPath
if (-not $vs) { throw 'Visual Studio の C++ ビルドツールが見つかりません。' }
$vcvars = Join-Path $vs 'VC\Auxiliary\Build\vcvarsall.bat'
# vcvarsall.bat は vswhere.exe を PATH から探すので、見つからないという表示が出ないように足しておく
$env:PATH = (Split-Path $vswhere) + ';' + $env:PATH

# ファイルの SHA-256 (Get-FileHash は、ほかのシェルから起動した PowerShell では読み込めないことがあるので .NET で計算する)
function Get-Sha256([string]$path) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($sha.ComputeHash([IO.File]::ReadAllBytes($path))).Replace('-', '') }
    finally { $sha.Dispose() }
}

# impl の静的ライブラリを作り、リンクに要る Windows のライブラリ (rustc の native-static-libs) と一緒に返す。
# native-static-libs は rustc がこの crate をコンパイルしたときだけ出すので、この crate だけ毎回コンパイルし直す
function Build-Impl([string]$target) {
    $profileArgs = if ($Configuration -eq 'Release') { '--release' } else { '' }
    $profileDir = if ($Configuration -eq 'Release') { 'release' } else { 'debug' }
    Push-Location $crate
    try {
        # Windows PowerShell 5.1 は、ネイティブのコマンドの標準エラーを例外にするので cmd に渡す
        # 出力は画面に流す。流さないと関数の戻り値に混ざり、リンクの引数に空の "" が入る
        # (rustup を入れた直後は、最初の cargo が rust-toolchain.toml の版をダウンロードする進捗を出す)
        cmd /c "cargo clean --quiet -p meltype-tip --target $target $profileArgs 2>&1" | Write-Host
        if ($LASTEXITCODE -ne 0) { throw "$target の impl を消せません。" }
        $output = cmd /c "cargo rustc --locked --lib --target $target $profileArgs -- --print=native-static-libs 2>&1"
        $output | Write-Host
        if ($LASTEXITCODE -ne 0) { throw "$target の impl をビルドできません。" }
    } finally { Pop-Location }
    $libs = @($output | Select-String -Pattern 'native-static-libs: (.*)$' | ForEach-Object { $_.Matches[0].Groups[1].Value }) | Select-Object -Last 1
    if (-not $libs) { throw "$target の impl のリンクに要るライブラリが分かりません。" }
    return @{ Lib = Join-Path $crate "target\$target\$profileDir\meltype_tip.lib"; NativeLibs = $libs }
}

# /Brepro: 同じソースからは同じ DLL にする (日時を埋め込まない)。入れ直したときに、変わっていない DLL を登録し直さない (UAC を出さない) ため
$optimize = if ($Configuration -eq 'Release') { '/O2 /MT /DNDEBUG' } else { '/Od /MTd /Zi' }
# cl と link を別々に呼ぶので、Debug の PDB は link に /DEBUG を渡して作る
$linkDebug = if ($Configuration -eq 'Debug') { '/DEBUG' } else { '' }
$stubSources = 'Dll.cpp', 'Stub.cpp', 'Common.cpp'
$stubLibs = 'ole32.lib oleaut32.lib uuid.lib user32.lib advapi32.lib'
$cl = "cl /nologo /c /Brepro /std:c++17 /EHsc /W4 /wd4100 /utf-8 /DUNICODE /D_UNICODE $optimize"

foreach ($arch in $Architectures) {
    $out = Join-Path $here "bin\$arch"
    $obj = Join-Path $here "obj\$arch"
    $vcarch = @{ x64 = 'x64'; arm64 = 'x64_arm64'; x86 = 'x64_x86' }[$arch]
    # ARM64X は、同じソースを ARM64 と ARM64EC で 1 回ずつコンパイルし、まとめてリンクする
    $passes = if ($arch -eq 'arm64') {
        @(@{ Dir = "$obj\native"; Flag = ''; Target = 'aarch64-pc-windows-msvc' }, @{ Dir = "$obj\ec"; Flag = '/arm64EC'; Target = 'arm64ec-pc-windows-msvc' })
    } else {
        @(@{ Dir = $obj; Flag = ''; Target = @{ x64 = 'x86_64-pc-windows-msvc'; x86 = 'i686-pc-windows-msvc' }[$arch] })
    }
    New-Item -ItemType Directory -Force -Path (@($out, $obj) + $passes.Dir) | Out-Null
    Write-Host "== $arch =="
    $impl = @($passes | ForEach-Object { Build-Impl $_.Target })
    # impl のリンクの入力は静的ライブラリだけで、link がマシンを決められない (決めないと x64 とみなし、x86 の関数名を見つけない) ので指定する
    $machine = @{ x64 = '/MACHINE:X64'; arm64 = '/MACHINE:ARM64X'; x86 = '/MACHINE:X86' }[$arch]
    # ARM64X の DLL は、ARM64 から見える関数 (/DEFARM64NATIVE) と x64 から見える関数 (/DEF) を別々に指定する
    $def = { param($name) if ($arch -eq 'arm64') { "/DEFARM64NATIVE:$name.def /DEF:$name.def" } else { "/DEF:$name.def" } }
    $stubObjects = foreach ($pass in $passes) { foreach ($source in $stubSources) { "`"$($pass.Dir)\$([IO.Path]::ChangeExtension($source, 'obj'))`"" } }
    $implLibs = ($impl | ForEach-Object { "`"$($_.Lib)`" $($_.NativeLibs)" }) -join ' '
    # ARM64EC の UCRT が使う x64 の命令の代わり (_mm_getcsr など)。cl /arm64EC のオブジェクトは指定するが、rustc のオブジェクトは指定しない
    if ($arch -eq 'arm64') { $implLibs += ' softintrin.lib' }
    $cmd = @(
        "`"$vcvars`" $vcarch >nul",
        "cd /d `"$here`"",
        "rc /nologo /fo `"$obj\MeltypeTip.res`" MeltypeTip.rc"
    ) + @($passes | ForEach-Object { "$cl $($_.Flag) /Fo`"$($_.Dir)\\`" /Fd`"$($_.Dir)\\`" $($stubSources -join ' ')" }) + @(
        "link /nologo /DLL /Brepro $linkDebug $machine $(& $def 'MeltypeTip') /IMPLIB:`"$obj\MeltypeTip.lib`" /OUT:`"$out\MeltypeTip.dll`" $($stubObjects -join ' ') `"$obj\MeltypeTip.res`" $stubLibs",
        "link /nologo /DLL /Brepro $linkDebug $machine $(& $def 'MeltypeTipImpl') /IMPLIB:`"$obj\MeltypeTipImpl.lib`" /OUT:`"$out\MeltypeTipImpl.dll`" $implLibs `"$obj\MeltypeTip.res`""
    ) -join ' && '
    cmd /c $cmd
    if ($LASTEXITCODE -ne 0) { throw "$arch のビルドに失敗しました。" }
    # 署名する前の中身のハッシュ。インストールのとき、登録済みの DLL と同じかを比べるのに使う (署名には毎回違う時刻が入るため)。
    # impl のハッシュは、インストール先での impl のフォルダー名にもなり、Meltype.exe が要求の impl と照合する
    foreach ($name in 'MeltypeTip', 'MeltypeTipImpl') {
        $dll = Join-Path $out "$name.dll"
        [IO.File]::WriteAllText("$dll.sha256", (Get-Sha256 $dll))
    }
}
Write-Host 'できました:' (Join-Path $here 'bin')
