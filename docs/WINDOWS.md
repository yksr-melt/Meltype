<p align="center">
  <img src="images/logo.png" alt="Meltype" width="360">
</p>

<a name="meltype-for-windows"></a>

# Meltype for Windows

<p align="center"><b>雪解けのように、半角/全角の壁を溶かす日本語入力。</b></p>

<p align="center">
  <a href="https://github.com/meltype/Meltype/releases/latest"><img src="https://img.shields.io/github/v/release/meltype/Meltype?color=5ec4f0" alt="release"></a>
  <img src="https://img.shields.io/badge/Windows-10%20%2F%2011%20(64bit)-5ec4f0?logo=windows&logoColor=white" alt="Windows 10 / 11">
  <img src="https://img.shields.io/badge/.NET-同梱-ff8ab4" alt=".NET は同梱">
</p>

<p align="center">
  <a href="https://github.com/meltype/Meltype/releases/latest"><b>ダウンロード</b></a>
  &nbsp;·&nbsp;
  <a href="USAGE.md">使い方</a>
  &nbsp;·&nbsp;
  <a href="../README.md">トップの README</a>
  &nbsp;·&nbsp;
  <a href="https://github.com/meltype/Meltype/issues/new/choose">不具合の報告・提案</a>
</p>

<p align="center">
  <a href="WINDOWS.md"><img src="images/cards/os-windows.svg" alt="Windows" width="30%"></a>
  <a href="MACOS.md"><img src="images/cards/os-mac.svg" alt="Mac" width="30%"></a>
  <a href="LINUX.md"><img src="images/cards/os-linux.svg" alt="Linux" width="30%"></a>
</p>

Windows 版のインストール・設定・困ったときの説明です。キー操作と、どの OS でも共通の機能は [USAGE.md](USAGE.md) にあります。

<a name="動く環境"></a>

## 動く環境

- Windows 10 / 11 (64bit)。ARM64 は Windows 11

.NET は同梱しているので、別にインストールする必要はありません。

<a name="インストール"></a>

## インストール

