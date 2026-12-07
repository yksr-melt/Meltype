// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! 1 回の起動 (ActivateEx から Deactivate まで) の Meltype IME。TSF から読んだ事実 (キー・キャレットの前後の文字・入力欄の種類・IME の開閉) を
//! Meltype.exe (TipServer の ImeHost) に渡し、返ってきた指示 (確定する文字・未確定の文字・候補・IME の開閉) を入力欄に反映する。
//! 入力モードとモードを切り替えるキーの意味は Meltype.exe が決めるので、ここでは持たない。
//!
//! TSF は、こちらが TSF を呼んでいる間に、同じスレッドでシンクを呼び直す (SetValue の中の OnChange・同期の編集セッションの中の OnEndEdit・
//! OnCompositionTerminated)。状態の RefCell は短く借りるだけにして、借りたまま TSF・Meltype.exe・ウィンドウの関数を呼ばない
//! (借りたまま呼び直されると panic し、COM の外に出る panic は入力先のアプリごと落とす)。
//! 非同期の編集セッションは、実行されずに捨てられることも、要求した時点と状態が変わってから実行されることもあるので、
//! Weak<Ime> で持ち、実行するときに対象の変換・入力欄・キャレットを照合し直す。

use std::cell::{Cell, RefCell};
use std::rc::{Rc, Weak};
use std::thread::JoinHandle;
use std::time::{Duration, Instant};

use windows::Win32::Foundation::{HWND, LPARAM, LRESULT, POINT, WPARAM};
use windows::Win32::System::Com::{CLSCTX_INPROC_SERVER, CoCreateInstance};
use windows::Win32::System::Threading::GetCurrentThreadId;
use windows::Win32::UI::Input::KeyboardAndMouse::{
    GetAsyncKeyState, GetFocus, GetKeyboardLayout, MAPVK_VK_TO_VSC, MapVirtualKeyExW, VK_BACK, VK_CONTROL, VK_DELETE, VK_DOWN, VK_END, VK_HOME,
    VK_LBUTTON, VK_LEFT, VK_LMENU, VK_LWIN, VK_MENU, VK_PACKET, VK_PROCESSKEY, VK_RBUTTON, VK_RETURN, VK_RIGHT, VK_RMENU, VK_RWIN, VK_SHIFT, VK_UP,
};
use windows::Win32::UI::TextServices::{
    CLSID_TF_CategoryMgr, GUID_COMPARTMENT_KEYBOARD_OPENCLOSE, ITfCategoryMgr, ITfCompartment, ITfCompartmentEventSink, ITfCompartmentMgr,
    ITfComposition, ITfCompositionSink, ITfContext, ITfContextComposition, ITfDocumentMgr, ITfEditRecord, ITfKeyEventSink, ITfKeystrokeMgr,
    ITfLangBarItemMgr, ITfRange, ITfSource, ITfTextEditSink, ITfThreadFocusSink, ITfThreadMgr, ITfThreadMgrEventSink, TF_AE_END, TF_ANCHOR_END,
    TF_GRAVITY_BACKWARD, TF_GTP_INCL_TEXT, TF_PRESERVEDKEY, TF_TMAE_SECUREMODE,
};
use windows::Win32::UI::WindowsAndMessaging::{
    AllowSetForegroundWindow, CREATESTRUCTW, CreateWindowExW, DefWindowProcW, DestroyWindow, GUITHREADINFO, GWLP_USERDATA, GetCursorPos,
    GetGUIThreadInfo, GetWindowLongPtrW, HWND_MESSAGE, KillTimer, PostMessageW, RegisterClassW, SetTimer, SetWindowLongPtrW, WINDOW_EX_STYLE,
    WINDOW_STYLE, WM_APP, WM_NCCREATE, WM_NCDESTROY, WM_TIMER, WNDCLASSW,
};
use windows::core::{GUID, Interface, w};
use windows_core::ComObject;

use crate::keys::{self, Composing as ComposingKey, Idle, VK_EISU, VK_GRAVE, VK_HANKAKU, VK_KANA, VK_SPACE};
use crate::protocol::{
    Caret, Event, EventKind, Field, FieldText, Key, KeyRelease, LanguageMode, Outcome, Output, Physical, Rect, Request, Response, State, View,
    parse_generation,
};
use crate::text::Wide;

use super::attributes::Attribute;
use super::candidates::{CandidateView, CandidateWindow, parse_color};
use super::guids::STUB_IMPL_STALE;
use super::keyboard::{self, KeyParam, Reinjector};
use super::lang_bar::{Button, Owner};
use super::module::{implementation_id, instance, log, process_name};
use super::pipe::Pipe;
use super::session::{self, Access, When};
use super::tsf::{self, Scope};

/// 背景の変換の結果を待ち終わった (この impl のメッセージ用のウィンドウへ)
const CONVERSION_DONE: u32 = WM_APP + 1;
/// Meltype.exe (TipServer.AltKeyMessage) が送る、左右の Alt の押下・解放。wParam は仮想キーコード、lParam は ALT_* の印 (TipServer.AltFlags と同じ)
const ALT_KEY: u32 = WM_APP + 2;
/// 編集セッション (文書ロック) の中からはパイプを待たず、ロックを解いてからキャレットの位置を送る
const SEND_CARET: u32 = WM_APP + 3;
/// Meltype.exe (TipServer.SettingsChangedMessage) が送る、設定が変わった知らせ
const SETTINGS_CHANGED: u32 = WM_APP + 4;
/// 編集の後にアプリが描き直してから、キャレットの位置を読み直す
const DEFERRED_CARET_TIMER: usize = 1;
const ALT_SHIFT: usize = 1;
const ALT_CTRL: usize = 2;
const ALT_COMMAND: usize = 8;
const ALT_RELEASED: usize = 0x100;
const ALT_INTERRUPTED: usize = 0x200;

/// 1 キーごとに同期で 1 往復する時間の上限。応答が無ければ、変換中の文字はそのまま確定し、打った文字はその場で入れる
const KEY_TIMEOUT: Duration = Duration::from_millis(800);
/// 状態の照会・キャレットの通知など、応答が遅くても困らない要求 (表示が次の出来事まで古いだけ)
const QUERY_TIMEOUT: Duration = Duration::from_millis(100);

/// Meltype.exe が最後に返した状態。応答ごとにまるごと置き換える
enum Server {
    /// まだ応答が無い・つながらない。日本語入力として文字と入力モードのキーを受け取る
    Unknown,
    Known(Known),
}

struct Known {
    handling: Handling,
    /// 打ったら効く言語モード (タスクバーの「あ / A」)。コードの行では、IME は開いたまま英数になる
    japanese: bool,
    capture: crate::protocol::Capture,
}

#[derive(Clone, Copy, PartialEq, Eq)]
enum Handling {
    Active,
    Inactive,
    /// パスワード欄で止めた。通常欄に戻ったかを打鍵の前にも確かめる。
    /// 入力の本体を作る前は、欄を省略した状態の照会の応答だけでは解除しない
    Password,
}

impl Server {
    fn handling(&self) -> Option<Handling> {
        match self {
            Server::Unknown => None,
            Server::Known(known) => Some(known.handling),
        }
    }

    fn active(&self) -> bool {
        self.handling() == Some(Handling::Active)
    }

    fn capture(&self) -> crate::protocol::Capture {
        match self {
            Server::Unknown => keys::fallback_capture(),
            Server::Known(known) => known.capture.clone(),
        }
    }
}

/// 入力欄に置いた文字
#[derive(Clone)]
enum Input {
    Idle,
    /// 変換中の文字 (TSF の composition) を置いている
    Composing(Composition),
    /// 打っている途中の文字をアプリが確定した (空のノートに最初の文字を入れたときに、アプリが入力欄を作り直して確定することがある)。
    /// キャレットがその文字の後ろのままなら、次のキーで変換中に戻して続ける。戻せなければ確定したことにする
    Resumable(Resumable),
}

#[derive(Clone)]
struct Composition {
    composition: ITfComposition,
    context: ITfContext,
    /// 最後に置いた文字
    shown: Wide,
    /// 変換した状態か (打っている途中なら false)
    converting: bool,
}

#[derive(Clone)]
struct Resumable {
    range: ITfRange,
    context: ITfContext,
    text: Wide,
}

/// 前の入力欄に手放した変換中の文字。編集できるようになったら、確定の文字を入れ、下線を消して終える
#[derive(Clone)]
struct Abandoned {
    composition: ITfComposition,
    context: ITfContext,
    /// 手放したときに表示していた文字
    shown: Wide,
    /// Core が確定した文字 (無ければ表示のまま終える)
    commit: Option<Wide>,
}

/// 欄の種類を読んだ結果
enum Read {
    Field(Field),
    Password,
    /// 種類の値はあるのに読めない。何も送らない
    Unreadable,
}

/// 最後にアプリに通したキー (キャレットが動いたときに Meltype.exe に伝える)。
/// 改行の後の自動のインデントなど、キーに続くアプリの編集でも通知が来るので、少しの間覚えておく
#[derive(Clone, Copy)]
struct Passed {
    vk: u8,
    /// そのキーで入力する印字文字。キャレットの前の文字が変わった最初の通知にだけ添える
    ch: Option<char>,
    ctrl: bool,
    at: Instant,
}

/// OnTestKeyDown で入力欄の種類を読んだ結果。続く同じキー・同じ入力欄の OnKeyDown で 1 回だけ使う
struct Probe {
    vk: u8,
    context: ITfContext,
    at: Instant,
    scope: Scope,
}

/// TextService の COM のインターフェース (シンクとして TSF に渡す)
pub struct Sinks {
    pub thread_mgr: ITfThreadMgrEventSink,
    pub thread_focus: ITfThreadFocusSink,
    pub key: ITfKeyEventSink,
    pub composition: ITfCompositionSink,
    pub compartment: ITfCompartmentEventSink,
    pub text_edit: ITfTextEditSink,
}

/// 背景の変換の結果を、専用のパイプで待つ (Meltype.exe は応答でしか知らせられない)。変換中だけ待つ
enum Waiter {
    Idle(Pipe),
    /// 待っているスレッドがパイプを持つ
    Waiting(JoinHandle<(Pipe, Option<i64>)>),
}

pub struct Ime {
    me: Weak<Ime>,
    thread: ITfThreadMgr,
    client: u32,
    /// サインインや UAC の画面 (TF_TMAE_SECUREMODE)。何もしない
    secure: bool,
    /// Meltype.exe の入力の本体は、この ID ごと
    instance: String,
    /// stub のウィンドウ (STUB_IMPL_STALE の送り先)
    stub: HWND,
    sinks: Sinks,
    atoms: [Cell<u32>; 3],
    cookies: Cookies,
    lang_bar: RefCell<Option<ComObject<Button>>>,
    candidates: CandidateWindow,
    window: Cell<Option<HWND>>,
    pipe: RefCell<Pipe>,
    /// スムーズカーソルの位置の通知だけに使う (入力用のパイプを塞がない・切らない)
    caret_pipe: RefCell<Pipe>,
    waiter: RefCell<Option<Waiter>>,
    /// 知っている背景の変換の世代 (Meltype.exe の ConversionSignal)。None は未取得
    generation: Cell<Option<i64>>,
    server: RefCell<Server>,
    input: RefCell<Input>,
    abandoned: RefCell<Vec<Abandoned>>,
    edit_sink: RefCell<Option<(ITfContext, u32)>>,
    /// 自分の編集セッションが終わった通知 (OnEndEdit) を、キャレットが動いたことにしない
    own_edit: Cell<bool>,
    /// 自分で開閉を変えている (OnChange で Meltype.exe に伝え直さない)
    setting_open: Cell<bool>,
    /// 応答の開閉を、編集セッションを終えてからコンパートメントに入れる
    pending_open: Cell<Option<bool>>,
    /// Meltype.exe の設定「スムーズカーソル」
    smooth_caret: Cell<bool>,
    /// 編集セッションを終えてから送るキャレットの位置
    pending_caret: Cell<Option<Rect>>,
    /// 受け取って、まだ離していないキー (離したことも受け取る。押したままなら自動の繰り返し)
    eaten: RefCell<[bool; 256]>,
    passed: Cell<Option<Passed>>,
    /// OnTestKeyDown で素通しにしたキー (アプリによっては、このあと OnKeyDown も呼ぶ)
    pass_through: Cell<Option<(u8, Instant)>>,
    probe: RefCell<Option<Probe>>,
    reinjector: RefCell<Reinjector>,
    preserved: RefCell<Vec<(keys::PreservedKey, GUID)>>,
}

#[derive(Default)]
struct Cookies {
    thread_mgr: Cell<Option<u32>>,
    thread_focus: Cell<Option<u32>>,
    compartment: Cell<Option<u32>>,
}

impl Owner for Ime {
    fn japanese(&self) -> bool {
        match &*self.server.borrow() {
            Server::Known(known) if known.handling == Handling::Active => known.japanese,
            _ => self.open(),
        }
    }

    fn toggle(&self) {
        self.toggle_input_mode(None);
    }

