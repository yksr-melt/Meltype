// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! 確定・アプリによる確定・手放した変換・候補。

use super::*;

/// 変換中の文字を確定するきっかけ
#[derive(Clone, Copy, PartialEq, Eq)]
pub(super) enum Trigger {
    /// キー・英数への切り替えなど。キャレットを確定した文字の後ろに置き、前の語を確定し直してよい
    Key,
    /// クリック・矢印・ほかのソフトが送り込んだ文字など、キャレットがアプリの側で動いた。
    /// キャレットはアプリが動かした所のままにし (クリックした所に打てるように)、前の語を確定し直さない
    CaretMoved,
    /// 別の入力欄・アプリに移った。CaretMoved と同じく、キャレットを動かさない
    FocusLeft,
}

impl Trigger {
    pub(super) fn keeps_caret(self) -> bool {
        self != Trigger::Key
    }

    /// Meltype.exe に知らせるキャレットの動き
    pub(super) fn caret(self) -> Option<Caret> {
        match self {
            Trigger::Key => None,
            Trigger::CaretMoved => Some(Caret::moved()),
            Trigger::FocusLeft => Some(Caret::left_field()),
        }
    }
}

impl Ime {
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
        let typing = matches!(scope, Scope::Regular(_)) && !c.converting && !tsf::disabled(&c.context);
        let resumable = typing
            .then(|| {
                let range = unsafe { composition.GetRange() }.ok()?;
                let text = tsf::text(cookie, &range, 64).filter(|t| !t.is_empty() && t.len() < 64)?;
                // 再開まで Private を DLL に保持せず、未確定入力を持つ Core に先に渡す。
                // 応答がなければ Core が同じ未確定入力を持つと分からないので、再開しない
                let core_holds = || self.send(EventKind::StateRequested, field.as_ref(), QUERY, None).is_some_and(|o| o.result.view.is_some());
                (field.is_none() || core_holds()).then(|| Resumable { range, context: c.context.clone(), text })
            })
            .flatten();
        self.candidates.hide();
        log!("アプリが変換中の文字を確定しました");
        match resumable {
            Some(resumable) => {
                self.input.replace(Input::Resumable(resumable));
            }
            None => {
                self.input.replace(Input::Idle);
                // 入力欄の文字は、アプリが書き換えたかもしれない: 前に確定した語を、次のキーで確定し直さない (関係ない文字を消さないように)
                self.committed_outside(field.as_ref());
            }
        }
    }

    /// アプリが確定した打ちかけの文字を、キャレットがその後ろのままなら変換中に戻す。戻せなければ確定したことにする
    pub(super) fn resume_or_commit(&self, context: Option<&ITfContext>) {
        let Some(r) = self.resumable() else { return };
        self.input.replace(Input::Idle);
        // 戻せなければ Err (確定したことにして送る欄の事実)
        let resumed = context.filter(|c| tsf::same(&r.context, *c)).map_or(Err(None), |context| {
            let resumed = session::now(context, self.client, Access::Write, |cookie| {
                let scope = tsf::read_scope(cookie, context);
                let field = self.field_for(cookie, context, scope);
                if matches!(scope, Scope::Password | Scope::Unreadable) || tsf::disabled(context) {
                    return Err(field);
                }
                // 文字がアプリに確定されたときのままで、キャレットがその後ろにある (選んでいない) ときだけ
                let Some(selection) = tsf::selection(cookie, context).filter(|_| tsf::text_is(cookie, &r.range, &r.text)) else { return Err(field) };
                let at_end = unsafe {
                    selection.range.CompareStart(cookie, &r.range, TF_ANCHOR_END) == Ok(0)
                        && selection.range.CompareEnd(cookie, &r.range, TF_ANCHOR_END) == Ok(0)
                };
                if !at_end {
                    return Err(field);
                }
                self.mark_own_edit(context);
                if !self.start_composition(cookie, context, &r.range, r.text.clone()) {
                    return Err(field);
                }
                tsf::set_attribute(cookie, context, &r.range, self.atoms.get(Attribute::Input));
                Ok(())
            });
            self.own_edit.set(false);
            resumed.unwrap_or(Err(None))
        });
        match resumed {
            Ok(()) => log!("アプリが確定した打ちかけの文字を、変換中に戻しました"),
            // 戻せない (キャレットが動いた・文字が変わった・別の入力欄): 確定したことにする
            Err(field) => self.committed_outside(field.as_ref()),
        }
    }

    /// 未確定の内容を確定する (フォーカスが移った・英数にしたなど)。非同期の編集セッションで行う
    pub(super) fn commit_async(&self, trigger: Trigger) {
        let Some(c) = self.composing() else { return };
        let me = self.me.clone();
        let target = c.clone();
        session::later(&c.context, self.client, Access::Write, When::Whenever, move |cookie| {
            // 動くまでに変換中の文字が変わっていたら (確定し終えた・別の入力欄で新しく始めた) 何もしない
            if let Some(ime) = me.upgrade()
                && ime.composing().is_some_and(|now| tsf::same(&now.composition, &target.composition))
            {
                ime.commit_in_session(cookie, &target.context, trigger);
            }
        });
    }

    /// 変換を切り離し、TSF の変換だけを非同期で終える。commit があれば、終えるときに表示済みの文字をそれに置き換える
    pub(super) fn end_composition_async(&self, commit: Option<Wide>) {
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

    pub(super) fn end_abandoned_now(&self) {
        let pending = self.abandoned.take();
        for item in &pending {
            if let Err(e) = session::now(&item.context, self.client, Access::Write, |cookie| finish_abandoned(cookie, item)) {
                log!("手放した変換中の文字を終えられませんでした: {e}");
            }
        }
    }

    /// 旧欄の非同期の編集より先に、同じ欄の編集ロックが取れた: 新しい入力を置く前に、前の変換を確定の文字で終える。
    /// 後から届く非同期の編集は、一覧に無いので何もしない
    pub(super) fn finish_abandoned_in(&self, cookie: u32, context: &ITfContext) {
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
    pub(super) fn commit_now(&self, trigger: Trigger) -> bool {
        let Some(c) = self.composing() else { return true };
        let result = session::now(&c.context, self.client, Access::Write, |cookie| self.commit_in_session(cookie, &c.context, trigger));
        self.own_edit.set(false);
        result.is_ok()
    }

    /// 編集できるのは、この編集セッションの入力欄にある変換中の文字だけ
    pub(super) fn commit_in_session(&self, cookie: u32, context: &ITfContext, trigger: Trigger) {
        if let Some(c) = self.composing_in(context) {
            self.mark_own_edit(context);
            match self.read_field(cookie, context) {
                Read::Unreadable => {
                    self.end_composition(cookie);
                    self.committed_outside(Some(&Field::PrivateUnread));
                }
                Read::Password => self.finish_password_transition(cookie, context),
                Read::Field(field) => {
                    let caret = trigger.caret();
                    if let Some(output) = self.send(EventKind::CommitRequested { caret }, Some(&field), KEY, None) {
                        // 旧欄への確定は、編集ロックを待った場合と同じく表示中の範囲だけに反映する。
                        // Tk は write_commit で文字をメッセージとして送る。
                        if trigger == Trigger::FocusLeft && !tsf::window_of(context).is_some_and(keyboard::is_tk) {
                            self.apply_state(&output.state, Some(&field));
                            replace_shown(cookie, &c.composition, &c.shown, commit_text(&output.result).as_ref());
                        } else {
                            self.apply_output(cookie, context, &output, Some(&field), trigger);
                        }
                    }
                    self.end_composition(cookie);
                }
            }
        }
        self.candidates.hide();
    }

    /// パスワード欄に変わった: 入力欄に表示済みの文字をそのまま確定し、次の打鍵からパスワード欄として扱う
    pub(super) fn finish_password_transition(&self, cookie: u32, context: &ITfContext) {
        if self.composing_in(context).is_some() {
            self.mark_own_edit(context);
            self.end_composition(cookie);
        }
        self.committed_outside(Some(&Field::Password));
        self.candidates.hide();
    }

    /// 候補をクリックした
    pub(super) fn select_candidate(&self, index: usize) {
        let Some(c) = self.composing() else { return };
        let me = self.me.clone();
        let target = c.clone();
        session::later(&c.context, self.client, Access::Write, When::Whenever, move |cookie| {
            let Some(ime) = me.upgrade() else { return };
            let context = &target.context;
            // 動くまでに変換中の文字が変わっていた・ほかに移った・キャレットが外に出たら選ばない
            if !ime.composing().is_some_and(|now| tsf::same(&now.composition, &target.composition))
                || !tsf::has_focus(&ime.thread, context)
                || ime.selection_in_composition(cookie, context) == Selection::Outside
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
            if let Some(output) = ime.send(EventKind::CandidateClicked { index }, Some(&field), KEY, None) {
                ime.apply_output(cookie, context, &output, Some(&field), Trigger::Key);
            }
        });
    }

    // ---- 候補 ----

    pub(super) fn show_candidates(&self, cookie: u32, context: &ITfContext, view: &View) {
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
        let extent = self.composing().and_then(|c| unsafe { c.composition.GetRange() }.ok()).map(|range| {
            let clause = view.selected_clause.filter(|&s| view.converting && s < view.clauses.len());
            let target = clause
                .and_then(|selected| {
                    let offset = view.clauses[..selected].iter().map(Wide::len).sum();
                    tsf::sub_range(cookie, &range, offset, view.clauses[selected].len())
                })
                .unwrap_or(range);
            // 一覧は、選んでいる文節が入力欄の表示範囲からはみ出していても (細い 1 行の欄で長く打ったときなど)、その位置に出す
            tsf::text_ext_details(cookie, context, &target).map_err(|error| error.code())
        });
        // 位置が分からないアプリ: キャレット → マウスカーソルの近く
        let range_position = extent.as_ref().and_then(|extent| extent.as_ref().ok()?.position(true));
        let caret = range_position.is_none().then(tsf::system_caret_details);
        let (source, anchor) = if let Some(anchor) = range_position {
            ("GetTextExt", anchor)
        } else if let Some(position) = caret.as_ref().and_then(|result| result.as_ref().ok()?.position) {
            ("キャレット", position)
        } else {
            let mut point = POINT::default();
            let _ = unsafe { GetCursorPos(&mut point) };
            ("マウスカーソル", Rect { left: point.x, top: point.y, right: point.x + 1, bottom: point.y + 16 })
        };
        let caret_window = caret.as_ref().map(|result| result.as_ref().map(|c| (c.window, c.client_rect)).map_err(|e| e.code()));
        log!("候補の位置: {source} {anchor:?}。GetTextExt: {extent:?}。キャレットの窓と矩形: {caret_window:?}");
        self.candidates.show(data, anchor);
    }
}

/// 確定の応答から、旧欄に入れる文字を取り出す。入れるものが無い・決められなければ None。
/// 旧欄への反映では確定し直し (removeBefore) をせず、今の語だけを入れる。キャレットも動かさない
pub(super) fn commit_text(result: &Outcome) -> Option<Wide> {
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

/// 変換中の文字の下線を消す (その変換中の文字がある入力欄で)
fn clear_attribute_of(cookie: u32, composition: &ITfComposition) {
    if let Ok(range) = unsafe { composition.GetRange() }
        && let Ok(context) = unsafe { range.GetContext() }
    {
        tsf::clear_attribute(cookie, &context, &range);
    }
}

/// 認証コードなど 1 文字で次の欄に進むアプリは、同じ文字を書き直すと次の欄にも入れる (#3049)。
/// 確定で表示が変わるときだけ、アプリが書き換えていない範囲を置き換える。選択位置は動かさない。
fn replace_shown(cookie: u32, composition: &ITfComposition, shown: &Wide, commit: Option<&Wide>) {
    if let Some(commit) = commit.filter(|c| *c != shown)
        && let Ok(range) = unsafe { composition.GetRange() }
    {
        if tsf::text_is(cookie, &range, shown) {
            tsf::set_text(cookie, &range, commit.as_slice());
        } else {
            log!("旧欄の文字が変わっていたので、確定の文字を入れずに変換を終えます");
        }
    }
}

fn finish_abandoned(cookie: u32, item: &Abandoned) {
    if !tsf::window_of(&item.context).is_some_and(keyboard::is_tk) {
        replace_shown(cookie, &item.composition, &item.shown, item.commit.as_ref());
    }
    clear_attribute_of(cookie, &item.composition);
    let _ = unsafe { item.composition.EndComposition(cookie) };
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
        font_scale: view.candidate_scale_percent.map_or(1.0, |p| p as f32 / 100.0),
        font_family: view.candidate_font.clone().filter(|f| !f.is_empty()),
        numbered: list.is_some_and(|l| l.numbered),
        typed: view.typed_keys.clone().unwrap_or_default(),
        hint: view.hint.clone(),
    }
}
