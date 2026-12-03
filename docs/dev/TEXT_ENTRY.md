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
| Unreal | 未確認 | |

外さないゲームは変換モードが常に 0 でないので、ゲートがないと、ゲームでは常にチャット欄が開いている扱いになり、移動のキーまで取ってしまう。
その場合は今までどおり止まる。そうしたゲームでチャットを打つには、アプリ別設定で種類を「ゲーム」にして「入力欄とみなす」を ON にする (#2403)。

#### Windows 以外

ゲームが入力欄の開閉を IME に知らせる手段。コードを読んで確かめた (SDL `d59ff4a`・LWJGL 版 GLFW `03f6397`)。本家 GLFW (`92dcf4c`) は、どの OS でも知らせない (X11 の `XSetICFocus` はウィンドウのフォーカスだけ)。

| フレームワーク | X11 | Wayland | macOS |
| --- | --- | --- | --- |
| SDL3 (`SDL_StopTextInput`) | `SDL_x11events.c`: 止めている間はキーを XIM に渡さない。XIM のフォーカスは変えない | `SDL_waylandkeyboard.c`: text-input-v3 の `disable` (IBus に届く形は下の実測) | `SDL_cocoakeyboard.m`: 入力用の responder (`fieldEdit`) を外す |
| LWJGL 版 GLFW (`GLFW_IME`) | `x11_window.c`: `XUnsetICFocus`。over-the-spot では何もしない | `wl_window.c`: 何もしない | `cocoa_window.m`: 止めると ASCII の入力ソースに、始めると `TISCopyInputSourceForLanguage` (優先言語の入力ソース) に切り替える。Meltype が選ばれるとは限らない |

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
ちらつき (`あり` → `null` → `あり` が 80 ms 以内) があり、ウィンドウの切り替え (Alt+Tab) でも `null` が来る。通知の時点では、切り替えと外れたことを区別できない。
VRChat は #539 (署名) のため TIP が読み込まれず、実機で確かめられない。

実装するなら、Meltype キーボードと同じ判定を Meltype.exe に 1 か所置き、`TipServer` が TSF の入力欄にも `ImeContext` を足す。TIP は外れている間は呼ばれないので、呼ばれた時点でゲートを通っていれば、チャット欄が開いている。