    fn open_settings(&self) {
        // 前面のアプリにいるこのプロセスから、Meltype.exe に「Meltype」を前に出す権利を渡す
        let mut pipe = self.pipe.borrow_mut();
        if let Some(pid) = pipe.server_process_id() {
            let _ = unsafe { AllowSetForegroundWindow(pid) };
        }
        pipe.transact(&Request::OpenSettings.to_json(implementation_id()), KEY_TIMEOUT, true);
    }
}

impl Ime {
    pub fn new(thread: ITfThreadMgr, client: u32, flags: u32, stub: HWND, sinks: Sinks) -> Rc<Ime> {
        let secure = flags & TF_TMAE_SECUREMODE != 0;
        let instance = format!("{}-{}-{}", std::process::id(), unsafe { GetCurrentThreadId() }, now_millis());
        log!("Activate ({}){}", process_name(), if secure { " 無効: セキュリティ保護された画面" } else { "" });
        Rc::new_cyclic(|me: &Weak<Ime>| {
            let select = me.clone();
            let candidates = CandidateWindow::new(
                thread.clone(),
                Box::new(move |index| {
                    if let Some(ime) = select.upgrade() {
                        ime.select_candidate(index);
                    }
                }),
            );
            Ime {
                me: me.clone(),
                thread,
                client,
                secure,
                instance,
                stub,
                sinks,
                atoms: Default::default(),
                cookies: Cookies::default(),
                lang_bar: RefCell::new(None),
                candidates,
                window: Cell::new(None),
                pipe: RefCell::new(Pipe::default()),
                caret_pipe: RefCell::new(Pipe::default()),
                waiter: RefCell::new(Some(Waiter::Idle(Pipe::default()))),
                generation: Cell::new(None),
                server: RefCell::new(Server::Unknown),
                input: RefCell::new(Input::Idle),
                abandoned: RefCell::new(Vec::new()),
                edit_sink: RefCell::new(None),
                own_edit: Cell::new(false),
                setting_open: Cell::new(false),
                pending_open: Cell::new(None),
                smooth_caret: Cell::new(false),
                pending_caret: Cell::new(None),
                eaten: RefCell::new([false; 256]),
                passed: Cell::new(None),
                pass_through: Cell::new(None),
                probe: RefCell::new(None),
                reinjector: RefCell::new(Reinjector::default()),
                preserved: RefCell::new(Vec::new()),
            }
        })
    }

    /// シンクを TSF に渡す。TSF は渡したそばからシンクを呼ぶことがある (AdviseKeyEventSink の中の OnSetFocus) ので、TextService に入れてから呼ぶ
    pub fn start(&self) {
        unsafe {
            if let Ok(source) = self.thread.cast::<ITfSource>() {
                self.cookies.thread_mgr.set(source.AdviseSink(&ITfThreadMgrEventSink::IID, &self.sinks.thread_mgr).ok());
                self.cookies.thread_focus.set(source.AdviseSink(&ITfThreadFocusSink::IID, &self.sinks.thread_focus).ok());
            }
            if let Ok(keystroke) = self.thread.cast::<ITfKeystrokeMgr>() {
                let _ = keystroke.AdviseKeyEventSink(self.client, &self.sinks.key, true);
            }
            // 下線の種類を GUID → 番号 (atom) にしておく
            if let Ok(category) = CoCreateInstance::<_, ITfCategoryMgr>(&CLSID_TF_CategoryMgr, None, CLSCTX_INPROC_SERVER) {
                for (atom, attribute) in self.atoms.iter().zip(Attribute::ALL) {
                    atom.set(category.RegisterGUID(&attribute.guid()).unwrap_or(0));
                }
            }
        }
        // 日本語 / 英数 (IME の開閉)。Meltype は日本語から始める (半角/全角 を押さなくてよいのが Meltype なので)。
        // 何もしないプロセス (サインインの画面) では、入力モードを変えず、タスクバーの「あ」も出さない (キーはそのまま通るので)
        if !self.secure {
            if let Some(compartment) = self.open_close() {
                let _ = unsafe { compartment.SetValue(self.client, &tsf::variant_i4(1)) };
                if let Ok(source) = compartment.cast::<ITfSource>() {
                    self.cookies.compartment.set(unsafe { source.AdviseSink(&ITfCompartmentEventSink::IID, &self.sinks.compartment) }.ok());
                }
            }
            let owner: Weak<dyn Owner> = self.me.clone();
            let button = ComObject::new(Button::new(owner));
            if let Ok(items) = self.thread.cast::<ITfLangBarItemMgr>() {
                let _ = unsafe { items.AddItem(&button.to_interface::<windows::Win32::UI::TextServices::ITfLangBarItemButton>()) };
            }
            self.lang_bar.replace(Some(button));
        }
        if let Ok(focus) = unsafe { self.thread.GetFocus() } {
            self.advise_text_edit_sink(Some(&focus));
        }
        if !self.secure {
            self.create_message_window();
            self.refresh_preserved_keys();
            self.sync(false);
        }
    }

    /// Deactivate。TextService はもうこの Ime をシンクに渡さない (この後のシンクの呼び出しでは何もしない)
    pub fn stop(&self) {
        self.destroy_message_window();
        log!("Deactivate");
        if let Some(c) = self.composing() {
            // 確定してから終わる
            let _ = session::now(&c.context, self.client, Access::Write, |cookie| {
                self.commit_in_session(cookie, &c.context, true, true);
                self.end_composition(cookie);
            });
        }
        if !self.secure {
            self.send(EventKind::InstanceDestroyed, None, QUERY_TIMEOUT, true, None);
        }
        // 確定の応答を反映すると切り替えキーを登録し直すので、応答を受け取り終えてから外す
        self.unpreserve_keys();
        self.input.replace(Input::Idle);
        self.probe.replace(None);
        // 手放した変換中の文字は、終われるならここで終える (下線を残さない)。終えられなかったものは、手放したときに頼んだ
        // 非同期の編集セッションに任せる (Ime が無ければ表示のまま終える)
        self.end_abandoned_now();
        self.pipe.borrow_mut().close();
        self.candidates.hide();
        self.unadvise_text_edit_sink();
        if let Some(button) = self.lang_bar.take() {
            if let Ok(items) = self.thread.cast::<ITfLangBarItemMgr>() {
                let _ = unsafe { items.RemoveItem(&button.to_interface::<windows::Win32::UI::TextServices::ITfLangBarItemButton>()) };
            }
            button.detach();
        }
        if let Some(cookie) = self.cookies.compartment.take()
            && let Some(source) = self.open_close().and_then(|c| c.cast::<ITfSource>().ok())
        {
            let _ = unsafe { source.UnadviseSink(cookie) };
        }
        if let Ok(keystroke) = self.thread.cast::<ITfKeystrokeMgr>() {
            let _ = unsafe { keystroke.UnadviseKeyEventSink(self.client) };
        }
        if let Ok(source) = self.thread.cast::<ITfSource>() {
            for cookie in [self.cookies.thread_mgr.take(), self.cookies.thread_focus.take()].into_iter().flatten() {
                let _ = unsafe { source.UnadviseSink(cookie) };
            }
        }
    }

    // ---- 状態の読み書き (短く借りるだけ) ----

    fn composing(&self) -> Option<Composition> {
        match &*self.input.borrow() {
            Input::Composing(c) => Some(c.clone()),
            _ => None,
        }
    }

    fn resumable(&self) -> Option<Resumable> {
        match &*self.input.borrow() {
            Input::Resumable(r) => Some(r.clone()),
            _ => None,
        }
    }

    fn holds_input(&self) -> bool {
        !matches!(&*self.input.borrow(), Input::Idle)
    }

    /// 入力を置いている入力欄 (変換中か、再開を待っている)
    fn input_context(&self) -> Option<ITfContext> {
        match &*self.input.borrow() {
            Input::Idle => None,
            Input::Composing(c) => Some(c.context.clone()),
            Input::Resumable(r) => Some(r.context.clone()),
        }
    }

    fn composing_in(&self, context: &ITfContext) -> Option<Composition> {
        self.composing().filter(|c| tsf::same(&c.context, context))
    }

    fn active(&self) -> bool {
        self.server.borrow().active()
    }

    fn atom(&self, attribute: Attribute) -> u32 {
        self.atoms[attribute as usize].get()
    }

    fn is_edit_sink(&self, context: &ITfContext) -> bool {
        self.edit_sink.borrow().as_ref().is_some_and(|(c, _)| tsf::same(c, context))
    }

    fn mark_own_edit(&self, context: &ITfContext) {
        // 終わりの通知 (OnEndEdit) が来るのは、今見ている入力欄だけ (前の入力欄では印を付けない。残ると次のクリックを見逃す)
        if self.is_edit_sink(context) {
            self.own_edit.set(true);
        }
    }

    fn forget_passed_char(&self) {
        if let Some(mut passed) = self.passed.get() {
            passed.ch = None;
            self.passed.set(Some(passed));
        }
    }

    // ---- フォーカス ----

    pub fn on_set_focus(&self, focus: Option<&ITfDocumentMgr>) {
        self.forget_passed_char();
        self.probe.replace(None);
        self.candidates.hide();
        self.advise_text_edit_sink(focus);
        // Excel はセル選択から編集に入るとき、同じコンテキストのまま文書フォーカスを一度 null にする。
        // 行き先が決まる前に確定すると、編集を始めた最初の子音だけが確定してしまう (tesuto が tえすと)
        if focus.is_none() && self.holds_input() {
            return;
        }
        let context = focus.and_then(|f| unsafe { f.GetTop() }.ok());
        if let Some(context) = &context
            && self.input_context().is_some_and(|held| tsf::same(&held, context))
        {
            // 未確定範囲へ戻る一時的な文書フォーカスの切り替えでは入力を続ける。
            // 通知中は同期の読み取りができない場合もあるので、そのときは次のキーの編集セッションで確かめる
            let mut inside = true;
            if self.composing().is_some() {
                let _ = session::now(context, self.client, Access::Read, |cookie| {
                    if let Some(within) = self.selection_in_composition(cookie, context) {
                        inside = within && !tsf::disabled(context) && tsf::read_scope(cookie, context) != Scope::Password;
                    }
                });
            }
            if inside {
                // フォーカスが無い間に受け取った背景の変換の世代も、戻ったときに取り直して候補を出す
                self.generation.set(None);
                self.start_conversion_wait();
                return;
            }
        }
        self.commit_on_focus_loss();
        if focus.is_some() && !self.secure {
            self.sync(true);
        }
    }

    /// 本当に別の欄へ移ったときだけ、元の欄のキャレットを動かさずに確定する
    fn commit_on_focus_loss(&self) {
        if self.composing().is_some() {
            if !self.commit_now(true, true) {
                // 旧欄を今は編集できない。Core の確定は次の入力より先にここで 1 回だけ求め、旧欄に入れるのは編集できるときに回す
                // (変換ごと遅らせると、戻ってから打った文字まで旧欄の確定に入る)。
                // 欄の属性は編集ロックが無いと読めないので送らない。Core は直前の欄 (この変換の欄) の属性 (Private など) で確定する
                match self.send(EventKind::CommitRequested { caret: Some(Caret::moved(true)) }, None, KEY_TIMEOUT, false, None) {
                    Some(output) => {
                        self.apply_state(&output.state, None);
                        self.end_composition_async(commit_text(&output.result));
                    }
                    None => {
                        self.end_composition_async(None);
                        self.committed_outside(None);
                    }
                }
            }
        } else if !self.secure
            && let Some(output) = self.send(EventKind::CaretMoved { caret: Caret::moved(true) }, None, QUERY_TIMEOUT, true, None)
        {
            self.apply_state(&output.state, None);
        }
        // アプリが確定した打ちかけの文字は、別の入力欄に移ったので確定したことにする
        self.resume_or_commit(None);
        self.probe.replace(None);
        self.candidates.hide();
    }

    /// ITfKeyEventSink::OnSetFocus。キーを受け取るスレッドが前面になった・前面でなくなった
    pub fn on_key_focus(&self, foreground: bool) {
        if foreground {
            // 別アプリ (Meltype の設定画面など) から戻ったとき、キー入力の前に状態と設定を受け取り直す
            if !self.secure {
                self.sync(true);
            }
            return;
        }
        self.candidates.hide();
        // 文書が残っている通常の別アプリへの移動は、入力を保持する。null の間に保持していた入力だけを区切る
        if self.holds_input() && unsafe { self.thread.GetFocus() }.is_err() {
            self.commit_on_focus_loss();
        }
        // キーを受け取らなくなった: 受け取ったキーを離したことは届かないかもしれないので忘れる
        // (このスレッドで次に押したキーの、離したことまで受け取らないように)
        self.caret_pipe.borrow_mut().close();
        *self.eaten.borrow_mut() = [false; 256];
    }

