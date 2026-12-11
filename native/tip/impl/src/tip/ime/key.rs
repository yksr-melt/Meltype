// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! キーを受け取るか決め、受け取ったキーを Meltype.exe に送る。

use super::messages::AltKey;
use super::*;

/// キーの通知の段階。OnTestKeyDown で読んだ入力欄の種類を、続く OnKeyDown で使う
#[derive(Clone, Copy, PartialEq, Eq)]
pub enum Phase {
    /// OnTestKeyDown・OnTestKeyUp: 受け取るかを答えるだけ
    Test,
    /// OnKeyDown・OnKeyUp
    Handle,
}

/// 受け取るか
enum Decision {
    Eat,
    /// アプリに通す。ch はアプリに通したキーとして覚える印字文字
    Pass {
        ch: Option<char>,
    },
}

impl Decision {
    const PASS: Decision = Decision::Pass { ch: None };
}

/// 受け取ったキー
struct Press {
    /// 正規化した仮想キー
    vk: u8,
    param: KeyParam,
    ch: Option<u16>,
    /// 押したままの自動の繰り返し
    repeat: bool,
    kind: PressKind,
    /// 押していた修飾キー
    held: Modifiers,
}

enum PressKind {
    /// 受け取るように言われたキー (Space・入力モードのキーなど)。入力モードを表示する位置も送る
    Shortcut,
    Text,
}

/// 受け取ったキーの処理の結果
enum Handled {
    /// Meltype.exe が答えた。used: キーを使った・英数の文字をここで入れた。carets: スムーズカーソルの編集の前後のキャレットの位置
    Answered { used: bool, carets: Option<(Option<Rect>, Option<Rect>)> },
    /// パスワード欄・IME を使わない文書だった (アプリに送り直す)
    Unused,
    /// Meltype.exe が応答しない。inserted: 打った文字をここで入れた
    NoAnswer { inserted: bool },
    /// 編集セッションを始められない (入力欄が無い・アプリが文書をロックしている)
    NoSession,
}

/// 入力モードのキー。Meltype.exe につながらない (管理者として動くアプリなど) ときは、開閉だけを切り替え、アプリには通さない
/// (アプリに通すと、PowerShell (PSReadLine) は文字の無いキーを @ として入れる)
enum ModeKey {
    /// 半角/全角・US 配列の Alt + `
    Toggle,
    /// かな
    Open,
    /// 英数
    Close,
}

impl ModeKey {
    fn of(vk: u8) -> Option<ModeKey> {
        match keys::normalize(vk) {
            VK_HANKAKU | VK_GRAVE => Some(ModeKey::Toggle),
            VK_KANA => Some(ModeKey::Open),
            VK_EISU => Some(ModeKey::Close),
            _ => None,
        }
    }
}

impl Ime {
    fn captures(&self, vk: u8, param: KeyParam) -> bool {
        keys::captures(&self.server.borrow().capture(), keyboard::shortcut_key(vk, param), keyboard::shortcut_modifiers(param))
    }

    pub(super) fn unpreserve_keys(&self) {
        let preserved = self.preserved.take();
        if let Ok(keystroke) = self.thread.cast::<ITfKeystrokeMgr>() {
            for (key, guid) in &preserved {
                let key = TF_PRESERVEDKEY { uVKey: u32::from(key.vk), uModifiers: key.tsf_modifiers() };
                let _ = unsafe { keystroke.UnpreserveKey(guid, &key) };
            }
        }
    }

