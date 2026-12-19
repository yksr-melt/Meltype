# テキスト入力の開始と終了

アプリがテキスト入力を始めた・終えたことを Meltype がどの事実で知り、入力モードをどうするか。
目標は、テキスト入力が始まったら利用者が切り替えなくても日本語で打て、終わったらキーをそのままアプリに通すこと。
対象は、ゲームのチャット欄・vim の挿入モードのように、同じ入力欄 (ウィンドウ) の中でキーが操作になったり文字になったりする場面。
利用者の説明は [USAGE.md](../USAGE.md)。

## 場面ごとの今の動き

| 場面 | OS・フロントエンド | 開始を知る事実 | 今の動き |
| --- | --- | --- | --- |
| ゲーム | Windows・Meltype キーボード (Unity・Godot など入力コンテキストを外すゲーム) | 入力コンテキストが結び付いたこと (下の「ゲームのチャット欄の判定」) | チャット欄が開くと日本語、閉じると止めて英数 |
| ゲーム | Windows・Meltype キーボード (GLFW など入力コンテキストを外さないゲーム) | なし | ゲームでは止める。チャット欄が開いたことが分からないので、Meltype キーボードではチャットを打てない (Meltype IME を使う) |
| ゲーム | Windows・Meltype IME (Unity・Godot など入力コンテキストを外すゲーム) | 入力コンテキストが外れたのを見たウィンドウで、文書フォーカスが入ったこと (下の「ゲームのチャット欄の判定」) | チャット欄が開くと日本語。Enter・Esc で確定したら英数に戻す。閉じている間はキーが TIP に来ない |
| ゲーム | Windows・Meltype IME (GLFW など入力コンテキストを外さないゲーム) | なし | 英数で始め、利用者が 半角/全角 で日本語にする。Enter・Esc で確定したら英数に戻す |
| ゲーム | Linux・IBus・fcitx5 | IBus の `focus_in`・fcitx5 の有効化 (下の「Linux」の L1〜L3)。ゲームとは分からない。Wine で動く Windows のゲームは届かない (L7) | ゲームと判定しないので、前のモードのまま |
| ゲーム | macOS・InputMethodKit | `activateServer:` (下の「macOS」の M1)。ゲームがテキスト入力を始めたときに届くかは未確認。ゲームとは分からない | ゲームと判定しないので、前のモードのまま |
| ターミナルの vim | すべて | なし | ターミナルなのでコードの行 ([CODE_INPUT.md](CODE_INPUT.md))。英数で通し、利用者が日本語に切り替える。アプリに通した Esc で英数に戻す |
| 入力欄にフォーカスが入った | すべて | 入力欄に入ったこと | 前のモードのまま。入力欄ごとのモードは覚えない (覚えたモードが、コードの行の判定 ([CODE_INPUT.md](CODE_INPUT.md)) で表示したモードと食い違うため) |

## 入力欄の開閉が Meltype に届く経路

OS ごとに 2 つの表に分ける。経路の表は、アプリが呼ぶ API が何を中継して Meltype にどの形で届くか。クライアントの表は、アプリ・フレームワークがどの経路を使うか。
クライアントの表の根拠は、断りがなければソースを読んで確かめたもの (SDL `d59ff4a`・LWJGL 版 GLFW `03f6397`・本家 GLFW `92dcf4c`)。「実測」は実機で計測したもの。「未確認」は文書・ソースで分からず、実機で計測していないもの。

### Windows