    pub fn on_pop_context(&self, context: &ITfContext) {
        // 外れた入力欄に Core の未確定入力を持ち越さない。文書の破棄でも、最後の context の Pop が先に通知される
        if self.input_context().is_some_and(|held| tsf::same(&held, context)) {
            self.commit_on_focus_loss();
        }
        // 外れた欄に残した前の変換には、もう書き込まない (Core には手放したときに確定を伝えてある)
        self.abandoned.borrow_mut().retain(|a| !tsf::same(&a.context, context));
        if self.is_edit_sink(context) {
            self.unadvise_text_edit_sink();
        }
    }

    /// 文書が残っている欄へ戻ったときも、隠した候補を取り直す。状態の照会はキーと文書の通知に任せる
    pub fn on_set_thread_focus(&self) {
        if self.composing().is_some() {
            self.generation.set(None);
            self.start_conversion_wait();
        }
    }

    /// 変換中の文字の範囲の中に選択位置があるか。読めなければ None (選択を提供しない欄・同期で読めない通知の中)
    fn selection_in_composition(&self, cookie: u32, context: &ITfContext) -> Option<bool> {
        let c = self.composing_in(context)?;
        let range = unsafe { c.composition.GetRange() }.ok()?;
        let selection = tsf::selection(cookie, context)?;
        tsf::inside(cookie, &selection.range, &range)
    }

    /// 新しい入力の前に、手放した変換を終え、キャレットが変換中の文字の外に出ていたら確定する
    fn prepare_composition(&self, cookie: u32, context: &ITfContext) {
        self.finish_abandoned_in(cookie, context);
        // 選択を提供しない欄も通常欄として扱う。読めないことは、入力欄から離れた証拠にならない
        if self.selection_in_composition(cookie, context) == Some(false) {
            self.commit_in_session(cookie, context, true, true);
        }
    }

    fn advise_text_edit_sink(&self, document: Option<&ITfDocumentMgr>) {
        self.unadvise_text_edit_sink();
        let Some(context) = document.and_then(|d| unsafe { d.GetTop() }.ok()) else { return };
        if let Ok(source) = context.cast::<ITfSource>()
            && let Ok(cookie) = unsafe { source.AdviseSink(&ITfTextEditSink::IID, &self.sinks.text_edit) }
        {
            self.edit_sink.replace(Some((context, cookie)));
        }
        self.own_edit.set(false);
    }

    fn unadvise_text_edit_sink(&self) {
        if let Some((context, cookie)) = self.edit_sink.take()
            && let Ok(source) = context.cast::<ITfSource>()
        {
            let _ = unsafe { source.UnadviseSink(cookie) };
        }
    }

    pub fn on_end_edit(&self, context: &ITfContext, cookie: u32, record: &ITfEditRecord) {
        // 自分の編集 (確定・変換中の文字) が終わった通知は、キャレットが動いたことにしない
        if self.own_edit.replace(false) {
            return;
        }
        let Ok(changed) = (unsafe { record.GetSelectionStatus() }) else { return };
        let Some(c) = self.composing_in(context) else {
            // 変換していないとき (変換中の文字が別の入力欄に残っているときも) に、キャレットが動いた・文字が変わった。
            // コードの行の判定・前の語の確定し直しは、Meltype.exe が今のキャレットの前の文字で決める
            self.send_caret(cookie, context, record, changed.as_bool());
            return;
        };
        let scope_changed = unsafe { record.GetTextAndPropertyUpdates(Default::default(), &[tsf::input_scope_property() as *const GUID]) }
            .ok()
            .and_then(|updates| {
                let mut ranges = [None];
                let mut fetched = 0u32;
                unsafe { updates.Next(&mut ranges, &mut fetched) }.ok()?;
                (fetched != 0).then_some(())
            })
            .is_some();
        if scope_changed && tsf::read_scope(cookie, context) == Scope::Password {
            // 同じ欄が変換中にパスワード欄に変わった: 表示済みの変換文字をその欄に確定する
            let me = self.me.clone();
            let (target, composition) = (context.clone(), c.composition.clone());
            session::later(context, self.client, Access::Write, When::Async, move |cookie| {
                if let Some(ime) = me.upgrade()
                    && ime.composing().is_some_and(|now| tsf::same(&now.composition, &composition))
                    && tsf::read_scope(cookie, &target) == Scope::Password
                {
                    ime.finish_password_transition(cookie, &target);
                }
            });
            return;
        }
        // クリック・矢印などで、キャレットが変換中の文字の外に出たら確定する。
        // 確定したあとで、キャレットを確定した文字の後ろに戻さない (クリックした所に打てるように)
        if changed.as_bool() && self.selection_in_composition(cookie, context) == Some(false) {
            log!("キャレットが変換中の文字の外に出たので確定します");
            self.commit_async(true, false);
        }
    }

    /// 変換していないときにキャレットが動いた・文字が変わったことを、すぐ伝える
    fn send_caret(&self, cookie: u32, context: &ITfContext, record: &ITfEditRecord, selection_changed: bool) {
        if self.secure || !self.active() {
            return;
        }
        // パスワード欄や IME が無効な欄では、通したキーをキャレットの通知に載せない
        let field = match self.read_field(cookie, context) {
            Read::Field(field) if !tsf::disabled(context) => field,
            read => {
                self.passed.set(None);
                // 先に編集の通知で切り替わりを知った場合も、属性だけを送り Core の保留している入力を捨てる
                if matches!(read, Read::Password) {
                    self.committed_outside(Some(&Field::Password));
                }
                return;
            }
        };
        // マウスのボタンを押しているあいだに選択が変わったら、キーの直後でもクリックとして伝える
        let mouse = unsafe { GetAsyncKeyState(i32::from(VK_LBUTTON.0)) | GetAsyncKeyState(i32::from(VK_RBUTTON.0)) } as u16 & 0x8000 != 0;
        let clicked = selection_changed && mouse;
        let passed = self.passed.get();
        let mut recent = !clicked && passed.is_some_and(|p| p.at.elapsed() < Duration::from_millis(500));
        // 選択位置が同じでも、文字の置換で画面上の座標は変わる
        let update_position = selection_changed || recent;
        let passed_char = passed.and_then(|p| p.ch);
        if passed_char.is_some() {
            // キャレットの直前の更新を確かめ、打鍵は最初の通知だけに結び付ける
            recent = recent && selection_changed && text_changed_before_caret(cookie, context, record);
            self.passed.set(None);
        } else {
            self.forget_passed_char();
        }
        let caret = Caret {
            moved: selection_changed || recent,
            passed_key: if recent { passed.map(|p| u32::from(p.vk)) } else { selection_changed.then_some(0) },
            passed_char: if recent { passed_char.map_or(0, u32::from) } else { 0 },
            ctrl: recent && passed.is_some_and(|p| p.ctrl),
            ..Caret::default()
        };
        let smooth = self.smooth_caret.get() && update_position;
        let anchor = if smooth { tsf::caret_rect(cookie, context) } else { None };
        if let Some(output) = self.send(EventKind::CaretMoved { caret }, Some(&field), QUERY_TIMEOUT, true, anchor) {
            self.apply_state(&output.state, Some(&field));
            self.update_lang_bar();
        }
        if smooth {
            // 通知の時点ではアプリの描き直しの前の古い座標・空の四角形のことがあるので、1 回だけ後で読み直す
            self.defer_caret();
        }
    }

    // ---- 入力欄の種類 ----

    fn read_field(&self, cookie: u32, context: &ITfContext) -> Read {
        match tsf::read_scope(cookie, context) {
            Scope::Password => Read::Password,
            Scope::Unreadable => Read::Unreadable,
            scope => Read::Field(self.field_text(cookie, context, scope == Scope::Private)),
        }
    }

    /// 入力欄の事実。キャレット (変換中なら変換中の文字) の前と後ろの文字・変換中か・選んでいる文字
    fn field_text(&self, cookie: u32, context: &ITfContext, private: bool) -> Field {
        let composing = self.composing();
        let anchor = match composing.as_ref().filter(|c| tsf::same(&c.context, context)) {
            Some(c) => unsafe { c.composition.GetRange() }.ok(),
            None => tsf::selection(cookie, context).map(|s| s.range),
        };
        if anchor.is_none() {
            log!("キャレットの前の文字を読めません");
        }
        // 選んでいる文字 (変換キーで再変換する)
        // IME を使わない欄の文字は送らない
        let readable = anchor.as_ref().filter(|_| !tsf::disabled(context));
        let selection = readable.filter(|_| composing.is_none()).and_then(|a| tsf::text(cookie, a, 1000));
        let surrounding = readable.and_then(|a| tsf::surrounding(cookie, a));
        Field::Read(FieldText {
            surrounding: surrounding.map(|(before, after)| (before.to_string_lossy(), after.to_string_lossy())),
            composing: composing.is_some(),
            selection: selection.map(|s| s.to_string_lossy()),
            private,
        })
    }

    /// 欄の種類を読んだ結果を、送る欄の事実にする (パスワード欄・読めない欄は、周辺の文字を読まない)
    fn field_for(&self, cookie: u32, context: &ITfContext, scope: Scope) -> Option<Field> {
        match scope {
            Scope::Password => Some(Field::Password),
            Scope::Private => Some(self.field_text(cookie, context, true)),
            Scope::Unreadable => Some(Field::PrivateUnread),
            Scope::Regular => None,
        }
    }

    /// キーを受け取る前の読み取り専用のセッションで、入力欄の種類を読む。開けなければ通常欄 (キーの処理の中で読み直す)
    fn probe_scope(&self, context: &ITfContext) -> Scope {
        session::now(context, self.client, Access::Read, |cookie| tsf::read_scope(cookie, context)).unwrap_or(Scope::Regular)
    }

    // ---- 日本語 / 英数 ----

    fn open_close(&self) -> Option<ITfCompartment> {
        let compartments = self.thread.cast::<ITfCompartmentMgr>().ok()?;
        unsafe { compartments.GetCompartment(&GUID_COMPARTMENT_KEYBOARD_OPENCLOSE) }.ok()
    }

    /// TSF の IME の開閉 (OS の事実)。何もしないプロセスでは閉じたまま
    fn open(&self) -> bool {
        !self.secure && self.open_close().and_then(|c| unsafe { c.GetValue() }.ok()).and_then(|v| tsf::i4(&v)).is_some_and(|v| v != 0)
    }

    pub fn on_change(&self, guid: &GUID) {
        if *guid != GUID_COMPARTMENT_KEYBOARD_OPENCLOSE {
            return;
        }
        let open = self.open();
        log!("入力モード: {}", if open { "日本語" } else { "英数" });
        if !open && self.composing().is_some() {
            self.commit_async(false, false);
        }
        // アプリ・Windows・Meltype.exe のキーボードフック (左右の Alt) が開閉を変えた: 次のキーを受け取るかが変わるので、すぐに伝える
        if !self.setting_open.get() && !self.secure {
            self.sync(false);
        }
        self.update_lang_bar();
    }

    fn set_open(&self, open: bool) {
        if open == self.open() {
            return;
        }
        let Some(compartment) = self.open_close() else { return };
        self.setting_open.set(true);
        // 中で OnChange が呼ばれる
        let _ = unsafe { compartment.SetValue(self.client, &tsf::variant_i4(i32::from(open))) };
        self.setting_open.set(false);
    }

    /// 応答の開閉をコンパートメントに入れる (編集セッションの外で)
    fn flush_open(&self) {
        if let Some(open) = self.pending_open.take() {
            self.set_open(open);
        }
        self.update_lang_bar();
    }

    fn update_lang_bar(&self) {
        let button = self.lang_bar.borrow().clone();
        if let Some(button) = button {
            button.update();
        }
    }

    /// タスクバーのボタンから日本語 ⇔ 英数を切り替える。context が None なら、フォーカスのある入力欄を使う
    pub fn toggle_input_mode(&self, context: Option<ITfContext>) {
        if self.secure {
            return;
        }
        let context = context.or_else(|| tsf::focused(&self.thread));
        if self.input_context().is_some_and(|held| !tsf::same_option(Some(&held), context.as_ref())) {
            self.commit_on_focus_loss();
        }
        self.resume_or_commit(context.as_ref());
        let mut sent = false;
        if let Some(context) = &context {
            let _ = session::now(context, self.client, Access::Write, |cookie| {
                self.prepare_composition(cookie, context);
                let field = match self.read_field(cookie, context) {
                    Read::Field(field) => field,
                    read => {
                        if matches!(read, Read::Password) {
                            self.finish_password_transition(cookie, context);
                        }
                        sent = true;
                        return;
                    }
                };
                let anchor = tsf::caret_rect(cookie, context);
                self.own_edit.set(true);
                if let Some(output) = self.send(EventKind::ModeToggleRequested, Some(&field), KEY_TIMEOUT, false, anchor) {
                    self.apply_output(cookie, context, &output, Some(&field), false);
                    sent = true;
                }
            });
            self.own_edit.set(false);
        }
        // Meltype.exe につながらない (管理者として動くアプリなど): 開閉だけを切り替える
        if !sent {
            if self.holds_input() {
                self.commit_on_focus_loss();
            }
            self.pending_open.set(Some(!self.open()));
        }
        self.flush_open();
    }

