// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! Meltype.exe とのやり取りと、入力欄の種類・IME の開閉。

use super::*;

/// 状態を受け取り直すきっかけ
#[derive(Clone, Copy, PartialEq, Eq)]
pub(super) enum Sync {
    /// IME の開閉・設定が変わった
    State,
    /// 入力欄にフォーカスが入った。入力欄の事実も送る (アプリ別設定・コードの行で、受け持つか・入力モードを表示するかが変わる)
    FocusEntered,
}

impl Ime {
    // ---- 入力欄の種類 ----

    pub(super) fn read_field(&self, cookie: u32, context: &ITfContext) -> Read {
        match tsf::read_scope(cookie, context) {
            Scope::Password => Read::Password,
            Scope::Unreadable => Read::Unreadable,
            Scope::Regular(traits) => Read::Field(self.field_text(cookie, context, traits)),
        }
    }

    /// 入力欄の事実。キャレット (変換中なら変換中の文字) の前と後ろの文字・変換中か・選んでいる文字
    fn field_text(&self, cookie: u32, context: &ITfContext, traits: Traits) -> Field {
        let composing = self.composing();
        let anchor = match composing.as_ref().filter(|c| tsf::same(&c.context, context)) {
            Some(c) => unsafe { c.composition.GetRange() }.ok(),
            None => tsf::selection(cookie, context).map(|s| s.range),
        };
        if anchor.is_none() {
            log!("キャレットの前の文字を読めません");
        }
        // IME を使わない欄の文字は送らない
        let readable = anchor.as_ref().filter(|_| !tsf::disabled(context));
        // 選んでいる文字 (変換キーで再変換する)
        let selection = readable.filter(|_| composing.is_none()).and_then(|a| tsf::text(cookie, a, 1000));
        let surrounding = readable.and_then(|a| tsf::surrounding(cookie, a));
        Field::Read(FieldText {
            surrounding: surrounding.map(|(before, after)| (before.to_string_lossy(), after.to_string_lossy())),
            composing: composing.is_some(),
            selection: selection.map(|s| s.to_string_lossy()),
            traits,
        })
    }

    /// 欄の種類を読んだ結果を、送る欄の事実にする (パスワード欄・読めない欄は、周辺の文字を読まない)
    pub(super) fn field_for(&self, cookie: u32, context: &ITfContext, scope: Scope) -> Option<Field> {
        match scope {
            Scope::Password => Some(Field::Password),
            Scope::Regular(traits) if traits != Traits::default() => Some(self.field_text(cookie, context, traits)),
            Scope::Unreadable => Some(Field::PrivateUnread),
            Scope::Regular(_) => None,
        }
    }

    /// キーを受け取る前の読み取り専用のセッションで、入力欄の種類を読む。開けなければ通常欄 (キーの処理の中で読み直す)
    pub(super) fn probe_scope(&self, context: &ITfContext) -> Scope {
        session::now(context, self.client, Access::Read, |cookie| tsf::read_scope(cookie, context)).unwrap_or(Scope::Regular(Traits::default()))
    }

    // ---- 日本語 / 英数 ----

    pub(super) fn open_close(&self) -> Option<ITfCompartment> {
        let compartments = self.thread.cast::<ITfCompartmentMgr>().ok()?;
        unsafe { compartments.GetCompartment(&GUID_COMPARTMENT_KEYBOARD_OPENCLOSE) }.ok()
    }

    /// TSF の IME の開閉 (OS の事実)。何もしないプロセスでは閉じたまま
    pub(super) fn open(&self) -> bool {
        !self.secure && self.open_close().and_then(|c| unsafe { c.GetValue() }.ok()).and_then(|v| tsf::i4(&v)).is_some_and(|v| v != 0)
    }

    pub fn on_change(&self, guid: &GUID) {
        if *guid != GUID_COMPARTMENT_KEYBOARD_OPENCLOSE {
            return;
        }
        let open = self.open();
        log!("入力モード: {}", if open { "日本語" } else { "英数" });
        if !open && self.composing().is_some() {
            self.commit_async(Trigger::Key);
        }
        // アプリ・Windows・Meltype.exe のキーボードフック (左右の Alt) が開閉を変えた: 次のキーを受け取るかが変わるので、すぐに伝える
        if !self.setting_open.get() && !self.secure {
            self.sync(Sync::State);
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
    pub(super) fn flush_open(&self) {
        if let Some(open) = self.pending_open.take() {
            self.set_open(open);
        }
        self.update_lang_bar();
    }

    pub(super) fn update_lang_bar(&self) {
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
        // 送れたか (パスワード欄・読めない欄では送らないが、開閉も切り替えない)
        let sent = context.as_ref().is_some_and(|context| {
            let sent = session::now(context, self.client, Access::Write, |cookie| {
                self.prepare_composition(cookie, context);
                let field = match self.read_field(cookie, context) {
                    Read::Field(field) => field,
                    read => {
                        if matches!(read, Read::Password) {
                            self.finish_password_transition(cookie, context);
                        }
                        return true;
                    }
                };
                let anchor = tsf::caret_rect(cookie, context);
                self.own_edit.set(true);
                let output = self.send(EventKind::ModeToggleRequested, Some(&field), KEY, anchor);
                output
                    .inspect(|output| {
                        self.apply_output(cookie, context, output, Some(&field), Trigger::Key);
                    })
                    .is_some()
            });
            self.own_edit.set(false);
            sent.unwrap_or(false)
        });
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
    pub(super) fn send(&self, kind: EventKind, field: Option<&Field>, wait: Wait, anchor: Option<Rect>) -> Option<Output> {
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
        let response = self.pipe.borrow_mut().transact(&request, wait)?;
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
    pub(super) fn apply_state(&self, state: &State, field: Option<&Field>) {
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
        self.server.replace(Server::Known(Known { handling, mode: state.language_mode, capture: state.capture.clone() }));
        self.refresh_preserved_keys();
        if handling == Handling::Active && state.ime_open != self.open() {
            self.pending_open.set(Some(state.ime_open));
        }
    }

    /// 状態を受け取る。応答が遅ければ待たない (次のキーで受け取る)。
    pub(super) fn sync(&self, sync: Sync) {
        let context = (sync == Sync::FocusEntered).then(|| tsf::focused(&self.thread)).flatten();
        let entered = context.is_some();
        let (field, anchor) = context
            .and_then(|context| {
                session::now(&context, self.client, Access::Read, |cookie| {
                    // パスワード欄の文字は読まずに、パスワード欄であることだけを伝える
                    let field = match self.read_field(cookie, &context) {
                        Read::Field(field) => Some(field),
                        Read::Password => Some(Field::Password),
                        Read::Unreadable => None,
                    };
                    (field, tsf::caret_rect(cookie, &context))
                })
                .ok()
            })
            .unwrap_or_default();
        let kind = match sync {
            Sync::State => EventKind::StateRequested,
            Sync::FocusEntered => EventKind::CaretMoved { caret: Caret::entered_field() },
        };
        let anchor = anchor.filter(|_| field.is_some());
        let output = self.send(kind, field.as_ref(), QUERY, anchor);
        if let Some(output) = &output {
            self.apply_state(&output.state, field.as_ref());
        }
        if entered {
            self.stale_state.set(output.is_none());
        }
        self.flush_open();
    }
}
