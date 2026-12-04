# テキスト入力の開始と終了

アプリがテキスト入力を始めた・終えたことを Meltype がどの事実で知り、入力モードをどうするか。
目標は、テキスト入力が始まったら利用者が切り替えなくても日本語で打て、終わったらキーをそのままアプリに通すこと。
対象は、ゲームのチャット欄・vim の挿入モードのように、同じ入力欄 (ウィンドウ) の中でキーが操作になったり文字になったりする場面。
利用者の説明は [USAGE.md](../USAGE.md)。

## 場面ごとの今の動き

| 場面 | 開始を知る事実 | 今の動き |
| --- | --- | --- |
| Windows の Meltype キーボード・ゲーム (Unity・Godot など入力コンテキストを外すもの) | `ImeTrait.ImeContext` (下の「ゲームのチャット欄」) | チャット欄が開くと日本語、閉じると止めて英数 |
| Windows の Meltype キーボード・入力コンテキストを外さないゲーム (GLFW など) | なし | ゲームでは止める。チャットを打つにはアプリ別設定で「入力欄とみなす」 |
| Windows の Meltype IME・ゲーム | なし (`ImeContext` を送らない) | 英数で始め、利用者が 半角/全角 で日本語にする。Enter・Esc で確定したら英数に戻す |
| Linux・macOS・ゲーム | IBus・fcitx5 の有効化 (下の「Windows 以外」)。ゲームとは分からない | ゲームと判定しないので、前のモードのまま |
| ターミナルの vim | なし | ターミナルなのでコードの行 ([CODE_INPUT.md](CODE_INPUT.md))。英数で通し、利用者が 半角/全角 で日本語にする。アプリに通した Esc で英数に戻す (`ImeSession.CaretMoved`) |
| 入力欄にフォーカスが入った | `FocusEntered` | `FieldModes` が覚えたモード (アプリと要素のクラス名ごと)。覚えていなければ前のモードのまま |

## ゲームのチャット欄

Meltype キーボードが、ゲームでチャット欄が開いている間だけキーを受け持ち、閉じている間は移動のキー (WASD) をそのままゲームに通す仕組み。
OS の入力欄の情報 (UI Automation・キャレット) はゲームのチャット欄に出てこないので、IME の入力コンテキストが前面のウィンドウに結び付いているかを手がかりにする。

### 判断の流れ

| 段階 | 場所 | 内容 |
| --- | --- | --- |
| 事実を読む | `KeyboardFront.PollSystemIme` | 100 ms ごとに前面のウィンドウの既定の IME ウィンドウへ `WM_IME_CONTROL` で変換モードと開閉を聞く。読めたとき、変換モードが 0 でなければ結び付いている |
| ゲートを通す | `KeyboardFront.SetImeContext`・`_detachedSeenIn` | 外れているのを一度見たウィンドウだけ、結び付いたことを `ImeTrait.ImeContext` として送る。読めなかったときは何も判断しない |
| 判断する | `ImeSession.IsGameChat`・`IsGame`・`IsActive` | ゲーム (アプリ別設定の種類か、「ゲームでは止める」) で `ImeContext` があればチャット欄が開いている。受け持って日本語にする。閉じたら止めて英数に戻す |

Meltype IME・macOS・Linux のフロントは `ImeContext` を送らないので、動きは変わらない。

### フレームワークごとの挙動

入力欄がないときに IME の入力コンテキストを外すかは、フレームワークで違う。コードを読んで確かめた。