    // ---- Meltype.exe とのやり取り ----

    /// 出来事を送って応答を読む。読めなければ None (つながらない・時間切れ・別ビルドの Meltype.exe)
    fn send(&self, kind: EventKind, field: Option<&Field>, timeout: Duration, optional: bool, anchor: Option<Rect>) -> Option<Output> {
        // Password を送ると Core は未確定入力を捨てる。応答を待つ前に変換を切り離し、
        // 遅れて動く旧欄の確定が空の応答で表示済みの文字を消したり、旧欄の属性を送り直したりしないようにする
        if field.is_some_and(Field::is_password) {
            if self.resumable().is_some() {
                self.input.replace(Input::Idle);
            }
            if self.composing().is_some() {
                self.end_composition_async(None);
            }
        }
        let event = Event::new(&self.instance, self.open(), field, kind);
        let request = Request::Event { thread: unsafe { GetCurrentThreadId() }, anchor, event }.to_json(implementation_id());
        let response = self.pipe.borrow_mut().transact(&request, timeout, optional)?;
        match Response::parse(&response) {
            Some(Response::Output(output)) => {
                self.smooth_caret.set(output.smooth_caret);
                Some(*output)
            }
            Some(Response::Stale) => {
                // この impl は Meltype.exe と別ビルド: stub に差し替えを求める (差し替わるまでは、時間切れと同じ扱い)
                if !self.stub.is_invalid() {
                    let _ = unsafe { PostMessageW(Some(self.stub), STUB_IMPL_STALE, WPARAM(0), LPARAM(0)) };
                }
                None
            }
            None => {
                log!("応答を読めません");
                None
            }
        }
    }

    /// 応答の状態を覚える。field は、その出来事で送った欄の事実
    fn apply_state(&self, state: &State, field: Option<&Field>) {
        let password = field.map_or(self.server.borrow().handling() == Some(Handling::Password), Field::is_password);
        let handling = if password {
            self.passed.set(None);
            Handling::Password
        } else if state.handles_input {
            Handling::Active
        } else {
            Handling::Inactive
        };
        let previous = self.server.borrow().handling();
        if previous.is_none_or(|p| (p == Handling::Active) != (handling == Handling::Active)) {
            log!("Meltype.exe: {}", if handling == Handling::Active { "受け持ちます" } else { "受け持ちません" });
        }
        self.server.replace(Server::Known(Known {
            handling,
            japanese: state.language_mode == LanguageMode::Japanese,
            capture: state.capture.clone(),
        }));
        self.refresh_preserved_keys();
        if handling == Handling::Active && state.ime_open != self.open() {
            self.pending_open.set(Some(state.ime_open));
        }
    }

    /// 状態を受け取る。応答が遅ければ待たない (次のキーで受け取る)。
    /// entered: 入力欄にフォーカスが入った。入力欄の事実も送る (アプリ別設定・コードの行で、受け持つか・入力モードを表示するかが変わる)
    fn sync(&self, entered: bool) {
        let mut field = None;
        let mut anchor = None;
        if entered && let Some(context) = tsf::focused(&self.thread) {
            let _ = session::now(&context, self.client, Access::Read, |cookie| {
                // パスワード欄の文字は読まずに、パスワード欄であることだけを伝える
                field = match self.read_field(cookie, &context) {
                    Read::Field(field) => Some(field),
                    Read::Password => Some(Field::Password),
                    Read::Unreadable => None,
                };
                anchor = tsf::caret_rect(cookie, &context);
            });
        }
        let kind =
            if entered { EventKind::CaretMoved { caret: Caret { focus_entered: true, ..Caret::moved(false) } } } else { EventKind::StateRequested };
        let anchor = anchor.filter(|_| field.is_some());
        if let Some(output) = self.send(kind, field.as_ref(), QUERY_TIMEOUT, true, anchor) {
            self.apply_state(&output.state, field.as_ref());
        }
        self.flush_open();
    }

    // ---- メッセージ用のウィンドウ (Meltype.exe と背景のスレッドからの知らせを、IME のスレッドで受ける) ----

    fn create_message_window(&self) {
        static REGISTERED: std::sync::OnceLock<bool> = std::sync::OnceLock::new();
        // Meltype.exe (TipServer) は、このクラス名で入力スレッドのウィンドウを探す
        let class = w!("Meltype.Tip.Messages");
        let registered = *REGISTERED.get_or_init(|| {
            let wc = WNDCLASSW { lpfnWndProc: Some(message_proc), hInstance: instance(), lpszClassName: class, ..Default::default() };
            unsafe { RegisterClassW(&wc) != 0 }
        });
        if !registered {
            return;
        }
        let owner = Box::into_raw(Box::new(self.me.clone()));
        let window = unsafe {
            CreateWindowExW(
                WINDOW_EX_STYLE(0),
                class,
                w!(""),
                WINDOW_STYLE(0),
                0,
                0,
                0,
                0,
                Some(HWND_MESSAGE),
                None,
                Some(instance()),
                Some(owner.cast()),
            )
        };
        match window {
            Ok(window) => self.window.set(Some(window)),
            Err(_) => drop(unsafe { Box::from_raw(owner) }),
        }
    }

    fn destroy_message_window(&self) {
        self.pending_caret.set(None);
        if let Some(window) = self.window.take() {
            let _ = unsafe { DestroyWindow(window) };
        }
        // 背景のスレッドは Ime にも TSF にも触れない。DLL を解放する前に通信の終わりを待つ
        if let Some(Waiter::Waiting(worker)) = self.waiter.take() {
            let _ = worker.join();
        }
        self.caret_pipe.borrow_mut().close();
    }

    fn on_message(&self, window: HWND, message: u32, wparam: WPARAM, lparam: LPARAM) -> bool {
        match message {
            CONVERSION_DONE => self.finish_conversion_wait(),
            ALT_KEY => self.handle_alt_key(wparam.0 as u8, lparam.0 as usize),
            // 受け持たない間はキーを Meltype.exe に送らないので、一時停止が解けたことをキーの応答では知れない (#2675)
            SETTINGS_CHANGED => {
                if !self.secure && !self.active() {
                    self.sync(true);
                }
            }
            SEND_CARET => {
                if let Some(caret) = self.pending_caret.take() {
                    self.send_caret_position(caret);
                }
            }
            WM_TIMER if wparam.0 == DEFERRED_CARET_TIMER => {
                let _ = unsafe { KillTimer(Some(window), DEFERRED_CARET_TIMER) };
                self.query_and_send_caret_async();
            }
            _ => return false,
        }
        true
    }

    /// 編集の後に描き直すアプリのために、16ms 後に 1 回だけキャレットの位置を読み直す
    fn defer_caret(&self) {
        if let Some(window) = self.window.get() {
            unsafe { SetTimer(Some(window), DEFERRED_CARET_TIMER, 16, None) };
        }
    }

    // ---- スムーズカーソル ----

    fn caret_usable(&self, caret: &Rect) -> bool {
        self.smooth_caret.get() && self.active() && caret.is_caret() && (caret.left != 0 || caret.top != 0)
    }

    fn send_caret_position(&self, caret: Rect) {
        if !self.caret_usable(&caret) {
            return;
        }
        let request = Request::Caret { thread: unsafe { GetCurrentThreadId() }, caret }.to_json(implementation_id());
        self.caret_pipe.borrow_mut().transact(&request, Duration::from_millis(50), true);
    }

    /// 編集セッション (文書ロック) の中からは直接パイプを待たず、ロックを解いてから送る
    fn post_caret_position(&self, caret: Option<Rect>) {
        let (Some(caret), Some(window)) = (caret, self.window.get()) else { return };
        if !self.caret_usable(&caret) {
            return;
        }
        if self.pending_caret.replace(Some(caret)).is_none() {
            let _ = unsafe { PostMessageW(Some(window), SEND_CARET, WPARAM(0), LPARAM(0)) };
        }
    }

    fn query_and_send_caret_async(&self) {
        if self.secure || !self.smooth_caret.get() || !self.active() {
            return;
        }
        let Some(context) = tsf::focused(&self.thread) else { return };
        let me = self.me.clone();
        let target = context.clone();
        session::later(&context, self.client, Access::Read, When::Whenever, move |cookie| {
            if let Some(ime) = me.upgrade()
                && !tsf::disabled(&target)
            {
                ime.post_caret_position(tsf::caret_rect(cookie, &target));
            }
        });
    }

    // ---- 背景の変換 ----

    fn start_conversion_wait(&self) {
        let (Some(c), Some(window)) = (self.composing(), self.window.get()) else { return };
        if !tsf::has_focus(&self.thread, &c.context) {
            return;
        }
        // 待っている間 (Waiting) は、そのスレッドの終わり (CONVERSION_DONE) を待つ
        let mut pipe = match self.waiter.take() {
            Some(Waiter::Idle(pipe)) => pipe,
            waiting => {
                self.waiter.replace(waiting);
                return;
            }
        };
        let request = Request::Wait { generation: self.generation.get().unwrap_or(-1) }.to_json(implementation_id());
        let window = window.0 as isize;
        let spawned = std::thread::Builder::new().name("Meltype conversion wait".into()).spawn(move || {
            // optional: wait は Meltype.exe が最大 250ms 持つので、時間切れは Meltype.exe が止まっているときだけ
            let generation = pipe.transact(&request, Duration::from_millis(1000), true).and_then(|r| parse_generation(&r));
            let _ = unsafe { PostMessageW(Some(HWND(window as *mut _)), CONVERSION_DONE, WPARAM(0), LPARAM(0)) };
            (pipe, generation)
        });
        match spawned {
            Ok(worker) => self.waiter.replace(Some(Waiter::Waiting(worker))),
            Err(_) => {
                log!("変換の結果を待つスレッドを開始できません");
                self.waiter.replace(Some(Waiter::Idle(Pipe::default())))
            }
        };
    }

    fn finish_conversion_wait(&self) {
        let Some(Waiter::Waiting(worker)) = self.waiter.take() else { return };
        let (mut pipe, generation) = worker.join().unwrap_or_else(|_| (Pipe::default(), None));
        let composing = self.composing();
        if composing.is_none() {
            // 入力していない間はつながりを持たない (全アプリの全スレッドの分がつながり続ける)
            pipe.close();
        }
        self.waiter.replace(Some(Waiter::Idle(pipe)));
        // つながらないときは次の反映までやり直さない (Meltype.exe が無いときに空回りしない)
        let Some(generation) = generation else { return };
        // 最初の wait (世代 -1) も、受け付ける前に届いた結果を反映するので変わったことにする
        let changed = self.generation.replace(Some(generation)) != Some(generation);
        let Some(c) = composing else { return };
        if !tsf::has_focus(&self.thread, &c.context) {
            return;
        }
        if changed {
            let me = self.me.clone();
            let target = c.clone();
            session::later(&c.context, self.client, Access::Write, When::Whenever, move |cookie| {
                let Some(ime) = me.upgrade() else { return };
                let context = &target.context;
                if !ime.composing().is_some_and(|now| tsf::same(&now.composition, &target.composition))
                    || !tsf::has_focus(&ime.thread, context)
                    || ime.selection_in_composition(cookie, context) == Some(false)
                {
                    return;
                }
                match tsf::read_scope(cookie, context) {
                    Scope::Password => return ime.finish_password_transition(cookie, context),
                    Scope::Unreadable => return,
                    _ if tsf::disabled(context) => return,
                    _ => {}
                }
                let Some(output) = ime.send(EventKind::ConversionFinished, None, KEY_TIMEOUT, false, None) else { return };
                if output.result.consumed {
                    ime.own_edit.set(true);
                    ime.apply_output(cookie, context, &output, None, false);
                    ime.post_caret_position(tsf::caret_rect(cookie, context));
                } else if let Some(view) = &output.result.view {
                    // 候補を選んでいる間は背景の変換を使わず、今の表示を返す。同じ欄へ戻ったときに隠した候補だけを戻す
                    ime.apply_state(&output.state, None);
                    if ime.active() {
                        ime.show_candidates(cookie, context, view);
                    }
                }
            });
        }
        self.start_conversion_wait();
    }

    // ---- キー ----

    fn captures(&self, vk: u8, param: KeyParam) -> bool {
        keys::captures(&self.server.borrow().capture(), keyboard::shortcut_key(vk, param), keyboard::shortcut_modifiers(param))
    }

    fn unpreserve_keys(&self) {
        let preserved = self.preserved.take();
        if let Ok(keystroke) = self.thread.cast::<ITfKeystrokeMgr>() {
            for (key, guid) in &preserved {
                let key = TF_PRESERVEDKEY { uVKey: u32::from(key.vk), uModifiers: key.modifiers };
                let _ = unsafe { keystroke.UnpreserveKey(guid, &key) };
            }
        }
    }

