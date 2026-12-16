# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors
#
# Mozc の変換サーバー (mozc_server.exe) に mozc.patch を当ててビルドし、native\mozc\bin に置く。
# Meltype の語の辞書の語を足した Mozc のデータ (mozc.data) もビルドして置く。Core は mozc_server を起動したら mozc.data を読ませる。
# Build-Package.ps1 / Install-Meltype.ps1 は、bin に mozc_server.exe があれば Meltype に同梱する (無ければ漢字に変換できない)。
# GitHub Actions (.github/workflows/windows.yml の mozc) でも同じスクリプトでビルドする。
#
# 必要なもの (Mozc の docs/build_mozc_in_windows.md と同じ):
#   Visual Studio 2022 (「C++ によるデスクトップ開発」、Windows 11 SDK、C++ ATL)、Python 3.12 以降、Bazelisk、Git
#
#   .\native\mozc\Build-Mozc.ps1 -Python C:\tools\python\python.exe -Bazelisk C:\tools\bazelisk.exe
param(
    # Mozc のソースを置く場所 (無ければ取得する)。Windows のパスの長さの制限があるので短い場所がよい。
    [string]$MozcSource = (Join-Path $env:USERPROFILE 'mozc'),
    [string]$Python = 'python',
    [string]$Bazelisk = 'bazelisk',
    # Visual Studio の VC フォルダー。省略すると vswhere で探す (Mozc の自動検出は一部の構成で失敗するため)。
    [string]$VcPath = '',
    # Bazel の結果を保存しておく場所 (GitHub Actions でビルドを速くするため)。省略すると使わない。
    [string]$DiskCache = '',
    # Mozc-UT の辞書 (mozcdic-ut.txt) を足す場合に指定する。省略すると環境変数 MELTYPE_UT_DICTIONARY。
    # 指定しなければ、Mozc の辞書だけの mozc_server を作る (前回の統合は自動で取り消す)。
    # 辞書は Mozc の辞書に足すだけで、同梱も再配布もしない (ライセンスは README.md)。
    [string]$UtDictionary = $env:MELTYPE_UT_DICTIONARY
)
$ErrorActionPreference = 'Stop'

# 外部のプログラムを実行する。進み具合を標準エラーに出すもの (git・Bazel) を、Windows PowerShell 5.1 が
# エラーとして扱って止まらないようにし、終了コードで成否を見る。
function Invoke-Native([string]$FilePath, [string[]]$Arguments, [string]$Failure) {
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { & $FilePath @Arguments 2>&1 | ForEach-Object { Write-Host $_ } }
    finally { $ErrorActionPreference = $previous }
    if ($LASTEXITCODE -ne 0) { throw $Failure }
}

# Python の出す日本語 (UTF-8) を、コンソールの文字コードに関係なく読めるようにしてから実行する。
function Invoke-PythonUtf8([string[]]$Arguments, [string]$Failure) {
    $previousPreference = $ErrorActionPreference
    $previousIo = $env:PYTHONIOENCODING
    $previousEncoding = $null
    try { $previousEncoding = [Console]::OutputEncoding } catch { }
    $ErrorActionPreference = 'Continue'
    try {
        try { [Console]::OutputEncoding = [System.Text.Encoding]::UTF8 } catch { }
        $env:PYTHONIOENCODING = 'utf-8'
        & $Python @Arguments 2>&1 | ForEach-Object { Write-Host $_ }
    }
    finally {
        $ErrorActionPreference = $previousPreference
        $env:PYTHONIOENCODING = $previousIo
        if ($null -ne $previousEncoding) { try { [Console]::OutputEncoding = $previousEncoding } catch { } }
    }
    if ($LASTEXITCODE -ne 0) { throw $Failure }
}
$here = $PSScriptRoot
$bin = Join-Path $here 'bin'
# ビルドする Mozc の版 (動作を確かめた commit に固定する)
$commit = (Get-Content -Raw -LiteralPath (Join-Path $here 'MOZC_COMMIT')).Trim()

if (-not $VcPath) {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    $vs = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    if (-not $vs) { throw 'Visual Studio (C++) が見つかりません。' }
    $VcPath = Join-Path $vs 'VC'
}

