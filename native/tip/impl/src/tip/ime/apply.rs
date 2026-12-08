// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! 応答を入力欄に反映する。

use super::*;

/// 確定した文字を書けた
pub(super) struct Written {
    /// 確定した文字の内側に置いたキャレット (caret_back)。1 つの応答の続きの確定は、ここから入れる
    pub(super) caret: Option<ITfRange>,
}

impl Ime {
    /// 応答を入力欄に反映する (編集セッションの中で)。使ったキーなら true。
    /// trigger: 確定するきっかけ (キャレットを確定した文字の後ろに置くか)
    pub(super) fn apply_output(&self, cookie: u32, context: &ITfContext, output: &Output, field: Option<&Field>, trigger: Trigger) -> bool {
        self.apply_state(&output.state, field);
        self.apply(cookie, context, &output.result, trigger);
        output.result.consumed
    }

    /// アプリ (や、確定できない前の入力欄) が変換中の文字を表示のまま確定した: Meltype.exe も確定したことにする
    pub(super) fn committed_outside(&self, field: Option<&Field>) {
        if self.secure {
            return;
        }
        if let Some(output) = self.send(EventKind::CommittedByApp { caret: Caret::moved() }, field, KEY, None) {
            self.apply_state(&output.state, field);
        }
    }

    pub(super) fn apply(&self, cookie: u32, context: &ITfContext, result: &Outcome, trigger: Trigger) {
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
                if !continues && delete_before == 0 && !trigger.keeps_caret() && result.consumed {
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
                    let Some(written) = self.write_commit(cookie, context, &range, current.as_slice(), caret_back, trigger) else { continue };
                    // 今の語の後ろの位置を覚えておき、書き換えるときにキャレットがそこにあるかを確かめる
                    // (後ろに文字が入っても動かないように、両端とも前に寄せる)
                    if let Some(end) = tsf::collapsed(cookie, &range, true)
                        && unsafe { end.SetGravity(cookie, TF_GRAVITY_BACKWARD, TF_GRAVITY_BACKWARD) }.is_ok()
                    {
                        self.rewrite_before_caret(context, end, Wide::concat(&[remove, current]), commit.text.clone());
                    }
                    written.caret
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
                    let Some(written) = self.write_commit(cookie, context, &range, commit.text.as_slice(), caret_back, trigger) else { continue };
                    if caret_after_commit > 0 {
                        self.move_caret_after_commit(cookie, context, &range, &commit.text, caret_after_commit);
                    }
                    written.caret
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
            if ime.write_commit(cookie, &target, &selection.range, text.as_slice(), 0, Trigger::Key).is_none() {
                ime.own_edit.set(false);
            }
        });
    }

    /// 確定する。書けなければ None。
    /// caret_back: 確定した文字の末尾から、キャレットを左へ戻す数。キャレットを動かさないきっかけなら、選択位置を設定しない (アプリが動かした所のまま)
    pub(super) fn write_commit(
        &self,
        cookie: u32,
        context: &ITfContext,
        range: &ITfRange,
        text: &[u16],
        caret_back: usize,
        trigger: Trigger,
    ) -> Option<Written> {
        // Tk には、変換中の文字を消して変換を終えてから、文字を送る (keyboard::is_tk のワークアラウンド)
        if let Some(window) = tsf::window_of(context).filter(|w| keyboard::is_tk(*w)) {
            if let Some(c) = self.composing()
                && let Ok(composing) = unsafe { c.composition.GetRange() }
            {
                tsf::set_text(cookie, &composing, &[]);
            }
            self.end_composition(cookie);
            keyboard::send_text_to_tk(window, text);
            return Some(Written { caret: None });
        }
        if self.composing().is_none() {
            self.start_composition(cookie, context, range, Wide::default());
        }
        tsf::clear_attribute(cookie, context, range);
        let written = tsf::set_text(cookie, range, text);
        let mut caret_inside = None;
        // 同じ編集セッションで、確定した範囲を基準に選択位置を設定する
        if written
            && !trigger.keeps_caret()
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
                Some(target) if tsf::select(cookie, context, &target, TF_AE_END) => caret_inside = Some(target),
                // 内側を指定できない場合も、通常の確定位置から続きの入力を反映する
                _ => {
                    tsf::select_caret(cookie, context, &caret);
                }
            }
        }
        self.end_composition(cookie);
        written.then_some(Written { caret: caret_inside })
    }

    pub(super) fn start_composition(&self, cookie: u32, context: &ITfContext, range: &ITfRange, shown: Wide) -> bool {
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

    pub(super) fn end_composition(&self, cookie: u32) {
        let Some(c) = self.composing() else { return };
        self.input.replace(Input::Idle);
        if let Ok(range) = unsafe { c.composition.GetRange() } {
            tsf::clear_attribute(cookie, &c.context, &range);
        }
        let _ = unsafe { c.composition.EndComposition(cookie) };
    }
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
