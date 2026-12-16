# Mozc の変換サーバー

Meltype はデスクトップ・TTY で、[Mozc](https://github.com/google/mozc)
(Google 日本語入力のオープンソース版、BSD-3-Clause) の変換サーバー `mozc_server` を別のプロセスで動かし、Mozc の IPC で Mozc の命令 (`src/protocol/commands.proto`) を送って変換します。
`mozc_server` は Mozc に小さなパッチ (`mozc.patch`) を当ててビルドしたもので、利用者が別に入れた Mozc とはプロファイルと IPC の名前を共有しません。

Android では同じプロセス内の Mozc を JNI 経由で使い、1 行の要求形式 (`src/Meltype.Core/Conversion/Engines/LineMozcEngine.cs`) をコールバックで受け渡します ([Android の構成](../../android/README.md#リポジトリ構成))。

| ファイル | 中身 |
| --- | --- |
| `mozc.patch` | Mozc に当てるパッチ (下の「パッチ」) |
| `src/` | Mozc の `src/` のうち、Core が使う命令の定義 (`.proto`) と品詞の表の写し (`MOZC_COMMIT` の版と同じもの) |
| `MOZC_COMMIT` | ビルドする Mozc の commit (動作を確かめた版に固定)。版を上げるときは、`mozc.patch` を当てられることと `src/` が同じことを確かめ (ビルドスクリプトが止める)、`src/data/dictionary_oss/BUILD.bazel` に `"dictionary09.txt",` の行が 1 か所だけあることを確かめる (`dictionary_ut.txt` を足す処理が目印にしている。直す場所は `build-mozc.sh` のコメントに書いてある)。Nix のパッケージのハッシュ (`MOZC_COMMIT.hash.nix`) も、そのファイルのコメントに従って更新する |
| `MOZC_RELEASE` | 開発の道具 (`src/Meltype.Core.DevTools`) が使う `mozc_server` のリリースのタグ。`node tools/fetch-mozc.ts` がそのリリースの zip から `bin/release/<タグ>/` に取り出す。`mozc.patch` や `MOZC_COMMIT` を変えたら、その変更を含むリリースのタグに上げる。リリースの `mozc.data` はそのリリースのときの語の辞書で作ったもので、`dictionaries/words/` の変更は入っていない (語の辞書を変えたら `build-mozc.sh` でビルドして `MELTYPE_MOZC` に指定する) |
| `BAZEL_SHA256` | Bazelisk が取得する Bazel の SHA-256。`MOZC_COMMIT` を上げて Mozc の Bazel の版が変わったら、ファイルの先頭のコメントに従って置き換える (無いとビルドが止まる) |
| `Build-Mozc.ps1` | Mozc を取得してパッチを当て、`mozc_server.exe` と `mozc.data` (下の「Meltype の語を足した Mozc のデータ」) をビルドし、`bin\` にライセンスと一緒に置く |
| `build-mozc.sh` | 同じことを Linux・macOS で行う (`bin/linux/`・`bin/mac/` に置く) |
| `make-meltype-dictionary.py` | Meltype の語の辞書 (`dictionaries/words/`) から、Mozc の辞書に無い語を Mozc の辞書の形にする (下の「Meltype の語を足した Mozc のデータ」) |
| `bazel-downloader.cfg` | Linux・macOS の Bazel が、GitHub Releases の依存ファイルを公式ミラーからも取得するための設定 |
| `merge-ut-dictionary.py` | Mozc-UT の辞書 (`mozcdic-ut.txt`) を Mozc の辞書に統合する (下の「Mozc-UT の辞書を使う」) |
| `tests/` | `merge-ut-dictionary.py`・`make-meltype-dictionary.py` のテスト。本物の Mozc も UT の辞書も要らない |
| `bin\` | ビルドした `mozc_server` と `mozc.data` (Git には入れない)。`Build-Package.ps1` / `Install-Meltype.ps1` が `app\mozc\` に同梱する。`bin/release/` は `tools/fetch-mozc.ts` が取り出したもの |

## Meltype の語を足した Mozc のデータ

Meltype の語の辞書の語のうち、Mozc の辞書に無い活用しない日本語の語 (選び方は `make-meltype-dictionary.py` の先頭) は、Mozc の辞書に足した Mozc のデータ `mozc.data` に入れて `mozc_server` の隣に置きます。
Core は `mozc_server` につないだら、Mozc の命令 `SEND_ENGINE_RELOAD_REQUEST` で `mozc.data` を読ませます (`MozcServer.LoadData`)。
`mozc_server` は語を空にしてビルドし、`mozc.data` は Mozc のデータのターゲット (`//data_manager/oss:mozc_dataset_for_oss`) だけをビルドするので、語の辞書を変えても `mozc_server` は変わりません。
`mozc.data` は、同じ Mozc (`MOZC_COMMIT`)・同じ Mozc-UT の辞書から作った `mozc_server` でしか読めません。

Mozc のユーザー辞書は、語が 100 語ほど増えるとほかの語が効かなくなるので (#3047)、活用する語と Zenzai の誤変換を直す語だけを渡します (`UserDictionary.cs`)。

## パッチ

`mozc.patch` は、利用者が別に入れた Mozc (OSS 版) とプロファイル・IPC を共有しないためのものです。変換の手順は Core (`src/Meltype.Core/Conversion/Engines/MozcServer.cs`) が Mozc の命令で組み立て、パッチには入れません。

| 箇所 | 消すとどうなるか | パッチを使わない方法 |
| --- | --- | --- |
| `base/system_util.cc`: プロファイルの場所を環境変数 `MELTYPE_MOZC_PROFILE` で受け取る | Windows のプロファイルは `%LOCALAPPDATA%` 系の `Mozc` に固定で、利用者の Mozc の `user_dictionary.db` を Meltype の語で上書きする | Linux は `HOME`・`XDG_CONFIG_HOME`、macOS は `CFFIXED_USER_HOME` (確かめていない) で分けられる。Windows には無い |
| `ipc/ipc_path_manager.cc`: Windows の IPC のキーにプロファイルの場所を混ぜる | Windows のキーは利用者の SID だけから作られ、名前付きパイプの名前が利用者の Mozc と同じになる | 無い |
| `ipc/*`: macOS も Unix ソケット (`unix_ipc.cc`) で IPC する | macOS の Mozc は launchd に登録した Mach port (名前は `org.mozc.inputmethod.Japanese.Converter.session` に固定) を使う | launchd に `MachServices` を登録し、Core から Mach の IPC (`mach_msg`) を呼ぶ |

Google 日本語入力は名前 (`googlejapaneseinput.`・`com.google…`) が違うので、パッチが無くても共有しません。
`mozc_server` は root で起動すると断ります (`base/run_level.cc`)。root で動かした Meltype は、漢字に変換しません。

## ビルド

必要なもの: Visual Studio 2022 (C++ によるデスクトップ開発、Windows 11 SDK、C++ ATL)、Python 3.12 以降、[Bazelisk](https://github.com/bazelbuild/bazelisk)、Git。

```powershell
.\native\mozc\Build-Mozc.ps1 -Python python -Bazelisk C:\tools\bazelisk.exe
```

初回は Mozc の依存関係 (LLVM など約 1 GB) を取得します。
GitHub Actions では `.github/workflows/windows.yml` の `mozc` ジョブが同じスクリプトでビルドし、`package` ジョブが同梱します。

Linux・macOS では `native/mozc/build-mozc.sh` でビルドします (macOS は Xcode が要る。`mac.yml` の Mac 版のビルドも同じスクリプト)。GitHub Releases の依存ファイルは Bazel の公式ミラー (`mirror.bazel.build`) を先に試し、なければ元の URL から取得します。取得した内容は、依存関係の定義にあるハッシュで Bazel が検証します。

Meltype は Mozc に学習させません。Mozc のユーザーデータの場所 (OS ごとの Meltype データフォルダーの `mozc/`) から、Meltype は起動のたびに学習データ (`boundary.db`・`segment.db`) だけを消します。データフォルダーの場所は [共通の使い方](../../docs/USAGE.md#データと学習) を参照してください。

Meltype は、Mozc の設定を操作する候補 (`COMMAND_CANDIDATE`) を変換結果から除外します。「シークレットモードをオン」などは入力する文字ではなく、Meltype ではその操作も実行しないためです。

## Mozc-UT の辞書を使う (任意)

[Mozc-UT](https://github.com/utuhiro78/merge-ut-dictionaries) の辞書 (`mozcdic-ut.txt`) を、変換の候補に足せます。
名前・地名・Wikipedia の語などが候補に出るようになります。**既定では統合しません**。何も指定しなければ、Mozc の辞書だけの `mozc_server` を作ります。

統合するときは、環境変数 `MELTYPE_UT_DICTIONARY` に辞書のファイルを指定して、いつものビルドを実行します。
Windows・Linux・macOS で同じ環境変数です。

```bash
# Linux
MELTYPE_UT_DICTIONARY=~/mozcdic-ut.txt native/mozc/build-mozc.sh
```

```powershell
# Windows
$env:MELTYPE_UT_DICTIONARY = 'C:\path\to\mozcdic-ut.txt'
.\native\mozc\Build-Mozc.ps1 -Python python -Bazelisk C:\tools\bazelisk.exe
```

`windows.yml` の `mozc` ジョブも同じスクリプトなので、CI で作るときも `env:` に `MELTYPE_UT_DICTIONARY` を置けば同じように統合できます。

- **辞書の入手方法・ライセンス・性能への影響・うまくいかないとき**: [../../docs/dev/MOZC-UT.md](../../docs/dev/MOZC-UT.md)
  (English: [../../docs/dev/MOZC-UT.en.md](../../docs/dev/MOZC-UT.en.md))
- 何を統合したかは `bin/MOZC-UT.json` に残ります (辞書と Mozc のハッシュ・品詞 ID の対応・除外した件数)。
- **標準の Mozc に戻すとき**は、`MELTYPE_UT_DICTIONARY` を指定せずにビルドし直します。Mozc-UT の語は Mozc の辞書とは別の `dictionary_ut.txt` に入れ、指定しないビルドではこのファイルを空にするので、語は残りません。Mozc の辞書 (`dictionary00.txt` など) は書き換えません。
- 統合するのは Mozc の辞書のテキストだけで、Meltype の変換エンジン (C#) は変えていません。`mozc_server` を差し替えるだけで候補が変わります。
