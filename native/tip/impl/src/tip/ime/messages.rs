// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! メッセージ用のウィンドウ (Meltype.exe と背景のスレッドからの知らせを、IME のスレッドで受ける)・スムーズカーソル・背景の変換。

use super::*;

impl Ime {
    pub(super) fn create_message_window(&self) {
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

    pub(super) fn destroy_message_window(&self) {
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
    pub(super) fn defer_caret(&self) {
        if let Some(window) = self.window.get() {
            unsafe { SetTimer(Some(window), DEFERRED_CARET_TIMER, 16, None) };
        }
    }

    // ---- スムーズカーソル ----

    fn caret_usable(&self, caret: &Rect) -> bool {
        self.smooth_caret.get() && self.active() && caret.is_caret() && (caret.left != 0 || caret.top != 0)
    }

    pub(super) fn send_caret_position(&self, caret: Rect) {
        if !self.caret_usable(&caret) {
            return;
        }
        let request = Request::Caret { thread: unsafe { GetCurrentThreadId() }, caret }.to_json(implementation_id());
        self.caret_pipe.borrow_mut().transact(&request, Duration::from_millis(50), true);
    }

    /// 編集セッション (文書ロック) の中からは直接パイプを待たず、ロックを解いてから送る
    pub(super) fn post_caret_position(&self, caret: Option<Rect>) {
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

    pub(super) fn start_conversion_wait(&self) {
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