| 経路 | アプリが呼ぶ API | 中継 | Meltype に届く形 | Meltype の対応 |
| --- | --- | --- | --- | --- |
| W1 入力コンテキストを外す | `ImmAssociateContext(hwnd, NULL)`・`ImmAssociateContextEx(hwnd, NULL, IACE_CHILDREN)` | IMM32 (TIP には TSF の IMM32 互換層) | キーボード: 既定の IME ウィンドウへの `WM_IME_CONTROL` の `IMC_GETCONVERSIONMODE` が 0。TIP: `OnSetFocus` の `pdimFocus` が NULL。Gecko で外れている間は、キーが TIP に来ない (`tip.log` に何も出ない) | キーボード: 100 ms ごとに読む (下の「ゲームのチャット欄の判定」)。TIP: `OnSetFocus` の NULL のときに、フォーカスのあるウィンドウの `ImmGetContext` が NULL なら、そのウィンドウを覚える |
| W2 空の document にフォーカスを移す | `ITfThreadMgr::AssociateFocus(hwnd, 空の document manager)` | TSF | TIP: `OnSetFocus` の context の `GUID_COMPARTMENT_EMPTYCONTEXT` が 1。アプリが `GUID_COMPARTMENT_KEYBOARD_DISABLED` も 1 にすることがある (Chromium)。キーボード: 変換モードは変わらない | TIP: 2 つの compartment を読み、キーを通す (`tip.log` に「キーを通します: この入力欄では使わない」)。Meltype.exe には知らせない |
| W3 開閉を変える | `ImmSetOpenStatus` | IMM32 | キーボード: `IMC_GETOPENSTATUS`。TIP: スレッドの `GUID_COMPARTMENT_KEYBOARD_OPENCLOSE` (実測: WinForms の `TextBox` に `ImmSetOpenStatus` を 3 秒ごとに呼ぶと、同じミリ秒に TIP の `OnChange` が来て `tip.log` に「入力モード: 日本語/英数」が出る) | TIP: 開閉として Core に送る |
| W4 入力欄の種類 | `SetInputScope`・`ITfInputScope` | TSF | TIP: InputScope のプロパティ | TIP: パスワードの判定だけ |
| W5 外のプロセスが開閉を変える | 外のプロセスが `WM_IME_CONTROL` の `IMC_SETOPENSTATUS` を送る | IMM32 | W3 と同じ | W3 と同じ |
| W6 外のプロセスがレイアウトを変える | 外のプロセスが `WM_INPUTLANGCHANGEREQUEST` を送る | Windows | キーボードレイアウト (HKL) の切り替え。IME の開閉は変わらない | |
| W7 UI Automation のフォーカス | フレームワークの UIA プロバイダーが、フォーカスのある要素の ControlType・`IsPassword`・TextPattern・ValuePattern を出す | UI Automation。フォーカスの移動は WinEvent の `EVENT_OBJECT_FOCUS` | キーボード: フォーカスのある要素 | キーボード: Meltype.exe が `EVENT_OBJECT_FOCUS` のたびに UIA で調べ、入力欄・パスワード欄を判定する。TIP: 使わない |
| W8 IAccessible2 の編集可能 | アプリが IAccessible2 の `IA2_STATE_EDITABLE` を出す | MSAA・IAccessible2 | キーボード: フォーカスのある要素の状態 | キーボード: UIA で `Group` で ValuePattern・TextPattern が無い要素を、IAccessible2 で編集可能なら入力欄とみなす |
| W9 Win32 のキャレット | `CreateCaret`・`SetCaretPos`・`DestroyCaret` | user32。`GetGUIThreadInfo` の `hwndCaret`、MSAA の `OBJID_CARET` | キーボード: フォーカスのあるウィンドウのキャレットの有無と位置 | キーボード: UIA で入力欄と分からない要素でも、フォーカスのあるウィンドウにキャレットがあれば入力欄とみなす (一覧・ツリーの行は除く。#1226)。変換ボックスの位置にも使う |
| W10 変換モードを変える | `ImmSetConversionStatus` | IMM32。TSF の変換モードの compartment `GUID_COMPARTMENT_KEYBOARD_INPUTMODE_CONVERSION` は IME_CMODE と同じ値 (Microsoft Learn「Flags for Conversion Mode」)。Windows 8 以降の Microsoft IME は、フォーカスを得るときの `ImmSetConversionStatus` を失敗させる (`ImmSetConversionStatus` の Remarks) | キーボード: `IMC_GETCONVERSIONMODE`。TIP: スレッドの `GUID_COMPARTMENT_KEYBOARD_INPUTMODE_CONVERSION` が同じ値になる。実測 (2026-12-08、エディット欄のあるウィンドウから呼んだ): compartment は最初は値が無く (IMM は 0x19 を返す)、今と同じ値を設定しても書かれない。Meltype IME では開閉の compartment は変わらない。Microsoft IME では、開いているときに 0 を設定すると 10 ms 以内に開閉の compartment も閉になり、閉じているときに 0 でない値を設定しても開かない | キーボード: W1 の判定に同じ値を使う (開閉が閉で変換モードが 0 なら外れたとみなす)。TIP: 変換モードの compartment を読まない。変換モードを 0 にされても日本語のまま |
| W11 CoreTextEditContext | `CoreTextServicesManager.CreateEditContext` の `NotifyFocusEnter`・`NotifyFocusLeave`・`InputScope`・`IsReadOnly` | OS の text input server。TSF の IME からも入力を受けられる (Microsoft Learn「Custom text input」)。実測 (2026-12-08): Windows 11 の Win32 のデスクトップアプリからも `GetForCurrentView` で使える | TIP: `NotifyFocusEnter` で、context のある document manager への `OnSetFocus`。`InputScope` を `Password` にすると InputScope 31 (`IS_PASSWORD`)。`NotifyFocusLeave` で別の document manager への `OnSetFocus` が来て、その context に `EMPTYCONTEXT`・`KEYBOARD_DISABLED` は無い。Meltype.exe が受け持ったとき、`NotifyFocusLeave` の後に送ったキーは、`tip.log`・アプリの `WM_KEYDOWN`・`TextUpdating` のどれにも出ない。Meltype.exe が受け持たなかったとき (同じプログラムで続けて計測し、受け持つかが変わった。原因は未確認) は、`NotifyFocusEnter` の後も `NotifyFocusLeave` の後も、キーは TSF を通ってアプリに `WM_KEYDOWN`・`WM_CHAR` として届き、`TextUpdating` は来ない。キーボード: UI Automation ではウィンドウが入力欄でない (W7) | TIP: `NotifyFocusEnter` で受け持ち、`Password` では受け持たない。`NotifyFocusLeave` は判定に使わない |
| W12 Steam のゲームパッド用テキスト入力 | `ISteamUtils::ShowGamepadTextInput` (Big Picture のダイアログ。Big Picture のオーバーレイが動いていなければ false を返す)・`ShowFloatingGamepadTextInput` (ゲームの上に画面キーボードを出し、OS のキー入力としてゲームに送る) | Steam。実測 (2026-12-08、Windows 11、Steam のデスクトップの画面): Steam から起動していない GDI のウィンドウのアプリ (appid 480) から呼ぶと、`IsSteamInBigPictureMode`・`IsOverlayEnabled` は false で (`GameOverlayRenderer64.dll` は読み込まれる)、どちらの関数も false を返し、新しいウィンドウは出ない。Steam から起動した Direct3D のゲームでの動きは未確認。実測 (2026-12-08、GNOME Shell 50 の Wayland セッション、Steam のデスクトップの画面): `steam://open/keyboard` で、steamwebhelper の Xwayland のウィンドウ `Steam Input On-screen Keyboard` (2560x720) が作られるが、画面には何も表示されず、Steam を終了するまで画面のどこもクリックできなくなる。i3 (Xorg) では画面キーボードが表示されるが、タップすると X のフォーカスが画面キーボードの窓に移り、入力欄はフォーカスを失う。タップしたキーは XTest で届く (XI2 のイベントの source が `Virtual core XTEST keyboard`。キーコードは物理キーボードの `a` と同じで、カーネルの入力デバイスは増えない) | 呼ばれたことを外のプロセスが知る手段は見つからない。Steam の画面キーボードのウィンドウ名は、フォーラムの報告で `Steam Keyboard` (2016)・`Steam Input On-screen Keyboard` (2023)。SteamOS のゲームモード (gamescope) は、非公開のプロトコル `gamescope-input-method` で受けた文字ごとに keymap を作り、キーイベントとして送る (`src/ime.cpp` の `type_text`)。text-input は通らない。このプロトコルのクライアントが Steam かは未確認 | |
| W13 Xbox GDK のテキスト入力 | `XGameUiShowTextEntryAsync` | GDK。Windows では、テキストの欄のある別のウィンドウを出し、確定した文字列をゲームに返す。`XGameUiTextEntryOpen` (ゲームが文字を描く画面キーボード) は「Currently unimplemented on desktop」 | 別のウィンドウの入力欄へのフォーカスの移動。どのプロセスのウィンドウかは文書に無く、未確認 | |

Windows のタッチキーボードは、フォーカスのある要素が UIA の TextPattern を持ち編集可能なとき、最後にタッチした点がその要素の中なら出る。アプリがプログラムからフォーカスを移しても出ない (Windows 8 の文書 hh465404。Windows 10・11 で同じかは文書に無く、未確認)。タッチ画面の無い Windows 11 の PC で、`InjectTouchInput` で合成したタップでは、設定 `TouchKeyboardTapInvoke` が 2 (常に表示) でも、エディット欄をタップしたときもプログラムからフォーカスを移したときも、`IFrameworkInputPane::Location` は空のままだった (2026-12-08)。合成したタップでは出ないのか、この方法で出たことが分からないのかは区別できていない。

`SetInputScope` は同じスレッドのウィンドウにしか設定できない。Microsoft は Windows 8 以降、IME のモードを変えたいアプリに `ImmSetConversionStatus` でなく InputScope を使うよう求めている (Microsoft Learn の `SetInputScope`・hh994466)。

| クライアント | 経路 | 根拠 |
| --- | --- | --- |
| Dota 2 | 不明 | Steam Deck で、ショップの検索とチャットで画面キーボードが出るという報告がある (2023-03、Steam コミュニティ)。どの API かは不明 |
| Unity (VRChat) | W1 | 実測。外れている間の変換モードは 0、結び付くと 25。Esc を押してから 0 になるまで 35〜146 ms。チャット欄は W7・W9 に出ない (#2248) |
| Godot (`window_set_ime_active`) | W1 | `display_server_windows.cpp`: ウィンドウを作るときに外し、入力欄にフォーカスがあるときだけ結び付ける。実測でも、入力欄に入ると変換モード 25・キャレット有り、出ると 0 |
| winit (`set_ime_allowed`: Bevy・Neovide など) | W1 | `ime.rs`。ゲームが呼ぶかは別 |
| SDL3 (`SDL_StopTextInput`) | W1 | `SDL_windowskeyboard.c`。呼ばないゲームは外さない |
| Minecraft 26.4-pre-2 (SDL3・LWJGL 3.4.3) | W1 | 実測 (2026-12)。ゲーム中は開閉が閉・変換モード 0。T でチャット欄を開くと開・25 になり、TIP が `Activate` する。送信・Esc で閉じると 40〜80 ms で閉・0 に戻る。クラス名は `SDL_app` |
| Counter-Strike 2 (Source 2・SDL3 3.5.0) | W1 | `tier0.dll` が `SDL_StartTextInput`・`SDL_StopTextInput` を、`imemanager.dll` が `ImmAssociateContextEx` を import する。実測 (2026-12-06、Microsoft IME): ゲーム中に Y でチャット欄を開くと変換モード 9、Esc で閉じると 15〜40 ms で 0。メニューの操作中も 0 と 0 以外を行き来する。Meltype キーボード 1.8.0-pre.2 では、チャット欄が開いている間だけ受け持ち、閉じている間は移動のキーをゲームに通した。クラス名は `SDL_app` |
| Minecraft 26.3 (SDL3・LWJGL 3.4.3) | なし | 実測。チャット欄の開閉に関係なく、変換モードは常に 25 か 9、開閉は常に開。クラス名は `SDL_app` (ゲームと推測する) |
| Unreal (UE4) | W1・W2 | ソースのミラー (`WindowsTextInputMethodSystem.cpp`)。入力欄の `ActivateContext` で `ImmAssociateContext(hwnd, IMMContextId)`・`AssociateFocus(hwnd, 入力欄の document manager)`、`DeactivateContext` で変換中の文字を `CPS_COMPLETE` してから全ウィンドウを `AssociateFocus(hwnd, TSFDisabledDocumentManager)`・`ImmAssociateContext(hwnd, nullptr)` にする。EULA のコードなので Meltype に流用しない |
| Unreal (UE5) | 未確認 | |
| THE FINALS (UE5、Steam の build 26706524) | W1 | 実行ファイルは暗号化されていて、import を静的に読めない。実測 (2026-12-08、Microsoft IME): ゲーム中に Enter でチャット欄を開くと 10〜45 ms で変換モード 25、Esc か Enter (送信) で閉じると 30 ms 以内に 0。開閉はどれも閉、キャレットは無い。ゲームのウィンドウ (`Discovery-d.exe`) は UI Automation で入力欄でない。Meltype キーボード 1.8.0-pre.3 では、チャット欄が開いている間だけ受け持ち (「nihongo」→「日本語」)、閉じている間は移動のキーをゲームに通した。Meltype IME は、起動の画面 (`Discovery.exe`) には読み込まれるが、ゲームのプロセスには読み込まれず (Meltype.exe に要求が来ない)、使えない。クラス名は `DefensiveApe\cd79aa1c`、ウィンドウのタイトルは「THE FINALS」の文字の間にゼロ幅の文字を挟んだもの |
| Blender 5.3.0 | W1 | `intern/ghost/intern/GHOST_ImeWin32.cc`: テキスト入力を始めると `ImmAssociateContextEx(hwnd, NULL, IACE_DEFAULT)`、終えると `ImmAssociateContextEx(hwnd, NULL, 0)`。ボタンのテキストの編集と、`cursor_ime` を持つ領域 (Text Editor など) が始める。実測 (2026-12-06): 起動後の 3D ビューで変換モード 0。名前の欄の編集を始めると 25、Esc で 40 ms 以内に 0。Text Editor はマウスを乗せただけでは 0 のままで、クリックすると 25 になり、3D ビューにマウスを移しても 25 のまま。クラス名は `GHOST_WindowClass`。Meltype で打った実測 (2026-12-08、1.8.0-pre.3): Meltype IME では、名前の欄 (アウトライナーのダブルクリック) と Text Editor で日本語を打てる。3D ビューのキーは TIP に来ない。どちらも、日本語にするには利用者が切り替える。Meltype キーボードでは、Meltype.exe がウィンドウ全体をキャレットのある入力欄とみなし (W9)、3D ビューの G も受け持つ。名前の欄と Text Editor では、変換ボックスで確定しても Blender に文字が入らない (#1289)。確定した文字は `KEYEVENTF_UNICODE` の `SendInput` (VK_PACKET) で送るが、GHOST はキーを `WM_INPUT` で読んで `WM_CHAR` を捨て、文字を `MapVirtualKeyW(vk, MAPVK_VK_TO_CHAR)` が 0 でないキーだけ `ToUnicodeEx` で作る (`GHOST_SystemWin32.cc` の `processKeyEvent`) |
| Warframe (2026.10.28.09.54、Evolution Engine) | W1 | 実測 (2026-12-06、Microsoft IME): ログイン画面で EMAIL の欄にフォーカスがあると変換モード 25、空いているところをクリックすると 0、EMAIL の欄をクリックすると 25 に戻る。PASSWORD の欄にフォーカスがあると 0。開閉はどれも閉。船の中 (オービター) では、T でチャット欄を開くと 15 ms 以内に 25、Esc で閉じると 50 ms 以内に 0。チャット欄は最初のチュートリアルを終えるまで開けない。Meltype キーボード 1.8.0-pre.2 では、チャット欄が開いている間だけ受け持ち、閉じている間は移動のキーをゲームに通した (Warframe は全画面なので、設定「全画面アプリでは無効」を OFF にして確認した)。表示言語が英語のときは、チャットの日本語のフォントが無い。ランチャーの右上の言語を「日本語」にすると表示される。クラス名は `WarframePublicEvolutionGfxD3D11` |
| Chromium の TSF (Electron: Figma など) | W2・W7 | main (2026-12) の `ui/base/ime/win/tsf_bridge.cc`: フォーカスのある要素が `TEXT_INPUT_TYPE_NONE` になると、NONE 用の document manager を `AssociateFocus` する。Windows 11 以降 (`GUID_COMPARTMENT_EMPTYCONTEXT` を取れるとき) は、その context に `GUID_COMPARTMENT_KEYBOARD_DISABLED`・`GUID_COMPARTMENT_EMPTYCONTEXT` を 1 で設定する。それより前の Windows では NULL の text store にして compartment を設定しない。パスワードの欄の context にも同じ 2 つを設定する。`tsf_bridge.cc`・`input_method_win_tsf.cc` に `ImmAssociateContext` はない。実測 (2026-12-06、Figma 126.12.8、Microsoft IME): 変換モードと開閉は、サインイン画面・キャンバス・テキストツールでの編集の間を移っても変わらない (変換モード 25、開閉は閉)。UI Automation のフォーカスのある要素は、キャンバスでは `Group` (AutomationId `hidden-input-activedescendant`、TextPattern なし)、テキストの編集中は `Document` (class `focus-target`、TextPattern あり) で、Esc で編集を終えるとキャンバスの `Group` に戻る。クラス名は `Chrome_WidgetWin_1`。Edge で Meltype IME を使った実測 (2026-12-06): ページの入力欄でないところと `input type=password` でキーを押すと、TIP は「この入力欄では使わない」としてキーを通す。パスワードの欄の種類は「IS_PRIVATE + IME 無効」。`textarea` は通常の入力欄 |
| VS Code 1.147.0 + VSCodeVim 1.33.1 | なし | `editor.editContext` (既定で true) で、エディターの入力に Chromium の EditContext を使う (`editorOptions.ts`)。Blink はフォーカスのある EditContext の要素を `CONTENT_EDITABLE` と報告し、`tsf_bridge.cc` は TEXT の document を使う。実測 (2026-12-06、Microsoft IME): エディターの NORMAL・INSERT のどちらでも、変換モード 25・開閉は閉で変わらない。UI Automation のフォーカスのある要素も、NORMAL・INSERT のどちらでも `Edit` (class `native-edit-context`) で同じ |
| Gecko (Zen Browser) | W1 | 実測 (2026-12-06、Microsoft IME): ページの入力欄でないところをクリックすると変換モード 0、`textarea` をクリックすると 0 以外 (この計測では 9) になりキャレットが出る。`input type=password` は変換モード 0 のままキャレットが出る。Meltype IME を使った実測: 入力欄でないところでキーを押しても `tip.log` に何も出ない。`input type=password` は InputScope 31 (`IS_PASSWORD`) で、キーを押すと「この入力欄では使わない」としてキーを通す。クラス名は `MozillaWindowClass` |
| サクラエディタなど、独自の編集画面を持つ Win32 のアプリ | W9 | UIA では入力欄と分からない |
| Zed・LibreOffice | なし | 画面をすべて自分で描き、W7・W9 のどちらでも入力欄と分からない (#75・#228) |
| 本家 GLFW (raylib など) | なし | `src` に `ImmAssociateContext` がない |
| LWJGL 版 GLFW (`GLFW_IME`) | W3 | `win32_window.c` の `_glfwSetIMEStatusWin32`。LWJGL 3.3.3 の `glfw.dll` は IMM の関数を import しない。3.4.1 の `glfw.dll` は `ImmSetOpenStatus`・`ImmGetOpenStatus` などを import する。`ImmAssociateContext` はどちらも import しない (Maven Central の `lwjgl-glfw-<版>-natives-windows.jar`) |
| Minecraft 1.20.5〜26.1-snapshot-7 (LWJGL 3.3.3) | なし | version json の LWJGL の版 |
| Minecraft 26.1-snapshot-8〜26.2 (LWJGL 3.4.1) | W3 | `client.jar` の `com.mojang.blaze3d.platform.TextInputManager`: テキスト入力の外では、毎 tick、ウィンドウにフォーカスがあり IME が開いていれば `GLFW_IME` で閉じる。テキスト入力の間は IME が開いているかを覚え、次にテキスト入力を始めるとき、開いていたなら開く。26.2 の実測 (2026-12-06、Microsoft IME): ワールドの作成画面・ゲーム中・T で開いたチャット欄のどれも、開閉は閉・変換モード 25 のまま。クラス名は `GLFW30` |
| zenhan・spzenhan.vim | W5 | |
| im-select (Windows) | W6 | |
| Windows Terminal | なし | Esc・Enter で IME を英数にする要望 microsoft/terminal#1304 は未実装。実装の PR #15590 は WIP のまま close |

### Linux

| 経路 | アプリが呼ぶ API | 中継 | Meltype に届く形 | Meltype の対応 |
| --- | --- | --- | --- | --- |
| L1 text-input-v3 | Wayland の `zwp_text_input_v3` の `enable`・`disable`・`set_content_type` | compositor。GNOME Shell は IBus のクライアントになる (fcitx5 には `ibusfrontend` 経由)。sway は text-input-v3 の `enable`・`disable` を input-method-v2 の `activate`・`deactivate` として送る (`sway/input/text_input.c`)。実測 (2026-12-08、sway 1.11・fcitx5 5.1.23、winit 0.30.13 の `set_ime_allowed`): `enable` から 1 ms 以内に input-method-v2 の `activate`・`content_type`・`done` が届き、fcitx5 はキーボードを grab して `activateInputMethod` する。`disable` では `deactivate`・`done` が届き、fcitx5 は grab を release して `deactivateInputMethod` (`event_type=4100`) する。KWin は text-input-v2・v3 のどちらかが有効なら input-method-v1 の `activate`、無効なら `deactivate` を送り、content type も送る (`src/inputmethod.cpp`)。実測 (2026-12-08、KWin 6.8.3・IBus 1.5.34 の `ibus-ui-gtk3 --enable-wayland-im`、winit 0.30.13 の `set_ime_allowed`): `enable` のたびに IBus に新しい入力コンテキスト (クライアント名 `wayland`) が作られて `FocusIn`・`ContentType` が届き、`disable` で `FocusOut`・`Destroy` が届く。fcitx5 の waylandim は、input-method-v1・v2 の `deactivate` で入力コンテキストを focus out し、purpose が password なら `CapabilityFlag::Password` を立てる (`waylandimserver.cpp`・`waylandimserverv2.cpp`) | IBus: `focus_in`・`focus_out`・`set_content_type`。fcitx5: `activate`・`deactivate` (下の実測) | IBus: `focus_in` を入力欄に入ったこと、`focus_out` を離れたこととして送る。content purpose の terminal・password・pin を読む。fcitx5: `activate` を入力欄に入ったこと、`deactivate` を離れたこととして送る |
| L2 XIM | `XSetICFocus`・`XUnsetICFocus` | XIM サーバー (`ibus-x11`・fcitx5 の xim frontend) | IC のフォーカス。入力欄かどうかを表す属性はない (fcitx5 `src/frontend/xim/xim.cpp`) | L1 と同じ |
| L3 IM モジュール | GTK の `GtkIMContext`・Qt の IM のフォーカス | IBus・fcitx5 の D-Bus | L1 と同じ | L1 と同じ |
| L4 キーを IM に渡さない | | | 何も届かない | |
| L5 外のプロセスが入力メソッドを切り替える | fcitx5 の D-Bus `org.fcitx.Fcitx.Controller1` の `Activate`・`Deactivate` (`fcitx5-remote -o`・`-c`)、`ibus engine <name>` | fcitx5・IBus | 入力メソッドの切り替え (Meltype ↔ `keyboard-us` など) | Meltype のモードは前のまま (下の実測) |
| L6 AT-SPI のフォーカス | ツールキットが AT-SPI の `object:state-changed:focused`・`ATSPI_STATE_EDITABLE`・role (`ENTRY`・`TEXT`・`PASSWORD_TEXT`・`TERMINAL`) を出す | AT-SPI (D-Bus)。GTK3・GTK4 は既定で出す (`NO_AT_BRIDGE=1`・`GTK_A11Y=none` で止まる)。Qt は `QT_LINUX_ACCESSIBILITY_ALWAYS_ON` かスクリーンリーダーなどで有効なときだけ。Chromium・Firefox は `GNOME_ACCESSIBILITY` などの環境変数・`org.a11y.Status` の `IsEnabled`・gsettings `toolkit-accessibility` で有効なときだけ (`atk_util_auralinux.cc`・`accessible/atk/Platform.cpp`)。実測 (2026-12-08、GNOME Shell 50・Brave 157 (Chromium) を Wayland で起動、支援技術なし): 既定ではアプリが AT-SPI に登録されない。`ACCESSIBILITY_ENABLED=1` だけではアプリとウィンドウは出るが、ページの要素は出ず、フォーカスのイベントも来ない。`--force-renderer-accessibility` だけでも登録されない。両方を付けるとページの要素が出て、フォーカスが移るたびに `object:state-changed:focused` が来る (テキストの欄は `entry`、パスワードの欄は `password text`、contenteditable は `section`。どれも `EDITABLE`。ボタンは `button`) | 届かない (IBus・fcitx5 は AT-SPI を読まない。GNOME Shell の `focusCaretTracker.js` は拡大鏡にだけ使う) | 使わない |
| L7 Wine の IMM | Windows のアプリが W1・W3 を呼ぶ | Wine の `winex11.drv`・`winewayland.drv` | W1 (`ImmAssociateContext(hwnd, NULL)`) は X11・Wayland に何も送らない。`XSetICFocus`・`XUnsetICFocus` は X11 の FocusIn・FocusOut のときだけ (`xim.c` の `xim_set_focus`)。W3 (`ImmSetOpenStatus`) は winex11 で XIC の `XNPreeditState` (閉では `XmbResetIC` も)。ibus-x11 は `XNPreeditState` を読まず (`client/x11/main.c`)、fcitx5 の xim frontend にも処理が見つからない。winewayland は `NotifyIMEStatus` を実装しない。実測 (2026-12-08、GNOME Shell 50・IBus。W1 と W3 を 4 秒ごとに呼ぶテストアプリで、IBus の `InputContext` への呼び出しを `dbus-monitor` で記録した): Wine 11.21 (Staging) の winex11 と Proton Experimental (11.0-20261123b) では、W1 の外す・結び付けるのどちらでも何も届かない。W3 の開は ibus-x11 から `SetCursorLocation`、閉は `SetCursorLocation`・`Reset` として届き、`FocusIn`・`FocusOut` はウィンドウを開いたときと閉じたときだけ。Wine の winewayland (`DISPLAY` なし) では、W1・W3 のどちらでも何も届かない。Proton で `PROTON_ENABLE_WAYLAND=1` にしても、ibus-x11 の入力コンテキストが作られ、届くものは winex11 と同じだった。XIM を使うには、Wine を起動する環境に `XMODIFIERS=@im=ibus` が要る | |

text-input-v3 の `enable` はフォーカスのある入力欄が変わるたび、`disable` は入力フォーカスがなくなったときに送る。content purpose に「日本語を入力する」を表す値はない (normal・alpha・digits・password・pin・terminal など。`text-input-unstable-v3.xml`)。

| クライアント | X11 | Wayland | 根拠 |
| --- | --- | --- | --- |
| SDL3 (`SDL_StopTextInput`) | L4 | L1 | `SDL_x11events.c`: 止めている間はキーを XIM に渡さず、XIM のフォーカスは変えない。`SDL_waylandkeyboard.c` |
| Minecraft 26.4-pre-2 (SDL3) | | L1 | 実測 (下の「実測」の「Linux」) |
| Godot (`window_set_ime_active`) | L2 | L1 | `display_server_x11.cpp`・`wayland_thread.cpp` |
| winit (`set_ime_allowed`) | XIC を別の input style で作り直す。実測 (2026-12-08、winit 0.30.13、GNOME Shell 50・IBus): `set_ime_allowed` を呼んだ直後には何も届かない。1.3〜1.6 秒後に、それまでの呼び出しの分の入力コンテキストの `Destroy`・`CreateInputContext`・`SetCapabilities` がまとめて届き、新しい入力コンテキストには `FocusIn` が来ない | L1。実測: `true` で GNOME Shell の入力コンテキストに `SetCapabilities`・`FocusIn` (1 ms 以内)、`false` で `Reset`・`FocusOut` | `winit-x11/src/ime/context.rs`・`winit-wayland/src/seat/text_input/mod.rs` |
| LWJGL 版 GLFW (`GLFW_IME`) | L2 (over-the-spot では何もしない) | なし | `x11_window.c`・`wl_window.c` |
| 本家 GLFW | L2 をウィンドウのフォーカスでだけ | なし (text-input-v3 を実装していない。IME の API の PR glfw/glfw#2130 は 2022 年から open) | |
| foot (1.6.0〜) | | L1 (端末の中のアプリが出す 737769。下の「端末」) | `ime.c` |
| kitty | | L1 をウィンドウのフォーカスでだけ | `glfw/wl_text_input.c` |
| Ghostty (GTK) | L3 をウィジェットのフォーカスでだけ。purpose は `terminal` で固定 | L3 と同じ | `surface.zig` の `updateFocus`・`surface.blp` (`3e18912`) |
| fcitx.vim・fcitx5.nvim・fcitx.nvim | L5 (fcitx5) | L5 (fcitx5) | fcitx.vim は ON・OFF をバッファごとに覚える |
| im-select.nvim (Linux) | L5 | L5 | |
| VSCodeVim `vim.autoSwitchInputMethod` | 利用者が設定した外部コマンド (L5 など) | 同じ | 挿入モードを出るときに今の IM を記録して既定の IM にし、入るときに戻す。どの OS でも同じ |
| Helix | L5 を `[keys]` の `:sh` から | L5・L1 (foot) を `[keys]` の `:sh` から | 下の「Helix」 |
| Chromium | L3 (`TEXT_INPUT_TYPE_NONE` で `gtk_im_context_focus_out`。パスワードの欄は focus in するが、キーは `GtkIMContextSimple` に回し IM に渡さない) | L1 (`NONE` で `disable`。パスワードの欄は purpose password、一度パスワードだった欄は hint `HIDDEN_TEXT`・`SENSITIVE_DATA` も) | `ui/gtk/input_method_context_impl_gtk.cc`・`ui/ozone/platform/wayland/host/wayland_input_method_context.cc`・`zwp_text_input_v3.cc` |
| Firefox | L3 (編集できない要素へ移ると `gtk_im_context_focus_out`。パスワードの欄は purpose password で IM に渡す。`intl.ime.use_simple_context_on_password_field` の既定は false) | L3 と同じ | `widget/gtk/IMContextWrapper.cpp` |
| Wine (winex11) | L7。XIM のフォーカスはウィンドウのフォーカスでだけ変わり、キーはいつも XIM に渡す (`event.c` の `XFilterEvent`) | | |
| Wine (winewayland) | | L7。キーボードフォーカスを得ると `enable`、失うと `disable`。content type は normal で固定 (`wayland_text_input.c`) | |
| Unity 2019.4 | L4 (テキストの欄でも) | 接続しない (X11 だけ) | `Input.imeCompositionMode` の既定 (Auto) は「テキストの欄を選んだときだけ IME の入力を有効にする」。Linux のプレイヤーの実装は非公開。プレイヤー (`UnityPlayer.so`) は SDL2 の X11 を同梱し、Wayland の関数を含まない。実測 (2026-12-08、Unity 2019.4.41f2 の Kingdoms and Castles、GNOME Shell 50・IBus、`XMODIFIERS=@im=ibus`): ゲームの名前の欄に打ったキーは英字のまま入り、打っている間、IBus にはどのクライアントからも `FocusIn`・`ProcessKeyEvent` が届かない。新しい版のプレイヤーは未確認 |
| Unreal (UE5) | 未確認 | 未確認 | Steam Deck で UE 5.7 のゲームが画面キーボードを常に出し、`SDL_ENABLE_SCREEN_KEYBOARD=0` で止めたという報告がある (Unreal Engine フォーラム) |

### macOS

| 経路 | アプリが呼ぶ API | 中継 | Meltype に届く形 | Meltype の対応 |
| --- | --- | --- | --- | --- |
| M1 キーを IME に渡さない | first responder を `NSTextInputClient` でないビューにする・`inputContext` で nil を返す・`interpretKeyEvents:` を呼ばない | AppKit・IMK | 未確認 (`deactivateServer:` が来るのか、キーが `handle` に来なくなるだけか)。`activateServer:` はアプリが前面に来たときに呼ばれ、入力欄の選択とは対応しない。フォーカスのある入力欄に `activateServer:` が呼ばれる保証は無く、`handle` は `activateServer:` によらず呼ばれる (fcitx5-macos `src/controller.swift` のコメント)。`deactivateServer:`・`activateServer:` は、`handle` の中でアプリを同期で呼んだときに入れ子で届く (Chromium・Electron でも。ghostface2232/PriType-Swift#15) | `InputController` が `activateServer:` を `focusEntered`、`deactivateServer:` を `focusLeft` として送る |
| M2 入力ソースを切り替える | `TISSelectInputSource` | TIS | 入力ソースの切り替え | |
| M3 使える入力ソースを制限する | `NSTextInputContext.allowedInputSourceLocales` (`NSAllRomanInputSourcesLocaleIdentifier` を指定できる) | AppKit | 未確認 | |
| M4 使える入力ソースを ASCII に限る・Secure Event Input | `TSMSetDocumentProperty` の `kTSMDocumentEnabledInputSourcesPropertyTag` に `TISCreateASCIICapableInputSourceList()` を設定する。パスワードの欄では `EnableSecureEventInput` と組にする | TSM。有効な入力ソースが 1 つだけなら自動で選ばれる (`TextServices.h`) | 入力ソースの切り替え (`kTISNotifySelectedKeyboardInputSourceChanged`)。ASCII の入力ソースが複数あるときに何が起きるかは文書に無く、未確認。Secure Event Input はシステム全体の状態 (`IsSecureEventInputEnabled`・`CGSessionCopyCurrentDictionary` の `kCGSSessionSecureInputPID`)。ほかのアプリの TSM document のプロパティを読む手段は見つからない | 打鍵ごとに `IsSecureEventInputEnabled` と今の入力ソースが ABC かを読み、パスワードの欄としてキーを通す (#1932) |
| M5 Accessibility のフォーカス | アプリが AX の focused element・role・subrole を出す | Accessibility。フォーカスの移動は `AXObserver` の `kAXFocusedUIElementChangedNotification` (アプリの pid ごとに登録する。AX の信頼が要る) | フォーカスのある要素の role (`AXTextField`・`AXTextArea` など)・subrole (`AXSecureTextField`) | 打鍵ごとに `kAXFocusedUIElementAttribute` の subrole・role を読み、パスワードの欄を判定する。フォーカスの移動の通知は使わない |

| クライアント | 経路 | 根拠 |
| --- | --- | --- |
| SDL3 (`SDL_StopTextInput`) | M1 | `SDL_cocoakeyboard.m`: `fieldEdit` を外す |
| Chromium | M1・M4・M5 | `render_widget_host_view_cocoa.mm` の `-inputContext`: `TEXT_INPUT_TYPE_NONE`・`TEXT_INPUT_TYPE_PASSWORD`・一度パスワードだった欄 (`TEXT_INPUT_FLAG_HAS_BEEN_PASSWORD`) で nil を返す。パスワードの欄では `secure_password_input.mm` の `SetPasswordInputEnabled` で M4 (WebKit の `WebHTMLView.mm` から移したもの)。AX は、VoiceOver などが `AXEnhancedUserInterface` を設定するか `accessibilityRole` を読むまで有効にしない (`chrome_browser_application_mac.mm`)。Electron は `AXManualAccessibility` でも有効になる (`electron_application.mm`) |
| Firefox | M1・M4 | `nsCocoaWindow.mm` の `SetInputContext`: IME が無効の欄では `EnableIME(false)` で `interpretKeyEvents:` を呼ばない (`TextInputHandler.mm` の `HandleKeyDownEvent`)。パスワードの欄では `SetASCIICapableOnly(true)` で M4 と Secure Event Input。`NotifyIMEOfFocusChangeInGecko` は、ページの中でフォーカスが移ると `[inputContext deactivate]`・`[inputContext activate]` を呼ぶ |
| LWJGL 版 GLFW (`GLFW_IME`) | M2 | `cocoa_window.m`: 止めると ASCII の入力ソースに、始めると `TISCopyInputSourceForLanguage` (優先言語の入力ソース) に切り替える。Meltype が選ばれるとは限らない |
| Godot (`window_set_ime_active`) | なし | `display_server_macos.mm`: フラグを立てて `cancelComposition` するだけ |
| winit (`set_ime_allowed`) | M1 | `winit-appkit/src/view.rs`: `inputContext` は変えず、IME を止めている間は `keyDown` で `interpretKeyEvents:` を呼ばない。止めるときに `discardMarkedText` を呼ぶ |
| Unity | 未確認 | `Input.imeCompositionMode` の既定 (Auto) は「テキストの欄を選んだときだけ IME の入力を有効にする」。macOS のプレイヤーの実装は非公開 |
| Unreal (UE5) | 未確認 | |
| 本家 GLFW | なし | `NSTextInputClient` を常に有効にしている |
| im-select・macism | M2 | macism は、CJKV の入力ソースへの切り替えが表示だけ変わって効かない macOS の不具合を、一時的なウィンドウを出して回避する |

### 端末

端末の中のアプリ (vim・Helix) は OS の API を呼べないので、端末のアプリ (foot・Ghostty など) が上の OS の経路に中継する。Meltype の TUI 版 (`tui/meltype-tty`) はこの文書の対象外。

| 経路 | アプリが出すもの | 端末が OS に送るもの |
| --- | --- | --- |
| T1 737769 | 独自の DECSET `CSI ? 737769 h`・`l` | foot: text-input-v3 の `enable` (purpose は terminal)・`disable` (L1)。DECRQM・XTSAVE・XTRESTORE にも対応する (`doc/foot-ctlseqs.7.scd`・`csi.c`)。CHANGELOG に用途として vim の挿入モードの出入りが書かれている。ほかの端末で実装したものは見つからなかった |
| T2 カーソルの形 | DECSCUSR | 送る端末は見つからなかった |

| 端末を挟むもの | T1 | 根拠 |
| --- | --- | --- |
| tmux | 知らない private mode を捨てる。`set -g allow-passthrough on` にして `\ePtmux;\e\e[?737769h\e\\` と包めば届く (tmux 3.8 で実測、2026-12-04)。ペインやウィンドウを切り替えても出し直さない (推測) | `input.c` の `input_csi_dispatch_sm_private` |

| クライアント | 経路 | 根拠 |
| --- | --- | --- |
| Neovim | T2 (既定の `guicursor` で、挿入は `ver25`、ノーマル・ビジュアル・コマンドラインは `block`) | |
| Vim | T2 (`t_SI`・`t_EI` を設定したときだけ) | |
| Helix | T1 (`[keys]` の `:sh printf '\033[?737769h' > /dev/tty`。Helix 25.07.1 で実測、2026-12-04)。T2 (`[editor.cursor-shape]` を設定したときだけ。既定はモードによらず `block`) | |

T2 は、`block` ではノーマルとコマンドライン (`/` の検索など、日本語を打つ場面) を区別できない。Esc から `ttimeoutlen` だけ遅れて届く (defaults.vim の Vim で 126 ms。wchoco/herdr-plugins#43・#48 の計測)。

## 実測

### Windows

#### 値の読み方

- 開閉と変換モードは、前面のウィンドウの既定の IME ウィンドウに `WM_IME_CONTROL` の `IMC_GETOPENSTATUS`・`IMC_GETCONVERSIONMODE` を 30 ms ごとに送って読んだ。
- 変換モードが 0 でない値は、設定や IME のモードで変わる (日本語 IME の既定は 25、IME を ON にすると 9 など)。値の一致ではなく、0 かどうかで見る。
- 問い合わせは、相手が忙しいとタイムアウトする (Minecraft・タスクバーなどで確認)。タイムアウトは外れたこととは別なので、判断しない。
- 100 ms ごとの問い合わせは、1 回 0.04〜0.13 ms の CPU (Claude Desktop・Discord・Godot で測定)。Godot では、相手の描画ループが処理を拾うまで 11 ms ほど待つが、待つのは問い合わせのスレッドだけ。

#### TSF の通知

W1 で外れると、TIP に document focus の `null` が届く (Godot で、変換モードが 0 になる 47 ms 前)。
Godot では、ちらつき (`あり` → `null` → `あり` が 80 ms 以内) があった。
VRChat は #539 (署名) のため TIP が読み込まれず、実機で確かめられない。

`ITfThreadMgrEventSink::OnSetFocus` はスレッドごとの通知なので、テスト用のウィンドウが自分のスレッドで受けた通知は、そのスレッドに読み込まれた TIP が受ける通知と同じ。
Windows 11 (10.0.26300) で実測した。管理者として動くプロセスでは、Meltype IME は `tip.log` を書かず、Meltype.exe にもつながらない (`native/tip/Common.cpp`・`Pipe.cpp`) ので、テスト用のウィンドウはふつうの権限で動かす。

TSF の document manager を使うウィンドウの手順 (2026-12-04)。`textDm` は context を 1 つ `Push` した document manager、`emptyDm` は何も `Push` していない document manager:

| 手順 | `OnSetFocus` の `pdimFocus` | `GetTop` の context | 通知の時点の前面のウィンドウ |
| --- | --- | --- | --- |
| 入力欄を開く (`AssociateFocus(hwnd, textDm)`) | `textDm` | アプリの context | 自分 |
| W2 で閉じる (`AssociateFocus(hwnd, emptyDm)`) | `emptyDm` | TSF が作った空の context。`GUID_COMPARTMENT_EMPTYCONTEXT` が 1 | 自分 |
| ほかのアプリを `SetForegroundWindow` で前面にする | NULL | なし | ほか |
| 前面に戻す | 切り替える前の document manager (`textDm` か `emptyDm`) | 切り替える前と同じ | 自分 |
| `AssociateFocus(hwnd, NULL)` (IMM だけのウィンドウにする) | NULL | なし | 自分 |
| IMM だけのウィンドウで `ImmAssociateContextEx(hwnd, NULL, IACE_DEFAULT)` | IMM32 の互換層の document manager | 静的フラグが `TF_SS_TRANSITORY` の context | 自分 |
| `AssociateFocus` したウィンドウで `ImmAssociateContext(hwnd, NULL)`・`ImmAssociateContextEx(hwnd, NULL, IACE_DEFAULT)` | 通知なし | | |

IMM だけのウィンドウ (W1 だけのアプリと同じ形) の手順 (2026-12-06)。キーとマウスは `SendInput` で送った:

| 手順 | `OnSetFocus` の `pdimFocus` | 通知の時点の前面のウィンドウ |
| --- | --- | --- |
| W1 で閉じる (`ImmAssociateContext(hwnd, NULL)`) | 0.5 ms 後に NULL | 自分 |
| W1 で開く (結び付けを戻す) | 0.5 ms 後に IMM32 の互換層の document manager | 自分 |
| キーボードの Alt+Tab (すぐ離す・800 ms 押して切り替えの画面を出す) | NULL | ほか (explorer の `ForegroundStaging`) |
| マウスでほかのアプリのウィンドウをクリック | NULL | ほか |
| Win キー (スタートメニュー) | NULL | ほか (`Windows.UI.Core.CoreWindow`) |
| Win+D | NULL | ほか (`Progman`) |
| 最小化 (`WM_SYSCOMMAND` の `SC_MINIMIZE`。最小化ボタンと同じ) | NULL | 自分。`IsIconic` も 0。12〜14 ms 後に前面がほかのアプリになる |
| 最小化 (`ShowWindow(hwnd, SW_MINIMIZE)`) | NULL | ほか。`IsIconic` は 1 |
| 同じスレッドの owned ウィンドウを前面にする | NULL の 1 ms 後に、owned ウィンドウの document manager | owned ウィンドウ |
| owned ウィンドウを閉じる | NULL の 1 ms 後に、元のウィンドウの document manager | 自分 |
| 外れている間に <kbd>A</kbd> を押す | 通知なし。ウィンドウに `WM_KEYDOWN` の `0x41` が届く。`tip.log` に記録なし | |
| 結び付いている間に <kbd>A</kbd> を押す | 通知なし。ウィンドウに `VK_PROCESSKEY` (`0xE5`) が届く。TIP が処理した記録が `tip.log` にある | |

- W2 は、ウィンドウの切り替え (NULL) と区別できる。
- 通知の時点で前面のウィンドウが自分のままの NULL は、W1 の閉じ方のほかに、`SC_MINIMIZE` での最小化と、同じスレッドのウィンドウへのフォーカスの移動 (1 ms 後に document manager が来る) でも来る。ほかのアプリへの切り替えは、通知の時点で前面のウィンドウがほかのアプリになっている。

### Linux

Minecraft 26.4-pre-2 (SDL3 の Wayland) を GNOME Shell 50.6・IBus 1.5.34 で実測した (2026-12)。IBus のエンジンが受け取ったもの:

| 操作 | エンジンが受け取ったもの |
| --- | --- |
| ゲーム中 (メニュー・移動) | 何も届かない。キーもエンジンを通らない |
| T でチャット欄を開く | `focus_out` → `focus_in`・`set_capabilities(9)`・`set_content_type(0, 69)`。以降のキーが届き、Meltype で日本語を打てる |
| 送信・Esc で閉じる | `reset`・`set_content_type(0, 0)`・`focus_out` → `focus_in`・`set_capabilities(41)` |

閉じたときも `focus_in` が来るので、`focus_out` だけでは閉じたと分からない。閉じた後の入力コンテキスト (capabilities 41 = SURROUNDING_TEXT あり) が何のものかは未確認。`focus_in_id` は呼ばれず、クライアント名は分からない。

同じ環境で、IBus の代わりに fcitx5 5.1.23 を `ibusfrontend` 経由で GNOME Shell につないで実測した。ゲーム中はキーが fcitx5 に届かない。チャット欄を開くと `activateInputMethod` で Meltype が有効になり、キーを Meltype が処理する。送信・Esc で閉じると `deactivateInputMethod event_type=4100` が来て、IBus と違い、続く有効化は来ない。チャット欄の入力コンテキストのプログラム名は `gnome-shell` で、ゲームとは分からない。

L5 は、fcitx5 5.1.23 の dbusfrontend で入力コンテキストを作って実測した (2026-12-04)。`Controller1.Activate` は、直近にフォーカスがあった入力コンテキスト (端末の vim なら端末の入力コンテキスト) を有効にする (`Instance::activate`)。

| 操作 | 結果 |
| --- | --- |
| `Activate` | 入力メソッドが Meltype になり、`ka` が「か」になる |
| 無変換で英数にしてから `Deactivate` → `Activate` | Meltype に戻り、英数のまま (`ka` はアプリに通る) |
| 英数のまま `FocusOut` → `FocusIn`・`Reset`・Meltype のときの `Activate` | 英数のまま |

fcitx.vim を使えば、ノーマルモードでは `keyboard-us` がキーを通し、挿入モードでは Meltype が前のモードで受け持つ。
<kbd>半角/全角</kbd> (`Zenkaku_Hankaku`) は fcitx5 の既定のトリガーキーなので、Meltype の英数・日本語の切り替えでなく fcitx5 の入力メソッドの切り替えになる。

### macOS

まだ実測していない。

## ゲームのチャット欄の判定

ゲームでチャット欄が開いたら日本語にし、閉じている間は移動のキー (WASD) をそのままゲームに通す仕組み。Meltype キーボードは、チャット欄が開いている間だけキーを受け持つ。Unity・GLFW のチャット欄は UI Automation・キャレットに出てこない (#2248) ので、W1 を手がかりにする。

1. Meltype キーボードは、100 ms ごとに前面のウィンドウの変換モードと開閉を読む。読めたとき、変換モードが 0 でなければ入力コンテキストが結び付いている。読めなかったときは何も判断しない
   Meltype IME は、文書フォーカスが NULL になったとき、フォーカスのあるウィンドウの `ImmGetContext` が NULL なら外れたとみなす (NULL は最小化・別のアプリへの切り替え・同じスレッドの別のウィンドウへの移動でも来るが、そのときは入力コンテキストが残っているか、フォーカスのあるウィンドウが無い)。閉じている間はキーが TIP に来ないので、結び付いたことは、そのウィンドウの入力欄に文書フォーカスが入ったことで分かる
2. 外れているのを一度見たウィンドウ (Meltype IME はトップレベルのウィンドウ) だけ、結び付いたこと (`ImeTrait.ImeContext`) を Core に送る
3. Core は、ゲーム (`ImeTrait.Game`) で結び付いていればチャット欄が開いていると判断し、受け持って日本語にする (OS の IME が閉じていても、前の出来事がゲームの外でも)。Meltype キーボードは閉じたら止めて英数に戻す

ゲームかは、Windows のフロントが、実行ファイルの場所 (Steam などのゲームのフォルダー) とウィンドウのクラス (ゲームエンジン) から推測する (`ForegroundTracker.LooksLikeGame`・`IsGameWindowClass`)。設定では変えない。1.8.0-pre.3 までは、設定「全画面アプリでは無効」(既定 ON) が全画面のゲーム (Warframe など) で Meltype を止める。この設定は main で削除された (#1032)。

結び付いたことを送るのは Windows の Meltype キーボードと Meltype IME だけで、Linux・macOS のフロントエンドは送らない。

実測 (2026-12-20、Meltype IME、`f5332f3f`): クラス名 `UnityWndClass` のテスト用のウィンドウで、起動時に `ImmAssociateContext(hwnd, NULL)` で外し、T で結び付け、結び付いている間の Enter・Esc で外した。T の後の `ka` と Enter で「か」が入り、閉じた後の W は `w` としてウィンドウに届いた。外さないウィンドウ (GLFW と同じ) では、T の後の `ka` は `k`・`a` として届いた。

ゲームと判定した入力欄は、ターミナルの性質が付いていても、コードの入力欄 ([CODE_INPUT.md](CODE_INPUT.md)) にしない (`CodeLines.CodeFocusOf`)。

W1 を使わないゲームは変換モードが常に 0 でないので、ゲートがないと、ゲームでは常にチャット欄が開いている扱いになり、移動のキーまで取ってしまう。
その場合、Meltype キーボードは止まったままでチャットを打てず (Meltype IME を使う)、Meltype IME は英数で始める。

## Helix

- 25.07 にはモードが変わったときに処理を実行する仕組みがない。Steel のプラグインシステム (helix-editor/helix#8675) は未マージで、それを使う fcitx5 のプラグイン (`helix-fcitx-focus`、Discussion #15773) はこの PR でビルドした Helix でだけ動く。
- 要望 helix-editor/helix#5086「IME control」が 2022-12 から open。メンテナー (pickfire) は、fcitx 以外 (IBus など) と共通のプロトコルがないとコメントした。
- 回避策は、`[keys.insert]` の `esc` と `[keys.normal]` の `i`・`a`・`o` などに、`:sh` で `macism`・`fcitx5-remote`・`busctl` (fcitx5-rime の D-Bus) を割り当てる方式 (#5086・Discussion #8797・#14937)。
- `:sh` の子プロセスは標準入力が tty でないが、制御端末の `/dev/tty` には書ける。

Vim の `'imactivatefunc'`・`'imstatusfunc'` は Neovim で削除された。skkeleton は Vim の中で動く SKK で、OS の IME を使わない。

## 他の IME の自動切り替え

| IME | 機能 | 出典 |
| --- | --- | --- |
| Mozc・Google 日本語入力 (Windows) | 入力欄の InputScope (W4) でモードを上書きする。`IS_HIRAGANA` ならひらがなで ON、`IS_URL`・`IS_EMAIL_*`・`IS_DIGITS`・`IS_PASSWORD`・`IS_ALPHANUMERIC_HALFWIDTH` などは OFF。複数のモードが混ざっていれば上書きしない。上書きは TSF の状態 (Windows 8 以降は全アプリで共有) と別に Mozc の中だけで持つ | `src/win32/tip/tip_input_mode_manager.cc` (`GetOverriddenState`) |
| Mozc (IBus) | purpose が `PASSWORD`・`PIN` なら無効 | `src/unix/ibus/property_handler.cc` |
| fcitx5 | 状態を共有する範囲 (`ShareInputState`: しない・全体・アプリごと)、フォーカスが入ったら状態を戻す (`resetStateWhenFocusIn`)、`ActiveByDefault`。Wayland の input-method-v2 は compositor ごとに 1 つの入力コンテキストなので、wlroots・Plasma・COSMIC の app monitor でアプリを判別して、アプリごとの仮想の入力コンテキストを作る | `src/lib/fcitx/globalconfig.cpp`・`src/frontend/virtualinputcontext/`・`src/frontend/waylandim/*appmonitor.cpp` |
| Microsoft IME | 変換モードをアプリごとに持ち、アプリを切り替えるとひらがなとして扱う。Windows 8 以降の入力方式の切り替えは利用者単位で、設定「アプリウィンドウごとに異なる入力方式を設定する」でスレッド単位に戻せる | Microsoft Learn hh994466 |
| macOS 標準 | 設定「書類の入力ソースに自動的に切り替える」。何を書類とみなすかは非公開。SDL のアプリでは効かないという報告がある | Apple サポート mchl84525d76・SDL Discourse |
| macSKK | Bundle ID ごとに直接入力にする設定 | macSKK のドキュメント |
| AquaSKK・azooKey (macOS) | アプリごとのモードの機能は見つからなかった | |
| ATOK | 一次ソースが見つからなかった | |