# mozc_server が使う Visual C++ のランタイム (MSVCP140.dll など) は、ビルドに使った Visual Studio から横に置く。
# 「Visual C++ 再頒布可能パッケージ」が入っていない PC でも動くように (Microsoft が、アプリと一緒に配ることを認めているファイル)。
# ビルドに使った Visual Studio に入っている、いちばん新しいランタイムにする (古い版のランタイムでは、新しい版でビルドした mozc_server が落ちることがある。
# ランタイムとビルドのツールは版の番号が一致しないので、番号では合わせない)。
# どの DLL が要るかは、ビルドした mozc_server を dumpbin で調べて決める (Mozc やビルドの設定で変わるので決め打ちしない)。
# 無ければ配れないので、時間のかかるビルドの前に確かめて止める
# Redist\MSVC\<版>\x64\Microsoft.VC*.CRT なので、2 つ上のフォルダーの名前が版
$crt = Get-ChildItem (Join-Path $VcPath 'Redist\MSVC\*\x64\Microsoft.VC*.CRT') -Directory -ErrorAction SilentlyContinue |
    Sort-Object { $v = $null; if ([version]::TryParse($_.Parent.Parent.Name, [ref]$v)) { $v } else { [version]'0.0' } } -Descending |
    Select-Object -First 1
if (-not $crt -or -not (Get-ChildItem -LiteralPath $crt.FullName -Filter '*.dll' -ErrorAction SilentlyContinue)) {
    throw "Visual C++ のランタイム (Redist\MSVC) が見つかりません ($VcPath)。Visual Studio Installer で「C++ によるデスクトップ開発」を入れ直してください。"
}
# Tools\MSVC\<版>\bin\Hostx64\x64\dumpbin.exe (いちばん新しいツール)
$dumpbin = Get-ChildItem (Join-Path $VcPath 'Tools\MSVC\*\bin\Hostx64\x64\dumpbin.exe') -ErrorAction SilentlyContinue |
    Sort-Object { $v = $null; if ([version]::TryParse($_.Directory.Parent.Parent.Parent.Name, [ref]$v)) { $v } else { [version]'0.0' } } -Descending |
    Select-Object -First 1
if (-not $dumpbin) { throw "dumpbin.exe が見つかりません ($VcPath)。Visual Studio Installer で「C++ によるデスクトップ開発」を入れ直してください。" }

# src の有無ではなく .git で見る (GitHub Actions のキャッシュが src\third_party_cache だけを先に戻すため)。
if (-not (Test-Path (Join-Path $MozcSource '.git'))) {
    New-Item -ItemType Directory -Force -Path $MozcSource | Out-Null
    Invoke-Native git @('-C', $MozcSource, 'init', '-q') 'git init に失敗しました。'
    Invoke-Native git @('-C', $MozcSource, 'remote', 'add', 'origin', 'https://github.com/google/mozc.git') 'git remote に失敗しました。'
}
# 前に取ってきた版が MOZC_COMMIT と違えば取り直す (取ってきていなければ HEAD は空)
$head = & git -C $MozcSource rev-parse -q --verify HEAD
# mozc.patch が書き換えるファイル
$patch = Join-Path $here 'mozc.patch'
$patched = & git -C $MozcSource apply --numstat $patch | ForEach-Object { ($_ -split "`t")[2] }
if ($LASTEXITCODE -ne 0 -or -not $patched) { throw 'mozc.patch を読めませんでした。' }
if ($head) {
    # 前に当てたパッチを戻す (パッチの変更を反映し、checkout が止まらないように)
    Invoke-Native git (@('-C', $MozcSource, 'checkout', '-q', 'HEAD', '--') + $patched) 'パッチを当てたファイルを戻せませんでした。'
    # 辞書の BUILD.bazel は利用者が書き換えていることがあるので、checkout せずに、足した dictionary_ut.txt・dictionary_meltype.txt の行だけを消す
    # (build-mozc.sh は Mozc の版を変えないので、この処理が無い。版を合わせる処理を足すときは同じ手当てが要る)
    $dictionaryBuild = Join-Path $MozcSource 'src\data\dictionary_oss\BUILD.bazel'
    $buildText = [IO.File]::ReadAllText($dictionaryBuild)
    if ($buildText -match '"dictionary_(ut|meltype)\.txt"') {
        [IO.File]::WriteAllText($dictionaryBuild, ($buildText -replace '(?m)^ *"dictionary_(ut|meltype)\.txt",\r?\n', ''))
    }
}
if ($head -ne $commit) {
    Invoke-Native git @('-C', $MozcSource, 'fetch', '-q', '--depth', '1', 'origin', $commit) "Mozc ($commit) を取得できませんでした。"
    Invoke-Native git @('-C', $MozcSource, 'checkout', '-q', 'FETCH_HEAD') 'git checkout に失敗しました。'
    Invoke-Native git @('-C', $MozcSource, 'submodule', 'update', '-q', '--init', '--recursive', '--depth', '1') 'Mozc のサブモジュールを取得できませんでした。'
}
$src = Join-Path $MozcSource 'src'
$merge = Join-Path $here 'merge-ut-dictionary.py'
if ($UtDictionary) {
    if (-not (Test-Path -LiteralPath $UtDictionary -PathType Leaf)) {
        throw "Mozc-UT の辞書が見つかりません: $UtDictionary"
    }
    $UtDictionary = (Resolve-Path -LiteralPath $UtDictionary).Path
}
New-Item -ItemType Directory -Force -Path $bin | Out-Null
$utReport = Join-Path $bin 'MOZC-UT.json'
# 統合した内容 (辞書と Mozc のハッシュ) は、ビルドが通ってから印 (MOZC-UT.json) にする。
# 途中で失敗したときに印だけ消すと、前のビルドの mozc_server (Mozc-UT 入りのことがある) が
# 標準の mozc_server に見えてしまうため、ビルドが終わるまでは書かない。
$utPending = Join-Path $bin 'MOZC-UT.json.tmp'
if (Test-Path -LiteralPath $utPending) { Remove-Item -LiteralPath $utPending -Force }