    /// Meltype.exe から受け取った切り替えキーのうち、修飾キー付きのものを TSF (PreserveKey) に登録し直す
    fn refresh_preserved_keys(&self) {
        let wanted = if self.secure {
            Vec::new()
        } else {
            keys::preserved_keys(&self.server.borrow().capture().shortcuts, keyboard::grave_key() == Some(VK_GRAVE))
        };
        if self.preserved.borrow().iter().map(|(k, _)| *k).eq(wanted.iter().copied()) {
            return;
        }
        self.unpreserve_keys();
        let Ok(keystroke) = self.thread.cast::<ITfKeystrokeMgr>() else { return };
        let mut registered = Vec::new();
        for key in wanted {
            let guid =
                GUID::from_values(0x7118DA00 | u32::from(key.vk), key.modifiers as u16, 0x4AC2, [0xAA, 0x4D, 0xC5, 0x51, 0x17, 0x39, 0x61, 0xC3]);
            let preserved = TF_PRESERVEDKEY { uVKey: u32::from(key.vk), uModifiers: key.modifiers };
            match unsafe { keystroke.PreserveKey(self.client, &guid, &preserved, &[]) } {
                Ok(()) => registered.push((key, guid)),
                Err(e) => log!("ショートカットを登録できません: 0x{:02X} ({e})", key.vk),
            }
        }
        self.preserved.replace(registered);
    }

    pub fn on_preserved_key(&self, context: Option<&ITfContext>, guid: &GUID) -> bool {
        let Some(key) = self.preserved.borrow().iter().find(|(_, g)| g == guid).map(|(k, _)| *k) else { return false };
        let scan = if keys::normalize(key.vk) == VK_HANKAKU || key.vk == VK_GRAVE {
            0x29
        } else {
            unsafe { MapVirtualKeyExW(u32::from(key.vk), MAPVK_VK_TO_VSC, Some(GetKeyboardLayout(0))) }
        };
        let param = KeyParam(LPARAM((scan as isize) << 16));
        let slot = usize::from(keyboard::shortcut_key(key.vk, param));
        if key.on_key_up() {
            return std::mem::take(&mut self.eaten.borrow_mut()[slot]);
        }
        if self.secure || context.is_none_or(tsf::disabled) || keyboard::down(VK_LWIN) || keyboard::down(VK_RWIN) || !self.captures(key.vk, param) {
            return false;
        }
        let repeat = std::mem::replace(&mut self.eaten.borrow_mut()[slot], true);
        self.handle_key(context, keyboard::shortcut_key(key.vk, param), param, 0, repeat, true);
        keyboard::mask_system_modifier();
        true
    }

    /// 受け取るか。受け取らないときは、アプリに通したキーとして覚える印字文字も返す
    /// test: OnTestKeyDown から (入力欄の種類を読んだ結果を、続く OnKeyDown で使うために覚える)
    fn would_eat(&self, context: Option<&ITfContext>, vk: u32, param: KeyParam, test: bool) -> (bool, Option<char>) {
        let Ok(vk) = u8::try_from(vk) else { return (false, None) };
        if self.secure || (modifier_or_caps(vk) && !self.captures(vk, param)) {
            return (false, None);
        }
        let facts = keyboard::facts(vk, param);
        // メニューのキーは入力欄のキーではないので、前の欄に保持した未確定入力にも渡さない
        if keys::taskbar_key(&facts) {
            return (false, None);
        }
        // アプリが確定した打ちかけの文字があれば、このキーの前に、変換中に戻すか確定したことにする
        self.resume_or_commit(context);
        // VK_PACKET: ほかのソフト (パスワード管理・AutoHotkey など) が送り込んだ文字。送り直せないので受け取らずに通す。
        // 変換中なら、変換中の文字の中に入って食い違わないように、先に確定する (キャレットは動かさず、前の語も確定し直さない)
        if vk == VK_PACKET.0 as u8 || vk == VK_PROCESSKEY.0 as u8 {
            if vk == VK_PACKET.0 as u8 && self.composing().is_some() && !self.commit_now(true, false) {
                self.commit_async(true, false);
            }
            return (false, None);
        }
        // フォーカスの通知より先に別の欄のキーが来た場合も、旧欄を確定または切り離してから新しい入力を始める
        if self.composing().is_some_and(|c| !tsf::same_option(Some(&c.context), context)) {
            self.commit_on_focus_loss();
        }
        if self.server.borrow().handling() == Some(Handling::Password) {
            // 同じ入力欄が通常欄へ戻ったときも、最初の打鍵の前に状態を受け取り直す
            let Some(context) = context.filter(|c| !tsf::disabled(c)) else { return (false, None) };
            let _ = session::now(context, self.client, Access::Read, |cookie| {
                if let Read::Field(field) = self.read_field(cookie, context)
                    && let Some(output) = self.send(EventKind::StateRequested, Some(&field), QUERY_TIMEOUT, true, None)
                {
                    self.apply_state(&output.state, Some(&field));
                }
            });
            if self.server.borrow().handling() == Some(Handling::Password) {
                return (false, None);
            }
        }
        let capture = self.server.borrow().capture();
        // 受け取るように言われたキー (Space・半角/全角・切り替えキーなど) は、変換中でもそうでなくても、意味は Meltype.exe が決める
        if self.composing().is_some() {
            // IME が無効になったときは変換を終える。同期の編集ができなければ、キーの処理で終えてから送り直す
            if context.is_none_or(tsf::disabled) {
                return (!self.commit_now(true, false), None);
            }
            return match keys::composing(&capture, &facts, keyboard::held()) {
                ComposingKey::Eat => (true, None),
                ComposingKey::CommitAndPass => (!self.commit_now(false, false), None),
            };
        }
        let handles = self.server.borrow().handling().map(|h| h == Handling::Active);
        match keys::idle(&capture, handles, &facts, context.is_some_and(tsf::disabled), context.is_some()) {
            Idle::Shortcut => (true, None),
            Idle::Pass(keys::Pass::NotCaptured) => (false, facts.ch),
            Idle::Pass(_) => (false, None),
            Idle::Text => {
                let Some(context) = context else { return (false, facts.ch) };
                // OnTestKeyDown で読んだ結果は、続く同じキー・同じ入力欄の OnKeyDown で 1 回だけ使う (ほかのキー・入力欄には使わない)
                let cached =
                    self.probe.take().filter(|p| !test && p.vk == vk && p.context == *context && p.at.elapsed() < Duration::from_millis(200));
                let scope = cached.map_or_else(|| self.probe_scope(context), |p| p.scope);
                if test {
                    self.probe.replace(Some(Probe { vk, context: context.clone(), at: Instant::now(), scope }));
                }
                match scope {
                    Scope::Password => {
                        log!("パスワードの入力欄なので、キーを通します");
                        self.committed_outside(Some(&Field::Password));
                        (false, facts.ch)
                    }
                    Scope::Unreadable => (false, facts.ch),
                    Scope::Regular | Scope::Private => (true, facts.ch),
                }
            }
        }
    }

    pub fn on_test_key_down(&self, context: Option<&ITfContext>, vk: u32, param: KeyParam) -> bool {
        if let Ok(vk8) = u8::try_from(vk)
            && self.reinjector.borrow_mut().arrived(vk8)
        {
            // アプリによっては、このあと OnKeyDown も呼ぶ
            self.pass_through.set(Some((vk8, Instant::now())));
            return false;
        }
        self.pass_through.set(None);
        let (eat, ch) = self.would_eat(context, vk, param, true);
        // アプリにそのまま渡すキー (BackSpace・矢印・Enter・Space など) はキャレットを動かす (編集の通知で Meltype.exe に伝える)
        if eat {
            self.forget_passed_char();
        } else if let Ok(vk) = u8::try_from(vk)
            && !modifier_or_caps(vk)
        {
            self.remember_passed(context, vk, ch);
        }
        eat
    }

    pub fn on_key_down(&self, context: Option<&ITfContext>, vk: u32, param: KeyParam) -> bool {
        let Ok(vk8) = u8::try_from(vk) else { return false };
        let passed_through = self.pass_through.take().is_some_and(|(v, at)| v == vk8 && at.elapsed() < Duration::from_millis(500));
        if passed_through || self.reinjector.borrow_mut().arrived(vk8) {
            return false;
        }
        let (eat, ch) = self.would_eat(context, vk, param, false);
        if !eat {
            if !modifier_or_caps(vk8) {
                self.remember_passed(context, vk8, ch);
            }
            return false;
        }
        self.forget_passed_char();
        let slot = usize::from(keyboard::shortcut_key(vk8, param));
        let repeat = std::mem::replace(&mut self.eaten.borrow_mut()[slot], true);
        if self.captures(vk8, param) {
            let ch = if vk8 == VK_SPACE { u16::from(b' ') } else { 0 };
            self.handle_key(context, keyboard::shortcut_key(vk8, param), param, ch, repeat, true);
            keyboard::mask_system_modifier();
            return true;
        }
        self.handle_key(context, vk8, param, keyboard::char_of(vk8, param), repeat, false);
        true
    }

    /// 受け取ったキーを離したことも受け取る。test なら覚えたまま
    pub fn on_key_up(&self, vk: u32, param: KeyParam, test: bool) -> bool {
        let mut eaten = self.eaten.borrow_mut();
        // VK_KANJI は解放の通知が来ない環境があるので、Alt を離したら次の操作を受け付ける
        if [VK_MENU.0, VK_LMENU.0, VK_RMENU.0].contains(&(vk as u16)) {
            eaten[usize::from(VK_HANKAKU)] = false;
        }
        let Ok(vk) = u8::try_from(vk) else { return false };
        let slot = usize::from(keyboard::shortcut_key(vk, param));
        if test { eaten[slot] } else { std::mem::take(&mut eaten[slot]) }
    }

    /// 受け取ったキーを Meltype.exe に送り、応答を入力欄に反映する。
    /// listed: 受け取るように言われたキー (入力モードを表示する位置も送る)。repeat: 押したままの自動の繰り返し
    fn handle_key(&self, context: Option<&ITfContext>, vk: u8, param: KeyParam, ch: u16, repeat: bool, listed: bool) {
        let held = keyboard::held();
        let mut failed = false;
        let mut consumed = true;
        let mut inserted = false;
        let mut carets: Option<(Option<Rect>, Option<Rect>)> = None;
        let session = context.map(|context| {
            session::now(context, self.client, Access::Write, |cookie| {
                // 復帰の通知の中で読めなかった場合も、Core に次のキーを送る前に未確定範囲からの離脱を確かめる
                self.prepare_composition(cookie, context);
                // 受け取る前に読んだ属性は変わることがある。編集セッションで読み直してから打鍵を送る
                let field = match self.read_field(cookie, context) {
                    Read::Field(field) => field,
                    read => {
                        if matches!(read, Read::Password) {
                            self.finish_password_transition(cookie, context);
                        }
                        consumed = false;
                        log!("パスワードの入力欄なので何もしません");
                        return;
                    }
                };
                if tsf::disabled(context) {
                    self.commit_in_session(cookie, context, true, false);
                    consumed = false;
                    return;
                }
                let smooth = self.smooth_caret.get();
                // 受け取るように言われたキーは、入力モードを表示する位置も送る。スムーズカーソルでは編集の前後の比較に使う
                let before = if listed || smooth { tsf::caret_rect(cookie, context) } else { None };
                self.own_edit.set(true);
                let scan = param.scan();
                let key = Key {
                    vk: u32::from(vk),
                    ch: u32::from(ch),
                    physical: (scan != 0).then(|| Physical::windows(scan, param.extended())),
                    shift: held.shift,
                    ctrl: held.ctrl,
                    alt: held.alt,
                    command: held.win,
                    caps_lock: keyboard::caps_lock(),
                    repeat,
                };
                let typed = char::from_u32(u32::from(ch));
                let Some(output) = self.send(EventKind::KeyPressed { key }, Some(&field), KEY_TIMEOUT, false, if listed { before } else { None })
                else {
                    // Meltype.exe が応答しない: 変換中の文字はそのまま確定する。打った文字はここで入れる
                    // (送り直すと、その間に打った次のキーより後に届いて順番が入れ替わる)
                    failed = true;
                    self.server.replace(Server::Unknown);
                    self.candidates.hide();
                    self.end_composition(cookie);
                    if ch >= 0x20 && !held.system() {
                        inserted = self.insert_at_caret(cookie, context, &[ch]);
                    }
                    return;
                };
                consumed = self.apply_output(cookie, context, &output, Some(&field), false);
                // 英数で使わなかった文字は、送り直さずにここで入れる (送り直しが届かないアプリがある)
                let result = &output.result;
                if !consumed
                    && !self.open()
                    && typed.is_some_and(|c| (' '..='~').contains(&c))
                    && vk != VK_SPACE
                    && !held.system()
                    && result.commits.is_empty()
                    && result.view.is_none()
                {
                    inserted = self.insert_at_caret(cookie, context, &[ch]);
                    if !inserted {
                        log!("英数の文字を直接入力できませんでした。キーをアプリへ送り直します");
                    }
                }
                if self.smooth_caret.get() && self.active() && (consumed || inserted) {
                    carets = Some((before, tsf::caret_rect(cookie, context)));
                }
            })
        });
        // 同期の編集セッションの終わりの通知 (OnEndEdit) はもう来ている。何も変えなかったときに印が残らないように戻す
        self.own_edit.set(false);
        if let Some((before, after)) = carets {
            match after {
                Some(after) if after.is_caret() && Some(after) != before => self.send_caret_position(after),
                // 編集セッションを終えてから描画の位置を変えるアプリ向けに、1 回だけ後で読む
                _ => self.defer_caret(),
            }
        }
        match session {
            Some(Ok(())) if failed => log!("Meltype.exe から応答が来ないので、打った文字をそのまま入れました"),
            Some(Ok(())) => {}
            _ => {
                log!("編集セッションを始められません");
                failed = true;
                // キーを送り直す前に、変換中の文字を確定する (キャレットは動かさない)
                if self.composing().is_some() {
                    self.commit_async(true, false);
                }
            }
        }
        // Meltype.exe につながらない (管理者として動くアプリなど) ときの 半角/全角・英数・かな: 開閉だけを切り替え、アプリには通さない
        // (アプリに通すと、PowerShell (PSReadLine) は文字の無いキーを @ として入れる)
        let key = keys::normalize(vk);
        let mode_key = [VK_HANKAKU, VK_GRAVE, VK_EISU, VK_KANA].contains(&key);
        if failed && mode_key && !repeat {
            self.pending_open.set(Some(match key {
                VK_EISU => false,
                VK_KANA => true,
                _ => !self.open(),
            }));
        }
        self.flush_open();
        // Meltype.exe が使わなかったキーは、アプリに送り直す
        if !inserted && (if failed { !mode_key } else { !consumed }) {
            self.reinject(vk);
        }
    }

