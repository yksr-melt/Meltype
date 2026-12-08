// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! キーの受け渡し。

use super::*;

/// タスクバーのメニュー・IME を使わない文書では、受け取るように言われたキーもアプリに通す
pub(crate) fn key_passing(env: &Env, checks: &mut Checks, context: &ITfContext, document: &ITfDocumentMgr) {
    let Env { fake, client, service, top, normal, .. } = env;
    let (client, top, normal) = (*client, *top, *normal);
    let f = || fake.lock().unwrap();
    let context = context.clone();
    // ---- キーの受け渡し ----
    let takes_key = |checks: &mut Checks, vk: u32| {
        let eaten = service.test_key_down(&context, vk, 1);
        checks.check(eaten.is_some(), "TSF key test succeeds");
        eaten == Some(true)
    };
    let ordinary = takes_key(checks, 'U' as u32);
    checks.check(ordinary, "ordinary input receives U");
    let space = takes_key(checks, u32::from(VK_SPACE.0));
    checks.check(space, "ordinary input captures Space as an input-mode shortcut");
    let numpad = takes_key(checks, u32::from(VK_NUMPAD5.0));
    checks.check(!numpad, "a numpad digit goes to the application while nothing is typed");
    // Win+X のメニューと Windows 10 のアドレス ツールバーの代わり。クラス名はテストのプロセスの中だけで使われる
    let instance = unsafe { GetModuleHandleW(None) }.unwrap();
    let class = WNDCLASSW { lpfnWndProc: Some(default_proc), hInstance: instance.into(), lpszClassName: w!("Shell_TrayWnd"), ..Default::default() };
    assert!(unsafe { RegisterClassW(&class) } != 0);
    let taskbar = window(w!("Shell_TrayWnd"), WS_POPUP | WS_VISIBLE, None, (100, 300, 420, 48));
    let menu = window(w!("STATIC"), WS_CHILD | WS_VISIBLE, Some(taskbar), (0, 0, 200, 48));
    let address = window(w!("EDIT"), WS_CHILD | WS_VISIBLE, Some(taskbar), (200, 0, 220, 48));
    unsafe {
        let _ = SetForegroundWindow(taskbar);
        let _ = SetWindowFocus(Some(menu));
    }
    // 通知を待たないので、フォーカスが移った直後の 1 打目からメニューへ渡る
    let first = takes_key(checks, 'U' as u32);
    checks.check(!first, "the first letter after the taskbar menu takes focus goes to the menu");
    let next = takes_key(checks, 'U' as u32);
    checks.check(!next, "the next submenu access key also goes to the menu");
    let digit = takes_key(checks, '1' as u32);
    checks.check(!digit, "a digit goes to the taskbar menu");
    let menu_space = takes_key(checks, u32::from(VK_SPACE.0));
    checks.check(!menu_space, "Space goes to the taskbar menu even when configured as a shortcut");
    let ate = service.key_down(&context, u32::from(VK_SPACE.0));
    checks.check(!ate && f().toggle_requests == 0, "the actual Space key does not toggle the input mode in a menu");
    unsafe {
        let _ = SetWindowFocus(Some(address));
    }
    let address_key = takes_key(checks, 'U' as u32);
    checks.check(address_key, "the address toolbar of the taskbar receives U as an input field");
    unsafe {
        let _ = SetForegroundWindow(top);
        let _ = SetWindowFocus(Some(normal));
    }
    let back = takes_key(checks, 'U' as u32);
    checks.check(back, "ordinary input receives U again after leaving the taskbar");
    let back_space = takes_key(checks, u32::from(VK_SPACE.0));
    checks.check(back_space, "ordinary input captures Space again after leaving the taskbar");
    let _ = unsafe { DestroyWindow(taskbar) };
    // IME を使わない文書 (ブラウザーの入力欄でない要素): 受け取ると送り直しの押下に repeat が付き、
    // YouTube のプレイヤーが Space を長押しとみなす (#1947)
    let context_compartments: ITfCompartmentMgr = context.cast().unwrap();
    assert!(set_compartment(&context_compartments, &GUID_COMPARTMENT_KEYBOARD_DISABLED, client, 1));
    let disabled_space = takes_key(checks, u32::from(VK_SPACE.0));
    checks.check(!disabled_space, "Space goes to a document without IME even when configured as a shortcut");
    let requests_before = f().event_requests;
    let ate = service.key_down(&context, u32::from(VK_SPACE.0));
    checks
        .check(!ate && f().event_requests == requests_before, "the actual Space key reaches a document without IME without a request to Meltype.exe");
    assert!(set_compartment(&context_compartments, &GUID_COMPARTMENT_KEYBOARD_DISABLED, client, 0));
    let enabled_space = takes_key(checks, u32::from(VK_SPACE.0));
    checks.check(enabled_space, "ordinary input captures Space again after IME is enabled");
    let _ = unsafe { document.Pop(TF_POPF_ALL) };
}
