// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! 入力欄のフォーカスとキャレットの移動。

use windows::Win32::UI::Input::Ime::{ImmGetContext, ImmReleaseContext};
use windows::Win32::UI::WindowsAndMessaging::{GA_ROOT, GetAncestor};

use super::commit::commit_text;
use super::*;

/// 選択位置と、変換中の文字の範囲
#[derive(Clone, Copy, PartialEq, Eq)]
pub(super) enum Selection {
    Inside,
    Outside,
    /// 読めない (選択を提供しない欄・同期で読めない通知の中)。読めないことは、入力欄から離れた証拠にならない
    Unknown,
}

impl Ime {
    pub fn on_set_focus(&self, focus: Option<&ITfDocumentMgr>) {
        if focus.is_none() {
            self.note_detached();
        }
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
            let inside = self.composing().is_none()
                || session::now(context, self.client, Access::Read, |cookie| match self.selection_in_composition(cookie, context) {
                    Selection::Inside => !tsf::disabled(context) && tsf::read_scope(cookie, context) != Scope::Password,
                    Selection::Outside => false,
                    Selection::Unknown => true,
                })
                .unwrap_or(true);
            if inside {
                // フォーカスが無い間に受け取った背景の変換の世代も、戻ったときに取り直して候補を出す
                self.generation.set(None);
                self.start_conversion_wait();
                return;
            }
        }
        self.commit_on_focus_loss();
        if focus.is_some() && !self.secure {
            self.sync(Sync::FocusEntered);
        }
    }

    /// 文書フォーカスが null になった。アプリが入力コンテキストを外した (Unity・Godot などのゲームがチャット欄を閉じた) なら、そのウィンドウを覚える。
    /// null は、最小化・別のアプリへの切り替え・同じスレッドの別のウィンドウへの移動でも来る。そのときはフォーカスのあるウィンドウに入力コンテキストが残っているか、
    /// フォーカスのあるウィンドウが無い (docs/dev/TEXT_ENTRY.md の「TSF の通知」)
    fn note_detached(&self) {
        let window = unsafe { GetFocus() };
        if window.is_invalid() {
            return;
        }
        let context = unsafe { ImmGetContext(window) };
        if context.is_invalid() {
            self.detached_window.set(Some(unsafe { GetAncestor(window, GA_ROOT) }));
        } else {
            let _ = unsafe { ImmReleaseContext(window, context) };
        }
    }

    /// 入力コンテキストを外したのを見たウィンドウにフォーカスがあるか。ゲームは、チャット欄にフォーカスがあるときだけ入力コンテキストを結び付けるので、
    /// ここで文書フォーカスがあればチャット欄が開いている。外さないアプリ (GLFW のゲームなど) は、入力欄でなくても結び付いているので含めない
    pub(super) fn window_traits(&self) -> Traits {
        let window = unsafe { GetFocus() };
        let ime_context = !window.is_invalid() && self.detached_window.get() == Some(unsafe { GetAncestor(window, GA_ROOT) });
        Traits { ime_context, ..Traits::default() }
    }

    /// 本当に別の欄へ移ったときだけ、元の欄のキャレットを動かさずに確定する
    pub(super) fn commit_on_focus_loss(&self) {
        if self.composing().is_some() {
            if !self.commit_now(Trigger::FocusLeft) {
                // 旧欄を今は編集できない。Core の確定は次の入力より先にここで 1 回だけ求め、旧欄に入れるのは編集できるときに回す
                // (変換ごと遅らせると、戻ってから打った文字まで旧欄の確定に入る)。
                // 欄の属性は編集ロックが無いと読めないので送らない。Core は直前の欄 (この変換の欄) の属性 (Private など) で確定する
                match self.send(EventKind::CommitRequested { caret: Trigger::FocusLeft.caret() }, None, KEY, None) {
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
            && let Some(output) = self.send(EventKind::CaretMoved { caret: Caret::left_field() }, None, QUERY, None)
        {
            self.apply_state(&output.state, None);
        }
        // アプリが確定した打ちかけの文字は、別の入力欄に移ったので確定したことにする
        self.resume_or_commit(None);
        self.probe.replace(None);
        self.candidates.hide();
    }

    /// ITfKeyEventSink::OnSetFocus(TRUE)。キーを受け取るスレッドが前面になった。
    /// 別アプリ (Meltype の設定画面など) から戻ったとき、キー入力の前に状態と設定を受け取り直す
    pub fn on_foreground(&self) {
        if !self.secure {
            self.sync(Sync::FocusEntered);
        }
    }

    /// ITfKeyEventSink::OnSetFocus(FALSE)・ITfThreadFocusSink::OnKillThreadFocus。キーを受け取るスレッドが前面でなくなった
    pub fn on_background(&self) {
        self.candidates.hide();
        // 文書が残っている通常の別アプリへの移動は、入力を保持する。null の間に保持していた入力だけを区切る
        if self.holds_input() && unsafe { self.thread.GetFocus() }.is_err() {
            self.commit_on_focus_loss();
        }
        // キーを受け取らなくなった: 受け取ったキーを離したことは届かないかもしれないので忘れる
        // (このスレッドで次に押したキーの、離したことまで受け取らないように)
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

    /// 変換中の文字の範囲の中に選択位置があるか
    pub(super) fn selection_in_composition(&self, cookie: u32, context: &ITfContext) -> Selection {
        let inside = || {
            let c = self.composing_in(context)?;
            let range = unsafe { c.composition.GetRange() }.ok()?;
            let selection = tsf::selection(cookie, context)?;
            tsf::inside(cookie, &selection.range, &range)
        };
        match inside() {
            Some(true) => Selection::Inside,
            Some(false) => Selection::Outside,
            None => Selection::Unknown,
        }
    }

    /// 新しい入力の前に、手放した変換を終え、キャレットが変換中の文字の外に出ていたら確定する
    pub(super) fn prepare_composition(&self, cookie: u32, context: &ITfContext) {
        self.finish_abandoned_in(cookie, context);
        // 選択を提供しない欄も通常欄として扱う。読めないことは、入力欄から離れた証拠にならない
        if self.selection_in_composition(cookie, context) == Selection::Outside {
            self.commit_in_session(cookie, context, Trigger::FocusLeft);
        }
    }

    pub(super) fn advise_text_edit_sink(&self, document: Option<&ITfDocumentMgr>) {
        self.unadvise_text_edit_sink();
        let Some(context) = document.and_then(|d| unsafe { d.GetTop() }.ok()) else { return };
        if let Ok(source) = context.cast::<ITfSource>()
            && let Ok(cookie) = unsafe { source.AdviseSink(&ITfTextEditSink::IID, &self.sinks.text_edit) }
        {
            self.edit_sink.replace(Some((context, cookie)));
        }
        self.own_edit.set(false);
    }

    pub(super) fn unadvise_text_edit_sink(&self) {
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
        if changed.as_bool() && self.selection_in_composition(cookie, context) == Selection::Outside {
            log!("キャレットが変換中の文字の外に出たので確定します");
            self.commit_async(Trigger::CaretMoved);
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
        if let Some(output) = self.send(EventKind::CaretMoved { caret }, Some(&field), QUERY, None) {
            self.apply_state(&output.state, Some(&field));
            self.update_lang_bar();
        }
    }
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
