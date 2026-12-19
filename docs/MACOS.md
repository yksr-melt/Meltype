<p align="center">
  <img src="images/logo.png" alt="Meltype" width="360">
</p>

<a name="meltype-for-mac"></a>

# Meltype for Mac

<p align="center"><b>雪解けのように、半角/全角の壁を溶かす日本語入力。</b></p>

<p align="center">
  <a href="https://github.com/meltype/Meltype/releases/latest"><img src="https://img.shields.io/github/v/release/meltype/Meltype?color=5ec4f0" alt="release"></a>
  <img src="https://img.shields.io/badge/macOS-14.0%2B-ff8ab4?logo=apple&logoColor=white" alt="macOS 14.0 以降">
</p>

<p align="center">
  <a href="https://github.com/meltype/Meltype/releases/latest"><b>ダウンロード</b></a>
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

Mac 版のインストール・設定・困ったときの説明です。キー操作と、どの OS でも共通の機能は [USAGE.md](USAGE.md) にあります。

<a name="動く環境"></a>

## 動く環境

- macOS 14.0 以降
- 配布している zip と DMG は Apple シリコン (M1 / M2 / M3 / M4 …) の Mac 用です。Intel の Mac では、[ソースからビルド](../mac/README.md#ビルドする)してください (ビルドした CPU 向けのアプリができるので、Apple シリコン版と Intel 版は互換ではありません)

<a name="インストール"></a>

## インストール

Meltype はアプリではなく「入力ソース」(日本語入力) です。`Meltype.app` をダブルクリックしても何も起きません。
ZIP・DMG・Homebrew のどれかで入れます。

インストールの途中で macOS から Meltype の有効化を求められたら「許可」を押してください。自動で切り替わらなかったときは、入力メニューから Meltype を選んでください。
起動エラーが出たときは、入力メニューから ABC または標準の日本語入力を選んでください。入力メニューに Meltype が出てこないときは、[困ったとき](#困ったとき)を見てください。

### ZIP で入れる

1. [Releases](https://github.com/meltype/Meltype/releases/latest) から `Meltype-<version>-mac.zip` をダウンロードして、**zip 全体を**展開する
2. 「Install Meltype.command」をダブルクリック
   - 「開発元が未確認のため開けません」と出たら、右クリック (control + クリック) →「開く」→「開く」
   - macOS 15 以降は、一度ダブルクリックしてから、システム設定 → プライバシーとセキュリティ → 下のほうの「このまま開く」を押す
   - それでも開けないときは、「ターミナル」で `bash ~/Downloads/Meltype-mac/install.sh` を実行する
3. インストーラーが Meltype を登録・起動します。初回は同梱の補助ツールで Meltype の選択を試み、配布 ZIP の更新時は更新前の入力ソースへ戻します

配布 ZIP からの更新も同じ手順です。`Meltype.app` を先に削除したり、手で上書きしたりせず、新しい ZIP 全体を展開してインストーラーを実行してください。ソースビルドからの更新も、外側のアプリを残して内容を交換します。更新時は入力メニューを再起動せず、更新前の入力ソースへ戻します。

### DMG で入れる

1. [Releases](https://github.com/meltype/Meltype/releases/latest) から `Meltype-<version>-mac.dmg` をダウンロードして開く
2. 中の「Install Meltype」をダブルクリック
   - 「“Install Meltype.app” は開いていません」と出たら「完了」を押し、システム設定 → プライバシーとセキュリティ → 下のほうの「このまま開く」を押して、パスワードなどで認証する
3. 「インストール」を押す。途中で「"Meltype" が "Meltype" を有効にすることを許可しますか?」と出たら「許可」を押す
4. 完了画面が出たら、入力メニューが Meltype になっていることを確かめて「取り出して閉じる」を押す (DMG も取り出されます)

DMG からの更新も同じ手順です。更新では許可の確認は出ず、更新前の入力ソースへ戻します。

### Homebrew で入れる

最初に tap を追加してからインストールします。以後は `brew upgrade --cask meltype` で更新できます。

```bash
brew tap meltype/Meltype https://github.com/meltype/Meltype.git
brew install --cask meltype/Meltype/meltype
```

更新後に入力メニューから Meltype が消えたときは、[困ったとき](#困ったとき)の「設定にはあるのに入力メニューに出ない」の手順で、入力ソースに追加し直してください。

<a name="更新"></a>

## 更新

「Meltype」の設定の「更新」→「今すぐ更新を確認」で、新しい版が出ているか確かめられます。新しい版は、入れたときと同じ方法で入れます。

| 入れ方 | 更新のしかた |
| --- | --- |
| ZIP・DMG | [Releases](https://github.com/meltype/Meltype/releases/latest) から新しい ZIP・DMG をダウンロードして、入れたときと同じ手順でインストールする |
| Homebrew | `brew upgrade --cask meltype` |

<a name="使い方"></a>

## 使い方

入力メニューの「日本語・英語の自動判定」で使います。JIS キーボードの <kbd>英数</kbd> / <kbd>かな</kbd> で、英数 (直接入力) / 日本語に切り替えます。

変換の候補と入力中の案内は、入力位置の近くに表示します。候補はキー操作やクリックで選べます。

設定・ユーザー辞書・定型文・学習データは、Launchpad の「Meltype」(入力メニューの「Meltype の設定…」でも開けます) で変えます。ファイルは `~/Library/Application Support/Meltype` にあります (入力メニューの「Meltype のデータフォルダを開く」)。Meltype を初めて起動したときは、使い方を出します (「Meltype」の最初のページの「使い方…」でまた開けます)。更新したあとに Meltype が最初に起動したときは、その版のリリースノートを一度だけ出します。あとから見るときは、「Meltype」の最初のページの「リリースノート…」から開けます。自動で出すかは、設定の「更新」→「更新後にリリースノートを表示する」か、リリースノートの画面の「今後表示しない」で変えられます。

かな漢字変換は、同梱の Mozc で行います。Zenzai (llama.cpp の llama-server と zenz-v3.2-small、同梱) で、キャレットの前の文を文脈にして変換します (既定で ON。CPU で計算します)。使わないときは「Meltype」の「Zenzai を使う」を OFF にします。自分の llama-server・モデルは「Zenzai: llama-server の場所」「Zenzai: モデル (GGUF) の場所」で「参照…」からファイルを選ぶか、パスを入力して指定できます (`config.json` では `UseZenzai`・`ZenzaiServerPath`・`ZenzaiModelPath`)。

<a name="入力モードのショートカット"></a>

### 入力モードのショートカット

入力メニューのモード (日本語・英語の自動判定 / 英数の直接入力) は、macOS の「サービス」にキーを割り当てて切り替えられます。最初はキーを割り当てていません。

1. Meltype をインストールした後、いったんログアウトしてログインし直す (サービスの一覧に Meltype の項目が出るようになります)
2. **システム設定 → キーボード → キーボードショートカット → サービス → 一般** を開く
3. 次の項目を有効にして、ショートカット欄をダブルクリックしてキーを割り当てる

| 操作 | サービス名 |
| --- | --- |
| 自動判定 | `Meltype：日本語・英語の自動判定` |
| 英数の直接入力 | `Meltype：英数の直接入力` |
| 日本語 ⇔ 英数 | `Meltype：日本語 ⇔ 英数` |

- Meltype が入力ソースに選ばれている間に使えます。前面のアプリによっては、ショートカットが届かないことや、アプリのショートカットとぶつかることがあります
- 割り当てが反映されないときは、アプリを開き直すか、ログアウトしてログインし直してください
- 切り替えると、入力カーソルの下 (位置が分からないときは画面の中央) に「あ」か「A」を約 1 秒出します。JIS の 英数 / かな キーで切り替えたときも出ます。出すかは設定 `ModeIndicator` で決めます (Windows 版と同じ。入力欄に入ったときも出すには `OnSwitchAndFocus`)
- VS Code・ターミナルなど「コード」のアプリでは、コメント・文字列の外は英数のまま入ります (Windows 版と同じアプリ別設定。既定で主なエディター・ターミナルが入っています。[共通の使い方](USAGE.md#コードエディターとターミナル))

### 空の括弧の中にカーソルを移動

設定「カッコを打ったら中にカーソルを移動」を ON にすると、`「」`・`（）`・`()`・`“”`・`''` などの空の括弧・引用符を確定したときに、カーソルを括弧の中に移せます。
システム設定の「プライバシーとセキュリティ」→「アクセシビリティ」で Meltype を許可してください。一覧に無い場合は「＋」からインストール先の Meltype.app を追加します。許可がない場合や、アプリから確定直後のカーソル位置を読み取れない場合は、括弧だけを確定します。

<a name="ユーザー辞書"></a>

### ユーザー辞書

「Meltype」の「ユーザー辞書」で登録・編集できます。ファイルを直接編集する場合は、Meltype を終了してから、データフォルダ (`~/Library/Application Support/Meltype`) の `userdict.txt` に、1 行に「読み<Tab>単語」(UTF-8、読みはひらがな) で書きます。動詞・形容詞などは「読み<Tab>単語<Tab>品詞」と 3 列目に品詞 (`動詞ラ行五段`・`形容詞` など。Google 日本語入力・Microsoft IME の品詞名も使えます) を書くと、活用した形も変換できます。品詞を書かなければ名詞です。登録した語は Mozc のユーザー辞書に入り、ほかの語の途中の読み (わたしのことがすき の しの) には当てはめません。

macOS の「ユーザ辞書」の語は、次の手順で `userdict.txt` に取り込めます。

1. システム設定 → キーボード →「テキスト置換…」で、使いたい項目を選んで Finder にドラッグする (`ユーザ辞書.plist` ができます)
2. 入力メニューの「macOSのユーザー辞書を取り込む…」で、そのファイルを選ぶ

- 登録済みの語は残し、まったく同じ語は飛ばします。取り込んだ語はすぐに変換に使います
- 空の読みと、タブや改行を含む語は取り込みません

<a name="windows-版との違い"></a>

### Windows 版との違い (今のところ)

- トレイはありません (入力メニューから操作します)

<a name="困ったとき"></a>

## 困ったとき

- **入力ソースに出てこない**: まず入力メニューを見る。無ければ、ターミナルで次を実行する
  ```bash
  ~/Library/Input\ Methods/Meltype.app/Contents/MacOS/MeltypeRegisterInputSource
  ```
  これで戻らなければ、システム設定 → キーボード →（テキスト入力の）入力ソース →「編集…」→「+」→ 日本語 → Meltype で追加する (macOS 27 では、この手順が必要になることがあります)。それでも出てこなければ、ログアウトしてログインし直し、`~/Library/Input Methods/Meltype.app` があるか確かめる。
- **設定にはあるのに入力メニューに出ない**: システム設定 → キーボード →（テキスト入力の）入力ソース →「編集…」で Meltype を選び、「–」で外す。「+」→ 日本語 → Meltype から追加し直して、入力メニューから選ぶ。
- **Meltype がいくつも並ぶ**: ターミナルで次を実行する
  ```bash
  "$HOME/Library/Input Methods/Meltype.app/Contents/MacOS/Meltype" --register-input-source
  ```
  それでも並んだままなら、システム設定 → キーボード → 入力ソース で Meltype を追加し直すか、ログアウトしてログインし直す。
- **入力メニューに「絵文字と記号を表示」「キーボードビューアを表示」「キーボード設定を開く…」の 3 つしか出ない**: 上の `MeltypeRegisterInputSource` を実行するか、ターミナルで `killall TextInputMenuAgent` を実行する。入力ソースが 1 つしか無いときも、この見え方になります
- **動きがおかしい**: ログを見る
  ```bash
  log stream --predicate 'process == "Meltype"' --level debug
  ```
- **止まってしまった**: まず入力メニューで ABC または標準の日本語入力を選び、`pkill -x Meltype` (次にキーを打つと macOS が起動し直します)。zip を展開したフォルダーで次を実行しても再起動できます
  ```bash
  bash ./start-input-method.sh "$HOME/Library/Input Methods/Meltype.app"
  ```
  起動したら、入力メニューから Meltype を選んでください。

不具合は、「Meltype」の最初のページの「不具合の報告・提案」から報告できます (Meltype の版と実行環境が入ります)。どのアプリで・何と打って・どうなったか (できればスクリーンショットも) を教えてください。

設定「ファイルにログを書く」を ON にしてから操作し、「Meltype」の「打鍵数・ログ」→「ログ」→「コピー」で、ログも貼り付けてもらえるとさらに助かります。入力した文字は設定「ログに入力した文字を残す」が ON のときだけ残ります。アプリ名なども含まれるので、中身を確認し、見られて困る部分を消してから送ってください。

### パスワード欄

ロック画面や、Finder・システム設定などから開く macOS の認証ダイアログでは、Meltype が打鍵をそのまま通します。

Chrome でパスワード欄にフォーカスしたまま別のアプリに切り替えると、切り替え先の入力メニューで Meltype を選べなくなります。Chrome に戻り、パスワード欄以外にフォーカスしてから、別のアプリに切り替えてください。

前面の Safari 自身が macOS の Secure Event Input を有効にしている場合は、パスワード欄とみなして打鍵を通します。アクセシビリティで Meltype を許可すると、Safari や AppKit がパスワード欄として通知する欄を見分けられます。判別できない欄では、入力メニューで入力ソースを ABC に変更してから入力してください。

<a name="アンインストール"></a>

## アンインストール

入力ソースから Meltype を外してから、ターミナルで次を実行します。

```bash
launchctl remove io.github.yksr-melt.Meltype.manual
rm -rf ~/Library/Input\ Methods/Meltype.app ~/Applications/Meltype\ Settings.app
# 設定と学習データも消すなら
rm -rf ~/Library/Application\ Support/Meltype
```