    fn insert_at_caret(&self, cookie: u32, context: &ITfContext, text: &[u16]) -> bool {
        tsf::selection(cookie, context).is_some_and(|s| self.write_commit(cookie, context, &s.range, text, 0, false).0)
    }

    /// 左右の Alt (VK_LMENU / VK_RMENU) の押下・解放を本体に送る (ImeCapture.AltKeys)。キーのシンクには Alt (WM_SYSKEYDOWN) が届かないので、
    /// Meltype.exe の低レベルフックが見て ALT_KEY で知らせる (TipServer.OnKey)。単独押しかは本体が決め、解放は Meltype.exe が送り直す
    fn handle_alt_key(&self, vk: u8, flags: usize) {
        let kind = || {
            if flags & ALT_RELEASED != 0 {
                EventKind::KeyReleased { key: KeyRelease { vk: u32::from(vk), interrupted: flags & ALT_INTERRUPTED != 0 } }
            } else {
                EventKind::KeyPressed {
                    key: Key {
                        vk: u32::from(vk),
                        alt: true,
                        shift: flags & ALT_SHIFT != 0,
                        ctrl: flags & ALT_CTRL != 0,
                        command: flags & ALT_COMMAND != 0,
                        ..Key::default()
                    },
                }
            }
        };
        let context = tsf::focused(&self.thread);
        // Alt の単独押しでも未確定の文字を確定し得る。適用先が無い間に Core だけを確定させない
        if self.input_context().is_some_and(|held| !tsf::same_option(Some(&held), context.as_ref())) {
            self.commit_on_focus_loss();
        }
        self.resume_or_commit(context.as_ref());
        // 単独押しで切り替えるときは変換中の文字を確定するので、入力欄を書き換えられる編集で送る
        let mut sent = false;
        if let Some(context) = &context {
            let result = session::now(context, self.client, Access::Write, |cookie| {
                self.prepare_composition(cookie, context);
                // パスワード欄の文字は読まずに、パスワード欄であることだけを伝える
                let field = match self.read_field(cookie, context) {
                    Read::Field(field) => field,
                    read => {
                        if matches!(read, Read::Password) {
                            self.finish_password_transition(cookie, context);
                        }
                        sent = true;
                        return;
                    }
                };
                let anchor = tsf::caret_rect(cookie, context);
                self.own_edit.set(true);
                if let Some(output) = self.send(kind(), Some(&field), KEY_TIMEOUT, false, anchor) {
                    sent = true;
                    self.apply_output(cookie, context, &output, Some(&field), false);
                }
            });
            self.own_edit.set(false);
            if let Err(e) = result {
                log!("編集セッションを始められません: {e}");
            }
        }
        // 入力欄が無い・編集できない: 本体には知らせる (押下と解放が対にならないと、次の単独押しを見分けられない)
        if !sent {
            // 編集できない場合も、保持した入力を残したまま確定の結果を捨てない
            if self.holds_input() {
                self.commit_on_focus_loss();
            }
            if let Some(output) = self.send(kind(), None, KEY_TIMEOUT, true, None) {
                self.apply_state(&output.state, None);
            }
        }
        self.flush_open();
    }

    fn remember_passed(&self, context: Option<&ITfContext>, vk: u8, ch: Option<char>) {
        // 通常欄に戻った直後の通知にも、秘密欄で通したキーを持ち越さない
        if !self.active() || context.is_none_or(tsf::disabled) {
            self.passed.set(None);
            return;
        }
        // 文字を生むキーでも、Esc や Enter は制御文字なので文字としては送らない (キーの番号だけを送る)
        let ch = ch.filter(char::is_ascii_graphic);
        self.passed.set(Some(Passed { vk, ch, ctrl: keyboard::down(VK_CONTROL), at: Instant::now() }));
        // 確定のあとの BackSpace・矢印などで編集の通知を送らない・描き直しを遅らせるアプリ向けに、1 回だけ位置を読む
        let moves_caret = [VK_BACK, VK_DELETE, VK_LEFT, VK_RIGHT, VK_UP, VK_DOWN, VK_HOME, VK_END, VK_RETURN].iter().any(|k| k.0 == u16::from(vk));
        if self.smooth_caret.get() && moves_caret {
            self.defer_caret();
        }
    }

    /// 受け取ったキーを使わなかった: アプリに送り直す (Ctrl などは押されたままなので、組み合わせもそのまま届く)
    fn reinject(&self, vk: u8) -> bool {
        self.eaten.borrow_mut()[usize::from(vk)] = false;
        self.reinjector.borrow_mut().send(vk)
    }

    // ---- 入力欄への反映 ----

    /// 応答を入力欄に反映する (編集セッションの中で)。使ったキーなら true。
    /// keep_caret: 確定したあと、キャレットを動かさない (クリック・別の入力欄で確定したとき)
    fn apply_output(&self, cookie: u32, context: &ITfContext, output: &Output, field: Option<&Field>, keep_caret: bool) -> bool {
        self.apply_state(&output.state, field);
        self.apply(cookie, context, &output.result, keep_caret);
        output.result.consumed
    }

    /// アプリ (や、確定できない前の入力欄) が変換中の文字を表示のまま確定した: Meltype.exe も確定したことにする
    fn committed_outside(&self, field: Option<&Field>) {
        if self.secure {
            return;
        }
        if let Some(output) = self.send(EventKind::CommittedByApp { caret: Caret::moved(false) }, field, KEY_TIMEOUT, false, None) {
            self.apply_state(&output.state, field);
        }
    }

    fn apply(&self, cookie: u32, context: &ITfContext, result: &Outcome, keep_caret: bool) {
        // 1 つの応答の中の確定は、前の確定の後ろに続けて入れる (クリックで確定したときは、キャレットがもうクリックした所にあるので、
        // キャレットの位置に入れると、クリックした所に入ったり、選んでいた文字を上書きしたりする)
        let mut next: Option<ITfRange> = None;
        let continues_after = result.view.as_ref().is_some_and(|v| !v.text.is_empty());
        for (i, commit) in result.commits.iter().enumerate() {
            // 確定し直すときの、キャレットの前の消す文字 (本体が照合済み)
            let delete_before = commit.remove_before.as_ref().map_or(0, Wide::len);
            let mut caret_back = commit.move_caret_back;
            let mut caret_after_commit = 0;
            if caret_back > 0 && tsf::transitory(context) {
                // Chromium は次の変換の開始位置を確定範囲の境界に使う。続きがあるときは閉じ括弧の後ろから入力する。
                // 一時的なコンテキストでは選択位置を移せないので、入力を消費して括弧だけを確定したときは、確定の後でアプリに左キーを送る
                let continues = i + 1 != result.commits.len() || continues_after;
                if !continues && delete_before == 0 && !keep_caret && result.consumed {
                    caret_after_commit = caret_back;
                }
                caret_back = 0;
            }
            let range = match (self.composing(), &next) {
                (Some(c), _) => unsafe { c.composition.GetRange() }.ok(),
                (None, Some(next)) => tsf::clone(next),
                (None, None) => tsf::selection(cookie, context).map(|s| s.range),
            };
            let Some(range) = range else { continue };
            let moved_caret = match (&commit.remove_before, &commit.current_word) {
                (Some(remove), Some(current)) => {
                    // 確定し直し (今確定した語つき): 今の語をふつうに確定してから、次の編集セッションで、前に確定した文字ごと書き換える。
                    // 同じ編集セッションで変換中の文字の外も書き換えると、Chrome はページに変換の終わり (compositionend) を伝えない。
                    // 変換中の範囲を前に広げて書き換えると、Chrome では TF_E_RANGE_NOT_COVERED で失敗する (#262)
                    let (written, moved) = self.write_commit(cookie, context, &range, current.as_slice(), caret_back, keep_caret);
                    if !written {
                        continue;
                    }
                    // 今の語の後ろの位置を覚えておき、書き換えるときにキャレットがそこにあるかを確かめる
                    // (後ろに文字が入っても動かないように、両端とも前に寄せる)
                    if let Some(end) = tsf::collapsed(cookie, &range, true)
                        && unsafe { end.SetGravity(cookie, TF_GRAVITY_BACKWARD, TF_GRAVITY_BACKWARD) }.is_ok()
                    {
                        self.rewrite_before_caret(context, end, Wide::concat(&[remove, current]), commit.text.clone());
                    }
                    moved
                }
                _ => {
                    // 確定し直し: 前に確定した文字を消して入れ直す。前の文字が確定したときのままでなければ (アプリが書き換えた・前の文字を読めない)、
                    // 関係ない文字を消したり、古い文字に重ねて入れたりしないように、確定し直さない (変換中の文字は、次の確定でそのまま確定する)
                    if let Some(remove) = &commit.remove_before
                        && delete_before > 0
                        && !extend_over_previous(cookie, &range, remove)
                    {
                        continue;
                    }
                    let (written, moved) = self.write_commit(cookie, context, &range, commit.text.as_slice(), caret_back, keep_caret);
                    if !written {
                        continue;
                    }
                    if caret_after_commit > 0 {
                        self.move_caret_after_commit(cookie, context, &range, &commit.text, caret_after_commit);
                    }
                    moved
                }
            };
            next = moved_caret.or_else(|| tsf::collapsed(cookie, &range, true));
        }
        match &result.view {
            Some(view) if !view.text.is_empty() => {
                self.apply_composition(cookie, context, view);
                self.show_candidates(cookie, context, view);
            }
            _ => {
                // 変換中の文字を消した (BackSpace で全部消した・Esc で取り消した)。
                // Meltype.exe がこの入力を受け持っていない (一時停止した・つなぎ直して入力の続きが無い) ときは、消さずにそのまま確定する
                if let Some(c) = self.composing() {
                    if self.active()
                        && let Ok(range) = unsafe { c.composition.GetRange() }
                    {
                        tsf::set_text(cookie, &range, &[]);
                    }
                    self.end_composition(cookie);
                }
                self.candidates.hide();
            }
        }
        self.start_conversion_wait();
    }

    /// 一時的なコンテキストで括弧だけを確定したとき、確定の後にアプリへ左キーを送って括弧の中にキャレットを入れる。
    /// 修飾キー・マウスのボタンを押していたら、左キーによる選択範囲の変更やショートカットの実行を避けるため送らない
    fn move_caret_after_commit(&self, cookie: u32, context: &ITfContext, range: &ITfRange, text: &Wide, count: usize) {
        let window = unsafe { GetFocus() };
        let Some(committed) = tsf::clone(range) else { return };
        if window.is_invalid() || count > text.len() || unsafe { committed.SetGravity(cookie, TF_GRAVITY_BACKWARD, TF_GRAVITY_BACKWARD) }.is_err() {
            return;
        }
        let me = self.me.clone();
        let target = context.clone();
        let text = text.clone();
        let window = window.0 as isize;
        session::later(context, self.client, Access::Read, When::Async, move |cookie| {
            let Some(ime) = me.upgrade() else { return };
            // 動くまでに次の入力を始めた・ほかの入力欄に移った・キャレットが動いた・アプリが文字を書き換えたら送らない
            if ime.composing().is_some() || !tsf::focused(&ime.thread).is_some_and(|f| tsf::same(&f, &target)) {
                return;
            }
            let Some(selection) = tsf::selection(cookie, &target) else { return };
            if !tsf::caret_at_end(cookie, &selection.range, &committed) || !tsf::text_is(cookie, &committed, &text) {
                return;
            }
            let mut foreground = GUITHREADINFO { cbSize: size_of::<GUITHREADINFO>() as u32, ..Default::default() };
            let pressed = [VK_SHIFT, VK_CONTROL, VK_MENU, VK_LWIN, VK_RWIN, VK_LBUTTON, VK_RBUTTON]
                .iter()
                .any(|k| unsafe { GetAsyncKeyState(i32::from(k.0)) } as u16 & 0x8000 != 0);
            if unsafe { GetGUIThreadInfo(0, &mut foreground) }.is_err() || foreground.hwndFocus.0 as isize != window || pressed {
                return;
            }
            for _ in 0..count {
                if !ime.reinject(VK_LEFT.0 as u8) {
                    return;
                }
            }
        });
    }

