// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! 未確定入力とフォーカス。

use super::*;

/// 打ちかけの入力を、文書のフォーカスの切り替え・編集ロック・アプリの確定・コンテキストの取り外しで保持するか確定するか。
/// 続くキーの受け渡しの確認に使う文書と入力欄を返す
pub(crate) fn composition_and_focus(env: &Env, checks: &mut Checks) -> (ITfDocumentMgr, ITfContext) {
    let Env { fake, manager, client, service, no_document, normal, .. } = env;
    let (client, normal) = (*client, *normal);
    let f = || fake.lock().unwrap();
    let (store, store_com) = new_store(normal);
    let (document, context) = create_document(manager, client, &store_com);
    let (other_store, other_com) = new_store(normal);
    let (other_document, other_context) = create_document(manager, client, &other_com);
    unsafe { manager.SetFocus(&document) }.unwrap();
    f().composing_test = true;
    let ate = service.key_down(&context, 'T' as u32);
    checks.check(ate && f().pending_text == "t", "the first consonant reaches the input service");
    checks.check(text_of(&store) == "t", "the first consonant is visible in the application text store");
    // 実機ログと同じ通知の順番を渡す
    service.focus(None, Some(&document));
    checks.check(f().committed_text.is_empty(), "a temporary document focus gap does not commit the first consonant");
    service.focus(Some(&document), None);
    service.key_down(&context, 'E' as u32);
    checks.check(
        f().composing_keys.len() == 2 && *f().composing_keys.last().unwrap(),
        "the next letter continues the same composition after document focus returns",
    );
    service.key_focus(false);
    service.kill_thread_focus();
    checks.check(
        f().committed_text.is_empty() && f().pending_text == "te",
        "losing keyboard and thread focus keeps input when its document remains focused",
    );
    let before_restore = f().event_requests;
    service.set_thread_focus();
    service.key_focus(true);
    checks.check(f().event_requests == before_restore + 1, "restoring thread and keyboard focus sends only one focus update");
    service.focus(Some(&other_document), Some(&document));
    checks.check(f().committed_text == ["te"], "moving to a different document commits the complete input once");
    service.key_focus(false);
    service.kill_thread_focus();
    checks.check(f().committed_text.len() == 1, "later focus-loss notifications do not commit the input twice");

    let reset_input = |checks: &mut Checks, initial: &str| {
        service.focus(Some(&other_document), Some(&document));
        if replace_all(&context, client, initial).is_err() {
            checks.check(false, "resetting the text store");
        }
        let mut fake = f();
        fake.pending_text.clear();
        fake.committed_text.clear();
        fake.composing_keys.clear();
        fake.commit_fields.clear();
        fake.app_commits = 0;
        drop(fake);
        service.focus(Some(&document), None);
    };
    let clear_other = |checks: &mut Checks| {
        if replace_all(&other_context, client, "").is_err() {
            checks.check(false, "resetting the other text store");
        }
    };
    let press = |vk: char| {
        service.key_down(&context, vk as u32);
    };
    let last_composing = || f().composing_keys.last().copied().unwrap_or(false);

    // 認証コードを 1 桁入れると次の欄に進む。表示済みの数字をもう一度書くと、アプリは次の桁として受け取る (#3049)
    reset_input(checks, "");
    let before = store.borrow().writes;
    press('7');
    service.focus(Some(&other_document), Some(&document));
    checks.check(
        text_of(&store) == "7" && store.borrow().writes == before + 1 && f().committed_text == ["7"],
        "auto-advancing after a digit writes it only once",
    );
    service.key_down(&other_context, '7' as u32);
    checks.check(text_of(&other_store) == "7" && !last_composing(), "a repeated digit in the next field starts new input");
    service.focus(Some(&document), Some(&other_document));
    clear_other(checks);

    reset_input(checks, "");
    press('T');
    f().commit_result = "と".into();
    service.focus(Some(&other_document), Some(&document));
    checks.check(text_of(&store) == "と", "a different commit still replaces the displayed text on focus loss");
    reset_input(checks, "");
    press('T');
    replace_all(&context, client, "x").unwrap();
    service.focus(Some(&other_document), Some(&document));
    checks.check(text_of(&store) == "x", "a synchronous commit preserves the application's replacement");
    f().commit_result.clear();

    reset_input(checks, "");
    press('T');
    service.focus(None, Some(&document));
    store.borrow_mut().block_reads = true;
    service.focus(Some(&document), None);
    checks
        .check(f().committed_text.is_empty() && f().pending_text == "t", "an unavailable read lock during focus restoration does not force a commit");
    store.borrow_mut().block_reads = false;
    press('E');
    checks.check(last_composing() && text_of(&store) == "te", "the next key validates and continues input after the read lock becomes available");

    reset_input(checks, "");
    press('T');
    service.focus(None, Some(&document));
    store.borrow_mut().fail_selection = true;
    service.focus(Some(&document), None);
    press('E');
    checks.check(
        f().committed_text.is_empty() && f().pending_text == "te" && text_of(&store) == "te" && last_composing(),
        "unreadable selection after a focus gap keeps letters in the same composition",
    );
    store.borrow_mut().fail_selection = false;

    reset_input(checks, "");
    press('T');
    store.borrow_mut().fail_selection = true;
    press('E');
    press('S');
    checks.check(
        f().committed_text.is_empty() && f().pending_text == "tes" && text_of(&store) == "tes" && f().composing_keys[1] && f().composing_keys[2],
        "repeated selection failures without any focus change keep input continuous",
    );
    store.borrow_mut().fail_selection = false;

    reset_input(checks, "");
    press('T');
    store.borrow_mut().empty_selection = true;
    press('E');
    checks.check(
        f().committed_text.is_empty() && f().pending_text == "te" && text_of(&store) == "te" && last_composing(),
        "an unavailable selection without an error also keeps input continuous",
    );
    store.borrow_mut().empty_selection = false;

    reset_input(checks, "");
    press('T');
    service.focus(None, Some(&document));
    let owner: ITfContextOwnerCompositionServices = context.cast().unwrap();
    checks.check(unsafe { owner.TerminateComposition(None) }.is_ok(), "the application can terminate the TSF composition");
    service.focus(Some(&document), None);
    press('E');
    checks.check(
        f().committed_text.is_empty() && last_composing() && text_of(&store) == "te",
        "application-terminated input resumes across a temporary focus gap",
    );

    reset_input(checks, "xx");
    press('T');
    service.focus(None, Some(&document));
    move_caret(&store, 0);
    service.focus(Some(&document), None);
    checks.check(f().committed_text == ["t"], "moving outside the composing range commits input even in the same context");
    press('E');
    checks.check(!last_composing() && f().pending_text == "e" && text_of(&store) == "exxt", "input at the new caret does not join the old range");

    // 旧欄を同期編集できない間に離れた: Core の確定は離れたときに 1 回だけ求め、旧欄には表示ではなく Core の確定の文字を入れる。
    // 偽の Core は表示 (t) と違う文字 (と) を確定する
    reset_input(checks, "");
    press('T');
    f().commit_result = "と".into();
    store.borrow_mut().block_writes = true;
    service.focus(Some(&other_document), Some(&document));
    checks.check(
        f().committed_text.len() == 1 && f().pending_text.is_empty() && f().app_commits == 0,
        "leaving a locked field asks the core to commit once instead of reporting the display as committed",
    );
    checks.check(f().commit_fields == [false], "the detached commit does not send field facts it could not read");
    service.key_down(&other_context, 'E' as u32);
    checks
        .check(f().pending_text == "e" && !last_composing() && text_of(&other_store) == "e", "the first key in the new field starts new input there");
    store.borrow_mut().block_writes = false;
    grant_pending_lock(&store);
    pump();
    checks.check(
        text_of(&store) == "と" && f().committed_text.len() == 1 && text_of(&other_store) == "e" && f().pending_text == "e",
        "the old field receives the core's committed text once the lock is released",
    );
    f().commit_result.clear();
    service.focus(Some(&document), Some(&other_document));
    clear_other(checks);

    // A → B → A と戻り、旧欄の非同期の編集より先に打つ: 打鍵の編集セッションで先に旧範囲を確定し、新しい入力は後ろに続ける
    reset_input(checks, "");
    press('T');
    f().commit_result = "とう".into();
    store.borrow_mut().block_writes = true;
    service.focus(Some(&other_document), Some(&document));
    store.borrow_mut().block_writes = false;
    service.focus(Some(&document), Some(&other_document));
    press('E');
    checks.check(
        text_of(&store) == "とうe" && f().committed_text.len() == 1 && f().pending_text == "e" && !last_composing(),
        "returning before the late edit commits only the old input and keeps new keys composing",
    );
    f().commit_result.clear();
    press('S');
    checks.check(text_of(&store) == "とうes" && f().pending_text == "es" && last_composing(), "keys after the return continue the new composition");
    grant_pending_lock(&store);
    pump();
    let caret = {
        let s = store.borrow();
        (s.selection.acpStart, s.selection.acpEnd)
    };
    checks.check(
        text_of(&store) == "とうes" && caret == (4, 4) && f().committed_text.len() == 1,
        "the late callback after the return changes neither the text nor the caret",
    );

    // アプリが旧範囲の変換を先に終えた: 遅れた反映はアプリの文字を上書きせず、Core にも確定を送り直さない
    reset_input(checks, "");
    press('T');
    f().commit_result = "と".into();
    store.borrow_mut().block_writes = true;
    service.focus(Some(&other_document), Some(&document));
    // アプリが変換を終えるときは、アプリ自身が編集ロックを与える。旧欄の非同期の編集はまだ待たせたまま
    store.borrow_mut().block_writes = false;
    checks.check(unsafe { owner.TerminateComposition(None) }.is_ok(), "the application can terminate the detached composition");
    grant_pending_lock(&store);
    pump();
    checks.check(
        text_of(&store) == "t" && f().committed_text.len() == 1 && f().app_commits == 0,
        "an application-ended old composition is neither overwritten nor committed again",
    );

    // アプリが旧範囲の文字を書き換えた: 遅れた反映はアプリの文字を残す
    reset_input(checks, "");
    press('T');
    store.borrow_mut().block_writes = true;
    service.focus(Some(&other_document), Some(&document));
    store.borrow_mut().block_writes = false;
    let _ = replace_all(&context, client, "x");
    grant_pending_lock(&store);
    pump();
    checks.check(text_of(&store) == "x" && f().committed_text.len() == 1, "an application-rewritten old range keeps the application's text");
    f().commit_result.clear();

    reset_input(checks, "");
    press('T');
    no_document.set(true);
    service.focus(None, Some(&document));
    service.kill_thread_focus();
    checks.check(f().pending_text.is_empty() && text_of(&store) == "t", "leaving the thread resolves retained input while document focus is absent");
    let after_null_departure = f().event_requests;
    service.key_focus(false);
    service.kill_thread_focus();
    checks.check(f().event_requests == after_null_departure, "repeated loss notifications do not resend idle caret updates");
    no_document.set(false);
    service.focus(Some(&document), None);

    // フォーカスの通知より先に、別の欄のキーが届いた: 同じく旧欄の確定を先に求めてから、新しい欄で始める
    reset_input(checks, "");
    press('T');
    f().commit_result = "と".into();
    store.borrow_mut().block_writes = true;
    service.key_down(&other_context, 'E' as u32);
    checks.check(
        f().pending_text == "e" && !last_composing() && text_of(&other_store) == "e" && f().committed_text.len() == 1,
        "a key in a different context commits the locked old field before starting new input",
    );
    store.borrow_mut().block_writes = false;
    grant_pending_lock(&store);
    pump();
    checks.check(
        text_of(&store) == "と" && text_of(&other_store) == "e" && f().committed_text.len() == 1,
        "the old field receives the committed text after a key arrives before the focus notification",
    );
    f().commit_result.clear();
    service.focus(Some(&document), Some(&other_document));
    clear_other(checks);
    reset_input(checks, "");
    press('T');
    service.focus(Some(&other_document), Some(&document));
    service.key_down(&other_context, 'E' as u32);
    checks.check(
        f().committed_text == ["t"] && !last_composing() && text_of(&store) == "t" && text_of(&other_store) == "e",
        "switching documents commits the old field and starts new input in the new field",
    );

    // 旧欄を編集できないまま、その context が取り外された: 遅れた反映をせず、Core にも 2 回目の確定を送らない
    f().commit_result = "え".into();
    other_store.borrow_mut().block_writes = true;
    service.focus(Some(&document), Some(&other_document));
    checks.check(
        f().committed_text.len() == 2 && f().committed_text.last().is_some_and(|t| t == "え") && f().pending_text.is_empty(),
        "leaving the locked new field commits it once",
    );
    let _ = unsafe { other_document.Pop(TF_POPF_ALL) };
    other_store.borrow_mut().block_writes = false;
    grant_pending_lock(&other_store);
    pump();
    checks.check(
        f().committed_text.len() == 2 && f().app_commits == 0 && text_of(&other_store) == "e",
        "removing the owning context neither writes late text nor commits again",
    );
    f().commit_result.clear();
    f().composing_test = false;

    // 一時停止を解いた知らせ (TipServer.NotifySettingsChanged) で、フォーカスを移さなくても次のキーから受け取る (#2675)
    let takes_letter = || service.test_key_down(&context, 'K' as u32, 1) == Some(true);
    f().handles_input = false;
    service.key_focus(true);
    checks.check(!takes_letter(), "a paused Meltype.exe leaves keys to the application");
    f().handles_input = true;
    // ほかのアプリの Meltype IME も同じクラスのウィンドウを持つので、このスレッドのものだけに送る
    let mut messages = None;
    while let Ok(found) = unsafe { FindWindowExW(Some(HWND_MESSAGE), messages, w!("Meltype.Tip.Messages"), None) } {
        if unsafe { GetWindowThreadProcessId(found, None) } == unsafe { GetCurrentThreadId() } {
            unsafe { SendMessageW(found, WM_APP + 4, None, None) };
        }
        messages = Some(found);
    }
    checks.check(takes_letter(), "resuming Meltype.exe takes keys again in the same field");

    (document, context)
}
