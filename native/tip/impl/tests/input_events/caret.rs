// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! キャレットの通知。

use super::*;

pub(crate) fn check_caret_notifications(context: &ITfContext, client: u32, service: &Service, store: &StoreRef, fake: &Shared, checks: &mut Checks) {
    let f = || fake.lock().unwrap();
    // アプリが文字を追加し、同じ編集セッションでキャレットをその直後へ進める。text が無ければ position へ動かすだけ
    let edit_at = |text: Option<&str>, position: i32| {
        let target = context.clone();
        let text: Option<Vec<u16>> = text.map(|t| t.encode_utf16().collect());
        edit(context, client, move |cookie| unsafe {
            let range = match &text {
                Some(text) => {
                    target.GetEnd(cookie)?.SetText(cookie, 0, text)?;
                    target.GetEnd(cookie)?
                }
                None => {
                    let range = target.GetStart(cookie)?;
                    let mut shifted = 0;
                    range.ShiftStart(cookie, position, &mut shifted, std::ptr::null())?;
                    if shifted != position {
                        return Err(E_FAIL.into());
                    }
                    range.Collapse(cookie, TF_ANCHOR_START)?;
                    range
                }
            };
            select(&target, cookie, &range)
        })
    };
    // 小文字の l を打つ条件を固定する。Caps Lock や修飾キーの状態は、このスレッドのキーの判定の間だけ変える
    let pass_key = |vk: u32| {
        let mut saved = [0u8; 256];
        if unsafe { GetKeyboardState(&mut saved) }.is_err() || unsafe { SetKeyboardState(&[0u8; 256]) }.is_err() {
            return false;
        }
        let eaten = service.test_key_down(context, vk, 0);
        unsafe { SetKeyboardState(&saved) }.is_ok() && eaten == Some(false)
    };
    let expect = |checks: &mut Checks, vk: u32, text: Option<&str>, position: i32, expected_key: u32, expected_char: Option<char>, label: &str| {
        f().caret_events.clear();
        if vk != 0 && !pass_key(vk) {
            checks.check(false, label);
            return;
        }
        let edited = edit_at(text, position);
        let events = f().caret_events.clone();
        if edited.is_err() || events.len() != 1 {
            println!("  edit: {edited:?}, caret notifications: {events:?}");
            checks.check(false, label);
            return;
        }
        let caret = &events[0];
        let char_matches = match expected_char {
            Some(c) => caret["passedChar"].as_u64() == Some(u64::from(u32::from(c))),
            None => caret.get("passedChar").is_none(),
        };
        checks.check(caret["moved"].as_bool() == Some(true) && caret["passedKey"].as_u64() == Some(u64::from(expected_key)) && char_matches, label);
    };

    let letter = unsafe { VkKeyScanW(u16::from(b'l')) };
    let plain_letter = letter != -1 && (letter as u16) >> 8 == 0;
    if plain_letter {
        // アプリがカーソルの直前の文字を置き換え、選択位置を保ったまま表示の位置だけを変える
        {
            let mut fake = f();
            fake.caret_events.clear();
            fake.immediate_caret = Value::Null;
            fake.deferred_caret = Value::Null;
        }
        store.borrow_mut().caret_rect = Some(RECT { left: 120, top: 100, right: 121, bottom: 120 });
        let passed = pass_key(u32::from(letter as u8));
        let target = context.clone();
        let replaced = edit(context, client, move |cookie| unsafe {
            let range = target.GetStart(cookie)?;
            let mut shifted = 0;
            range.ShiftEnd(cookie, 1, &mut shifted, std::ptr::null())?;
            if shifted != 1 {
                return Err(E_FAIL.into());
            }
            range.SetText(cookie, 0, &[u16::from(b'W')])
        });
        let at_x = |rect: &Value, x: i64| rect.as_array().is_some_and(|r| r.len() == 4 && r[0].as_i64() == Some(x));
        let events = f().caret_events.clone();
        if events.len() != 1 {
            println!("  caret notifications: {events:?}");
        }
        checks.check(
            passed
                && replaced.is_ok()
                && events.len() == 1
                && events[0]["moved"].as_bool() == Some(false)
                && events[0].get("passedChar").is_none()
                && at_x(&f().immediate_caret, 120),
            "text-only edit sends the visual caret without a printable key",
        );
        // レイアウトが後から更新された場合も、タイマーから取り直した座標が届く
        store.borrow_mut().caret_rect = Some(RECT { left: 140, top: 100, right: 141, bottom: 120 });
        let deadline = Instant::now() + Duration::from_millis(500);
        while f().deferred_caret.is_null() && Instant::now() < deadline {
            unsafe { MsgWaitForMultipleObjects(None, false, 20, QS_ALLINPUT) };
            pump();
        }
        checks.check(at_x(&f().deferred_caret, 140), "text-only edit refreshes the visual caret after layout");
    }
    let ready = plain_letter && edit_at(Some("sample"), 0).is_ok();
    checks.check(ready, "caret test context accepts text and an unmodified l key");
    if !ready {
        return;
    }
    let letter_key = u32::from(letter as u8);
    expect(checks, 0, None, 1, 0, None, "selection without a key sends only the caret movement");
    expect(checks, u32::from(VK_ESCAPE.0), None, 2, u32::from(VK_ESCAPE.0), None, "Esc keeps its key number without a text edit");
    expect(checks, u32::from(VK_RETURN.0), None, 3, u32::from(VK_RETURN.0), None, "Enter keeps its key number without a text edit");
    expect(checks, letter_key, None, 4, 0, None, "selection after a printable key does not report text input");
    expect(checks, letter_key, Some("l"), 0, letter_key, Some('l'), "insertion before the caret sends the printable key and character");
    expect(checks, 0, None, 5, 0, None, "selection after insertion does not repeat the printable key or character");
}