    /// 次の編集セッションで、キャレットの前の expected (前に確定した文字と今確定した語) を text に書き換える
    fn rewrite_before_caret(&self, context: &ITfContext, end: ITfRange, expected: Wide, text: Wide) {
        let me = self.me.clone();
        let target = context.clone();
        session::later(context, self.client, Access::Write, When::Async, move |cookie| {
            let Some(ime) = me.upgrade() else { return };
            // 動くまでに次の語を打ち始めていたら書き換えない
            if ime.composing().is_some() {
                return;
            }
            let Some(selection) = tsf::selection(cookie, &target) else { return };
            // キャレットが今の語の後ろのまま (選んでいない) で、その前が expected のままのときだけ書き換える。
            // キャレットが動いた (同じ文字が並んだ別の所へ動いたときも)・前の文字を読めないときは、今の語を確定したままにする
            if !tsf::caret_at_end(cookie, &selection.range, &end) || !extend_over_previous(cookie, &selection.range, &expected) {
                return;
            }
            ime.mark_own_edit(&target);
            if !ime.write_commit(cookie, &target, &selection.range, text.as_slice(), 0, false).0 {
                ime.own_edit.set(false);
            }
        });
    }

    /// 確定する。(書けたか, 続きの入力位置として選択したキャレット)。
    /// caret_back: 確定した文字の末尾から、キャレットを左へ戻す数。keep_caret なら選択位置を設定しない (アプリが動かした所のまま)
    fn write_commit(
        &self,
        cookie: u32,
        context: &ITfContext,
        range: &ITfRange,
        text: &[u16],
        caret_back: usize,
        keep_caret: bool,
    ) -> (bool, Option<ITfRange>) {
        // Tk には、変換中の文字を消して変換を終えてから、文字を送る (keyboard::is_tk のワークアラウンド)
        if let Some(window) = tsf::window_of(context).filter(|w| keyboard::is_tk(*w)) {
            if let Some(c) = self.composing()
                && let Ok(composing) = unsafe { c.composition.GetRange() }
            {
                tsf::set_text(cookie, &composing, &[]);
            }
            self.end_composition(cookie);
            keyboard::send_text_to_tk(window, text);
            return (true, None);
        }
        if self.composing().is_none() {
            self.start_composition(cookie, context, range, Wide::default());
        }
        tsf::clear_attribute(cookie, context, range);
        let written = tsf::set_text(cookie, range, text);
        let mut moved = None;
        // 同じ編集セッションで、確定した範囲を基準に選択位置を設定する
        if written
            && !keep_caret
            && let Some(caret) = tsf::collapsed(cookie, range, true)
        {
            let inside = (caret_back > 0 && caret_back <= text.len())
                .then(|| {
                    let offset = text.len() - caret_back;
                    let target = tsf::collapsed(cookie, range, false)?;
                    let mut shifted = 0;
                    unsafe { target.ShiftEnd(cookie, offset as i32, &mut shifted, std::ptr::null()) }.ok()?;
                    (shifted as usize == offset).then_some(())?;
                    unsafe { target.Collapse(cookie, TF_ANCHOR_END) }.ok()?;
                    Some(target)
                })
                .flatten();
            match inside {
                Some(target) if tsf::select(cookie, context, &target, TF_AE_END) => moved = Some(target),
                // 内側を指定できない場合も、通常の確定位置から続きの入力を反映する
                _ => {
                    tsf::select_caret(cookie, context, &caret);
                }
            }
        }
        self.end_composition(cookie);
        (written, moved)
    }

    fn start_composition(&self, cookie: u32, context: &ITfContext, range: &ITfRange, shown: Wide) -> bool {
        let Ok(contexts) = context.cast::<ITfContextComposition>() else { return false };
        match unsafe { contexts.StartComposition(cookie, range, &self.sinks.composition) } {
            Ok(composition) => {
                self.input.replace(Input::Composing(Composition { composition, context: context.clone(), shown, converting: false }));
                true
            }
            Err(_) => false,
        }
    }

    fn apply_composition(&self, cookie: u32, context: &ITfContext, view: &View) {
        if self.composing().is_none() {
            let started = tsf::selection(cookie, context).is_some_and(|s| self.start_composition(cookie, context, &s.range, Wide::default()));
            if !started {
                log!("変換中の文字を置けません");
                return;
            }
        }
        let Some(c) = self.composing() else { return };
        let Ok(range) = (unsafe { c.composition.GetRange() }) else { return };
        let written = tsf::set_text(cookie, &range, view.text.as_slice());
        if let Input::Composing(c) = &mut *self.input.borrow_mut() {
            if written {
                c.shown = view.text.clone();
            }
            c.converting = view.converting;
        }
        // 下線: 変換中は文節ごと (選んでいる文節は太線)、打っている途中は点線
        if view.converting && !view.clauses.is_empty() {
            let mut offset = 0;
            for (i, clause) in view.clauses.iter().enumerate() {
                if let Some(part) = tsf::sub_range(cookie, &range, offset, clause.len()) {
                    let attribute = if view.selected_clause == Some(i) { Attribute::Target } else { Attribute::Converted };
                    tsf::set_attribute(cookie, context, &part, self.atom(attribute));
                }
                offset += clause.len();
            }
        } else {
            tsf::set_attribute(cookie, context, &range, self.atom(Attribute::Input));
        }
        // キャレットは変換中の文字の後ろ。読みの途中を直している間は、末尾から caretBack 文字 (UTF-16) 前
        if let Some(caret) = tsf::collapsed(cookie, &range, true) {
            if view.caret_back > 0 {
                tsf::extend_back(cookie, &caret, view.caret_back);
                let _ = unsafe { caret.Collapse(cookie, windows::Win32::UI::TextServices::TF_ANCHOR_START) };
            }
            tsf::select_caret(cookie, context, &caret);
        }
    }

    fn end_composition(&self, cookie: u32) {
        let Some(c) = self.composing() else { return };
        self.input.replace(Input::Idle);
        if let Ok(range) = unsafe { c.composition.GetRange() } {
            tsf::clear_attribute(cookie, &c.context, &range);
        }
        let _ = unsafe { c.composition.EndComposition(cookie) };
    }

    /// アプリが変換を終えた。欄に表示済みの文字はアプリが保持する
    pub fn on_composition_terminated(&self, cookie: u32, composition: &ITfComposition) {
        // 下線が残らないように (その変換中の文字がある入力欄で消す)
        clear_attribute_of(cookie, composition);
        let Some(c) = self.composing().filter(|c| tsf::same(&c.composition, composition)) else {
            // 今の変換中の文字ではない (前の入力欄で手放した変換中の文字): 今の入力の状態には触らない
            self.abandoned.borrow_mut().retain(|a| !tsf::same(&a.composition, composition));
            return;
        };
        // 打っている途中 (変換していない) なら、Meltype.exe の側はまだ確定しない。空のノートに最初の文字を入れたときなどに、
        // アプリが入力欄を作り直して確定してしまうことがある (そのまま確定すると、ka が「kあ」になる)。
        // キャレットがその文字の後ろのままなら、次のキーで変換中に戻して続ける (resume_or_commit)
        let scope = if self.secure { Scope::Unreadable } else { tsf::read_scope(cookie, &c.context) };
        let field = if self.secure { None } else { self.field_for(cookie, &c.context, scope) };
        let mut resumable = None;
        if matches!(scope, Scope::Regular | Scope::Private)
            && !c.converting
            && !tsf::disabled(&c.context)
            && let Ok(range) = unsafe { composition.GetRange() }
            && let Some(text) = tsf::text(cookie, &range, 64).filter(|t| !t.is_empty() && t.len() < 64)
        {
            // 再開まで Private を DLL に保持せず、未確定入力を持つ Core に先に渡す。
            // 応答がなければ Core が同じ未確定入力を持つと分からないので、再開しない
            let core_holds =
                || self.send(EventKind::StateRequested, field.as_ref(), QUERY_TIMEOUT, true, None).is_some_and(|o| o.result.view.is_some());
            if field.is_none() || core_holds() {
                resumable = Some(Resumable { range, context: c.context.clone(), text });
            }
        }
        let resumed = resumable.is_some();
        self.input.replace(resumable.map_or(Input::Idle, Input::Resumable));
        self.candidates.hide();
        log!("アプリが変換中の文字を確定しました");
        if !resumed {
            // 入力欄の文字は、アプリが書き換えたかもしれない: 前に確定した語を、次のキーで確定し直さない (関係ない文字を消さないように)
            self.committed_outside(field.as_ref());
        }
    }

    /// アプリが確定した打ちかけの文字を、キャレットがその後ろのままなら変換中に戻す。戻せなければ確定したことにする
    fn resume_or_commit(&self, context: Option<&ITfContext>) {
        let Some(r) = self.resumable() else { return };
        self.input.replace(Input::Idle);
        let mut field = None;
        let mut resumed = false;
        if let Some(context) = context.filter(|c| tsf::same(&r.context, *c)) {
            let _ = session::now(context, self.client, Access::Write, |cookie| {
                let scope = tsf::read_scope(cookie, context);
                field = self.field_for(cookie, context, scope);
                if matches!(scope, Scope::Password | Scope::Unreadable) || tsf::disabled(context) {
                    return;
                }
                // 文字がアプリに確定されたときのままで、キャレットがその後ろにある (選んでいない) ときだけ
                if !tsf::text_is(cookie, &r.range, &r.text) {
                    return;
                }
                let Some(selection) = tsf::selection(cookie, context) else { return };
                let at_end = unsafe {
                    selection.range.CompareStart(cookie, &r.range, TF_ANCHOR_END) == Ok(0)
                        && selection.range.CompareEnd(cookie, &r.range, TF_ANCHOR_END) == Ok(0)
                };
                if !at_end {
                    return;
                }
                self.mark_own_edit(context);
                if self.start_composition(cookie, context, &r.range, r.text.clone()) {
                    tsf::set_attribute(cookie, context, &r.range, self.atom(Attribute::Input));
                    resumed = true;
                }
            });
            self.own_edit.set(false);
        }
        if resumed {
            log!("アプリが確定した打ちかけの文字を、変換中に戻しました");
            return;
        }
        // 戻せない (キャレットが動いた・文字が変わった・別の入力欄): 確定したことにする
        self.committed_outside(field.as_ref());
    }

    /// 未確定の内容を確定する (フォーカスが移った・英数にしたなど)。非同期の編集セッションで行う
    fn commit_async(&self, keep_caret: bool, left: bool) {
        let Some(c) = self.composing() else { return };
        let me = self.me.clone();
        let target = c.clone();
        session::later(&c.context, self.client, Access::Write, When::Whenever, move |cookie| {
            // 動くまでに変換中の文字が変わっていたら (確定し終えた・別の入力欄で新しく始めた) 何もしない
            if let Some(ime) = me.upgrade()
                && ime.composing().is_some_and(|now| tsf::same(&now.composition, &target.composition))
            {
                ime.commit_in_session(cookie, &target.context, keep_caret, left);
            }
        });
    }

    /// 変換を切り離し、TSF の変換だけを非同期で終える。commit があれば、終えるときに表示済みの文字をそれに置き換える
    fn end_composition_async(&self, commit: Option<Wide>) {
        log!(
            "{}",
            if commit.is_some() {
                "確定した文字を旧欄に入れられるようになってから変換を終えます"
            } else {
                "表示済みの文字を残して変換を終えます"
            }
        );
        // 以後の確定や候補の操作がこの変換に触れないよう、編集を待つ前に手放す
        if let Some(c) = self.composing() {
            self.input.replace(Input::Idle);
            {
                let mut abandoned = self.abandoned.borrow_mut();
                // いくつも溜まらないように (古いものは、アプリが終えたときに下線だけ消える)
                if abandoned.len() >= 8 {
                    abandoned.remove(0);
                }
                abandoned.push(Abandoned { composition: c.composition.clone(), context: c.context.clone(), shown: c.shown.clone(), commit });
            }
            // 前の入力欄が編集を受け付けるようになったら、下線を消して終える (それまでにアプリの側が終えたら on_composition_terminated で消す)
            let me = self.me.clone();
            let (composition, context) = (c.composition, c.context);
            session::later(&context.clone(), self.client, Access::Write, When::Async, move |cookie| {
                let Some(ime) = me.upgrade() else {
                    // 終わった後 (Deactivate) は表示のまま終える
                    clear_attribute_of(cookie, &composition);
                    let _ = unsafe { composition.EndComposition(cookie) };
                    return;
                };
                // 同じ欄の次の編集セッション (finish_abandoned_in)・アプリの終了 (on_composition_terminated) で済んでいたら何もしない
                let item = {
                    let mut abandoned = ime.abandoned.borrow_mut();
                    let index = abandoned.iter().position(|a| tsf::same(&a.composition, &composition));
                    index.map(|i| abandoned.remove(i))
                };
                if let Some(item) = item {
                    ime.mark_own_edit(&context);
                    finish_abandoned(cookie, &item);
                }
            });
        }
        self.candidates.hide();
    }

