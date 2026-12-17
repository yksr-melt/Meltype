# Meltype の開発

ソースからのビルド、テスト、配布用のパッケージ、動作の仕組みです。全体の案内は [文書一覧](../README.md) にあります。

文書は main の実装を説明します。公開済みの版との差は [リリースノート](../release-notes/) で確認してください。
使い方は [USAGE.md](../USAGE.md)、貢献の方法は [CONTRIBUTING.md](../../CONTRIBUTING.md)、リリースの手順は [RELEASE.md](RELEASE.md) にあります。

## フォルダーの構成

| フォルダー | 中身 |
|---|---|
| `src/Meltype.Core/` | 入力の判断を受け持つ部分 (Windows・Mac・Linux・TTY・Android 共通)。英語 / 日本語の判定・ローマ字・変換ボックスの中身・辞書・学習・設定 |
| `src/Meltype.Windows/` | Windows 版 (キーボードフック・変換ボックスの画面・IMM32 / TSF・UI Automation・トレイ) |
| `src/Meltype.Core.CApi/` | Mac・Linux・TTY・Android 版から呼ぶ C の関数 (Meltype.Core を NativeAOT で dylib・so にする) |
| `tui/` | Linux の pty で動く端末版 (`meltype-tty`、Python) |
| `android/` | Android のソフトウェアキーボード (Kotlin・JNI・NativeAOT) |
| `src/Meltype.Settings/` | 設定アプリ (Windows・Mac・Linux 共通、Avalonia)。設定・ユーザー辞書・定型文・学習データ・バックアップ。各 OS のビルドが NativeAOT で同梱する。Windows のインストーラーのウィザードの画面も出す (`SetupWindow`) |
| `src/Meltype.Setup/`・`src/Meltype.Setup.Core/` | Windows のインストーラー (setup.exe・uninstall.exe。NativeAOT) と、入れる・外す処理 |
| `mac/` | Mac 版の IME (Swift、Input Method Kit) |
| `linux/` | Linux 版 (IBus・fcitx5 のエンジン) |
| `native/` | Meltype IME (Windows の TSF の DLL)・Mozc (mozc_server)・Zenzai の取得とビルド ([native/mozc/README.md](../../native/mozc/README.md)) |
| `src/Meltype.Core.Tests/` | 共通部分のテスト (判定・変換ボックス・学習・品質テスト。xUnit)。Mac・Linux でも動く |
| `src/Meltype.Core.DevTools/` | 共通部分の調査・計測の CLI (`--repro`・`--perf`・`--accuracy` など) と、テストと共有する打鍵の土台 |
| `src/Meltype.Windows.Tests/` | Windows 版のテスト (xUnit) |
| `src/Meltype.Windows.DevTools/` | Windows 版の調査・パッケージ作成の CLI (`--tip-e2e`・`--runtime-closure` など) |
| `dictionaries/words/` | 組み込みの語の辞書 (`表記<Tab>CLASS …<Tab>READING …`)。どのファイルも同じに扱う。形式は `src/Meltype.Core/Libraries/Lexicon/WordDictionary.cs` |
| `special/` | ファイルごとに使い道の違う組み込みの辞書 (Mozc・Zenzai が誤変換する語・絵文字)。形式は語の辞書と同じで、使う側がファイルの名前で読む |
| `dictionaries/tables/` | 組み込みの表 (読みの一覧・英単語・かな配列など)。形式はファイルごとに違い、`tools/check-dictionaries.ts` が検査する |
| `tools/` | 辞書の生成と検査 |
| `packaging/` | 配布用のファイル (インストーラー・自動更新・Meltype IME の登録) |
| `web/` | 公式サイトと報告フォーム (Cloudflare Workers) |
| `docs/` | 利用者向けの文書 (使い方・OS ごとの説明)。`docs/release-notes/` はリリースノート |
| `docs/dev/` | 開発者向けの文書 (開発・設計・リリースの手順) |

