# Meltype IME (TSF) の設計

Windows 版の Meltype を、Windows 正規の IME の仕組み (TSF, Text Services Framework) でも動くようにしたもの。
打った文字が入力欄そのものに下線付きで入り、変換の候補だけを入力位置の下に一覧で出す。
判定・変換のロジック (Meltype.Core) は書き直さず、Mac 版・Linux 版と同じく `ImeHost` を使う。

使い方は [WINDOWS.md](../WINDOWS.md#meltype-ime-で入力する)、セキュリティの考え方は [SECURITY.md](../../SECURITY.md)。

## 全体の形

```mermaid
flowchart TD
    subgraph app["入力先のアプリ"]
        stub["MeltypeTip.dll"]
        impl["MeltypeTipImpl.dll"]
        stub --> impl
    end
    impl <-->|"名前付きパイプ / JSON"| server
    subgraph resident["Meltype.exe"]
        server["TipServer"]
        host["接続ごとの ImeHost"]
        runtime["共有の辞書・学習・エンジン"]
        server --> host
        host --> runtime
    end
```

| 場所 | 中身 |
|---|---|
| `native/tip/` | TSF のテキストサービス。stub (`MeltypeTip.dll`) は C++、impl (`MeltypeTipImpl.dll`) は Rust (`impl/`)。`build.ps1` で x64・ARM64X (`arm64`)・x86 をビルド、`Register-Tip.ps1` で登録 |
| `src/Meltype.Windows/Tip/TipServer.cs` | Meltype.exe の中のパイプのサーバー。DLL が読めない入力欄の事実 (アプリ・ウィンドウのタイトル・UI Automation の要素・ゲームらしさ) を足して `ImeHost` に渡す |
| `src/Meltype.Windows/Keyboard/KeyboardFront.cs` | もう 1 つのフロント (Meltype キーボード)。キーボードフックのキーを同じ `ImeHost` に渡し、確定を SendInput で入れ、変換ボックスを自分の窓に出す |
| `packaging/meltype-ime.ps1`・`packaging/setup-ime.ps1` | IME を登録する / 外す。setup.exe・uninstall.exe (`src/Meltype.Setup`)・Meltype.exe (設定アプリで動作モードを Meltype IME にしたとき) が setup-ime.ps1 を実行する |
| `src/Meltype.Core/Ime/` | フロント (TSF・Meltype キーボード・Mac・IBus・fcitx5・TTY・Android) と本体の境目 (`ImeEvent` / `ImeOutput`)。入力モードとモードを切り替えるキーの意味は `ImeSession` が決める |
| `src/Meltype.Core.Tests/Contract/ImeContractTests.cs` | 境目の契約テスト。判断を持たないフロントで出来事を送り、確定・表示・モード・受け取るキーを確かめる (どの OS でも流れる) |
| `src/Meltype.Windows.DevTools/TipHarness.cs` | `--tip-server` (サーバーだけ動かす)、`--tip-client <打鍵>` (パイプに打鍵を送って応答を出す) |
| `src/Meltype.Windows.DevTools/TipEndToEnd.cs` | `--tip-e2e [画像の保存先]` (登録した DLL を RichEdit の入力欄で動かす。数秒間ウィンドウが前面に出る。Meltype.exe は止めておく。`MELTYPE_E2E_EXTERNAL_SERVER=1` なら常駐している Meltype.exe につなぐ) |

設定「入力モードをカーソルの近くに表示」(`ModeIndicator`。どのフロントも同じ設定) で、明示的に入力モードを切り替えたとき (と入力欄に入ったとき)、入力位置の近くに「あ / A」を表示します。既定 (`Default`) は、Meltype IME では表示しません (`Settings.EffectiveModeIndicator`)。
出すかと表示する時間 (応答の `state.modeIndicatorMs`) は本体が決め、表示は Meltype.exe (`TipServer`) が出します。DLL は、入力モードのキーとタスクバーのボタンの出来事に、入力スレッドの ID と TSF の選択範囲の位置 (`GetTextExt`) を付けます。
位置が分からなければ常駐側でキャレットを探し、それも分からなければマウス位置へ戻します (Terminal の入力欄の左上を入力位置と推測しません)。入力欄に入ったときの表示は、DLL が位置を付けたときだけ出します (常駐側でキャレットを探さず、マウス位置にも出しません)。入力欄でない所 (IME を使わない文書) からも入ったという知らせは来て、そこへ UI Automation と MSAA で問い合わせるとアプリが応答しなくなることがあるためです (#2083)。`FocusInspector` の結果では入力欄か決められません。`FocusInspector` はフォーカスの移動を知らせより遅れて知ることがあり、そのときは直前の欄の結果が残っているためです。表示時に別の入力先へ移っていたら表示しません。
アプリ・Windows による自動的な開閉やパスワード欄への移動だけでは表示されません。

impl を更新した後の確認では、入力先アプリの再起動は要りません (下の「stub と impl」)。stub (`Dll.cpp`・`Stub.cpp`・`Common.cpp`) を変更したときは、入力先アプリのプロセスを再起動します。Windows Terminal は複数ウィンドウでプロセスを共有するため、新しいウィンドウを作るだけでは古い stub が残ることがあります。

自動開閉の検証は次で行えます (`native/tip/impl/tests/input_events/`)。短時間テスト画面が前面に出ます。Windows の実際の TSF コンパートメントと通常欄・パスワード欄を使い、プログラムからの開閉は明示的な切り替え (`ModeToggleRequested`) として送らず、タスクバーのボタンでは 1 回ずつ送ることを確認します。テストのプロセスがテスト専用の名前のパイプのサーバーになり、impl とは実際のパイプでやり取りします。通常の Meltype 本体・設定・学習データには接続しないので、Meltype.exe やインストール済みの Meltype IME を動かしたまま流せます。テストのウィンドウを前面に出せない (ssh のセッションから直接流した) 場合は失敗します。ssh からは、対話型のログオン (`New-ScheduledTaskPrincipal -LogonType Interactive`) のスケジュールされたタスクで流します。

同じテストで、タスクバーと同じクラス名のウィンドウにフォーカスを移し、最初の打鍵から英数字と Space をメニューに通すこと、タスクバーの Edit (アドレス ツールバー) とタスクバーから出た後は通常どおり受け取ることも確かめます。IME を使わない文書 (`GUID_COMPARTMENT_KEYBOARD_DISABLED`) では、受け取るキーに設定した Space も Meltype.exe に送らずにアプリに通すことも確かめます。

```powershell
cd native/tip/impl
cargo test --test input_events -- --ignored --nocapture
```

`--tip-e2e` の制約: Windows は、人のキーボード操作がしばらく無い状態だと、プログラムが送り込んだキー (SendInput) も、TSF のキー処理を直接呼んだキー (ITfKeystrokeMgr) も、IME に渡さない。
このときは TSF の状態がすべて正常なのに、IME のキー処理が呼ばれず、英字のまま入る。人が操作している間に流すと通る。
IME を変えたときは、このテストに加えて、メモ帳などで実際に打って確かめる。

### なぜ DLL に本体を入れないか

TSF の IME は、入力するアプリ全部のプロセスに読み込まれる。本体 (Meltype.Core) を DLL に入れると、アプリごとに辞書を読み込んでメモリを食い、
学習データ・ユーザー辞書を複数のプロセスが同時に書き換えて壊し、Mozc (mozc_server) をアプリのプロセスから起動して管理することになる。
そのため、Google 日本語入力 (Mozc) と同じく、本体は 1 つのプロセス (Meltype.exe) に置き、DLL は薄い殻にして通信する。

### stub と impl

DLL は、COM に登録する stub (`MeltypeTip.dll`) と、TSF の処理を持つ impl (`MeltypeTipImpl.dll`) に分割する。プロセスがロードした DLL はプロセスの終了まで残るので、
stub が impl をロードし、Meltype の更新後は、アプリを再起動せずに impl を差し替える (#1670)。

- stub は、TSF が IME のオブジェクトに QueryInterface して impl の差し替えをまたいで持ち続ける `ITfTextInputProcessorEx`・`ITfDisplayAttributeProvider` を、今の impl の `TextService` に委譲するだけ。
  それ以外のインターフェース (ほかのアプリが設定画面を開くときの `ITfFnConfigure` など) は、stub の QueryInterface が impl の `TextService` のものを返すので、impl に足すだけで stub は変えない。
  下の表のシンクは、impl の `TextService` が TSF に直接 Advise する
- impl は `C:\Program Files\Meltype\tip\<x64|arm64|x86>\impl\<SHA-256>\MeltypeTipImpl.dll` に配置する。フォルダー名は署名前のバイナリの SHA-256。
  SHA-256 をファイル名にすると、Gecko (Firefox・Thunderbird など) がロードを拒否する (ファイル名の `.` より前が 16 桁以上の 16 進数の DLL を拒否する)。
  stub は impl の中身の SHA-256 を照合しない。改竄は置き場所 (Program Files) の ACL で防ぐので、管理者以外が書けるフォルダーに移すなら、中身も照合する。
  stub がロードする impl は、stub と同じフォルダーの `MeltypeTipImpl.dll.sha256` で指定する。Meltype.exe からパイプで指定する形にはしない
  (パイプのサーバーを偽装したプロセスによる、残っている古い impl へのダウングレードを防ぐ)。
  `Register-Tip.ps1` は、stub を登録できてから `MeltypeTipImpl.dll.sha256` を書き換える (stub の登録に失敗して前の stub に戻したときは、前の impl を指したまま)
- impl は要求に自分の SHA-256 (`impl`) を付ける。Meltype.exe は、同梱の `tip\<x64|arm64|x86>\MeltypeTipImpl.dll.sha256` (この PC に登録するもの) と一致しなければ `{"stale":true}` を返す (`TipBuild`)。
  impl は stub のウィンドウに `kStubImplStale` を PostMessage し、stub は `MeltypeTipImpl.dll.sha256` を読み直して、変わっていたら前の impl を `Deactivate` し、
  新しい impl を同じ `ITfThreadMgr`・`TfClientId` で `ActivateEx` する (未確定文字列は、前の impl の `Deactivate` が確定する)。
  差し替わるまでのキーは、Meltype.exe の応答がタイムアウトしたときと同じ扱いになる
- `Register-Tip.ps1` は、登録した Meltype IME を同梱した Meltype の版 (`tip\version.txt`。`Build-Package.ps1` が Meltype.exe の版を書く) を `C:\Program Files\Meltype\tip\version.txt` に置く。
  登録済みの impl が別ビルドのとき、Meltype.exe はこの版を「ばーじょん」の候補に出す (`TipServer.OtherRegisteredVersion`)。
  DLL に版を埋め込まないのは、DLL が同じなら登録し直さない (UAC を出さない) ため (`MeltypeTip.rc`)
- 別ビルドの impl とは通信しないので、パイプのプロトコルに後方互換性は要らない。
  互換性が要るのは stub と impl の ABI (`Globals.h` の `MeltypeTipCreateFn`・`kStubImplStale`) で、変更したら `kStubImplAbi` を上げる。
  stub は impl の `MeltypeTipAbi` が自分の `kStubImplAbi` と一致しなければロードした impl を使わないので、ABI を変更した更新は、アプリを再起動するまでそのアプリに反映されない
- 前の impl は `FreeLibrary` しない (プロセスの終了まで残る)。ファイルは、どのプロセスもロードしていなければ次の登録で削除する
- 差し替えられないアプリ (stub と impl に分割する前の DLL が残っている・古い stub が今の impl をロードできない) は、登録済みの impl が Meltype.exe と同じビルドになってから 3 秒たっても、同じ接続から別ビルドの要求が届くことで検出する。
  分割前の DLL は更新前から開いているアプリすべてに残るので、Meltype.exe は PC の再起動を求める通知を 1 回だけ出す。通知を見逃しても打てない理由が分かるように、そのアプリで打っている間は、入力モードの表示と同じ所にアプリの再起動を求める表示も出す (届いた要求から決めるので、覚えておく状態は持たない)。分割前の DLL には今までの形式で応答しない (後方互換レイヤーを持たない)
- 登録済みの impl が Meltype.exe と別ビルドのときは、Meltype キーボードで動かす (`TipServer.IsUsable`)。setup.exe は Meltype IME を先に登録し、登録できなければ本体を入れ替えない (下の「インストール」) ので、
  更新ではこうならない。残るのは、同じ PC のほかのユーザーが別の版の Meltype IME を登録したときと、Meltype IME を登録したあとに setup.exe がファイルのコピーに失敗して本体を戻したとき。
  動作モードが Meltype IME なら、Meltype.exe が起動のたびに再登録するかを聞く (聞いたことを覚える状態は持たない)
- `tip` フォルダーが無い Meltype.exe (`dotnet run`・テスト・ポータブル版) は、impl を照合しない

プロトコルの版の番号 (`ImeEvent.version`) では照合しない。項目名を変更しても番号が `1` のままで、不一致を検出できていなかった。

## MeltypeTip.dll・MeltypeTipImpl.dll

| インターフェース | やること |
|---|---|
| ITfTextInputProcessorEx | IME として起動・終了 |
| ITfKeyEventSink | キーを受け取り、サーバーに渡して「使ったか」を返す |
| ITfThreadFocusSink | 文書フォーカスが `null` の間に保持した入力を、スレッドのフォーカス喪失で確定する。キーのフォーカス通知が届かない場合も扱う |
| ITfThreadMgrEventSink / ITfTextEditSink | 別の入力欄へ移った・キャレットが変換中の文字の外に出た → 確定する。同じ未確定範囲へ戻る一時的な文書フォーカスの切り替えでは入力を続ける。変換していないときにキャレットが動いた・文字が変わった → `CaretMoved` ですぐ伝える (コードの行か・前の語を確定し直すかは本体がキャレットの前の文字で決め、タスクバーの「あ / A」も応答で合わせる) |
| ITfCompositionSink | アプリの側が変換中の文字を確定したとき (打っている途中で、キャレットがその後ろのままなら、次のキーで変換中に戻して続ける。空のノートに最初の文字を入れたときに、アプリが入力欄を作り直して確定することがあるため) |
| ITfDisplayAttributeProvider | 下線の種類 (打っている途中は点線、変換した文節は細線、選んでいる文節は太線) |
| ITfCompartmentEventSink | 日本語 ⇔ 英数 (IME の ON/OFF)。半角/全角 と、タスクバーの「あ / A」のボタン (ITfLangBarItemButton) のクリックで切り替える。右クリックでは切り替えず、`{"openSettings":true}` で Meltype.exe に「Meltype」を開かせる |
| ITfCandidateListUIElement | 候補の一覧を UI Element として `ITfUIElementMgr` に知らせる (`impl/src/tip/candidates/`)。アプリが自分で描くと答えたら (`BeginUIElement` の show が FALSE) 窓は出さない |

ゲームなど、候補を自分で描くアプリ (UILess) は、スレッドを `TF_TMAE_UIELEMENTENABLEDONLY` で始め、`GUID_TFCAT_TIPCAP_UIELEMENTENABLED` に登録した IME だけを有効にする。
登録していないと、そのアプリでは IME が動かず、打ったキーがそのまま入る。そのため、このカテゴリに登録し、候補の一覧は必ず `ITfUIElementMgr` を通して出す。
アプリが自分で描くときに渡すのは候補の一覧だけで、「もしかして」・打ったキー・案内・候補の意味は出ない。ページの区切りは Meltype が決める (`SetPageIndex` は受け付けない)。

### 入力欄のフォーカスと未確定文字

Excel はセルを選択した状態から文字を打ち始めると、同じ `ITfContext` のまま document manager のフォーカスを一度 `null` にして戻す。
`null` の通知だけで確定すると、最初の子音が残り、`tesuto` が `tえすと` になる。
未確定文字がある間は行き先が決まるまで候補を隠して入力を保持し、復帰先の COM identity と、選択位置が未確定範囲に収まることを確認して続ける。
通知中に同期読み取りができなければ移動とは断定せず、次のキーの編集セッションで再確認する。
選択位置を提供しない欄では、同じコンテキストで入力を続ける。取得失敗や選択が無いことを、範囲外への移動とはみなさない。
アプリが TSF の変換を終了した場合は、既存の `ResumeOrCommit` が文字とキャレットを照合して再開する。

別のコンテキスト・範囲外の選択位置・所有コンテキストの取り外しが分かったら、元の欄で確定する。
別アプリへの移動では、文書フォーカスが残っていれば入力を保持する。`null` の間に保持していた入力だけを、キーまたはスレッドのフォーカス喪失で確定する。
両方の喪失通知が来ても、未確定入力を解決した後は通知を送り直さない。復帰時の `Sync(true)` は既存のキー／文書通知に任せる。
元の欄を同期編集できなければ、次の入力より先に Core へ `CommitRequested` を 1 回だけ送り、確定の文字を旧欄の変換に結び付けて TSF の変換を切り離す。
編集ロックが無いと欄の属性は読めないので送らず、Core は直前の欄の属性 (Private など) で確定する。
旧欄への反映 (確定の文字に置き換えて下線を消す) だけを遅らせ、旧欄が先に同期編集できたら、その編集セッションの冒頭で新しい入力より先に済ませる。
変換ごと遅らせないので、旧欄の編集を待つ間に同じコンテキストへ戻って打った文字を、遅れた確定が巻き込まない。
反映するときは範囲の文字が手放したときのままかを確かめ、アプリが書き換えていた・変換を終えていた・コンテキストを取り外していたら書き込まない。Core には確定を送り直さない。選択位置は設定しない。
背景変換と候補クリックも、実行時に現在のフォーカスと未確定範囲を照合する。
フォーカスが無い間の結果は適用せず、同じ欄へ戻ったときは現在の変換結果を取り直す。

### キーの流れ

1. `OnTestKeyDown`: 変換中ならキーを使う。変換していないときは、最後の応答の `state.capture` が受け取ると言ったキーだけを使う
   (`printableAscii` の文字から `printableAsciiExcept` を除いたもの、`kanaKeys` のキー (文字によらない)、`shortcuts` の入力モードのキー・切り替えキー・Space・Shift+Space)。Ctrl・Alt・Windows キー付き・ほかのソフトが送り込んだ文字 (VK_PACKET) は使わない。
   IME を使わない文書 (ブラウザーの入力欄でない要素など) では、`shortcuts` のキーも使わない (使っても本体に送らずに送り直すだけで、送り直したキーは押したままの扱いになる)
   (変換中なら、その場で確定してからアプリに通す。その場で確定できないアプリでは受け取り、2. で確定してから送り直す)。
   フォーカスが入ったときに受け取れなかった `state` は、その入力欄の最初のキーの前に `StateRequested` で受け取り直す (待つのは 1 回だけ)。
   受け持たない入力欄 (数字・メール欄・アプリ別設定など) のキーを、受け取ってから送り直さずに済むように。
   まだ応答が無い・つながらないときは、日本語入力として文字と入力モードのキーを使う。
   パスワード欄か (入力欄の種類 InputScope) も、ここでキーごとに読み直す (読んだ結果は、続く同じキー・同じ入力欄の `OnKeyDown` で 1 回だけ使う)。
   変換中の文字が前の入力欄に残っていれば、先に確定する
2. `OnKeyDown`: 同期の編集セッションの中で、本体に `KeyPressed` の出来事 (キー・IME の開閉・入力欄の事実) を送り、応答 (`state` と `result`) を受け取る。
   入力欄の事実は、キャレット (変換中なら変換中の文字) の前 4000 文字と後ろ 20 文字、変換中か、入力を覚えないように求める入力欄か。
   変換中なのに本体に入力の続きが無ければ (つなぎ直した)、本体は新しく始めずに受け持たない。DLL は変換中の文字を消さずに確定する。
   応答の `state` は毎回まるごと置き換え (`revision` が古いものは捨てる)、`state.imeOpen` を IME の開閉 (コンパートメント) に入れる
3. `commits` を確定し、`view` を未確定の文字として置く。`removeBefore` のある確定は、キャレットの前のその文字を消して入れ直す (確定し直し)。
   `removeBefore` が入力欄の文字と違えば (アプリが書き換えた・前の文字を読めない) 消さない。1 つの応答の中の確定は、前の確定の後ろに続けて入れる
   (クリックで確定したとき、クリックした所に入らないように)。クリック・別の入力欄で確定するときの `CommitRequested` には `caret.moved` を付け、確定し直さない。
   アプリが変換中の文字を確定したときは `CommittedByApp` を送る (本体は確定を返さない)
   通常のコンテキストでは、`moveCaretBack` のある確定と同じ編集セッションで選択位置を移し、続きも反映する。
   一時コンテキストでは、入力を消費して括弧だけを確定した場合に、非同期の編集セッションで入力先・確定文字・選択位置を確かめ、アプリに左キーを送る。
   修飾キーが押されている場合は、左キーによる選択範囲の変更やショートカットの実行を避けるため送らない。
   後続の確定または未確定文字がある場合は、閉じ括弧を保持するため括弧の末尾に続ける。
   確定に使った Enter は消費し、アプリへ送り直さない。
4. 変換中で候補が 2 つ以上あるか、「もしかして」があれば、候補の一覧を出す
5. 受け取ったあとでサーバーが使わなかったキー (変換中に一時停止した・時間内に応答が無かったときの Enter など) は、確定してから SendInput でアプリに送り直す
   (送り直したキーには印 dwExtraInfo を付けて見分ける)。送り込みを許されていないアプリ (ストアアプリなど) では届かないことがあるので、
   前もって分かるキー (Ctrl・Alt 付き、パスワード欄、IME を使わない文書、本体が受け持たない入力欄) は受け取らずに通す。送り直したキーは、そのあいだに打ったキーより後に届く (まれに順番が入れ替わる)。
   指がキーを押したまま送り直すので、アプリには押したままの繰り返し (repeat) として届き、離したことは本物と送り直しの 2 回届く
6. 時間内に応答が無ければ、変換中の文字を確定し、打った文字はその場で入れる (送り直すと、その間に打った次のキーより後に届いて順番が入れ替わる)

### 何もしない場面

- Meltype.exe より高い権限で動いているアプリ (ふつうは管理者として動いているアプリ)、サインインや UAC の画面 (Meltype.exe の権限より上の入力を扱わない。
  UAC を切っていて、アプリも Meltype.exe も管理者として動く PC では使える)。
  入力モードのキー (半角/全角・US 配列の Alt + `・英数・かな) だけは受け取って、DLL が IME の開閉だけを切り替える (アプリに通すと、PowerShell (PSReadLine) は文字の無いキーを @ として入れる)
- パスワード・暗証番号の入力欄。InputScope は Windows が持つもの (`GetProperty`) とアプリが知らせるもの (`GetAppProperty`) を読む。
  Chromium 系では、アプリが知らせるパスワード属性や `IS_PRIVATE` は、同じ TSF コンテキストで IME が無効な場合にパスワード欄として扱う。
  属性の値があっても中身を読めない場合はキーや周辺文字列を送らない。
  同じ欄が変換中にパスワード欄に変わった場合は、表示済みの変換文字をその欄に確定する。パスワード属性を確認したら Core に `Password` を通知し、以後のキーをアプリに通す。
  パスワード欄や IME が無効な欄では、打鍵に伴うキャレット通知も送らない。
  パスワード欄として捕捉を止めていた場合は、次の入力を始める前に欄の属性を読み直す。
  別のパスワード欄に移った場合は、変換中の文字を元の通常欄で確定する。IME が無効なコンテキストではキーを通す。
  元の欄をすぐに編集できず `Password` の通知が先になる場合は、元の欄に表示済みの文字を残し、編集できるようになった時点で TSF の変換だけを終了する。
  `IS_PRIVATE` のみを受け取った欄では、`Private` を送って学習を抑止し、変換は継続する。
- Meltype.exe が動いていない・一時停止中・動作モードが Meltype IME でない・アプリ別設定で OFF のアプリ (応答の `state.handlesInput` が false)
- タスクバーの XAML メニュー (Win+X など) やボタンにフォーカスしているときの、修飾キー (Shift を含む) なしで入力される英数字・記号 (ASCII の `!` から `~` の範囲) と Space。Space を入力モードのキーに割り当てていても、メニューに通す。
  Win32 のメニューフラグが立たないため、TIP がキーを処理するときに、このスレッドのフォーカスのルート HWND のクラスが `Shell_TrayWnd` / `Shell_SecondaryTrayWnd` かを調べる。打鍵と同時に調べるので、メニューを開いた直後の 1 打目にも間に合う。
  タスクバーで文字を入力する Windows 10 のアドレス ツールバー (`Edit`) は除く。

## 通信

状態は応答ごとに置き換え、確定・表示などの結果はその応答の分だけ適用します。JSON の項目は [ImeProtocol.cs](../../src/Meltype.Core/Ime/ImeProtocol.cs)、外側の要求は [TipServer.cs の TipRequest](../../src/Meltype.Windows/Tip/TipServer.cs) が定義します。

```mermaid
sequenceDiagram
    participant TSF as TSF の DLL
    participant Server as TipServer
    participant Core as ImeHost
    TSF->>Server: KeyPressed と入力欄の事実
    Server->>Core: ImeEvent
    Core-->>Server: ImeOutput
    Server-->>TSF: state と result
    Note over TSF: state を置き換え、確定と表示を適用
    opt 非同期の変換結果が届く
        Server-->>TSF: 別接続の wait に世代を通知
        TSF->>Server: ConversionFinished
        Server->>Core: ImeEvent
        Core-->>Server: 更新された ImeOutput
        Server-->>TSF: state と result
    end
```

- 名前付きパイプ `\\.\pipe\Meltype.Tip.<ユーザーの SID>`。メッセージ単位で、1 メッセージが 1 JSON。
  要求は `{"impl":impl の SHA-256,"thread":入力スレッド,"x":…,"y":…,"event":{ImeEvent}}` (`TipRequest`)。`thread`・`x`・`y` は Meltype.exe が入力モードの表示と、自分の UI スレッドからの要求を見分けるのに使い、本体には渡さない。
  応答は `ImeOutput` (`{"version":…,"state":{…},"result":{…}}`)。別ビルドの impl には `{"stale":true}` (上の「stub と impl」)、パースできない要求には `{"active":false,…}` を返し、DLL はどちらもキーを消費しない
- キャレットの通知 (`CaretMoved`) には、直前にアプリへ通したキー (`caret.passedKey`) を含める。印字文字はキャレット直前の文字が更新された最初の通知にだけ文字コード (`caret.passedChar`) を添える。Esc・Enter などの制御キーは文字の更新がなくてもキー番号を伝える。Core は、英数入力中の語が続くかをその文字で判断する。
- 状態 (`StateRequested`) は、起動したとき・前面に戻ったとき・アプリや Windows が IME を開閉したとき・受け持たない間に設定が変わったとき (`TipServer.NotifySettingsChanged` が前面の入力スレッドに知らせる) に受け取り直す (待つのは最大 100ms)。変換中だけ、背景の変換の結果を別のつながりの `{"wait":世代}` で待つ
- `{"openSettings":true}` (タスクバーの「あ / A」の右クリックと、ほかのアプリが IME を起動せずに設定を開くときの `ITfFnConfigure::Show`) には、「Meltype」を開くのを待たずに `{}` を返す。アプリのプロセスからは設定アプリを起動できない (ストアアプリ) ので、Meltype.exe が起動する。DLL は前面のアプリのプロセスから、パイプの相手の Meltype.exe にだけ `AllowSetForegroundWindow` で前に出す権利を渡す。
  DLL は、応答が `{}` (空のオブジェクト) のときだけ受け付けたとみなし (`parse_accepted`)、`{"stale":true}`・`{"active":false,…}`・応答なしでは `Show` から失敗を返す (呼んだ側が代わりの画面を出せる)。この応答に項目を足すと、設定画面が開いても `Show` は失敗を返すので、変えるときは両方を直す
- impl は、TSF・Windows から呼ばれる入口 (COM のメソッドとウィンドウプロシージャ。`impl/src/tip/guard.rs`) で panic を止め、その呼び出しだけを失敗にして動き続ける (入力先のアプリを落とさない)。panic の場所と内容は、tip-log の設定にかかわらず `tip.log` に書き、`{"panic":"…"}` で Meltype.exe に送る。Meltype.exe はログに書き、アプリごとに 1 回通知を出す
- 1 キーごとに同期で 1 往復。待つのは最大 800ms。応答が無ければ、変換中の文字はそのまま確定し、打った文字はその場で入れる。
  書き込み・読み取りが時間内に終わらなかったら、閉じて、次の要求でつなぎ直す。5 秒以内にまた時間切れになったら、そのあと 3 秒はつながない (応答しない Meltype.exe を、どのアプリでも打鍵のたびに待たないように)。
  1 回の時間切れで 3 秒つながないと、Meltype.exe の画面のスレッドが少しふさがっただけで、その間に打ったキーが打った文字のまま入る。`StateRequested`・`CaretMoved` など、待つ時間の短い要求の時間切れは数えない。
  Meltype.exe を起動し直して前のつながりが切れていたら (書き込みが ERROR_NO_DATA などで失敗する)、つなぎ直して 1 回だけ送り直す
- 入力の本体は、パイプのつながりごとに持つ (つなぎ直した DLL が古い入力の続きを拾わない。ほかのアプリの入力を読めない)
- アクセス権: 本人・SYSTEM・管理者と、ストアアプリ (AppContainer) には読み書きだけ。整合性レベル Low の印を付ける (ストアアプリは Low で動く)
- 最初のパイプは FirstPipeInstance で作り、先に作られていたらサーバーを始めない
- DLL は、つないだ相手が自分と同じユーザーの、整合性レベル Medium 以上のプロセスかを確かめる (Meltype.exe が止まっている間に、権限の低いプログラムが同じ名前のパイプを作って打鍵を受け取るのを防ぐ)。
  相手が自分 (IME を読み込んだアプリ) より低い権限 (整合性レベル) なら、つながない。相手を調べられない (ほかのユーザーのプロセスなど) ときもつながない。
  ただし自分が Low (ストアアプリなど) で相手のプロセスを開けないときは、パイプの所有者が自分と同じユーザーかだけを確かめる (Meltype.exe もパイプの印を Low にしているので、印では見分けられない)
  そのため、UAC が有効な PC で Meltype.exe を管理者として動かすと、ふつうのアプリからはつながらない (Meltype.exe はふつうの権限で動かす)
- つなぎかけて切れたパイプは DisconnectNamedPipe で戻して待ち直す (閉じると、ほかにつながりが無いときに独占と印が外れる)

## 候補の一覧

DLL の中で、Direct2D + DirectWrite で描く (絵文字もカラーで出る)。Windows 11 の Microsoft IME に寄せた見た目:
角丸、Windows のライト / ダークとアクセントの色に合わせる、縦に 1 列で番号 + 候補、選んでいる行は背景を薄く塗って左端にアクセントの縦線、
1 ページ 9 個 (2 ページ以上なら下に「3 / 27」)、「もしかして」は一覧の上、候補で 1.5 秒止まったら意味を右に出す、英訳の候補は右端に「英訳」。
出す位置は、選んでいる文節の左下 (`ITfContextView::GetTextExt`)。画面の下にはみ出すなら上に出す。

## Meltype.exe 側

- 動作モードは `Tsf` (Meltype IME) と `Keyboard` (Meltype キーボード)。どちらのフロントも事実を同じ `ImeHost` に送るだけで、入力の判断は Core がする。
  `MeltypeEngine` はアプリの部分 (設定・キーボードフックの取り込み・Ctrl + 半角/全角 の一時停止・打鍵数) だけを持ち、動作モードが Keyboard のときだけフックのキーを `KeyboardFront` に渡す
- Core が `Password` を受け取ると、そのインスタンスの変換状態・候補・文脈をリセットし、以後のキーを変換や学習に使わずアプリに通す。
  アプリに表示済みの文字の確定は、上記のとおりフロントが扱う。すでに入力の本体がある場合、後続の出来事で `field` が省略されても、最後に通知された `Password` を適用する。
  `Private` の欄で扱った未確定入力は変換でき、通常欄に移った後で確定しても学習しない。
  候補をクリックしたときも、DLL は入力欄の種類を読み直し、`CandidateClicked` の `field` で `Private` の有無を知らせる。
  アプリが確定した打ちかけの文字を再開する場合も、`Private` なら、その欄で読める周辺文字列などと一緒に、再開を保留する前に Core に通知する。
- 左右の Alt の単独押し: キーのシンクには Alt が届かないので、`TipServer.OnKey` が低レベルフックで見て、DLL の入力スレッドのメッセージ用のウィンドウに知らせる。
  DLL は押下を `KeyPressed`、解放を `KeyReleased` で送り、単独押しかは Core が決める。フォーカスのあるウィンドウのスレッドの最後の応答が `capture.altKeys` のときだけ知らせる。
  解放は、単独押しでないとフックで分かるとき以外は 0xE8 のあとに送り直す (Core の答えは待たない)
- 切り替えキーに登録した CapsLock: キーのシンクに届いた時点で OS がロックを切り替えているので、`TipServer.OnCapsLock` が低レベルフックで止め (ロックは切り替わらない)、
  DLL の入力スレッドのメッセージ用のウィンドウに知らせる。フォーカスのあるウィンドウのスレッドの最後の応答の `capture.shortcuts` に、押していた修飾キーとの組み合わせがあるときだけ止める。
  フックは本体の答えを待てないので最後の応答で決める。フォーカスが入ったときの応答より先に押すと、その 1 回はロックが切り替わる
  DLL は `KeyPressed` で送り、Core が使わなければ送り直す (送り直した CapsLock でロックが切り替わる)。押したままの繰り返しと解放は、押下を止めたなら止める。
  DLL のキーのシンクと PreserveKey は CapsLock を受け取らない。管理者として動くアプリには知らせを送れない (UIPI) ので、止めずにふつうの CapsLock として通す
- Meltype IME が登録されていて、このユーザーのキーボードの一覧にも入っていれば、一度だけ自動で Tsf にする。
  そのとき (と動作モードを Meltype IME に変えたとき) は、いま使う入力方式も Meltype IME にする (ITfInputProcessorProfileMgr::ActivateProfile の TF_IPPMF_FORSESSION)
- Meltype.exe 自身の画面 (はじめに・設定など) でも使える。そこでは UI スレッドが DLL の中で応答を待って止まるので、
  UI スレッドからの要求 (要求の `thread` で見分ける) は、UI スレッドに移さずにパイプのスレッドで処理する (UI スレッドは止まっているので、ほかの処理と同時には動かない)
- つながりごとの `ImeHost` は `CompositionService.CreateHost` で作り、辞書・学習データ・変換エンジンを変換ボックスと共有する。すべて UI スレッドで動かす

## インストール

- IME の登録は HKLM に要る (HKCU だけでは ActivateProfile が失敗した) ので、登録するときだけ UAC で管理者権限を求める。本体 (`%LOCALAPPDATA%\Programs\Meltype`) の入れ替えには要らない
- 本体を入れるのは setup.exe (`src/Meltype.Setup`。入れる処理は `src/Meltype.Setup.Core` の `Installer`) だけ。新規インストール・アプリ内の自動更新 (`Updater.Apply` が `/VERYSILENT` で実行)・winget・`Install-Meltype.ps1` が同じ経路を通る。
  1.6.0 以前の Meltype の自動更新は、リリースの `Meltype-<版>-windows.zip` の `install.ps1` を実行するので、その zip にはインストーラーと、それを同じ引数で実行するだけの `install.ps1` を入れる
- setup.exe は、展開した新しい版で、本体を入れ替える前に Meltype IME を登録する。このユーザーが使っている (PC に登録されていて、このユーザーの言語の一覧にある) なら必ず登録し直し、
  UAC を断られたり失敗したりしたら、本体も入れ替えずにインストールを止め、前の版の Meltype.exe を起動し直す (本体だけ新しくすると、別ビルドの impl と通信できない)。
  使っていなければ、ウィザードの「Meltype IME を登録する」を選んだときだけ登録し、断られても本体は入れる。
  登録は PC で 1 つなので、ほかのユーザーが登録しただけの PC で、管理者でないユーザーのインストール・更新を止めないように、「登録済み」でなく「使っている」で分ける。
  止めたインストールは、自動更新が ON なら次のサインインでもう一度試す (断った版を覚えて聞き直さないことはしない)
- ウィザードを出さない実行 (自動更新・`winget upgrade`) では、UAC の前に setup-ime.ps1 (`-Explain`) が Meltype からの確認だと分かる説明を出す。UAC には「Windows PowerShell」と読めない `-EncodedCommand` しか出ないため (#970)
- 未登録の人が後から登録するのは、設定アプリで動作モードを Meltype IME にしたとき (`MeltypeEngine.TsfUnavailable`) と、Meltype IME が無かった版から更新して初めて起動したとき (一度だけ聞く: `TsfOffered`)。
  初めて起動したとき (インストーラーが聞いている)・前に Meltype IME を使っていたとき (`TsfIntroduced`) は聞かない
- 入れ直すたびに UAC を出さないように、stub と impl が同じ (署名する前の中身のハッシュ `MeltypeTip.dll.sha256`・`MeltypeTipImpl.dll.sha256` が同じ) なら登録し直さない。
  登録できてからハッシュを置くので、途中で失敗したら次に入れ直したときに登録し直す。新しい DLL を登録できなければ、前の DLL に戻して登録し直す。
  TIP のキーだけ残り、COM の登録 (`InprocServer32`) か DLL が無いとき (セキュリティソフトが登録を途中で止めたとき) も、DLL が同じでも登録し直す
- 動作モードが Meltype IME なのに、ポータブル版か、登録されていないか (登録を外した・ほかのユーザーがアンインストールした・TIP のキーだけ残り、64 ビットの `InprocServer32` か DLL が無い)、
  このユーザーのキーボードの一覧に無ければ、Meltype キーボードで動かす。起動したとき・config.json を読み直したとき・設定画面で変えたときのどれでも同じ。
  config.json は書き換えない (動かしている動作モードは `MeltypeEngine.Mode`)。Meltype IME を入れ直したら、Meltype.exe を起動し直すか、設定アプリで動作モードを Meltype IME に選び直すと Meltype IME で動く
- 「言語と地域」のキーボードの一覧に Meltype を足す (今のユーザー)。既定の入力方式を自分で決めていなければ、Meltype にする (アンインストールで、Meltype のままなら戻す)
- アンインストールでは、一覧から外し、登録を外して DLL を消す。画面の無いアンインストール (winget uninstall) でも、インストールと同じく UAC の前に説明を出して外す。UAC を断られたら、一覧から外すだけで登録は残す。アプリが使っていて消せない DLL は、次に Windows を起動したときに消す。
  PC 全体の登録を外すスクリプトは Program Files に置いたものだけを使う。無ければこのユーザーの一覧から外すだけで、PC 全体の登録は残す。昇格した処理の結果は終了コードで返し、元のユーザーの TEMP には書かない。
  IME の登録は PC 全体なので、同じ PC のほかのユーザーも Meltype を使っていると、そのユーザーの Meltype IME も使えなくなる

## セキュリティ上の制限

- 同じユーザーの権限で動くほかのプログラムが Meltype.exe より先に同じ名前のパイプを作ると、Meltype IME はそのプログラムにつながり、打鍵とキャレットの前後の文字がそのプログラムに渡り、返ってきた文字が入力欄に入る。同じユーザーの権限で動くプログラムはもともとキーボードの入力を読めるので、それ以上の被害にはならない
- ストアアプリ (自分も Low で、相手のプロセスを調べられない) は、パイプの所有者が同じユーザーかだけを確かめる。同じユーザーの Low のプログラムが先に作ったパイプにはつながってしまう
- ストアアプリは自分で入力の本体を作って変換を頼めるので、変換の候補の順番 (学習した結果)・ユーザー辞書の語・定型文を間接的に知り、学習データに書き込める。ほかのアプリの入力やファイルは読めない
- クリップボードの文字を候補に加えるときは、読み取りの前後に、前面のスレッドのキーボードフォーカスがパイプをつないだプロセスにあることを確かめる (`TipConnection.ClipboardText`)。フォーカスが分からなければ候補に加えない。ストアアプリは Windows の上でも前面でないとクリップボードを読めないので、Meltype.exe が代わりに読むときも同じ条件にする
- 登録のときに管理者として動くスクリプトと DLL は、ユーザーが書き換えられるインストール先から読み、中身を確かめない。同じユーザーの権限で動くプログラムが書き換えていれば、UAC で「はい」を選んだときに書き換えたものが登録される。インストール先にハッシュを置いても、同じプログラムがハッシュも書き換えられるので防げない (インストーラーをユーザーのフォルダーに置く作りに共通の制限)

## アプリが変換開始直後に取り消して応答しなくなるとき

[Sublime Text の報告](https://github.com/meltype/Meltype/issues/1937) では、アプリが `WM_IME_STARTCOMPOSITION` を処理している途中に `OnCompositionTerminated` が呼ばれた。空の文書で [tip.log を有効にして](../WINDOWS.md) 試し、同じプロセス・スレッドの「OnCompositionTerminated 開始」と「OnCompositionTerminated 終了」を対にして見る。入れ子になった場合は内側から対応させる。

- 開始だけなら、下線の解除、入力欄の照会、本体との通信など、終了処理のどこまで進んだかを停止時のスタックと照合する。
- 終了まであれば、Meltype の終了処理は戻っている。アプリが開始メッセージの処理を抜けたか、終了後に届いた `WM_IME_COMPOSITION` をどう処理したかを調べる。

開始と終了だけでは原因を特定できない。ログを共有するときは該当箇所だけを抜き出し、編集中の内容を含み得るダンプは公開しない。

## 未対応・確かめていないこと

- ARM64 の Windows では、64 ビットのアプリ用に ARM64X の DLL (`tip\arm64`。ARM64 と x64 のアプリのどちらにも読み込める) を登録する。
  ARM64 の実機では、まだ広くは確かめていない
- 確かめたのは、RichEdit の入力欄 (`--tip-e2e`)、パイプ (`--tip-client`)、ストアアプリと同じ AppContainer からの接続。
  実際のアプリ (メモ帳・Chrome・VS Code など)、表示スケール 150%、コード署名をしない DLL を読み込まないアプリがあるかは、まだ広くは確かめていない

**自動テストで確かめている範囲** (issue #1215):

| 層 | テスト | CI | 確かめること |
|---|---|---|---|
| 入力の本体 (ImeSession) | `src/Meltype.Core.Tests/Contract/SessionFacadeTests.cs`・`src/Meltype.Core.Tests/Typing/InputRegressionTests.cs` など | Windows・Linux・Mac | 打鍵ごとの確定・表示、予測の候補と Tab、変換中のショートカット、コードの行、英数の自動判定 |
| フロントと本体の境目 (ImeHost の JSON) | `src/Meltype.Core.Tests/Contract/ImeContractTests.cs` | Windows・Linux・Mac | 入力 → 変換 → 確定 → 続けて入力、BackSpace・Esc、確定で変換を終える、キャレットを動かしたら前の確定を直さない、入力欄 (instance) ごとに分ける・閉じる、つなぎ直したフロントの続きを受け持たない、受け持たなくなったときの確定、入力モードのキー、受け取るキー、選んだ文字の再変換、コードの行 |
| TipServer の要求と入力モードの表示 | `src/Meltype.Windows.Tests/TipIndicatorTests.cs` | Windows (`windows.yml` の `test`) | 要求の位置の読み取り、明示的な切り替えで設定が ON のときだけ表示する |
| パイプ | `--tip-client` | 手で流す | 実際のパイプでのやり取り |
| DLL を含めた全体 | `--tip-e2e` | 手で流す (人が操作しているデスクトップが要る) | 登録した DLL で、RichEdit の入力欄に実際に打つ |

- **契約テストが通っても、実際の Windows のデスクトップでキーが届き、正しく打てることは保証しない。** DLL の TSF と OS がキーを IME に配る部分の全体は、Core のテストだけでは確かめられない。TSF のシンクを直接呼ぶ `input_events` が確認する自動開閉・タスクバーのキー通過・未確定入力のフォーカス切り替えと、OS からのキー配送まで含む `--tip-e2e` を分けて扱う (どちらも対話型デスクトップが要る)
- `native/tip/impl/tests/input_events/` は、テストのテキストストアと実際の TSF で未確定範囲を作り、実機で記録した通知順を渡す。先頭文字を保持して続ける場合、アプリが変換を終了した場合、範囲外・別欄・別スレッドへの移動、編集ロック中の離脱 (表示と違う確定の文字を旧欄に入れる・戻ってすぐ打つ・アプリが先に終える)、コンテキストの取り外しを確かめる。パイプの応答と、文書なしの通知時の `GetFocus` の結果を固定し、実際のキー配送や Excel 固有のイベント発生はこのテストに含めない
- Core の契約テストは設定値の変更も確かめる。実ファイルの `config.json` を書き換えて DLL・常駐側・画面へ反映されるところまでの流れは、実機で確認する
- DLL まで含めた実際の打鍵のテスト (`--tip-e2e`) を定期的に流すなら、隔離した対話型の Windows で、任意または定期の実行にする。外部の Pull Request のコードを、個人の PC や権限の強いセルフホストランナーで無条件に動かさない
- 不具合の報告を直したら、Core で確かめられることは Core のテストに、フロントとの境目の受け渡しで起きることは `ImeContractTests` に、操作の順番どおりに足す

## ビルドに要るもの

- .NET 11 SDK
- Visual Studio Build Tools の「C++ によるデスクトップ開発」(MSVC と Windows SDK) と rustup。通常版の `Build-Package.ps1` は x64・ARM64X・x86 の DLL を必ず作り、1 つでも失敗したら止まる。手元の `Install-Meltype.ps1` は、その PC に必要なアーキテクチャを作る。必要なコンポーネントは [DEVELOPMENT.md](DEVELOPMENT.md#windows-でビルドして試す) を参照。ポータブル版は DLL を作らない