    fn end_abandoned_now(&self) {
        let pending = self.abandoned.take();
        for item in &pending {
            if let Err(e) = session::now(&item.context, self.client, Access::Write, |cookie| finish_abandoned(cookie, item)) {
                log!("手放した変換中の文字を終えられませんでした: {e}");
            }
        }
    }

    /// 旧欄の非同期の編集より先に、同じ欄の編集ロックが取れた: 新しい入力を置く前に、前の変換を確定の文字で終える。
    /// 後から届く非同期の編集は、一覧に無いので何もしない
    fn finish_abandoned_in(&self, cookie: u32, context: &ITfContext) {
        let items: Vec<Abandoned> = {
            let mut abandoned = self.abandoned.borrow_mut();
            let (here, others) = std::mem::take(&mut *abandoned).into_iter().partition(|a| tsf::same(&a.context, context));
            *abandoned = others;
            here
        };
        for item in &items {
            finish_abandoned(cookie, item);
        }
    }

    /// 同期で確定する (キーをアプリに通す前・別の入力欄に移ったときに、変換中の文字を確定しておくため)。できなければ false。
    /// keep_caret: キャレットを動かさず、前の語も確定し直さない
    fn commit_now(&self, keep_caret: bool, left: bool) -> bool {
        let Some(c) = self.composing() else { return true };
        let result = session::now(&c.context, self.client, Access::Write, |cookie| self.commit_in_session(cookie, &c.context, keep_caret, left));
        self.own_edit.set(false);
        result.is_ok()
    }

    /// 編集できるのは、この編集セッションの入力欄にある変換中の文字だけ
    fn commit_in_session(&self, cookie: u32, context: &ITfContext, keep_caret: bool, left: bool) {
        if self.composing_in(context).is_some() {
            self.mark_own_edit(context);
            match self.read_field(cookie, context) {
                Read::Unreadable => {
                    self.end_composition(cookie);
                    self.committed_outside(Some(&Field::PrivateUnread));
                }
                Read::Password => self.finish_password_transition(cookie, context),
                Read::Field(field) => {
                    // クリック・別の入力欄で確定する (keep_caret) ときは、キャレットが動いたので前の語を確定し直さない
                    let caret = keep_caret.then(|| Caret::moved(left));
                    if let Some(output) = self.send(EventKind::CommitRequested { caret }, Some(&field), KEY_TIMEOUT, false, None) {
                        self.apply_output(cookie, context, &output, Some(&field), keep_caret);
                    }
                    self.end_composition(cookie);
                    if self.smooth_caret.get() && self.active() && !left {
                        match tsf::caret_rect(cookie, context) {
                            Some(caret) if caret.is_caret() => self.post_caret_position(Some(caret)),
                            _ => self.defer_caret(),
                        }
                    }
                }
            }
        }
        self.candidates.hide();
    }

    /// パスワード欄に変わった: 入力欄に表示済みの文字をそのまま確定し、次の打鍵からパスワード欄として扱う
    fn finish_password_transition(&self, cookie: u32, context: &ITfContext) {
        if self.composing_in(context).is_some() {
            self.mark_own_edit(context);
            self.end_composition(cookie);
        }
        self.committed_outside(Some(&Field::Password));
        self.candidates.hide();
    }

    /// 候補をクリックした
    fn select_candidate(&self, index: usize) {
        let Some(c) = self.composing() else { return };
        let me = self.me.clone();
        let target = c.clone();
        session::later(&c.context, self.client, Access::Write, When::Whenever, move |cookie| {
            let Some(ime) = me.upgrade() else { return };
            let context = &target.context;
            // 動くまでに変換中の文字が変わっていた・ほかに移った・キャレットが外に出たら選ばない
            if !ime.composing().is_some_and(|now| tsf::same(&now.composition, &target.composition))
                || !tsf::has_focus(&ime.thread, context)
                || ime.selection_in_composition(cookie, context) == Some(false)
            {
                return;
            }
            // 候補をクリックしたときも入力欄の種類を読み直し、Private の有無を知らせる
            let field = match ime.read_field(cookie, context) {
                Read::Field(field) if !tsf::disabled(context) => field,
                Read::Password => return ime.finish_password_transition(cookie, context),
                _ => return,
            };
            ime.own_edit.set(true);
            if let Some(output) = ime.send(EventKind::CandidateClicked { index }, Some(&field), KEY_TIMEOUT, false, None) {
                ime.apply_output(cookie, context, &output, Some(&field), false);
                ime.post_caret_position(tsf::caret_rect(cookie, context));
            }
        });
    }

    // ---- 候補 ----

    fn show_candidates(&self, cookie: u32, context: &ITfContext, view: &View) {
        if !tsf::has_focus(&self.thread, context) {
            self.candidates.hide();
            return;
        }
        let data = candidate_view(view);
        if data.is_empty() {
            self.candidates.hide();
            return;
        }
        // 選んでいる文節の画面上の位置
        let anchor = self
            .composing()
            .and_then(|c| unsafe { c.composition.GetRange() }.ok())
            .and_then(|range| {
                let clause = view.selected_clause.filter(|&s| view.converting && s < view.clauses.len());
                let target = clause
                    .and_then(|selected| {
                        let offset = view.clauses[..selected].iter().map(Wide::len).sum();
                        tsf::sub_range(cookie, &range, offset, view.clauses[selected].len())
                    })
                    .unwrap_or(range);
                // 一覧は、選んでいる文節が入力欄の表示範囲からはみ出していても (細い 1 行の欄で長く打ったときなど)、その位置に出す
                tsf::text_ext(cookie, context, &target, true)
            })
            // 位置が分からないアプリ: キャレット → マウスカーソルの近く
            .or_else(tsf::system_caret)
            .unwrap_or_else(|| {
                let mut point = POINT::default();
                let _ = unsafe { GetCursorPos(&mut point) };
                Rect { left: point.x, top: point.y, right: point.x + 1, bottom: point.y + 16 }
            });
        self.candidates.show(data, anchor);
    }
}

fn modifier_or_caps(vk: u8) -> bool {
    keys::is_modifier(vk) || vk == 0x14
}

fn now_millis() -> u64 {
    unsafe { windows::Win32::System::SystemInformation::GetTickCount64() }
}

/// 確定の応答から、旧欄に入れる文字を取り出す。入れるものが無い・決められなければ None。
/// 旧欄への遅れた反映では確定し直し (removeBefore) をせず、今の語だけを入れる。キャレットも動かさない
fn commit_text(result: &Outcome) -> Option<Wide> {
    if result.commits.is_empty() {
        return None;
    }
    let mut text = Wide::default();
    for commit in &result.commits {
        let part = match (&commit.remove_before, &commit.current_word) {
            (None, _) => &commit.text,
            (Some(_), Some(current)) => current,
            (Some(_), None) => return None,
        };
        text = Wide::concat(&[&text, part]);
    }
    Some(text)
}

/// 範囲の始まりを expected の長さだけ前に広げる。前の文字が expected のままでなければ (アプリが書き換えた・前の文字を読めない) 広げない
fn extend_over_previous(cookie: u32, range: &ITfRange, expected: &Wide) -> bool {
    // Tk には文字をメッセージで送るので (keyboard::send_text_to_tk)、前に確定した文字を消せない。確定し直さない
    let Ok(context) = (unsafe { range.GetContext() }) else { return false };
    if tsf::window_of(&context).is_some_and(keyboard::is_tk) {
        return false;
    }
    let count = expected.len();
    let matches = tsf::collapsed(cookie, range, false)
        .is_some_and(|previous| tsf::extend_back(cookie, &previous, count) == count && tsf::text_is(cookie, &previous, expected));
    if !matches {
        log!("前の文字が確定したときと違うので、確定し直しません");
        return false;
    }
    tsf::extend_back(cookie, range, count) == count
}

/// 変換中の文字の下線を消す (その変換中の文字がある入力欄で)
fn clear_attribute_of(cookie: u32, composition: &ITfComposition) {
    if let Ok(range) = unsafe { composition.GetRange() }
        && let Ok(context) = unsafe { range.GetContext() }
    {
        tsf::clear_attribute(cookie, &context, &range);
    }
}

/// 範囲の文字が手放したときのままなら、Core の確定の文字に置き換える。アプリが書き換えていたら、アプリの文字を残す。
/// 範囲の中だけを書き換え、選択位置は設定しない (アプリのキャレットは、範囲の後ろなら文字の後ろへずれるだけ)
fn finish_abandoned(cookie: u32, item: &Abandoned) {
    if let Some(commit) = item.commit.as_ref().filter(|c| **c != item.shown)
        && let Ok(range) = unsafe { item.composition.GetRange() }
        && let Ok(context) = unsafe { range.GetContext() }
        && !tsf::window_of(&context).is_some_and(keyboard::is_tk)
    {
        if tsf::text_is(cookie, &range, &item.shown) {
            tsf::set_text(cookie, &range, commit.as_slice());
        } else {
            log!("旧欄の文字が変わっていたので、確定の文字を入れずに変換を終えます");
        }
    }
    clear_attribute_of(cookie, &item.composition);
    let _ = unsafe { item.composition.EndComposition(cookie) };
}

/// キャレットが空で、その直前の文字が変わった (打鍵がキャレットの前に文字を入れた)
fn text_changed_before_caret(cookie: u32, context: &ITfContext, record: &ITfEditRecord) -> bool {
    let Some(selection) = tsf::selection(cookie, context) else { return false };
    if !unsafe { selection.range.IsEmpty(cookie) }.is_ok_and(|e| e.as_bool()) {
        return false;
    }
    let Ok(updates) = (unsafe { record.GetTextAndPropertyUpdates(TF_GTP_INCL_TEXT, &[]) }) else { return false };
    loop {
        let mut ranges = [None];
        let mut fetched = 0u32;
        if unsafe { updates.Next(&mut ranges, &mut fetched) }.is_err() || fetched != 1 {
            return false;
        }
        let [Some(changed)] = ranges else { return false };
        let before =
            unsafe { changed.CompareStart(cookie, &selection.range, windows::Win32::UI::TextServices::TF_ANCHOR_START) }.is_ok_and(|c| c < 0);
        let reaches =
            unsafe { changed.CompareEnd(cookie, &selection.range, windows::Win32::UI::TextServices::TF_ANCHOR_START) }.is_ok_and(|c| c >= 0);
        if before && reaches {
            return true;
        }
    }
}

fn candidate_view(view: &View) -> CandidateView {
    let list = view.candidates.as_ref();
    CandidateView {
        candidates: list.map(|l| l.items.clone()).unwrap_or_default(),
        notes: list.map(|l| l.notes.clone()).unwrap_or_default(),
        colors: list.map(|l| l.colors.iter().map(|c| c.as_deref().and_then(parse_color)).collect()).unwrap_or_default(),
        selected: list.and_then(|l| l.selected),
        suggestion: view.spelling_suggestion.clone().unwrap_or_default(),
        meaning: list.and_then(|l| l.selected_meaning.clone()).unwrap_or_default(),
        meaning_delay_ms: list.map_or(0, |l| l.meaning_delay_ms),
        font_scale: view.candidate_scale_percent.map_or(1.0, |p| p.clamp(80, 200) as f32 / 100.0),
        font_family: view.candidate_font.clone().filter(|f| !f.is_empty()),
        numbered: list.is_some_and(|l| l.numbered),
        typed: view.typed_keys.clone().unwrap_or_default(),
        hint: view.hint.clone(),
    }
}

unsafe extern "system" fn message_proc(window: HWND, message: u32, wparam: WPARAM, lparam: LPARAM) -> LRESULT {
    unsafe {
        if message == WM_NCCREATE {
            let create = &*(lparam.0 as *const CREATESTRUCTW);
            SetWindowLongPtrW(window, GWLP_USERDATA, create.lpCreateParams as _);
        }
        let owner = GetWindowLongPtrW(window, GWLP_USERDATA) as isize as *mut Weak<Ime>;
        if message == WM_NCDESTROY && !owner.is_null() {
            SetWindowLongPtrW(window, GWLP_USERDATA, 0);
            drop(Box::from_raw(owner));
        } else if let Some(ime) = owner.as_ref().and_then(Weak::upgrade)
            && ime.on_message(window, message, wparam, lparam)
        {
            return LRESULT(0);
        }
        DefWindowProcW(window, message, wparam, lparam)
    }
}