# Mozc-UT の語は Mozc の辞書とは別の dictionary_ut.txt に置き、ビルドのたびに作り直す
# (Mozc の辞書は書き換えないので、手元で書き換えた辞書も残る)。
# dictionary_ut.txt はいつもビルドに含め、-UtDictionary が無いときは空にする。
# BUILD.bazel は "dictionary09.txt", の行を目印に、その次の行に足す。同じ書き換えを build-mozc.sh も行い、
# merge-ut-dictionary.py (ensure_registered) が足した行を確かめるので、Mozc の BUILD.bazel の形が変わったら 3 か所を直す。
# Meltype の語の辞書の語 (make-meltype-dictionary.py が書く dictionary_meltype.txt) も同じように BUILD.bazel に足す。
# mozc_server は dictionary_meltype.txt を空にしてビルドし、語は mozc.data にだけ入れる (語を変えても mozc_server は変わらない)。
$dictionaryBuild = Join-Path $src 'data\dictionary_oss\BUILD.bazel'
foreach ($name in @('dictionary_ut.txt', 'dictionary_meltype.txt')) {
    $buildText = [IO.File]::ReadAllText($dictionaryBuild)
    if ($buildText -notmatch ('"' + [regex]::Escape($name) + '"')) {
        $buildText = $buildText -replace '(?m)^( *)"dictionary09\.txt",(\r?)$', "`$0`n`$1`"$name`",`$2"
        if ($buildText -notmatch ('"' + [regex]::Escape($name) + '"')) {
            throw "$dictionaryBuild に $name を足せませんでした (Mozc の BUILD.bazel の形が変わった可能性があります)。"
        }
        [IO.File]::WriteAllText($dictionaryBuild, $buildText)
    }
    [IO.File]::WriteAllText((Join-Path $src "data\dictionary_oss\$name"), '')
}

if ($UtDictionary) {
    Invoke-PythonUtf8 @($merge, '--mozc-src', $src, '--dictionary', $UtDictionary, '--report', $utPending) 'Mozc-UT の辞書を統合できませんでした。'
}

# Core (src\Meltype.Core) が使う Mozc の命令と品詞の表の写し (native\mozc\src) が、この版の Mozc と同じか確かめる。
# 違えば Core が Mozc と違う形でやり取りするので止める (build-mozc.sh と同じ)。
$copies = Join-Path $here 'src'
foreach ($copy in Get-ChildItem -LiteralPath $copies -File -Recurse) {
    $relative = $copy.FullName.Substring($copies.Length + 1)
    $original = Join-Path $src $relative
    if (-not (Test-Path -LiteralPath $original) -or
        [Convert]::ToBase64String([IO.File]::ReadAllBytes($copy.FullName)) -ne [Convert]::ToBase64String([IO.File]::ReadAllBytes($original))) {
        throw "native\mozc\src\$relative が Mozc ($commit) の src\$relative と違います。Mozc のファイルで置き換えてください。"
    }
}