`src/Meltype.Core/` の中は、次のように分かれています。参照の向きは AGENTS.md の「構成」のとおりです。

- `Ime/`: `ImeHost`・`ImeSession` (入力の判断を受け持ち、各 OS のフロントはこれを呼ぶ)・部品の組み立て (`MeltypeRuntime`)・コードの行の判定
- `Composition/`: 変換ボックスの状態と出来事の処理 (場面の遷移・キー・F6〜F10・文節の移動・候補の選択・確定・学習の呼び出し)
- `Conversion/`: 打ったキーの読み・英日の区間分け・文節を作る処理・候補の元の一覧・変換サービス。`Conversion/Utility/` はユーティリティ変換 (計算・日付・再生中の曲など)、`Conversion/Engines/` は変換エンジン (Mozc・Zenzai) とのやり取り
- `Detection/`: ローマ字・英語・辞書・かなの判定と、英語か日本語かの学習
- `Learning/`: 変換の学習と予測変換
- `Dictionary/`: ユーザー辞書・補助辞書・英訳・意味・もしかしての辞書・スニペット
- `Libraries/Chars/`・`Libraries/Lexicon/`: どこからでも使う文字の判定と、同梱の辞書の読み込み
- `Input/`・`Config/`・`Diagnostics/`: キーの表し方・設定・ログと誤判定の報告

## Windows でビルドして試す

```powershell
powershell -ExecutionPolicy Bypass -File .\Install-Meltype.ps1
```

