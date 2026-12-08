// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! キーを受け取るか決め、受け取ったキーを Meltype.exe に送る。

use super::*;

impl Ime {
    fn captures(&self, vk: u8, param: KeyParam) -> bool {
        keys::captures(&self.server.borrow().capture(), keyboard::shortcut_key(vk, param), keyboard::shortcut_modifiers(param))
    }

    pub(super) fn unpreserve_keys(&self) {
        let preserved = self.preserved.take();
        if let Ok(keystroke) = self.thread.cast::<ITfKeystrokeMgr>() {
            for (key, guid) in &preserved {
                let key = TF_PRESERVEDKEY { uVKey: u32::from(key.vk), uModifiers: key.modifiers };
                let _ = unsafe { keystroke.UnpreserveKey(guid, &key) };
            }
        }
    }

    /// Meltype.exe から受け取った切り替えキーのうち、修飾キー付きのものを TSF (PreserveKey) に登録し直す
    pub(super) fn refresh_preserved_keys(&self) {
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
    pub(super) fn handle_alt_key(&self, vk: u8, flags: usize) {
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
    pub(super) fn reinject(&self, vk: u8) -> bool {
        self.eaten.borrow_mut()[usize::from(vk)] = false;
        self.reinjector.borrow_mut().send(vk)
    }
}

fn modifier_or_caps(vk: u8) -> bool {
    keys::is_modifier(vk) || vk == 0x14
}