# Meltype のプロファイルを使うパッチ (mozc.patch) を当てる
Invoke-Native git @('-C', $MozcSource, 'apply', $patch) 'mozc.patch を当てられませんでした。'

Push-Location $src
try {
    # LLVM・MSYS2・Ninja (Qt・WiX・Android NDK は使わない)
    Invoke-Native $Python @('build_tools/update_deps.py', '--noqt', '--nowix', '--nondk') '依存関係を取得できませんでした。'
    $env:BAZEL_VC = $VcPath
    $target = '//server:mozc_server_win'
    $options = @('build', $target, '--config', 'release_build')
    if ($DiskCache) { $options += "--disk_cache=$DiskCache" }
    # Bazelisk が取ってくる Bazel を BAZEL_SHA256 の SHA-256 で確かめる (build-mozc.sh と同じ)
    $bazelVersion = ((Get-Content -LiteralPath '.bazeliskrc') -match '^USE_BAZEL_VERSION=' | Select-Object -First 1) -replace '^USE_BAZEL_VERSION=', ''
    $bazelCpu = switch ($env:PROCESSOR_ARCHITECTURE) { 'AMD64' { 'x86_64' } 'ARM64' { 'arm64' } default { throw "対応していない CPU です: $env:PROCESSOR_ARCHITECTURE" } }
    $bazelFile = "bazel-$bazelVersion-windows-$bazelCpu.exe"
    $bazelSha = Get-Content -LiteralPath (Join-Path $here 'BAZEL_SHA256') | ForEach-Object { $f = -split $_; if ($f.Count -eq 2 -and $f[1] -eq $bazelFile) { $f[0] } } | Select-Object -First 1
    if (-not $bazelSha) { throw "$here\BAZEL_SHA256 に $bazelFile の SHA-256 がありません (Mozc の Bazel の版が変わったら、BAZEL_SHA256 の先頭のコメントに従って足してください)。" }
    $env:BAZELISK_VERIFY_SHA256 = $bazelSha
    # シンボリックリンクは Windows の開発者モードか管理者権限が要るので使わない。
    Invoke-Native $Bazelisk (@('--nowindows_enable_symlinks') + $options) 'ビルドに失敗しました。'
    # 出力の名前 (mozc_server_win.exe) は Mozc の Windows 用の規則 (mozc_win32_cc_prod_binary) が決め、構成を切り替えてビルドするので、
    # bazel-bin ではなく、切り替えた構成の bazel-out\<構成>\bin に置かれる。今回のビルドで書いたもの (いちばん新しいもの) を使う。
    # 同梱するときは mozc_server.exe にする (Core が起動する名前)
    $built = Get-ChildItem -Path (Join-Path $src 'bazel-out\*\bin\server\mozc_server_win.exe') -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $built) { throw 'ビルドした mozc_server_win.exe が bazel-out にありません。' }
    Write-Host "ビルドしたもの: $($built.FullName)"
    $built = $built.FullName
    # Meltype の語の辞書の語を足した Mozc のデータ (mozc.data)。mozc_server と同じ Mozc・同じ Mozc-UT の辞書から作る
    # (Mozc は版の違うデータを読まない。build-mozc.sh と同じ)。mozc_server の options から、ターゲットだけを替える
    Invoke-PythonUtf8 @((Join-Path $here 'make-meltype-dictionary.py'), '--mozc-src', $src, '--words', (Join-Path $here '..\..\dictionaries\words')) 'Meltype の語の辞書を Mozc の辞書の形にできませんでした。'
    $options[1] = '//data_manager/oss:mozc_dataset_for_oss'
    Invoke-Native $Bazelisk (@('--nowindows_enable_symlinks') + $options) 'Mozc のデータのビルドに失敗しました。'
    $data = Get-ChildItem -Path (Join-Path $src 'bazel-out\*\bin\data_manager\oss\mozc.data') -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $data) { throw 'ビルドした mozc.data が bazel-out にありません。' }
    $data = $data.FullName
}
catch {
    # ビルドできなかったので、前の mozc_server とその印はそのまま残す。
    if (Test-Path -LiteralPath $utPending) { Remove-Item -LiteralPath $utPending -Force }
    throw
}
finally {
    Pop-Location
}

