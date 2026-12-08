// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! 実際の TSF のコンパートメント・入力欄・composition で、自動開閉・明示的な切り替え・キーの受け渡し・キャレットの通知・
//! 未確定入力のフォーカスの切り替えを確かめる。impl は MeltypeTipCreate で作り、シンクを TSF と同じ順番で呼ぶ。
//! Meltype.exe の代わりに、このプロセスが同じ名前のパイプのサーバーになる (impl とは本物のパイプとプロトコルでやり取りする。
//! 通常の Meltype・辞書・設定には接続しない)。タスクバーは、このプロセスに同じクラス名のウィンドウを作って再現する。
//! 前面に出せるデスクトップが要り、Meltype.exe が動いていると同じ名前のパイプを作れないので、CI では流さない:
//!   cargo test --test input_events -- --ignored --nocapture
#![cfg(windows)]

mod caret;
mod composition;
mod fake;
mod focus_manager;
mod keys;
mod store;
mod support;

use std::cell::RefCell;
use std::mem::ManuallyDrop;
use std::rc::Rc;
use std::sync::{Arc, Mutex};
use std::time::{Duration, Instant};

use serde_json::{Value, json};
use windows::Win32::Foundation::{
    E_FAIL, E_INVALIDARG, E_NOINTERFACE, E_NOTIMPL, ERROR_MORE_DATA, ERROR_PIPE_CONNECTED, HANDLE, HWND, LPARAM, POINT, RECT, S_OK, WPARAM,
};
use windows::Win32::Security::Authorization::ConvertSidToStringSidW;
use windows::Win32::Security::{GetTokenInformation, TOKEN_QUERY, TOKEN_USER, TokenUser};
use windows::Win32::Storage::FileSystem::{FILE_FLAG_FIRST_PIPE_INSTANCE, PIPE_ACCESS_DUPLEX, ReadFile, WriteFile};
use windows::Win32::System::Com::{CLSCTX_INPROC_SERVER, COINIT_APARTMENTTHREADED, CoCreateInstance, CoInitializeEx, FORMATETC, IDataObject};
use windows::Win32::System::LibraryLoader::GetModuleHandleW;
use windows::Win32::System::Pipes::{
    ConnectNamedPipe, CreateNamedPipeW, PIPE_READMODE_MESSAGE, PIPE_TYPE_MESSAGE, PIPE_UNLIMITED_INSTANCES, PIPE_WAIT,
};
use windows::Win32::System::Threading::{GetCurrentProcess, GetCurrentThreadId, OpenProcessToken};
use windows::Win32::System::Variant::VARIANT;
use windows::Win32::UI::Input::KeyboardAndMouse::{
    ACTIVATE_KEYBOARD_LAYOUT_FLAGS, GetKeyboardState, LoadKeyboardLayoutW, SetFocus as SetWindowFocus, SetKeyboardState, VK_ESCAPE, VK_NUMPAD5,
    VK_RETURN, VK_SPACE, VkKeyScanW,
};
use windows::Win32::UI::TextServices::*;
use windows::Win32::UI::WindowsAndMessaging::{
    CreateWindowExW, DefWindowProcW, DestroyWindow, DispatchMessageW, FindWindowExW, GetForegroundWindow, GetWindowRect, GetWindowThreadProcessId,
    HWND_MESSAGE, MSG, MsgWaitForMultipleObjects, PM_REMOVE, PeekMessageW, QS_ALLINPUT, RegisterClassW, SendMessageW, SetForegroundWindow,
    TranslateMessage, WINDOW_EX_STYLE, WM_APP, WNDCLASSW, WS_BORDER, WS_CHILD, WS_EX_TOPMOST, WS_OVERLAPPEDWINDOW, WS_POPUP, WS_VISIBLE,
};
use windows::core::{BOOL, GUID, HRESULT, IUnknown, Interface, PCWSTR, PWSTR, Ref, Result, implement, w};

/// テストのスレッドでだけ使う値 (#[implement] は Send + Sync を求める。TSF のオブジェクトは、作ったスレッドでだけ呼ばれる)
struct Local<T>(T);
unsafe impl<T> Send for Local<T> {}
unsafe impl<T> Sync for Local<T> {}

use caret::*;
use composition::*;
use fake::*;
use focus_manager::*;
use keys::*;
use store::*;
use support::*;

/// 場面に共通のもの
pub(crate) struct Env {
    pub(crate) fake: Shared,
    pub(crate) manager: ITfThreadMgr,
    pub(crate) client: u32,
    /// 打鍵とフォーカスの確認に使うテキストサービス (TSF には FocusManager を渡す)
    pub(crate) service: Service,
    /// FocusManager の GetFocus を「文書なし」にする
    pub(crate) no_document: Rc<std::cell::Cell<bool>>,
    pub(crate) top: HWND,
    pub(crate) normal: HWND,
}