    /// Meltype.exe から受け取った切り替えキーのうち、修飾キー付きのものを TSF (PreserveKey) に登録し直す
    pub(super) fn refresh_preserved_keys(&self) {
        let wanted = if self.secure { Vec::new() } else { keys::preserved_keys(&self.server.borrow().capture().shortcuts, keyboard::grave_key()) };
        if self.preserved.borrow().iter().map(|(k, _)| *k).eq(wanted.iter().copied()) {
            return;
        }
        self.unpreserve_keys();
        let Ok(keystroke) = self.thread.cast::<ITfKeystrokeMgr>() else { return };
        let mut registered = Vec::new();
        for key in wanted {
            let modifiers = key.tsf_modifiers();
            let guid = GUID::from_values(0x7118DA00 | u32::from(key.vk), modifiers as u16, 0x4AC2, [0xAA, 0x4D, 0xC5, 0x51, 0x17, 0x39, 0x61, 0xC3]);
            let preserved = TF_PRESERVEDKEY { uVKey: u32::from(key.vk), uModifiers: modifiers };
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
        let vk = keyboard::shortcut_key(key.vk, param);
        let slot = usize::from(vk);
        if key.edge == Edge::Up {
            return std::mem::take(&mut self.eaten.borrow_mut()[slot]);
        }
        if self.secure || context.is_none_or(tsf::disabled) || keyboard::down(VK_LWIN) || keyboard::down(VK_RWIN) || !self.captures(key.vk, param) {
            return false;
        }
        let repeat = std::mem::replace(&mut self.eaten.borrow_mut()[slot], true);
        self.handle_key(context, Press { vk, param, ch: None, repeat, kind: PressKind::Shortcut, held: keyboard::held() });
        keyboard::mask_system_modifier();
        true
    }

    fn decide(&self, context: Option<&ITfContext>, vk: u8, param: KeyParam, phase: Phase) -> Decision {
        // CapsLock は、キーシンクに届いた時点で OS がロックを切り替えている。受け取るなら Meltype.exe のフックが止めて知らせる (handle_caps_lock)
        if self.secure || vk == VK_CAPS_LOCK || (keys::is_modifier(vk) && !self.captures(vk, param)) {
            return Decision::PASS;
        }
        let facts = keyboard::facts(vk, param);
        // メニューのキーは入力欄のキーではないので、前の欄に保持した未確定入力にも渡さない
        if keys::taskbar_key(&facts) {
            return Decision::PASS;
        }
        // アプリが確定した打ちかけの文字があれば、このキーの前に、変換中に戻すか確定したことにする
        self.resume_or_commit(context);
        // VK_PACKET: ほかのソフト (パスワード管理・AutoHotkey など) が送り込んだ文字。送り直せないので受け取らずに通す。
        // 変換中なら、変換中の文字の中に入って食い違わないように、先に確定する (キャレットは動かさず、前の語も確定し直さない)
        if vk == VK_PACKET.0 as u8 || vk == VK_PROCESSKEY.0 as u8 {
            if vk == VK_PACKET.0 as u8 && self.composing().is_some() && !self.commit_now(Trigger::CaretMoved) {
                self.commit_async(Trigger::CaretMoved);
            }
            return Decision::PASS;
        }
        // フォーカスの通知より先に別の欄のキーが来た場合も、旧欄を確定または切り離してから新しい入力を始める
        if self.composing().is_some_and(|c| !tsf::same_option(Some(&c.context), context)) {
            self.commit_on_focus_loss();
        }
        if self.stale_state.replace(false) || self.server.borrow().handling() == Some(Handling::Password) {
            // 最初の打鍵の前に、この入力欄を受け持つか (数字・メール欄・アプリ別設定など) を Meltype.exe から受け取り直す。
            // 受け取ってから送り直すと、送り直したキーが届かないアプリがある。
            // stale_state: フォーカスが入ったときの受け取り (sync) が間に合わなかった。受け取れなくても待つのは 1 回だけにする。
            // Password: パスワード欄で止めたあと、同じ入力欄が通常欄へ戻ることがある。
            let Some(context) = context.filter(|c| !tsf::disabled(c)) else { return Decision::PASS };
            let _ = session::now(context, self.client, Access::Read, |cookie| {
                if let Read::Field(field) = self.read_field(cookie, context)
                    && let Some(output) = self.send(EventKind::StateRequested, Some(&field), QUERY, None)
                {
                    self.apply_state(&output.state, Some(&field));
                }
            });
            if self.server.borrow().handling() == Some(Handling::Password) {
                return Decision::PASS;
            }
        }
        let capture = self.server.borrow().capture();
        // 受け取るように言われたキー (Space・半角/全角・切り替えキーなど) は、変換中でもそうでなくても、意味は Meltype.exe が決める
        if self.composing().is_some() {
            // IME が無効になったときは変換を終える。同期の編集ができなければ、キーの処理で終えてから送り直す
            let commit = |trigger| if self.commit_now(trigger) { Decision::PASS } else { Decision::Eat };
            if context.is_none_or(tsf::disabled) {
                return commit(Trigger::CaretMoved);
            }
            return match keys::composing(&capture, &facts, keyboard::held()) {
                ComposingKey::Eat => Decision::Eat,
                ComposingKey::CommitAndPass => commit(Trigger::Key),
            };
        }
        let server = match self.server.borrow().handling() {
            None => keys::Server::Unknown,
            Some(Handling::Active) => keys::Server::Handles,
            Some(Handling::Inactive | Handling::Password) => keys::Server::Ignores,
        };
        let document = match context {
            None => Document::Absent,
            Some(context) if tsf::disabled(context) => Document::ImeDisabled,
            Some(_) => Document::Editable,
        };
        let passed = Decision::Pass { ch: facts.ch };
        match keys::idle(&capture, server, &facts, document) {
            Idle::Shortcut => Decision::Eat,
            Idle::Pass(keys::Pass::NotCaptured) => passed,
            Idle::Pass(_) => Decision::PASS,
            Idle::Text => {
                let Some(context) = context else { return passed };
                // OnTestKeyDown で読んだ結果は、続く同じキー・同じ入力欄の OnKeyDown で 1 回だけ使う (ほかのキー・入力欄には使わない)
                let cached = self
                    .probe
                    .take()
                    .filter(|p| phase == Phase::Handle && p.vk == vk && p.context == *context && p.at.elapsed() < Duration::from_millis(200));
                let scope = cached.map_or_else(|| self.probe_scope(context), |p| p.scope);
                if phase == Phase::Test {
                    self.probe.replace(Some(Probe { vk, context: context.clone(), at: Instant::now(), scope }));
                }
                match scope {
                    Scope::Password => {
                        log!("パスワードの入力欄なので、キーを通します");
                        self.committed_outside(Some(&Field::Password));
                        passed
                    }
                    Scope::Unreadable => passed,
                    Scope::Regular(_) => Decision::Eat,
                }
            }
        }
    }

    /// 受け取るか。アプリにそのまま渡すキー (BackSpace・矢印・Enter・Space など) はキャレットを動かすので、編集の通知で Meltype.exe に伝えるために覚える
    fn would_eat(&self, context: Option<&ITfContext>, vk: u8, param: KeyParam, phase: Phase) -> bool {
        match self.decide(context, vk, param, phase) {
            Decision::Eat => {
                self.forget_passed_char();
                true
            }
            Decision::Pass { ch } => {
                if !keys::is_modifier(vk) && vk != VK_CAPS_LOCK {
                    self.remember_passed(context, vk, ch);
                }
                false
            }
        }
    }

    pub fn on_test_key_down(&self, context: Option<&ITfContext>, vk: u32, param: KeyParam) -> bool {
        let Ok(vk) = u8::try_from(vk) else { return false };
        if self.reinjector.borrow_mut().arrived(vk) {
            // アプリによっては、このあと OnKeyDown も呼ぶ
            self.pass_through.set(Some((vk, Instant::now())));
            return false;
        }
        self.pass_through.set(None);
        self.would_eat(context, vk, param, Phase::Test)
    }

    pub fn on_key_down(&self, context: Option<&ITfContext>, vk: u32, param: KeyParam) -> bool {
        let Ok(vk) = u8::try_from(vk) else { return false };
        let passed_through = self.pass_through.take().is_some_and(|(v, at)| v == vk && at.elapsed() < Duration::from_millis(500));
        if passed_through || self.reinjector.borrow_mut().arrived(vk) || !self.would_eat(context, vk, param, Phase::Handle) {
            return false;
        }
        let shortcut = keyboard::shortcut_key(vk, param);
        let repeat = std::mem::replace(&mut self.eaten.borrow_mut()[usize::from(shortcut)], true);
        if self.captures(vk, param) {
            let ch = (vk == VK_SPACE).then_some(u16::from(b' '));
            self.handle_key(context, Press { vk: shortcut, param, ch, repeat, kind: PressKind::Shortcut, held: keyboard::held() });
            keyboard::mask_system_modifier();
        } else {
            self.handle_key(context, Press { vk, param, ch: keyboard::char_of(vk, param), repeat, kind: PressKind::Text, held: keyboard::held() });
        }
        true
    }

    /// 受け取ったキーを離したことも受け取る。Phase::Test なら覚えたまま
    pub fn on_key_up(&self, vk: u32, param: KeyParam, phase: Phase) -> bool {
        let mut eaten = self.eaten.borrow_mut();
        // VK_KANJI は解放の通知が来ない環境があるので、Alt を離したら次の操作を受け付ける
        if [VK_MENU.0, VK_LMENU.0, VK_RMENU.0].contains(&(vk as u16)) {
            eaten[usize::from(VK_HANKAKU)] = false;
        }
        let Ok(vk) = u8::try_from(vk) else { return false };
        let slot = usize::from(keyboard::shortcut_key(vk, param));
        match phase {
            Phase::Test => eaten[slot],
            Phase::Handle => std::mem::take(&mut eaten[slot]),
        }
    }

    /// 受け取ったキーを Meltype.exe に送り、応答を入力欄に反映する
    fn handle_key(&self, context: Option<&ITfContext>, press: Press) {
        let Press { vk, param, ch, repeat, kind, held } = press;
        let shortcut = matches!(kind, PressKind::Shortcut);
        let handled = context
            .and_then(|context| {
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
                            log!("パスワードの入力欄なので何もしません");
                            return Handled::Unused;
                        }
                    };
                    if tsf::disabled(context) {
                        self.commit_in_session(cookie, context, Trigger::CaretMoved);
                        return Handled::Unused;
                    }
                    let smooth = self.smooth_caret.get();
                    // 受け取るように言われたキーは、入力モードを表示する位置も送る。スムーズカーソルでは編集の前後の比較に使う
                    let before = if shortcut || smooth { tsf::caret_rect(cookie, context) } else { None };
                    self.own_edit.set(true);
                    let key = Key {
                        vk: u32::from(vk),
                        ch: ch.map_or(0, u32::from),
                        physical: Physical::windows(param.scan()),
                        shift: held.shift,
                        ctrl: held.ctrl,
                        alt: held.alt,
                        command: held.win,
                        caps_lock: keyboard::caps_lock(),
                        repeat,
                    };
                    let Some(output) = self.send(EventKind::KeyPressed { key }, Some(&field), KEY, if shortcut { before } else { None }) else {
                        // Meltype.exe が応答しない: 変換中の文字はそのまま確定する。打った文字はここで入れる
                        // (送り直すと、その間に打った次のキーより後に届いて順番が入れ替わる)
                        self.server.replace(Server::Unknown);
                        self.candidates.hide();
                        self.end_composition(cookie);
                        let inserted = ch.filter(|c| *c >= 0x20 && !held.system()).is_some_and(|ch| self.insert_at_caret(cookie, context, &[ch]));
                        return Handled::NoAnswer { inserted };
                    };
                    let consumed = self.apply_output(cookie, context, &output, Some(&field), Trigger::Key);
                    // 英数で使わなかった文字は、送り直さずにここで入れる (送り直しが届かないアプリがある)
                    let result = &output.result;
                    let inserted = !consumed
                        && !self.open()
                        && vk != VK_SPACE
                        && !held.system()
                        && result.commits.is_empty()
                        && result.view.is_none()
                        && ch.filter(|c| (0x20..=0x7E).contains(c)).is_some_and(|ch| {
                            let inserted = self.insert_at_caret(cookie, context, &[ch]);
                            if !inserted {
                                log!("英数の文字を直接入力できませんでした。キーをアプリへ送り直します");
                            }
                            inserted
                        });
                    let carets =
                        (self.smooth_caret.get() && self.active() && (consumed || inserted)).then(|| (before, tsf::caret_rect(cookie, context)));
                    Handled::Answered { used: consumed || inserted, carets }
                })
                .ok()
            })
            .unwrap_or(Handled::NoSession);
        // 同期の編集セッションの終わりの通知 (OnEndEdit) はもう来ている。何も変えなかったときに印が残らないように戻す
        self.own_edit.set(false);
        if let Handled::Answered { carets: Some((before, after)), .. } = handled {
            match after {
                Some(after) if after.is_caret() && Some(after) != before => self.send_caret_position(after),
                // 編集セッションを終えてから描画の位置を変えるアプリ向けに、1 回だけ後で読む
                _ => self.defer_caret(),
            }
        }
        let mode_key = ModeKey::of(vk);
        // Meltype.exe が使わなかったキーは、アプリに送り直す
        let unused = match handled {
            Handled::Answered { used, .. } => !used,
            Handled::Unused => true,
            Handled::NoAnswer { inserted } => {
                log!("Meltype.exe から応答が来ないので、打った文字をそのまま入れました");
                !inserted && mode_key.is_none()
            }
            Handled::NoSession => {
                log!("編集セッションを始められません");
                // キーを送り直す前に、変換中の文字を確定する (キャレットは動かさない)
                if self.composing().is_some() {
                    self.commit_async(Trigger::CaretMoved);
                }
                mode_key.is_none()
            }
        };
        if matches!(handled, Handled::NoAnswer { .. } | Handled::NoSession)
            && !repeat
            && let Some(mode_key) = &mode_key
        {
            self.pending_open.set(Some(match mode_key {
                ModeKey::Toggle => !self.open(),
                ModeKey::Open => true,
                ModeKey::Close => false,
            }));
        }
        self.flush_open();
        if unused {
            self.reinject(vk);
        }
    }

    fn insert_at_caret(&self, cookie: u32, context: &ITfContext, text: &[u16]) -> bool {
        tsf::selection(cookie, context).is_some_and(|s| self.write_commit(cookie, context, &s.range, text, 0, Trigger::Key).is_some())
    }

    /// 切り替えキーに登録した CapsLock の押下を本体に送る。OS がロックを切り替える前に、Meltype.exe の低レベルフックが止めて知らせる (TipServer.OnCapsLock)。
    /// 本体が使わなければアプリに送り直し、送り直した CapsLock でロックが切り替わる。押したままの繰り返しは、フックが止めて知らせない
    pub(super) fn handle_caps_lock(&self, held: Modifiers) {
        let context = tsf::focused(&self.thread);
        if self.input_context().is_some_and(|input| !tsf::same_option(Some(&input), context.as_ref())) {
            self.commit_on_focus_loss();
        }
        self.resume_or_commit(context.as_ref());
        let scan = unsafe { MapVirtualKeyExW(u32::from(VK_CAPS_LOCK), MAPVK_VK_TO_VSC, Some(GetKeyboardLayout(0))) };
        let param = KeyParam(LPARAM((scan as isize) << 16));
        self.handle_key(context.as_ref(), Press { vk: VK_CAPS_LOCK, param, ch: None, repeat: false, kind: PressKind::Shortcut, held });
    }

    /// 左右の Alt (VK_LMENU / VK_RMENU) の押下・解放を本体に送る (ImeCapture.AltKeys)。キーのシンクには Alt (WM_SYSKEYDOWN) が届かないので、
    /// Meltype.exe の低レベルフックが見て知らせる (TipServer.OnKey)。単独押しかは本体が決め、解放は Meltype.exe が送り直す
    pub(super) fn handle_alt_key(&self, alt: AltKey) {
        let kind = || match alt {
            AltKey::Released { vk, interrupted } => EventKind::KeyReleased { key: KeyRelease { vk: u32::from(vk), interrupted } },
            AltKey::Pressed { vk, modifiers } => EventKind::KeyPressed {
                key: Key {
                    vk: u32::from(vk),
                    shift: modifiers.shift,
                    ctrl: modifiers.ctrl,
                    alt: modifiers.alt,
                    command: modifiers.win,
                    ..Key::default()
                },
            },
        };
        let context = tsf::focused(&self.thread);
        // Alt の単独押しでも未確定の文字を確定し得る。適用先が無い間に Core だけを確定させない
        if self.input_context().is_some_and(|held| !tsf::same_option(Some(&held), context.as_ref())) {
            self.commit_on_focus_loss();
        }
        self.resume_or_commit(context.as_ref());
        // 単独押しで切り替えるときは変換中の文字を確定するので、入力欄を書き換えられる編集で送る
        // 送れたか (パスワード欄・読めない欄では送らない)
        let sent = context.as_ref().is_some_and(|context| {
            let sent = session::now(context, self.client, Access::Write, |cookie| {
                self.prepare_composition(cookie, context);
                // パスワード欄の文字は読まずに、パスワード欄であることだけを伝える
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
                let output = self.send(kind(), Some(&field), KEY, anchor);
                output
                    .inspect(|output| {
                        self.apply_output(cookie, context, output, Some(&field), Trigger::Key);
                    })
                    .is_some()
            });
            self.own_edit.set(false);
            sent.unwrap_or_else(|e| {
                log!("編集セッションを始められません: {e}");
                false
            })
        });
        // 入力欄が無い・編集できない: 本体には知らせる (押下と解放が対にならないと、次の単独押しを見分けられない)
        if !sent {
            // 編集できない場合も、保持した入力を残したまま確定の結果を捨てない
            if self.holds_input() {
                self.commit_on_focus_loss();
            }
            if let Some(output) = self.send(kind(), None, Wait::Optional(KEY_TIMEOUT), None) {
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
    pub(super) fn reinject(&self, vk: u8) -> bool {
        self.eaten.borrow_mut()[usize::from(vk)] = false;
        self.reinjector.borrow_mut().send(vk)
    }
}