| フレームワーク | 外すか | 根拠 |
| --- | --- | --- |
| Unity (VRChat) | 外す | 実測。外れている間の変換モードは 0、結び付くと 25。Esc を押してから 0 になるまで 35〜146 ms |
| Godot | 外す | `display_server_windows.cpp`: ウィンドウを作るときに外し、入力欄にフォーカスがあるときだけ `window_set_ime_active` で結び付ける。実測でも、入力欄に入ると変換モード 25・キャレット有り、出ると 0 |
| winit (Rust: Bevy など) | 外す | `ime.rs`: `set_ime_allowed(false)` で `ImmAssociateContextEx(..., NULL, IACE_CHILDREN)`。ゲームが呼ぶかは別 |
| SDL3 | 外せる | `SDL_windowskeyboard.c`: `SDL_StopTextInput` で `ImmAssociateContext(hwnd, 0)`。呼ばないゲームは外さない |
| Minecraft 26.3 (SDL3・LWJGL 3.4.3) | 外さない | 実測。チャット欄の開閉に関係なく、変換モードは常に 25 か 9、開閉は常に開。クラス名は `SDL_app` で、ゲームとは判定されない |
| Minecraft 26.4-pre-2 (SDL3・LWJGL 3.4.3) | 外す | 実測 (2026-12)。ゲーム中は開閉が閉・変換モード 0。T でチャット欄を開くと開・25 になり、TIP が `Activate` する。送信・Esc で閉じると 40〜80 ms で閉・0 に戻る。クラス名は 26.3 と同じ `SDL_app` |
| GLFW (Minecraft 26.2 まで・LWJGL3・raylib など) | 外さない | `src` に `ImmAssociateContext` がない。常に既定のコンテキストのまま |
| LWJGL 版 GLFW (`LWJGL-CI/glfw`) | 外さない。開閉を変えられる | `win32_window.c`: 本家にない `GLFW_IME` の入力モードがあり、`_glfwSetIMEStatusWin32` で `ImmSetOpenStatus` を呼ぶ。Minecraft 1.21.5・1.21.8・25w36b などが使う LWJGL 3.3.3 の `glfw.dll` は IMM の関数を呼ばない (バイナリに `ImmGetContext`・`ImmSetOpenStatus` がない) ので、これらの版は開閉も変えない。26.1・26.2 の LWJGL の版は未確認 |
| Unreal (UE4) | 外す | ソースのミラー (`WindowsTextInputMethodSystem.cpp`) を読んだ。起動時に空の document manager (`TSFDisabledDocumentManager`) を作る。入力欄の `ActivateContext` で `ImmAssociateContext(hwnd, IMMContextId)`・`AssociateFocus(hwnd, 入力欄の document manager)`、`DeactivateContext` で変換中の文字を `CPS_COMPLETE` してから全ウィンドウを `AssociateFocus(hwnd, TSFDisabledDocumentManager)`・`ImmAssociateContext(hwnd, nullptr)` にする。UE5 は未確認。EULA のコードなので Meltype に流用しない |