#[test]
#[ignore = "前面に出せるデスクトップが要り、Meltype.exe を止めておく"]
fn input_events() {
    unsafe { CoInitializeEx(None, COINIT_APARTMENTTHREADED) }.ok().unwrap();
    let name = pipe_name();
    let Some(first) = create_pipe(&name, true) else {
        println!("SKIP: Meltype.exe が動いているので、同じ名前のパイプを作れません");
        return;
    };
    let fake: Shared = Arc::new(Mutex::new(Fake { handles_input: true, ..Fake::default() }));
    serve(name, first, fake.clone());
    let f = || fake.lock().unwrap();

    let top = window(w!("STATIC"), WS_OVERLAPPEDWINDOW | WS_VISIBLE, None, (100, 100, 420, 180));
    let normal = window(w!("EDIT"), WS_CHILD | WS_VISIBLE | WS_BORDER, Some(top), (20, 20, 360, 30));
    let password = window(
        w!("EDIT"),
        WS_CHILD | WS_VISIBLE | WS_BORDER | windows::Win32::UI::WindowsAndMessaging::WINDOW_STYLE(0x20),
        Some(top),
        (20, 70, 360, 30),
    );
    unsafe {
        let _ = SetForegroundWindow(top);
        let _ = SetWindowFocus(Some(normal));
    }
    pump();
    if unsafe { GetForegroundWindow() } != top {
        println!("SKIP: テストのウィンドウを前面に出せません");
        return;
    }
    let mut checks = Checks(0);

    let manager: ITfThreadMgr = unsafe { CoCreateInstance(&CLSID_TF_ThreadMgr, None, CLSCTX_INPROC_SERVER) }.unwrap();
    let client = unsafe { manager.Activate() }.unwrap();
    let compartments: ITfCompartmentMgr = manager.cast().unwrap();
    let no_document = Rc::new(std::cell::Cell::new(false));
    let focus_manager: ITfThreadMgr = FocusManager(Local((manager.clone(), no_document.clone()))).into();
    let service = Service::create();
    // テストのウィンドウを作った時点で、このスレッドの TSF は PC にインストールしてある IME (Meltype IME も) を読み込んでいる。
    // Meltype IME は同じ名前のパイプ (このテスト) につなぎ、入力モードのボタンもテストの impl と同じ CLSID・GUID で出す
    // (同じボタンがあると、テストの impl のボタンは足されない) ので、このスレッドだけ英語 (US) のキーボードに切り替えて外す
    let us = unsafe { LoadKeyboardLayoutW(w!("00000409"), ACTIVATE_KEYBOARD_LAYOUT_FLAGS(0)) }.unwrap();
    let profiles: ITfInputProcessorProfileMgr = unsafe { CoCreateInstance(&CLSID_TF_InputProcessorProfiles, None, CLSCTX_INPROC_SERVER) }.unwrap();
    unsafe {
        profiles.ActivateProfile(TF_PROFILETYPE_KEYBOARDLAYOUT, 0x0409, &GUID::zeroed(), &GUID::zeroed(), us, TF_IPPMF_DONTCARECURRENTINPUTLANGUAGE)
    }
    .unwrap();
    unsafe { service.processor.ActivateEx(&focus_manager, client, 0) }.unwrap();
    let button = mode_button(&manager);

    // ---- 自動開閉 ----
    let automatic = |checks: &mut Checks, open: bool| {
        set_compartment(&compartments, &GUID_COMPARTMENT_KEYBOARD_OPENCLOSE, client, i32::from(open));
        pump();
        checks.check(japanese(&button) == open, "automatic change reaches the real OnChange callback and Meltype.exe");
    };
    automatic(&mut checks, false);
    automatic(&mut checks, true);
    checks.check(f().toggle_requests == 0, "application-driven close/open is not sent as an explicit toggle");
    unsafe {
        let _ = SetWindowFocus(Some(password));
    }
    automatic(&mut checks, false);
    checks.check(f().toggle_requests == 0, "password-field entry and automatic close are not explicit toggles");
    unsafe {
        let _ = SetWindowFocus(Some(normal));
    }
    automatic(&mut checks, true);
    checks.check(f().toggle_requests == 0, "password-field exit and automatic open are not explicit toggles");

    let env = Env { fake: fake.clone(), manager: manager.clone(), client, service, no_document, top, normal };
    let (document, context) = composition_and_focus(&env, &mut checks);
    key_passing(&env, &mut checks, &context);
    let Env { service, .. } = env;

    // ---- 明示的な切り替え (タスクバーのボタン) ----
    // 入力欄にフォーカスがあるときだけ Meltype.exe に送る (無ければ IME の開閉だけを切り替える) ので、文書を外す前に押す
    for i in 1..=5 {
        let was = japanese(&button);
        let _ = unsafe { button.OnClick(TF_LBI_CLK_LEFT, POINT::default(), &RECT::default()) };
        pump();
        checks.check(japanese(&button) != was, "explicit toggle changes the input mode");
        checks.check(f().toggle_requests == i, "each explicit toggle is sent once (Meltype.exe shows the indicator)");
    }
    let _ = unsafe { document.Pop(TF_POPF_ALL) };
    unsafe { service.processor.Deactivate() }.unwrap();

    // ---- キャレットの通知 ----
    // 先のテストで通したキーを持ち込まないよう、別のテキストサービスで通知を確かめる
    let (caret_store, caret_com) = new_store(normal);
    caret_store.borrow_mut().text = "i".encode_utf16().collect();
    move_caret(&caret_store, 1);
    let (caret_document, caret_context) = create_document(&manager, client, &caret_com);
    let caret_compartments: ITfCompartmentMgr = caret_context.cast().unwrap();
    for guid in [GUID_COMPARTMENT_KEYBOARD_DISABLED, GUID_COMPARTMENT_EMPTYCONTEXT] {
        assert!(set_compartment(&caret_compartments, &guid, client, 0));
    }
    let caret_service = Service::create();
    f().smooth_caret = true;
    unsafe {
        caret_service.processor.ActivateEx(&manager, client, 0).unwrap();
        manager.SetFocus(&caret_document).unwrap();
    }
    check_caret_notifications(&caret_context, client, &caret_service, &caret_store, &fake, &mut checks);
    unsafe { caret_service.processor.Deactivate() }.unwrap();
    let _ = unsafe { caret_document.Pop(TF_POPF_ALL) };
    let _ = unsafe { manager.Deactivate() };
    let _ = unsafe { DestroyWindow(top) };
    assert_eq!(checks.0, 0, "{} 件の確認が通りませんでした", checks.0);
}
