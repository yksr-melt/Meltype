// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! 1 回の起動 (ActivateEx から Deactivate まで) の Meltype IME。TSF から読んだ事実 (キー・キャレットの前後の文字・入力欄の種類・IME の開閉) を
//! Meltype.exe (TipServer の ImeHost) に渡し、返ってきた指示 (確定する文字・未確定の文字・候補・IME の開閉) を入力欄に反映する。
//! 入力モードとモードを切り替えるキーの意味は Meltype.exe が決めるので、ここでは持たない。
//!
//! TSF は、こちらが TSF を呼んでいる間に、同じスレッドでシンクを呼び直す (SetValue の中の OnChange・同期の編集セッションの中の OnEndEdit・
//! OnCompositionTerminated)。状態の RefCell は短く借りるだけにして、借りたまま TSF・Meltype.exe・ウィンドウの関数を呼ばない
//! (借りたまま呼び直されると panic する。入口 (guard) が止めるのでアプリは落ちないが、そのシンクの処理は途中で終わる)。
//! 非同期の編集セッションは、実行されずに捨てられることも、要求した時点と状態が変わってから実行されることもあるので、
//! Weak<Ime> で持ち、実行するときに対象の変換・入力欄・キャレットを照合し直す。

mod apply;
mod commit;
mod focus;
mod key;
mod messages;
mod server;

pub use key::Phase;

use commit::Trigger;
use focus::Selection;
use server::Sync;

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
use windows::core::{GUID, HSTRING, Interface, w};
use windows_core::ComObject;

use crate::keys::{self, Composing as ComposingKey, Document, Edge, Idle, Modifiers, VK_CAPS_LOCK, VK_EISU, VK_GRAVE, VK_HANKAKU, VK_KANA, VK_SPACE};
use crate::protocol::{
    Capture, Caret, Event, EventKind, Field, FieldText, Key, KeyRelease, LanguageMode, Outcome, Output, Physical, Rect, Request, Response, State,
    Traits, View, parse_generation,
};
use crate::text::Wide;

use super::attributes::Attribute;
use super::candidates::{CandidateView, CandidateWindow, parse_color};
use super::guids::STUB_IMPL_STALE;
use super::keyboard::{self, KeyParam, Reinjector};
use super::lang_bar::{Button, Owner};
use super::module::{implementation_id, instance, log, process_name};
use super::pipe::{Pipe, Wait};
use super::session::{self, Access, When};
use super::tsf::{self, Scope};

/// 1 キーごとに同期で 1 往復する時間の上限。応答が無ければ、変換中の文字はそのまま確定し、打った文字はその場で入れる
const KEY_TIMEOUT: Duration = Duration::from_millis(800);
const KEY: Wait = Wait::Required(KEY_TIMEOUT);
/// 状態の照会・キャレットの通知など、応答が遅くても困らない要求 (表示が次の出来事まで古いだけ)
const QUERY: Wait = Wait::Optional(Duration::from_millis(100));

/// Meltype.exe が最後に返した状態。応答ごとにまるごと置き換える
enum Server {
    /// まだ応答が無い・つながらない。日本語入力として文字と入力モードのキーを受け取る
    Unknown,
    Known(Known),
}

struct Known {
    handling: Handling,
    /// 打ったら効く言語モード (タスクバーの「あ / A」)。コードの行では、IME は開いたまま英数になる
    mode: LanguageMode,
    capture: Capture,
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

    /// 写しを返す (キーの判定の途中で TSF を呼び、応答で状態が置き換わるので、借りたままにしない)
    fn capture(&self) -> Capture {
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
    atoms: Atoms,
    cookies: Cookies,
    lang_bar: RefCell<Option<ComObject<Button>>>,
    candidates: CandidateWindow,
    window: Cell<Option<HWND>>,
    /// Meltype.exe のパイプの名前
    endpoint: HSTRING,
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
    /// フォーカスが入った入力欄の状態を、まだ Meltype.exe から受け取っていない (最初の打鍵の前に受け取る)
    stale_state: Cell<bool>,
    reinjector: RefCell<Reinjector>,
    preserved: RefCell<Vec<(keys::PreservedKey, GUID)>>,
}

/// 下線の種類の GUID の番号 (TfGuidAtom)。登録できなかった種類は None (下線を付けない)
struct Atoms {
    input: Option<u32>,
    converted: Option<u32>,
    target: Option<u32>,
}

impl Atoms {
    fn register() -> Atoms {
        let category = unsafe { CoCreateInstance::<_, ITfCategoryMgr>(&CLSID_TF_CategoryMgr, None, CLSCTX_INPROC_SERVER) }.ok();
        let atom = |attribute: Attribute| category.as_ref().and_then(|c| unsafe { c.RegisterGUID(&attribute.guid()) }.ok());
        Atoms { input: atom(Attribute::Input), converted: atom(Attribute::Converted), target: atom(Attribute::Target) }
    }

    fn get(&self, attribute: Attribute) -> Option<u32> {
        match attribute {
            Attribute::Input => self.input,
            Attribute::Converted => self.converted,
            Attribute::Target => self.target,
        }
    }
}

#[derive(Default)]
struct Cookies {
    thread_mgr: Cell<Option<u32>>,
    thread_focus: Cell<Option<u32>>,
    compartment: Cell<Option<u32>>,
}

impl Owner for Ime {
    fn mode(&self) -> LanguageMode {
        let told = match &*self.server.borrow() {
            Server::Known(known) if known.handling == Handling::Active => Some(known.mode),
            _ => None,
        };
        // 受け持たない間は、IME の開閉 (コンパートメント) のまま
        told.unwrap_or(if self.open() { LanguageMode::Japanese } else { LanguageMode::Alphanumeric })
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
        pipe.transact(&Request::OpenSettings.to_json(implementation_id()), Wait::Optional(KEY_TIMEOUT));
    }
}

impl Ime {
    pub fn new(thread: ITfThreadMgr, client: u32, flags: u32, stub: HWND, endpoint: HSTRING, sinks: Sinks) -> Rc<Ime> {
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
                atoms: Atoms::register(),
                cookies: Cookies::default(),
                lang_bar: RefCell::new(None),
                candidates,
                window: Cell::new(None),
                pipe: RefCell::new(Pipe::new(endpoint.clone())),
                caret_pipe: RefCell::new(Pipe::new(endpoint.clone())),
                waiter: RefCell::new(Some(Waiter::Idle(Pipe::new(endpoint.clone())))),
                endpoint,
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
                stale_state: Cell::new(false),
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
            self.sync(Sync::State);
        }
    }

    /// Deactivate。TextService はもうこの Ime をシンクに渡さない (この後のシンクの呼び出しでは何もしない)
    pub fn stop(&self) {
        self.destroy_message_window();
        log!("Deactivate");
        if let Some(c) = self.composing() {
            // 確定してから終わる
            let _ = session::now(&c.context, self.client, Access::Write, |cookie| {
                self.commit_in_session(cookie, &c.context, Trigger::FocusLeft);
                self.end_composition(cookie);
            });
        }
        if !self.secure {
            self.send(EventKind::InstanceDestroyed, None, QUERY, None);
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
}

fn now_millis() -> u64 {
    unsafe { windows::Win32::System::SystemInformation::GetTickCount64() }
}