外さないゲームは変換モードが常に 0 でないので、ゲートがないと、ゲームでは常にチャット欄が開いている扱いになり、移動のキーまで取ってしまう。
その場合は今までどおり止まる。そうしたゲームでチャットを打つには、アプリ別設定で種類を「ゲーム」にして「入力欄とみなす」を ON にする (#2403)。

#### Windows 以外

ゲームが入力欄の開閉を IME に知らせる手段。コードを読んで確かめた (SDL `d59ff4a`・LWJGL 版 GLFW `03f6397`)。本家 GLFW (`92dcf4c`) は、どの OS でも知らせない (X11 の `XSetICFocus` はウィンドウのフォーカスだけ)。

| フレームワーク | X11 | Wayland | macOS |
| --- | --- | --- | --- |
| SDL3 (`SDL_StopTextInput`) | `SDL_x11events.c`: 止めている間はキーを XIM に渡さない。XIM のフォーカスは変えない | `SDL_waylandkeyboard.c`: text-input-v3 の `disable` (IBus に届く形は下の実測) | `SDL_cocoakeyboard.m`: 入力用の responder (`fieldEdit`) を外す |
| LWJGL 版 GLFW (`GLFW_IME`) | `x11_window.c`: `XUnsetICFocus`。over-the-spot では何もしない | `wl_window.c`: 何もしない | `cocoa_window.m`: 止めると ASCII の入力ソースに、始めると `TISCopyInputSourceForLanguage` (優先言語の入力ソース) に切り替える。Meltype が選ばれるとは限らない |
| Godot (`window_set_ime_active`) | `display_server_x11.cpp`: `XSetICFocus`・`XUnsetICFocus` | `wayland_thread.cpp`: text-input-v3 の `enable`・`disable` | `display_server_macos.mm`: フラグを立てて `cancelComposition` するだけ |
| winit (`set_ime_allowed`) | `winit-x11/src/ime/context.rs`: XIC を別の input style で作り直す | `winit-wayland/src/seat/text_input/mod.rs`: text-input-v3 の `enable`・`disable` | 未確認 |
| 本家 GLFW | IC のフォーカスはウィンドウのフォーカスのまま | text-input-v3 を実装していない (IME の API の PR glfw/glfw#2130 は 2022 年から open) | NSTextInputClient を常に有効にしている |

Minecraft 26.4-pre-2 (SDL3 の Wayland) を GNOME Shell 50.6・IBus 1.5.34 で実測した (2026-12)。IBus のエンジンが受け取ったもの:

| 操作 | エンジンが受け取ったもの |
| --- | --- |
| ゲーム中 (メニュー・移動) | 何も届かない。キーもエンジンを通らない |
| T でチャット欄を開く | `focus_out` → `focus_in`・`set_capabilities(9)`・`set_content_type(0, 69)`。以降のキーが届き、Meltype で日本語を打てる |
| 送信・Esc で閉じる | `reset`・`set_content_type(0, 0)`・`focus_out` → `focus_in`・`set_capabilities(41)` |

閉じたときも `focus_in` が来るので、`focus_out` だけでは閉じたと分からない。閉じた後の入力コンテキスト (capabilities 41 = SURROUNDING_TEXT あり) が何のものかは未確認。`focus_in_id` は呼ばれず、クライアント名は分からない。

同じ環境で、IBus の代わりに fcitx5 5.1.23 を `ibusfrontend` 経由で GNOME Shell につないで実測した (KDE などの Wayland の input-method プロトコルの経路は未確認)。ゲーム中はキーが fcitx5 に届かない。チャット欄を開くと `activateInputMethod` で Meltype が有効になり、キーを Meltype が処理する。送信・Esc で閉じると `deactivateInputMethod event_type=4100` が来て、IBus と違い、続く有効化は来ない。チャット欄の入力コンテキストのプログラム名は `gnome-shell` で、ゲームとは分からない。

### 値の読み方

- 実測の開閉と変換モードは、前面のウィンドウの既定の IME ウィンドウに `WM_IME_CONTROL` の `IMC_GETOPENSTATUS`・`IMC_GETCONVERSIONMODE` を 30 ms ごとに送って読んだ。
- 変換モードが 0 でない値は、設定や IME のモードで変わる (日本語 IME の既定は 25、IME を ON にすると 9 など)。値の一致ではなく、0 かどうかで見る。
- 問い合わせは、相手が忙しいとタイムアウトする (Minecraft・タスクバーなどで確認)。タイムアウトは外れたこととは別なので、判断しない。
- 100 ms ごとの問い合わせは、1 回 0.04〜0.13 ms の CPU (Claude Desktop・Discord・Godot で測定)。Godot では、相手の描画ループが処理を拾うまで 11 ms ほど待つが、待つのは問い合わせのスレッドだけ。

### 検討して取らなかった案

- **OS からチャット欄を読む (UI Automation・キャレット)**: Unity・GLFW のチャット欄は OS から見えない (#2248)。
- **変換モードが 25 のとき**: 25 は IME の既定値で、外さないアプリ・ゲームでも常に 25。IME のモードが変わると 25 以外になる。
- **Esc・長押しで英数に戻す**: 閉じたことを知らせないゲームの代替策 (#2248・#2403)。外すゲームは、外れたことで閉じたと分かる。

### Meltype IME (TSF)

外れると、TIP に document focus の `null` が届く (Godot で、変換モードが 0 になる 47 ms 前)。外れている間は `OnTestKeyDown` の記録がなかったが、その間にキーを押したかは未確認。
ちらつき (`あり` → `null` → `あり` が 80 ms 以内) があり、ウィンドウの切り替え (Alt+Tab) でも `null` が来る。`null` だけでは、切り替えと外れたことを区別できない (前面のウィンドウで区別できるかは下の実測)。
VRChat は #539 (署名) のため TIP が読み込まれず、実機で確かめられない。

`ITfThreadMgrEventSink::OnSetFocus` はスレッドごとの通知なので、テスト用のウィンドウが自分のスレッドで受けた通知は、そのスレッドに読み込まれた TIP が受ける通知と同じ。
入力欄の開閉の手順ごとに、azalea の Windows (10.0.26300) で実測した (2026-12-04)。`textDm` は context を 1 つ `Push` した document manager、`emptyDm` は何も `Push` していない document manager:

| 手順 | `OnSetFocus` の `pdimFocus` | `GetTop` の context | 通知の時点の前面のウィンドウ |
| --- | --- | --- | --- |
| 入力欄を開く (`AssociateFocus(hwnd, textDm)`) | `textDm` | アプリの context | 自分 |
| Unreal の閉じ方 (`AssociateFocus(hwnd, emptyDm)`) | `emptyDm` | TSF が作った空の context。`GUID_COMPARTMENT_EMPTYCONTEXT` が 1 | 自分 |
| ほかのアプリを `SetForegroundWindow` で前面にする | NULL | なし | ほか |
| 前面に戻す | 切り替える前の document manager (`textDm` か `emptyDm`) | 切り替える前と同じ | 自分 |
| `AssociateFocus(hwnd, NULL)` (IMM だけのウィンドウにする) | NULL | なし | 自分 |
| IMM だけのウィンドウで `ImmAssociateContextEx(hwnd, NULL, IACE_DEFAULT)` | IMM32 の互換層の document manager | 静的フラグが `TF_SS_TRANSITORY` の context | 自分 |
| `AssociateFocus` したウィンドウで `ImmAssociateContext(hwnd, NULL)`・`ImmAssociateContextEx(hwnd, NULL, IACE_DEFAULT)` | 通知なし | | |

- Unreal の閉じ方は、`GUID_COMPARTMENT_EMPTYCONTEXT` が 1 の context で、ウィンドウの切り替え (NULL) と区別できる。
- IMM だけのアプリ (SDL・Godot) の閉じ方とウィンドウの切り替えは、どちらも NULL。`SetForegroundWindow` での切り替えでは、通知の時点で前面のウィンドウがほかのアプリになっていた。キーボードの Alt+Tab (タスクの切り替えの画面が出る) で同じかは未確認。
- IMM だけのアプリで、閉じた状態から `ImmAssociateContext` の結び付けを外すところは測れていない (`AssociateFocus(hwnd, NULL)` の時点で NULL になっていた)。Godot で外れると NULL が届くのは上の実測。

実装するなら、Meltype キーボードと同じ判定を Meltype.exe に 1 か所置き、`TipServer` が TSF の入力欄にも `ImeContext` を足す。TIP は外れている間は呼ばれないので、呼ばれた時点でゲートを通っていれば、チャット欄が開いている。

## vim・Helix

モード付きエディターのモードを IME に届ける既存の経路は 2 つある。端末が制御シーケンスを text-input-v3 の `enable`・`disable` に変換する経路 (foot だけ) と、vim の autocmd が IME の IPC を呼ぶ経路。

### 端末

| 端末 | 内容 | 出典 |
| --- | --- | --- |
| foot (1.6.0〜) | 独自の DECSET `CSI ? 737769 h` で text-input-v3 の `enable` (purpose は terminal)、`l` で `disable` を送る。DECRQM・XTSAVE・XTRESTORE にも対応する。CHANGELOG に用途として vim の挿入モードの出入りが書かれている | `doc/foot-ctlseqs.7.scd`・`csi.c`・`ime.c` (`ime_enable`・`ime_disable`) |
| kitty | Wayland の text-input の enable・disable はウィンドウのフォーカスだけで送る | `glfw/wl_text_input.c` |
| Windows Terminal | Esc・Enter で IME を英数にする要望 microsoft/terminal#1304 は未実装。実装の PR #15590 は WIP のまま close | |
| Ghostty (GTK) | IM の `focusIn`・`focusOut` はウィジェットのフォーカスでだけ呼ぶ (`surface.zig` の `updateFocus`)。`input-purpose` は `terminal` で固定 (`surface.blp`)。ghostty-org/ghostty の Issue・Discussion に、アプリが IME を制御するシーケンスの要望はない (2026-12-04 に検索) | `3e18912` |
| wezterm・alacritty | アプリが IME を制御するシーケンスは見つからなかった | |
| tmux | 知らない private mode を捨てるので、737769 は外側の端末に届かない (`input.c` の `input_csi_dispatch_sm_private`)。`set -g allow-passthrough on` にして `\ePtmux;\e\e[?737769h\e\\` と包めば届く (tmux 3.8 で実測、2026-12-04)。ペインやウィンドウを切り替えても、tmux は 737769 を出し直さない (推測) | |

foot 以外で 737769 を実装した端末は見つからなかった。

カーソルの形 (DECSCUSR) からモードを推測する方法:

- Neovim の既定の `guicursor` は、モードが変わるたびに DECSCUSR を出す (挿入は `ver25`、ノーマル・ビジュアル・コマンドラインは `block`)。Vim は `t_SI`・`t_EI` を設定しないと出さない。
- `block` ではノーマルとコマンドライン (`/` の検索など、日本語を打つ場面) を区別できない。
- Esc から `ttimeoutlen` だけ遅れて届く (defaults.vim の Vim で 126 ms。wchoco/herdr-plugins#43・#48 の計測)。
- DECSCUSR を IME に伝える端末は見つからなかった。`meltype-tty` は pty の出力を読めるので、自分で DECSCUSR を読める。

### エディターから IME を切り替える既存のプラグイン

どれも、挿入モード (とコマンドラインの `/`・`?`) に入ったら IME を ON、出たら OFF にする。

| プラグイン | IME への経路 |
| --- | --- |
| fcitx.vim | fcitx5 の D-Bus `org.fcitx.Fcitx.Controller1` の `Activate`・`Deactivate` (または `fcitx5-remote -o`・`-c`)。ON・OFF はバッファごとに覚える |
| fcitx5.nvim・fcitx.nvim・im-select.nvim (Linux) | `fcitx5-remote`・`ibus engine <name>` |
| VSCodeVim `vim.autoSwitchInputMethod` | 利用者が設定した外部コマンド。挿入モードを出るときに今の IM を記録して既定の IM にし、入るときに戻す |
| im-select (Windows) | 前面のウィンドウに `WM_INPUTLANGCHANGEREQUEST` を送り、キーボードレイアウト (HKL) を切り替える。IME の開閉は変えない |
| zenhan・spzenhan.vim (Windows) | 前面のウィンドウの既定の IME ウィンドウに `WM_IME_CONTROL` の `IMC_SETOPENSTATUS` を送る |
| im-select・macism (macOS) | `TISSelectInputSource`。macism は、CJKV の入力ソースへの切り替えが表示だけ変わって効かない macOS の不具合を、一時的なウィンドウを出して回避する |
| Neovide `g:neovide_input_ime` | winit の `set_ime_allowed` (上の「Windows 以外」の表)。IPC でなく、アプリが入力欄の開閉を IME に知らせる経路になる |

fcitx5 の `Controller1.Activate` は、直近にフォーカスがあった入力コンテキスト (端末の vim なら端末の入力コンテキスト) を有効にする (`Instance::activate`)。
Meltype は fcitx5 の上では入力メソッドの 1 つなので、fcitx.vim の `Activate`・`Deactivate` は Meltype と他の入力メソッド (`keyboard-us` など) の切り替えとして届く。
fcitx5 5.1.23 の dbusfrontend で入力コンテキストを作り、azalea で実測した (2026-12-04):

| 操作 | 結果 |
| --- | --- |
| `Activate` | 入力メソッドが Meltype になり、`ka` が「か」になる |
| 無変換で英数にしてから `Deactivate` → `Activate` | Meltype に戻り、英数のまま (`ka` はアプリに通る) |
| 英数のまま `FocusOut` → `FocusIn`・`Reset`・Meltype のときの `Activate` | 英数のまま |

fcitx.vim を使えば、ノーマルモードでは `keyboard-us` がキーを通し、挿入モードでは Meltype が前のモードで受け持つ。
<kbd>半角/全角</kbd> (`Zenkaku_Hankaku`) は fcitx5 の既定のトリガーキーなので、Meltype の英数・日本語の切り替えでなく fcitx5 の入力メソッドの切り替えになる。

### Helix

- 25.07 にはモードが変わったときに処理を実行する仕組みがない。Steel のプラグインシステム (helix-editor/helix#8675) は未マージで、それを使う fcitx5 のプラグイン (`helix-fcitx-focus`、Discussion #15773) はこの PR でビルドした Helix でだけ動く。
- 要望 helix-editor/helix#5086「IME control」が 2022-12 から open。メンテナー (pickfire) は、fcitx 以外 (IBus など) と共通のプロトコルがないとコメントした。
- 回避策は、`[keys.insert]` の `esc` と `[keys.normal]` の `i`・`a`・`o` などに、`:sh` で `macism`・`fcitx5-remote`・`busctl` (fcitx5-rime の D-Bus) を割り当てる方式 (#5086・Discussion #8797・#14937)。
- `:sh` の子プロセスは標準入力が tty でないが、制御端末の `/dev/tty` には書ける。`:sh printf '\033[?737769h' > /dev/tty` の出力は Helix の外の pty に届く (Helix 25.07.1 で実測、2026-12-04)。`[keys]` の設定だけで foot の 737769 を出せる。
- 既定のカーソルの形はモードによらず `block`。`[editor.cursor-shape]` を設定すると、モードごとに DECSCUSR を出す。

Vim の `'imactivatefunc'`・`'imstatusfunc'` は Neovim で削除された。skkeleton は Vim の中で動く SKK で、OS の IME を使わない。

## OS が IME に知らせる事実

| OS | 事実 | 出典 |
| --- | --- | --- |
| Windows (TSF) | `ITfThreadMgrEventSink::OnSetFocus` の `pdimFocus` は、どの document にもフォーカスがないとき NULL。Unreal のように空の document manager にフォーカスを移すアプリでは NULL にならず、`GetTop` が context を返さない document manager になる (推測) | Microsoft Learn の `OnSetFocus` |
| Windows (InputScope) | `SetInputScope` は同じスレッドのウィンドウにしか設定できない。Microsoft は Windows 8 以降、IME のモードを変えたいアプリに `ImmSetConversionStatus` でなく InputScope を使うよう求めている | Microsoft Learn の `SetInputScope`・hh994466 |
| Wayland (text-input-v3) | `enable` はフォーカスのある入力欄が変わるたび、`disable` は入力フォーカスがなくなったときに送る。content purpose に「日本語を入力する」を表す値はない (normal・alpha・digits・password・pin・terminal など) | `text-input-unstable-v3.xml` |
| X11 (XIM) | IC のフォーカス (`XSetICFocus`) だけを知らせる。入力欄かどうかを表す属性はない | fcitx5 `src/frontend/xim/xim.cpp` |
| macOS (IMK) | クライアントのフォーカスを `activateServer:`・`deactivateServer:` で知らせる。アプリは `NSTextInputContext.allowedInputSourceLocales` で使える入力ソースを制限できる | Apple Developer・Mozc `mozc_imk_input_controller.mm` |

## 他の IME の自動切り替え

| IME | 機能 | 出典 |
| --- | --- | --- |
| Mozc・Google 日本語入力 (Windows) | 入力欄の InputScope でモードを上書きする。`IS_HIRAGANA` ならひらがなで ON、`IS_URL`・`IS_EMAIL_*`・`IS_DIGITS`・`IS_PASSWORD`・`IS_ALPHANUMERIC_HALFWIDTH` などは OFF。複数のモードが混ざっていれば上書きしない。上書きは TSF の状態 (Windows 8 以降は全アプリで共有) と別に Mozc の中だけで持つ | `src/win32/tip/tip_input_mode_manager.cc` (`GetOverriddenState`) |
| Mozc (IBus) | purpose が `PASSWORD`・`PIN` なら無効 | `src/unix/ibus/property_handler.cc` |
| fcitx5 | 状態を共有する範囲 (`ShareInputState`: しない・全体・アプリごと)、フォーカスが入ったら状態を戻す (`resetStateWhenFocusIn`)、`ActiveByDefault`。Wayland の input-method-v2 は compositor ごとに 1 つの入力コンテキストなので、wlroots・Plasma・COSMIC の app monitor でアプリを判別して、アプリごとの仮想の入力コンテキストを作る | `src/lib/fcitx/globalconfig.cpp`・`src/frontend/virtualinputcontext/`・`src/frontend/waylandim/*appmonitor.cpp` |
| Microsoft IME | 変換モードをアプリごとに持ち、アプリを切り替えるとひらがなとして扱う。Windows 8 以降の入力方式の切り替えは利用者単位で、設定「アプリウィンドウごとに異なる入力方式を設定する」でスレッド単位に戻せる | Microsoft Learn hh994466 |
| macOS 標準 | 設定「書類の入力ソースに自動的に切り替える」。何を書類とみなすかは非公開。SDL のアプリでは効かないという報告がある | Apple サポート mchl84525d76・SDL Discourse |
| macSKK | Bundle ID ごとに直接入力にする設定 | macSKK のドキュメント |
| AquaSKK・azooKey (macOS) | アプリごとのモードの機能は見つからなかった | |
| ATOK | 一次ソースが見つからなかった | |

## 検討した案

どれも未決定。

| 案 | 内容 | 状態 |
| --- | --- | --- |
| 入力欄に入ったら日本語で始める | `FocusEntered` で、`FieldModes` に覚えたモードがなければ日本語にする (今は前のモードのまま)。Linux のゲームのチャット欄は、開くたびに `focus_in` が来るので日本語で始まる。ターミナルはコードの行の判定が先に効くので、vim・Helix は変わらない | 要相談 |
| 外から入力モードを切り替える CLI | fcitx5-remote のように、Meltype の日本語・英数を外のプロセスから切り替える。Helix の `[keys]` から呼べば、端末によらず動く | 要相談 (変更が大きい) |
| foot の 737769 | 端末が 737769 を text-input-v3 の `enable`・`disable` に変換し、Meltype はそれを入力欄の出入りとして受け取る。Helix は `[keys]` の `:sh` で出せる。Ghostty に実装がない。ターミナルの `enable` でコードの行を日本語にする処理が Meltype に要る | 端末の対応待ち |
| Meltype IME が TSF の通知で入力欄の開閉を知る | `OnSetFocus` で、`GUID_COMPARTMENT_EMPTYCONTEXT` が 1 の context (Unreal) か、前面のウィンドウが自分のままの NULL (SDL・Godot) を、入力欄が閉じた事実として Meltype.exe に送る (上の「Meltype IME (TSF)」) | 未検討。キーボードの Alt+Tab とちらつきの扱いが未確認 |
| `meltype-tty` が DECSCUSR を読む | pty の出力のカーソルの形から挿入モードを推測する。`meltype-tty` の中で動くエディターだけが対象 | 未検討 |
| 打ったキーから vim のモードを推測する | アプリに通した `i`・`a`・`o`・Esc などを追う | 取らない。数・オペレーター (`ci(`)・`f` の後の文字・キーの割り当ての変更を追えない |