Copy-Item -LiteralPath $built -Destination (Join-Path $bin 'mozc_server.exe') -Force
# ビルドが通ったので、このフォルダーの mozc_server に合わせて印を入れ替える。
if (Test-Path -LiteralPath $utReport) { Remove-Item -LiteralPath $utReport -Force }
if (Test-Path -LiteralPath $utPending) { Move-Item -LiteralPath $utPending -Destination $utReport -Force }
Copy-Item -LiteralPath $data -Destination (Join-Path $bin 'mozc.data') -Force
# Bazel の出力は読み取り専用なので、上書きやアンインストールで困らないように外す。
(Get-Item -LiteralPath (Join-Path $bin 'mozc_server.exe')).IsReadOnly = $false
(Get-Item -LiteralPath (Join-Path $bin 'mozc.data')).IsReadOnly = $false
# Mozc と辞書 (IPAdic など)・ライブラリのライセンス
Copy-Item -LiteralPath (Join-Path $src 'data\installer\credits_en.html') -Destination (Join-Path $bin 'MOZC-CREDITS.html') -Force
Copy-Item -LiteralPath (Join-Path $MozcSource 'LICENSE') -Destination (Join-Path $bin 'MOZC-LICENSE.txt') -Force
# mozc_server が読み込む DLL のうち、Visual C++ のランタイムにあるものを横に置く。置いた DLL がさらに読み込むものも辿る。
# ランタイムにも Windows にも無い DLL を使っていたら、配っても動かないので止める
$server = Join-Path $bin 'mozc_server.exe'
$system = [Environment]::SystemDirectory
$seen = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
$placed = New-Object 'System.Collections.Generic.List[string]'
$queue = New-Object 'System.Collections.Generic.Queue[string]'
$queue.Enqueue($server)
while ($queue.Count -gt 0) {
    $file = $queue.Dequeue()
    $dependents = & $dumpbin.FullName /nologo /dependents $file | ForEach-Object { $_.Trim() } | Where-Object { $_ -match '^[\w.-]+\.dll$' }
    if ($LASTEXITCODE -ne 0) { throw "dumpbin で $file を調べられませんでした。" }
    foreach ($dll in $dependents) {
        if (-not $seen.Add($dll)) { continue }
        # 名前の大文字・小文字は、ランタイムのファイルに合わせる (dumpbin は大文字で出すことがある)
        $runtime = Get-ChildItem -LiteralPath $crt.FullName -Filter $dll -File -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($runtime) {
            Copy-Item -LiteralPath $runtime.FullName -Destination $bin -Force
            $placed.Add($runtime.Name)
            $queue.Enqueue($runtime.FullName)
        }
        elseif ($dll -notlike 'api-ms-win-*' -and $dll -notlike 'ext-ms-*' -and -not (Test-Path -LiteralPath (Join-Path $system $dll))) {
            throw "mozc_server が使う $dll が、Visual C++ のランタイム ($($crt.FullName)) にも Windows にもありません。"
        }
    }
}
if ($placed.Count -eq 0) { throw 'mozc_server が Visual C++ のランタイムを使っていません (dumpbin の出力を読めなかった可能性があります)。' }
# 置いたランタイムの一覧 (Build-Package.ps1 が、全部そろっているかを確かめるのに使う)
Set-Content -LiteralPath (Join-Path $bin 'VC-RUNTIME.txt') -Value $placed -Encoding ASCII
Write-Host "Visual C++ のランタイムを置きました ($($crt.FullName)): $($placed -join ', ')"
Write-Host "作成しました: $bin"
if ($UtDictionary) {
    Write-Host "この mozc_server には Mozc-UT の辞書が入っています ($utReport)。"
    Write-Host '再配布するときは、辞書ごとのライセンスに従ってください (native\mozc\README.md)。'
}
else {
    Write-Host 'Mozc-UT の辞書は入っていません (MELTYPE_UT_DICTIONARY を指定すると入ります)。'
}