配布用のインストーラーを作り ([配布用のパッケージを作る](#配布用のパッケージを作る))、それで `%LOCALAPPDATA%\Programs\Meltype` に入れて起動します。配布するものと同じ経路で入るので、自動更新とも同じ場所です。
`-NoIme` を付けると、Meltype IME を新しく登録しません (登録済みなら、インストーラーが更新します)。
`-ExecutionPolicy Bypass` はこのコマンドにだけ効き、PC 全体の設定は変えません。

アンインストールは、ふつうに入れたときと同じく、「Meltype」の最初のページの「アンインストール…」か Windows の「設定」→「アプリ」です。

必要なもの:

- Windows 10 / 11 (x64)、Windows 11 (ARM64)
- .NET 11 SDK
- Visual Studio (Build Tools でもよい) の「C++ によるデスクトップ開発」と [rustup](https://rustup.rs) (Meltype IME の DLL と、NativeAOT でビルドするインストーラーのエンジンを作ります。Rust の版とターゲットは `native\tip\impl\rust-toolchain.toml` で固定していて、初めてビルドするときに rustup が入れます)

Meltype IME の DLL と、それに要る Visual Studio Installer の「個別のコンポーネント」:

| 作るもの | 作る DLL | 要るコンポーネント |
| --- | --- | --- |
| x64 の PC で `Install-Meltype.ps1` | x64・x86 | MSVC x64/x86 ビルド ツール (最新)・Windows 11 SDK |
| ARM64 の PC で `Install-Meltype.ps1` | ARM64X・x86 | 上に加えて MSVC ARM64/ARM64EC ビルド ツール (最新) |
| 配布用のパッケージ (`Build-Package.ps1`) | x64・ARM64X・x86 (1 つでも失敗したら止まる) | ARM64 の PC と同じ |
| ポータブル版 (`Build-Package.ps1 -Portable`) | 作らない | 要らない |

`Install-Meltype.ps1 -NoIme` も DLL を作って入れます (`-NoIme` は Meltype IME を新しく登録しないだけで、登録済みなら更新し、アンインストールで外すため)。

`native\tip\build.ps1` は、ARM64 のビルドツールを `vswhere` でコンポーネント ID `Microsoft.VisualStudio.Component.VC.Tools.ARM64` から探します。
これは「(最新)」の付いたコンポーネントで、版の付いた ARM64 ビルドツール (「v14.xx」など) だけを入れていると見つかりません。
「Visual Studio の C++ ビルドツールが見つかりません」と出たら、次で確かめてください (何も出なければ、上のコンポーネントを入れる)。

```powershell
& "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.ARM64 -property installationPath
```

## Mac・Linux・TTY・Android でビルドする

- Mac 版: [mac/README.md](../../mac/README.md)
- Linux 版 (WSL を含む): [linux/README.md](../../linux/README.md)
- TTY 版: [tui/README.md](../../tui/README.md)
- Android 版: [android/README.md](../../android/README.md#ビルド)

## テスト

```powershell
dotnet test --solution Meltype.sln                                              # すべてのテスト (Windows。共通部分と Windows 版)
dotnet test --project src/Meltype.Core.Tests --filter-class '*TypingKeysTests'   # クラスの名前で絞る (--filter-method でメソッドの名前)
```

### Mac・Linux でのテスト

OS に依存しない部分 (`src/Meltype.Core`) とそのテストは、Mac・Linux でも動きます。.NET 11 SDK を入れて次を実行します。GitHub Actions でも、Ubuntu と macOS で毎回流しています。

```bash
dotnet test --project src/Meltype.Core.Tests                    # すべてのテスト
dotnet run --project src/Meltype.Core.DevTools -- --eval        # 品質テストの正解率と外れた例
dotnet run --project src/Meltype.Core.DevTools -- --explain konnichiwa hello   # 1 文字ずつの判定理由
dotnet run --project src/Meltype.Core.DevTools -- --version     # 版 (Meltype.Core)
dotnet run --project src/Meltype.Core.DevTools -- --repro kyouhagoogle enter   # 打ったときの見え方と確定の結果
dotnet run --project src/Meltype.Core.DevTools -- --repro 26niti space --learn "niti → （日）"  # 先に niti を （日） と確定して学習させてから打つ (--learn は 5 つまで)
dotnet run --project src/Meltype.Core.DevTools -- --expect src/Meltype.Core.DevTools/data/issue-cases.tsv out.json  # 報告された誤変換
dotnet run --project src/Meltype.Core.DevTools -- --mixed-context  # 英単語が決め手になる変換の、種類ごとの正解率
dotnet run -c Release --project src/Meltype.Core.DevTools -- --perf perf.json  # 遅延 (p95 / p99)・候補の数・控え・メモリ
```

打って変換するコマンド (`--repro`・`--henkan`・`--jht`・`--perf`・`--accuracy`・`--expect`) は、Mozc の `mozc_server` で漢字に変換します。`mozc_server` は `node tools/fetch-mozc.ts` で公開版の zip から取得します (`native/mozc/MOZC_RELEASE` の版)。環境変数 `MELTYPE_MOZC` を指定すれば、その `mozc_server` を使います。どちらも無ければエラーになります。漢字にせず判定だけで打つときは、コマンドの前に `--judge-only` を付けます (`-- --judge-only --repro kyouhagoogle enter`)。
`mozc_server` は、隣の `mozc.data` (語の辞書 `dictionaries/words/`・`special/mozc.txt` の語を足した Mozc のデータ) を読みます。`mozc.data` が無ければ、語の辞書の語は Mozc の変換に出ません。公開版の `mozc.data` は、その版のときの語の辞書で作ったものです。`dictionaries/words/`・`special/mozc.txt` を変えたときと、`native/mozc/mozc.patch` や `MOZC_COMMIT` を変えたときは、[手元でビルド](../../native/mozc/README.md) した `mozc_server` (隣に `mozc.data` を置いたもの) を `MELTYPE_MOZC` に指定します。CI の「精度の比較」・「報告の再現」も、ブランチでビルドした `mozc_server` と `mozc.data` を使います。

`--repro`・`--jht` で Zenzai も比べるには、`MELTYPE_ZENZAI_SERVER` に llama-server、`MELTYPE_ZENZAI_MODEL` に zenz の GGUF を指定します (Mozc だけの結果と並べて `zenzai` に出ます)。

`mixed-context-cases.tsv` は、変換ボックスの中の英単語で同音の語が決まる例 (`TypeScriptの型`・`mergeしたら競合`・`pianoを弾く`) と、その対照 (英単語の無い文・英単語が関係ない文) です。どの例も英単語が英語として区切られることを確かめてあります。1 行に「打つキー<Tab>期待する確定結果<Tab>種類」で、種類は技術・ゲーム・日常・対照・表記ゆれです。表記ゆれ (`coffeeを淹れる` / `coffeeを入れる`) の例は、4 列目からほかの正しい表記を書いてあります。`--mixed-context` は、種類ごとに Mozc だけ (A)・Zenzai も使ったとき (B) の Enter で確定した結果の正解率と、Space で変換したときに出てほしい表記が文節ごとに候補の 10 番目以内にある割合 (C) を表にします (B は `MELTYPE_ZENZAI_*` があるときだけ)。
多くの文の正解率を測るときは、`--jht-batch 1` に「出てほしい文 / 読み」を 1 行ずつ渡します (打ち方を 1 通りだけ試す)。結果の `rank` は、文節ごとに出てほしい表記が候補の何番目にあるかの最大で、候補から選び直せば届くかを数えるのに使えます。

Windows のアプリ本体・Mac / Linux の IME も同じ形で版を出せます (`Meltype.exe --version`、`Meltype.app/.../Meltype --version`、`ibus-engine-meltype --version`)。
Windows のアプリ本体は GUI アプリ (WinExe) なので、cmd では版がプロンプトの後に出ます。
コンソールアプリ (Exe) にすると、エクスプローラーやタスク スケジューラから起動したときにコンソールの窓が一瞬フォーカスを取り、その間に打ったキーが消えるので、WinExe のままにしています。

変更の前と後の性能は、両方の版で `--perf` を動かして `--perf-compare 前.json 後.json` で比べます。手順と測る項目は [src/Meltype.Core.DevTools/PERFORMANCE.md](../../src/Meltype.Core.DevTools/PERFORMANCE.md) にあります。

<a name="精度の比較"></a>

### 精度の比較

Pull Request とマージキューの必須チェック「精度の比較」は、関連する変更があるとき、`--accuracy` で次の 3 種類の例を統合結果とそのベースの両方で確かめます。変更調査や必要な辞書検査に失敗するとチェックも失敗します。
期待のある例 (品質テスト・報告の例) で、main で通っていて外れた例と、新しく足して外れた例があれば失敗にします。
期待の無い例 (よく使う語) を含めて、正解・不正解は同じで結果が変わった例は、Summary に 200 個まで一覧にします (失敗にはしません。全件はログと、成果物 `accuracy` の `changes.tsv` にあります)。

- **品質テスト** の例 ([品質テスト](#品質テスト))
- **報告の例** (`src/Meltype.Core.DevTools/data/issue-cases.tsv`): GitHub の issue (open / closed) から「打ったもの」と「期待した結果」を取り出したコーパスです。Mozc で変換し、[期待する打鍵と変換](../../AGENTS.md#pr-の期待する打鍵と変換) と同じ比べ方で確かめます
- **よく使う語** ([下の説明](#よく使う語の判定の変化)): 期待は無く、判定だけで確定した見え方を比べます

`--accuracy 出力 [相手の版の結果 …]` に相手の版の結果を渡すと、その報告の例とよく使う語もこの版で確かめます。チェックでは、main の側に Pull Request の結果を、Pull Request の側に main の結果を渡すので、まだ直していない報告を足しても、辞書から語を足した・消しても、同じ例どうしを比べます。
手元では次のように比べます (`MELTYPE_MOZC` が要ります)。`dictionaries/words/`・`special/mozc.txt` を変えたときは、`mozc.data` を側ごとに作ります。ブランチの側はブランチでビルドした `mozc_server` と `mozc.data`、main の側は同じ `mozc_server` と main の語の辞書で作った `mozc.data` を使います (チェックも同じように比べます)。

```bash
tmp=$(mktemp -d)
git worktree add ../meltype-base main
native/mozc/build-mozc.sh                                     # ブランチの側 (native/mozc/bin/linux/)
MELTYPE_SOURCE="$PWD/../meltype-base" MELTYPE_MOZC_OUT="$tmp/base-mozc" native/mozc/build-mozc.sh   # main の側
MELTYPE_MOZC=native/mozc/bin/linux/mozc_server dotnet run -c Release --project src/Meltype.Core.DevTools -- --accuracy "$tmp/first.json"
(cd ../meltype-base && MELTYPE_MOZC="$tmp/base-mozc/mozc_server" dotnet run -c Release --project src/Meltype.Core.DevTools -- --accuracy "$tmp/base.json" "$tmp/first.json")
MELTYPE_MOZC=native/mozc/bin/linux/mozc_server dotnet run -c Release --project src/Meltype.Core.DevTools -- --accuracy "$tmp/current.json" "$tmp/base.json"
node bots/github/pr-checks.ts compare "$tmp/base.json" "$tmp/current.json" "$tmp/changes.tsv"
```

### 品質テスト

`src/Meltype.Core.DevTools/Quality.cs` に、日本語の文・英文・混在・英語とも日本語とも読める語・英語の後の短い語・記号と数字・小書き文字・大文字・かな入力・コードの行・文章ファイル・絵文字・もしかして の例をまとめてあります。
期待値は説明できる仕様と実装が満たす結果に合わせ、未実装の理想はコメントに残します。`--eval` でカテゴリーごとの正解率と外れた例を表示します。

- 通常のテストでは、全体 95% 以上・どのカテゴリーも 80% 以上を基準にしています (ある直しで別の場所が壊れたら気づけるように)
- Pull Request では「精度の比較」のチェックが main と比べ、新しく外れた例があれば失敗にします
- 新しい不具合の報告を受けたら、まずここに例を足してから直すのがおすすめです
- 直した語だけでなく、**偽陽性になりそうな似た入力の例** も足してください。たとえば `midi` を英語にする直し (#1122) は、`midika` (身近) を `midiか` にしてしまいました (#1179)。英語にする直しなら、その語で始まる日本語の語を、日本語にする直しなら、その語を含む英単語を足します

<a name="よく使う語の判定の変化"></a>
**よく使う語の判定の変化 (影響範囲の確認)**: 品質テストの例は数百個なので、そこに無い語が変わっても気づけません。
「精度の比較」は、よく使う語の読み (`dictionaries/tables/readings.txt` をローマ字にしたもの)・英単語 (`dictionaries/tables/english-words.txt`)・日本語の文の中に英単語を入れた入力 (`soredealcoholicwotsukau` など約 550 例) を 1 つずつ打って確定し、main と見え方が変わった語を「結果が変わった例」に出します。
変わった語が間違いとは限らない (直したかった語は変わって当然) ので期待を持たず、意図しない語が変わっていないかを人が確かめるための参考にします。

## 配布用のパッケージを作る

```powershell
powershell -ExecutionPolicy Bypass -File .\Build-Package.ps1
```

`dist\Meltype\app` にビルド済みのアプリを作り、インストーラーのエンジン ([src/Meltype.Setup](../../src/Meltype.Setup)) に付けてインストーラー `dist\Meltype-test-<日時>-setup.exe` を作ります。ウィザードの画面は設定アプリ (`MeltypeSettings.exe --setup`) が出します。リリースビルドでは版番号を含む `Meltype-<版>-setup.exe` になります。
新規インストール・アプリ内の自動更新・winget・`Install-Meltype.ps1` は、どれもこのインストーラーで入れます。
あわせて作る `Meltype-<版>-windows.zip` は、1.6.0 以前の Meltype の自動更新用です (インストーラーと、それを実行するだけの `install.ps1` が入っています)。

先に Mozc (mozc_server) を `native\mozc\bin\` に作っておきます ([native/mozc/README.md](../../native/mozc/README.md))。無ければ `Build-Package.ps1` は止まります。Zenzai (llama-server とモデル) は `Build-Package.ps1` が `native\zenzai\Get-Zenzai.ps1` で取ってきます。

- .NET のランタイムを `app\dotnet` に同梱しているので、使う人の PC に .NET は要りません (`Meltype.exe` がそこを使う: `AppHostDotNetSearch=AppRelative`)
- 同梱ランタイムを小さくするために、ランタイムから Meltype が使わない部品を削ります
  1. Meltype.dll が使う型から参照をたどり、要らないアセンブリを削る (`Meltype.Windows.DevTools -- --runtime-closure`)
  2. 自己診断 (`Meltype.exe --selftest`) を走らせ、実際に読み込まれなかった大きなアセンブリを削る
  3. もう一度自己診断を走らせ、削りすぎていないことを確かめる (失敗したらインストーラーを作らない)
- 自己診断は、設定・判定・辞書・変換エンジン・Windows の候補 API・UI Automation・各画面・タスクトレイ・データの保存を、キーボードフックを掛けずに一通り動かします
- 本体のインストール先は `%LOCALAPPDATA%\Programs\Meltype` で、管理者権限は要りません。Meltype IME の登録・DLL の更新には管理者権限が必要です。配布用のファイルの元は [packaging/](../../packaging/) にあります

インストーラーや Meltype IME の登録を変えたときは、実機で次を確かめます。

- 新しく入れる: Meltype IME の登録 (UAC)、メモ帳などでの入力と変換、Win + Space で Meltype を選べること
- 前の版 (リリースの setup.exe) からの上書き更新:
  - 更新の前から開いていたアプリで打てるか、再起動の案内が出るか
  - 再起動したあとに、入力・変換ができ、設定と学習した辞書が引き継がれているか
- アンインストール: Meltype IME の登録が外れ、`C:\Program Files\Meltype` が消えるか (使われていた DLL は再起動のあと)
- ARM64 の PC では、ARM64 のアプリ (メモ帳など)・x64 のアプリ・32 ビットのアプリのそれぞれで打てるか

ポータブル版は次で作れます。

```powershell
powershell -ExecutionPolicy Bypass -File .\Build-Package.ps1 -Portable
```

通常版と分けて `dist\Meltype-test-<日時>-windows-portable.zip` を作ります。リリースビルドでは版番号を含む `Meltype-<版>-windows-portable.zip` になります。ZIPをフォルダーごと展開し、その中の `Meltype.exe` を実行してください。アプリと.NETランタイムを同梱するため、.NET未導入のPCでも起動できます。ユーザーデータは `Meltype.exe` の隣の `data` に保存します。IME登録、自動起動、アプリ内更新は含めません。

### ウイルス対策ソフトの検査

GitHub Actions の配布ジョブは、公開する前に Microsoft Defender の定義を更新し、できたフォルダー・zip・インストーラーを検査します。検出・検査のエラー・Defender が無効のときは、公開を止めます。
手元で配布するときも、管理者の PowerShell で次を実行してください。

```powershell
packaging/Scan-WindowsPackage.ps1 -Path @('dist/Meltype', 'dist/Meltype-<version>-setup.exe')
```

検査は駆除せずに行い、検出した内容をコマンドの出力に残します。検出されたら、対象のファイル・版・ハッシュ・Defender の定義の版を確かめ、誤検知が疑われるときは [Microsoft の審査窓口](https://www.microsoft.com/en-us/wdsi/filesubmission) に出してください。
検査に通ったことは、その時点の判定で、安全や将来の判定を保証するものではありません。検査に失敗したときの動きは `powershell -NoProfile -File packaging/Test-WindowsPackageScan.ps1` で確かめられます。

## 動作の仕組み

入力の判断は [ImeHost](../../src/Meltype.Core/Ime/ImeHost.cs) が行います。OS ごとのフロントは入力欄・キー・キャレットの事実を送り、[ImeOutput](../../src/Meltype.Core/Ime/ImeProtocol.cs) の確定・表示・キーの受け取り方を適用します。

```mermaid
flowchart TD
    subgraph front["OS ごとのフロント"]
        windows["Windows: TSF / キーボード"]
        desktop["Mac / IBus / fcitx5 / TTY"]
        android["Android: Kotlin / JNI"]
    end
    windows --> host["ImeHost / ImeSession"]
    desktop --> capi["C API / NativeAOT"]
    android --> capi
    capi --> host
    host --> composition["CompositionController"]
    composition --> detection["日英判定 / ローマ字"]
    composition --> engine["HybridConverter"]
    engine --> mozc["Mozc"]
    engine --> zenzai["Zenzai"]
```

デスクトップ・TTY は Mozc (mozc_server) と llama-server を別プロセスで動かします。Android は同じプロセス内の Mozc に JNI コールバックで要求し、Zenzai は同梱しません。辞書・学習・エンジンの組み立ては [MeltypeRuntime](../../src/Meltype.Core/Ime/MeltypeRuntime.cs) が受け持ちます。

### Meltype キーボード

低レベルのキーボードフックを専用スレッドで受け、受け取るキーを順番どおり UI スレッドへ渡します。変換中はキーとクリックを保留します。送り直したキーには印 (`dwExtraInfo = "MELT"`) を付けて再処理を防ぎます。

| 部分 | 役割 |
| --- | --- |
| `KeyboardMonitor` / `KeyboardFront` | キーとクリックを受け、入力欄の事実を Core に送る |
| `ImeHost` / `ImeSession` | 入力モード・キーの意味・入力を受け持つかを決める |
| `CompositionController` と各 `Composition*` | 判定・変換・確定・表示・学習の呼び出しを分担する |
| `FocusInspector` | UI Automation で入力欄と周囲の文字を調べる |
| `CompositionWindow` / `KeyInjector` | 変換ボックスを描き、確定した文字を SendInput または貼り付けで渡す |

Meltype IME は TSF の DLL が入力を受け、名前付きパイプで Meltype.exe の Core を呼び、入力欄に未確定文字を置きます。フックは一時停止や Alt 単独押しなどにも使いますが、通常の文字入力の入口は TSF です。詳しくは [TSF_DESIGN.md](TSF_DESIGN.md) を参照してください。

### 変更後の確認

文書だけを変更した場合は、相対リンク・見出しへのリンク・図の構文を確認します。[公式サイトのガイド](../../web/scripts/make-guide.ts) に使う `USAGE.md`・`WINDOWS.md`・`MACOS.md`・`LINUX.md` は、`web/` で `pnpm install` の後に `pnpm test` と `pnpm run guide` を実行します。ガイドの生成物はコミットしません。

C# を変更した場合のフォーマットと静的解析は次のとおりです。

```bash
dotnet format whitespace --folder --verify-no-changes
dotnet build Meltype.sln -c Release -p:AnalysisLevel=latest-recommended -p:TreatWarningsAsErrors=true -p:EnableWindowsTargeting=true
```

JavaScript・TypeScript を変更した場合は、ルートで `pnpm install` の後にフォーマットと型検査を実行します。

```bash
pnpm run format
pnpm run typecheck
```

Core の JSON は NativeAOT でも動くソース生成のシリアライザーを使います。通常のテストだけでなく、C API と設定アプリの AOT 解析も [lint.yml](../../.github/workflows/lint.yml) が行います。