1. [Releases](https://github.com/meltype/Meltype/releases/latest) から `Meltype-<version>-setup.exe` をダウンロード
2. 開いて、案内どおりに進める
3. タスクトレイ (「^」の中のこともあります) に Meltype のアイコンが出たら準備完了！ Windows の起動時にも自動で起動します

設定・辞書は、タスクトレイの Meltype のアイコンをクリックするか、スタートメニューの「Meltype」で開きます。終了したあとにもう一度使うときも、スタートメニューの「Meltype」を開きます。

新しい版は自動で入ります。

- 「Windows によって PC が保護されました」と出たら、公式リリースから取得したことを確認し、「詳細情報」で発行元・ファイル名を確かめてから実行します。SmartScreen の表示は署名の有無だけでは決まりません。署名の扱いは [コード署名](CODE-SIGNING.md) にあります
- インストールせずに使うときは、ポータブル版 `Meltype-<version>-windows-portable.zip` をフォルダーごと展開して `Meltype.exe` を実行します。設定と学習データは `Meltype.exe` の隣の `data` に入ります。Meltype IME・自動起動・自動更新は使えず、Meltype キーボードで動きます
- 「Meltype を終了できませんでした」と出たら、「Meltype」の最初のページの「Meltype を終了」を押してから、もう一度インストールしてください

<a name="meltype-ime"></a>

### Meltype IME

インストールの途中で、Meltype IME を Windows に登録するための管理者権限の確認が出ます。
「はい」を選ぶと [Meltype IME](#動作モード) で、「いいえ」を選ぶと Meltype キーボードで動きます。あとから登録するときは、「Meltype」の最初のページの「動作モード」で Meltype IME を選びます (もう Meltype IME になっていたら、Meltype キーボードにしてから選び直します)。

Meltype IME を登録していると、新しい版の Meltype IME が変わっているときだけ、更新の途中でも管理者権限の確認が出ます。「いいえ」を選ぶと、Meltype を更新せずに前の版のまま使い、次に Windows にサインインしたときにもう一度聞きます。

<a name="ウイルスを検出しましたと出たとき"></a>

### 「ウイルスを検出しました」と出たとき

SmartScreen の警告とは別のものです。誤検知のこともありますが、検出名だけでは見分けられません。

1. Windows セキュリティ →「ウイルスと脅威の防止」→「保護の更新」で定義を新しくする
2. 公式のリリースからダウンロードし直して、もう一度検査する
3. それでも検出されるときは、保護を切ったりフォルダーを除外したりせずに、「保護の履歴」で検出名を確かめて [Issues](https://github.com/meltype/Meltype/issues) で教えてください (個人名・パス・ダウンロード URL の一時トークンは隠してください)

ダウンロードしたファイルがリリースの配布物と一致するかは、リリースのページにある SHA-256 と比べて確かめられます。PowerShell なら `Get-FileHash .\Meltype-<version>-setup.exe` です。

<a name="動作モード"></a>

## 動作モード

「Meltype」の最初のページの「動作モード」で、次の 2 つから選びます。判定・変換・キー操作はどちらも同じです。

| モード | 動き |
| --- | --- |
| **Meltype IME** (既定) | Windows の IME として、打った文字が入力欄にそのまま下線付きで入る。変換の候補は入力位置の下に一覧で出る |
| **Meltype キーボード** (Meltype IME を入れていないときの既定) | 変換ボックスで入力する (既定は入力位置に重ねる)。確定した文字を入力欄に送る |

<a name="meltype-ime-で入力する"></a>

### Meltype IME で入力する

- 入れると、既定の入力方式が Meltype になります (自分で既定を決めていたときは変えません)。Microsoft IME など、ほかの IME との切り替えは <kbd>Win</kbd> + <kbd>Space</kbd> です
- 日本語の入力方式が 2 つになるので、<kbd>Ctrl</kbd> + <kbd>Shift</kbd> でも入力方式が切り替わります。ゲームなどで困るときは、「設定」→「時刻と言語」→「入力」→「キーボードの詳細設定」→「入力言語のホット キー」→「キー シーケンスの変更」で、「キーボード レイアウトの切り替え」を「割り当てなし」にしてください
- 打っている途中は点線、変換した文節は細い線、選んでいる文節は太い線の下線が付きます
- 設定「カッコを打ったら中にカーソルを移動」が ON のとき、`「」`・`（）`・`()`・`“”`・`''` などの空の括弧・引用符を <kbd>Enter</kbd> で確定すると、改行せず括弧の中へ移ります。Windows Terminal ではこの移動は未対応です
- <kbd>Win</kbd> + <kbd>X</kbd> のメニューでは、文字のアクセスキーと <kbd>Space</kbd> による項目の選択を使えます。<kbd>Space</kbd> を入力モードの切り替えに設定していても、メニューの操作を優先します
- Chrome など一部の入力欄では、空の括弧を <kbd>Space</kbd> で変換し、続けて文字を打って括弧を確定すると、次の文字は閉じ括弧の後ろに入ります。括弧の中に入力するには、先に <kbd>Enter</kbd> で括弧を確定します
- 入力・変換中の <kbd>Ctrl</kbd> + <kbd>Enter</kbd> は文字を確定します。チャットなどで送信に使う場合は、確定した後でもう一度押します
- <kbd>半角/全角</kbd> か <kbd>Alt</kbd> + <kbd>&#96;</kbd> で日本語 ⇔ 英数です (設定の「入力モード切り替えキー」で変えられます)。タスクバーの「あ」「A」をクリックしても切り替わり、右クリックすると「Meltype」が開きます
- タスクトレイの Meltype が動いていない・一時停止中・動作モードが Meltype IME でないときは、Meltype IME を選んでいても英字がそのまま入ります
- 管理者として動いているアプリ・サインインや UAC の画面・パスワードの入力欄・アプリ別設定で OFF にしたアプリでは何もしません (英字がそのまま入ります)
- ブラウザーなどが学習を止めるよう知らせた入力欄では、日本語変換を使えて、入力は学習しません
- ゲーム (Steam などのゲームのフォルダーにあるアプリと、Unity・Unreal Engine・SDL・GLFW で作ったアプリ。Minecraft も含む) では英数で始め、英数ではキーを横取りしないので、操作のキーはそのままゲームに届きます。チャットでは <kbd>半角/全角</kbd> で日本語にできます。<kbd>Enter</kbd> で確定するか <kbd>Esc</kbd> で取り消すと英数に戻るので、チャットを閉じたあとも操作のキーはゲームに届きます
- IME の登録は PC 全体です。同じ PC のほかのユーザーも Meltype を使っているときにアンインストールすると、そのユーザーの Meltype IME も使えなくなります (そのユーザーが「Meltype」の「動作モード」で Meltype IME を選び直せば戻ります)

<a name="今のモード-日本語--英数-の見分け方"></a>

### 今のモード (日本語 / 英数) の見分け方

Meltype IME では、タスクバーの「あ」「A」が今のモードです。設定の「入力モードをカーソルの近くに表示」で、切り替えたとき (と入力欄に入ったとき) にカーソルの近くにも出せます。入力欄に入ったときは、入力位置が分かる欄でだけ出します。

既定では、英数に切り替えた後はそのまま英数で入力できます。英数状態でローマ字から日本語に自動で戻すには、設定の「判定」で「英数状態でもローマ字を検知」を ON にします。以前から ON の場合は、英数を維持したいときにこの設定を OFF にしてください。

Meltype キーボードのときは、タスクバーの IME の表示は常に「A」になります (故障ではありません)。Meltype が Windows の IME を OFF にして、代わりに入力を受け持っているためです。入力欄に入ったときと <kbd>半角/全角</kbd> を押したとき、カーソルの近くに「あ」(日本語) か「A」(英数) が 1.2 秒出ます。設定の「入力モードをカーソルの近くに表示」で出さないか <kbd>半角/全角</kbd> を押したときだけにできます。

タスクバーの「A」が紛らわしいときは、Windows の設定で入力インジケーターを非表示にできます (Windows 10: 設定 → 個人用設定 → タスクバー → システム アイコンのオン/オフ →「入力インジケーター」)。

キーボードの ImeOn (Lang1) キーで日本語、ImeOff (Lang2) キーで英数にできます。

<a name="ほかの-ime-と併用するとき"></a>

### ほかの IME と併用するとき

Meltype IME では、<kbd>Win</kbd> + <kbd>Space</kbd> でほかの IME に切り替えます。

Meltype キーボードのときは、Windows の IME (Microsoft IME・Google 日本語入力など) を自動で OFF にします。ほかの IME を使いたいときは、<kbd>Ctrl</kbd> + <kbd>半角/全角</kbd> で Meltype を一時停止してください。

<a name="アプリの種類-コードエディターターミナル"></a>

## アプリの種類 (コードエディター・ターミナル)

アプリ別設定の「種類」を **コード** にしたアプリ (既定で VS Code・Cursor・Visual Studio・JetBrains の IDE・Sublime Text・Notepad++・Windows Terminal・PowerShell・コマンドプロンプトなど) では、基本は英数のまま通し、日本語を書く場所だけ判定します。Meltype IME でも Meltype キーボードでも同じです。

Notepad++ で Meltype キーボードがキャレットの直前の文字を読めないときは、キャレットを移したあとに打った文字で判定します。たとえば `//` から続けて打つとコメントとして判定できます。既存のコメントや文字列の途中にキャレットを移した場合は英数のままになることがあるので、<kbd>半角/全角</kbd> を押して日本語を入力してください。

**VSCodeVim で挿入モードを抜けたときに英数にする**

Meltype IME を選び、VS Code の `settings.json` に次の項目を追加します。`C:/Tools/Meltype.exe` は実際の Meltype.exe の場所に置き換えてください。Meltype キーボードには使えません。

```json
{
  "vim.autoSwitchInputMethod.enable": true,
  "vim.autoSwitchInputMethod.defaultIM": "off",
  "vim.autoSwitchInputMethod.obtainIMCmd": "\"C:/Tools/Meltype.exe\" --ime",
  "vim.autoSwitchInputMethod.switchIMCmd": "\"C:/Tools/Meltype.exe\" --ime {im}"
}
```

[VSCodeVim の入力方式の自動切り替え](https://github.com/VSCodeVim/Vim#input-method) が挿入モードを出るときに IME の状態を記録し、英数にします。挿入モードに戻ると直前の状態を復元します。`--ime` は手前の入力欄で選択中の日本語 IME の開閉を読み、`--ime on` と `--ime off` はその IME を開閉します。

どこで日本語を判定するか、コメントの記号の設定、コードの行で日本語を打つ方法は、[共通の使い方](USAGE.md#コードエディターとターミナル) にあります。

<a name="変換ボックス"></a>

## 変換ボックス

Meltype キーボードで入力するときの変換ボックスの設定と、変換ボックスが出ないときの対処です。

<a name="変換ボックスの見た目と位置"></a>

### 変換ボックスの見た目と位置

「Meltype」の「表示」で変えられます。

| 設定 | 選べるもの |
|---|---|
| 変換ボックスの位置 | **入力位置に重ねる** (既定) / **カーソルの下** / **カーソルの上** |
| 変換ボックスの文字の大きさ | 自動 (入力欄に合わせる、既定) / 小 / 中 / 大 / 特大 / 最大 |
| 変換ボックスのフォント | この PC にあるフォント (既定は Yu Gothic UI) |
| 変換ボックスの色 | **ダーク** (既定) / **ライト** / **Windows の設定に合わせる** |
| 変換ボックスの不透明度 | 100% (既定) / 90% / 80% / 70% |

- 候補の一覧が入力欄や下の行を隠すときは、「変換ボックスの位置」を **カーソルの上** にしてください
- 文字の下に小さく出る打ったキーは「打ったキーを表示」で、漢字にする前の形に変えたり消したりできます

<a name="変換ボックスが出ない場面"></a>

### 変換ボックスが出ない場面

- 文字入力欄以外 (Gmail の `j`/`k` のようなショートカット、エクスプローラー、ゲーム)
- パスワード欄
- 管理者権限のアプリ、アプリ別設定で OFF にしたアプリ (既定でリモートデスクトップと VM は OFF)
- ほかのソフトが送ったキー (Windows のタッチキーボード、AnyDesk・VNC などの遠隔操作、ULE4JIS などキー配列を変えるソフト)。設定「ほかのソフトが送ったキーも処理する」を ON にすると処理します。Meltype より整合性レベルの低いソフトが送ったキーは、この設定にかかわらず変換せずに通します。ULE4JIS は Meltype より後に起動してください

出ない理由は「Meltype」の「打鍵数・ログ」→「ログ」に「フォーカス → 入力欄ではない: …」のように残ります (設定「ファイルにログを書く」が ON のとき)。

<a name="文字を打つ所なのに変換ボックスが出ないアプリ"></a>

### 文字を打つ所なのに変換ボックスが出ないアプリ

画面をすべて自分で描くアプリ (Premiere Pro など) では、文字を打つ所でも変換ボックスが出ないことがあります。ログに「フォーカス → 入力欄ではない: …」と出ていたら、次のどちらかで打てます。

- 設定の「動作する場面」→「アプリ別設定」にプロセス名 (例: `Adobe Premiere Pro.exe`) の行を足し (「実行中のアプリから追加…」でも足せます)、「入力欄とみなす」を ON にする。そのアプリでは `V` `C` のような 1 文字のショートカットも変換ボックスに入るので、ショートカットを使うときは <kbd>Ctrl</kbd> + <kbd>半角/全角</kbd> で一時停止してください
- アプリ別設定でそのアプリを OFF にして、Windows の IME で打つ

<a name="日本語キーボードのときだけ動作させる"></a>

## 日本語キーボードのときだけ動作させる

設定の「動作する場面」→「入力言語が日本語のときだけ」を ON にすると、前面の入力欄で日本語のキーボード / IME が選ばれているときだけ動作します (既定は OFF)。
<kbd>Win</kbd> + <kbd>Space</kbd> などで韓国語・英語などに切り替えると Meltype は止まり、日本語に戻すと再開します。判定するのは Windows の入力言語で、物理キーボードの JIS / US 配列ではありません。

<a name="貼り付けで入力するアプリ"></a>

## 貼り付けで入力するアプリ

Meltype キーボードで、確定した文字を 1 文字ずつ送ると取り違えるアプリ (DaVinci Resolve で「あいうえお」→「あああああ」) では、クリップボードを使って貼り付けで入れます。元のクリップボードの中身は、貼り付け後に戻します。

- Qt のアプリ (LINE・OBS Studio・Telegram Desktop・DaVinci Resolve など) は自動で貼り付けになります
- ほかのアプリは、設定の「動作する場面」→「アプリ別設定」で「確定した文字の入れ方」を「貼り付け」にします
- 貼り付けにしたくないアプリは、「確定した文字の入れ方」を「1 文字ずつ送る」にします

<a name="zenzai-ニューラルかな漢字変換"></a>

## Zenzai (ニューラルかな漢字変換)

[Zenzai](https://github.com/ensan-hcl/azooKey) (azooKey の zenz モデル) で、前の文脈を見てかな漢字変換します。**既定で ON** で、llama.cpp の `llama-server.exe` (CPU 版) とモデル [zenz-v3.2-small](https://huggingface.co/Miwa-Keita/zenz-v3.2-small-gguf) (Apache-2.0) を Meltype に同梱しています (`app\zenzai\`)。

- Meltype が llama-server を 127.0.0.1 で起動します。使えないときは、Mozc で変換します
- Zenzai の答えを出しているときは、変換ボックスの下の説明の行の頭に「Zenzai」と出ます。候補の一覧では、Zenzai の答えの候補の右に「Zenzai」と出ます。Zenzai の状態はトレイのアイコンにマウスを乗せると出ます
- CPU の負荷が気になるときは、設定の「Zenzai を使う」を OFF にしてください
- 自分で用意した llama-server や zenz v3 系のモデルを使うときは、設定の「変換」→「Zenzai の詳しい設定」の「Zenzai: llama-server の場所」「Zenzai: モデル (GGUF) の場所」に書きます (空なら同梱のもの)

<a name="タスクトレイと設定"></a>

## タスクトレイと設定

候補の文字が小さく見えるときは、「表示」→「変換ボックスの文字の大きさ」で「大」「特大」「最大」を選べます。「変換ボックスのフォント」も変更できます。どちらも Meltype IME と Meltype キーボードの候補に反映されます。

- <kbd>Ctrl</kbd> + <kbd>半角/全角</kbd>、または <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>F12</kbd> で一時停止 / 再開します (<kbd>F12</kbd> がほかのアプリと重なっていたら <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>F11</kbd> → <kbd>Ctrl</kbd> + <kbd>Shift</kbd> + <kbd>Alt</kbd> + <kbd>A</kbd> → <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>Pause</kbd> の順に使います)
- アイコンをクリック (左右どちらでも) すると「Meltype」が開きます。スタートメニューの「Meltype」でも開けます ([アイコンの位置](USAGE.md#設定の開き方) を図で確認できます)
- 選択した語をユーザー辞書に登録するキーは、設定の「キー操作」→「ユーザー辞書に単語を登録」で変更できます。既定は Ctrl+F7 (使用中なら Ctrl+Alt+F7) です。ゲームなどでキーを使うときは、欄を空にして Enter を押すと無効になります。
- 一時停止 / 再開・終了・設定・ユーザー辞書・定型文・学習データ・バックアップ・プロファイル・更新・報告・アンインストールは、「Meltype」で扱います。「Meltype」を開いている間は、入力の処理をする Meltype も動いています。「Meltype」の最初のページの「Meltype を終了」で両方とも閉じ、もう一度使うときはスタートメニューの「Meltype」を開きます
- 「Meltype」の「打鍵数・ログ」→「ログ」で、日本語か英語かの判定とその理由を見られます (設定「ファイルにログを書く」が ON のとき)
- **アイコンを押しても「Meltype」が開かないとき**: タスクバーの「あ」「A」と、その横の Meltype のロゴは Windows の入力モードの表示です。「あ」「A」は、クリックすると日本語 ⇔ 英数を切り替え、右クリックすると「Meltype」を開きます (Meltype IME のとき)。「Meltype」が開く Meltype のアイコンは、タスクバーの右の「^」の中に入っていることがあります。それでも出ないときは、Meltype を終了してから `%LOCALAPPDATA%\Meltype` の `config.json` (設定) と `userdict.txt` (ユーザー辞書) を直接編集できます
- **プロファイル**: 仕事用・趣味用など、設定の値をまとめて切り替えられます。「Meltype」の「プロファイル」で作り、切り替えます。「書き出す...」でファイルにして人に渡し、相手は「読み込む...」で足せます。Meltype の ON/OFF・ログ・更新・Zenzai の llama-server とモデルの場所は、プロファイルで変わらず、書き出したファイルにも入りません
- **プレリリース版の自動更新**: 設定の「更新」→「プレリリース版も含める」を ON にすると、正式版の前に公開するプレリリース版 (`1.3.1-pre.4` など) にも更新します。不具合が含まれることがあります
- **リリースノート**: 更新したあとの最初の起動で、その版のリリースノートを一度だけ出します。あとから見るときは、設定の「Meltype」のページの「リリースノート…」から開けます。自動で出すかは、設定の「更新」→「更新後にリリースノートを表示する」か、リリースノートの画面の「今後表示しない」で変えられます

<a name="おかしな動きがあったら"></a>

## おかしな動きがあったら

Meltype を更新した後、前から開いていたアプリで日本語を入力できず、Meltype が再起動を求めているときは、そのアプリに古い Meltype IME の DLL が残っています。通常は自動で入れ替わりますが、入れ替えられない DLL の更新では再起動が必要です。PC を再起動してください (そのアプリを閉じて開き直しても直ります。Meltype が見つけたときは、通知と、打っている所の表示でも知らせます)。

漢字に変換されず、ひらがなのまま確定するときは、Meltype が同梱の Mozc (`app\mozc\mozc_server.exe`) を起動できていません。ログ (「Meltype」の「打鍵数・ログ」→「ログ」) に「Mozc (mozc_server) を起動できません」か「Mozc を使えませんでした」と出ていれば、Meltype を入れ直してください。会社の PC でアプリの実行が制限されているときは、管理者に `mozc_server.exe` の実行を許可してもらってください。

「Meltype」の最初のページの「不具合の報告・提案」から報告できます (Meltype の版と実行環境が入ります)。次の 3 つを書いてもらえると助かります！

1. どのアプリで (メモ帳 / Chrome / Discord など)
2. 何と打って (例: `kyouhagoogle` と打って Enter)
3. どうなったか (例: 「今日はごおｇぇ」になった)

あわせて、設定「ファイルにログを書く」を ON にしてから操作し、「Meltype」の「打鍵数・ログ」→「ログ」→「コピー」で、ログを貼り付けてもらえるとさらに助かります。入力した文字は設定「ログに入力した文字を残す」が ON のときだけ残ります。アプリ名・入力欄の名前なども含まれるので、中身を確認し、見られて困る部分を消してから送ってください。
Meltype IME の不具合のときは、`%LOCALAPPDATA%\Meltype` に `tip-log` という名前の空のファイルを作ると、`tip.log` に Meltype IME の動きが残ります。「Meltype IME の内部エラー」の通知が出たときは、`tip-log` が無くても、`tip.log` にエラーの場所と内容が残ります。

Chrome・Edge だけで入力方式が Meltype IME に切り替わらないときは、ブラウザーをすべて終了して開き直した後、`tip.log` にそのブラウザーの `Activate` や DLL の読み込みエラーがあるかを確認してください。ESET を使っている環境では、「ツール」→「ログファイル」→「ブラウザーの保護」にも `MeltypeTip.dll`・`MeltypeTipImpl.dll` の読み込み拒否が記録される場合があります。該当する記録があれば報告に添えてください。

Meltype キーボードで、Chrome・Edge などのブラウザーだけ打ったキーと別の文字が入るときは、セキュリティソフトやブラウザーにキーボード入力を保護する機能 (ESET の「キーボード保護」など) があるかを確認してください。その機能が守っているブラウザーでは、Meltype が受け取るキーが打ったキーと違うことがあります。ログに「ほかのソフトが送ったキーを、変換せずにそのままアプリに通しました」と出ているかもあわせて報告に添えてください。そのブラウザーで打つときは、<kbd>Ctrl</kbd> + <kbd>半角/全角</kbd> で Meltype を一時停止するか、アプリ別設定でそのブラウザーを OFF にして、Windows の IME で打てます。

<a name="保存されるデータ"></a>

## 保存されるデータ

設定と学習データは `%LOCALAPPDATA%\Meltype` に保存されます。学習の消し方は [USAGE.md の「データと学習」](USAGE.md#データと学習)、通信については [README の「プライバシー」](../README.md#プライバシー) にあります。

<a name="制限"></a>

## 制限

- カーソルの前後の文字を読めないアプリでは、Meltype が最後に確定した文字列で代用します。Chrome などでは、カーソルの前後を読むために動作が少し重くなることがあります
- 32bit Windows には対応していません

<a name="アンインストール"></a>

## アンインストール

「Meltype」の最初のページの「アンインストール…」を押します。Windows の「設定」→「アプリ」から消すこともできます。

- 最後に Meltype のデータ (設定・学習データ・ユーザー辞書・打鍵数など) もすべて消すかを聞かれます
