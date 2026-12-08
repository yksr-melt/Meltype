// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! 手順の部品。

use super::*;

pub(crate) type Action = Box<dyn FnOnce(u32) -> Result<()>>;

#[implement(ITfEditSession)]
pub(crate) struct Session(pub(crate) Local<RefCell<Option<Action>>>);

impl ITfEditSession_Impl for Session_Impl {
    fn DoEditSession(&self, cookie: u32) -> Result<()> {
        let action = self.0.0.borrow_mut().take();
        action.map_or(Ok(()), |action| action(cookie))
    }
}

/// 同期の読み書きの編集セッション (アプリの編集の代わり)
pub(crate) fn edit(context: &ITfContext, client: u32, action: impl FnOnce(u32) -> Result<()> + 'static) -> Result<()> {
    let session: ITfEditSession = Session(Local(RefCell::new(Some(Box::new(action))))).into();
    unsafe { context.RequestEditSession(client, &session, TF_ES_SYNC | TF_ES_READWRITE)?.ok() }
}

pub(crate) fn select(context: &ITfContext, cookie: u32, range: &ITfRange) -> Result<()> {
    let selection =
        [TF_SELECTION { range: ManuallyDrop::new(Some(range.clone())), style: TF_SELECTIONSTYLE { ase: TF_AE_NONE, fInterimChar: false.into() } }];
    let result = unsafe { context.SetSelection(cookie, &selection) };
    let [selection] = selection;
    drop(ManuallyDrop::into_inner(selection.range));
    result
}

/// 入力欄の文字をすべて text にし、キャレットを末尾に置く
pub(crate) fn replace_all(context: &ITfContext, client: u32, text: &str) -> Result<()> {
    let context2 = context.clone();
    let text: Vec<u16> = text.encode_utf16().collect();
    edit(context, client, move |cookie| unsafe {
        let range = context2.GetStart(cookie)?;
        let end = context2.GetEnd(cookie)?;
        range.ShiftEndToRange(cookie, &end, TF_ANCHOR_END)?;
        range.SetText(cookie, 0, &text)?;
        range.Collapse(cookie, TF_ANCHOR_END)?;
        select(&context2, cookie, &range)
    })
}

pub(crate) unsafe extern "system" fn default_proc(window: HWND, message: u32, wparam: WPARAM, lparam: LPARAM) -> windows::Win32::Foundation::LRESULT {
    unsafe { DefWindowProcW(window, message, wparam, lparam) }
}

pub(crate) fn pump() {
    let mut message = MSG::default();
    while unsafe { PeekMessageW(&mut message, None, 0, 0, PM_REMOVE) }.as_bool() {
        unsafe {
            let _ = TranslateMessage(&message);
            DispatchMessageW(&message);
        }
    }
}

pub(crate) struct Checks(pub(crate) usize);

impl Checks {
    pub(crate) fn check(&mut self, condition: bool, name: &str) {
        println!("{} {name}", if condition { "PASS" } else { "FAIL" });
        if !condition {
            self.0 += 1;
        }
    }
}

/// 入力モードのボタン (タスクバーの「あ / A」)
pub(crate) fn mode_button(manager: &ITfThreadMgr) -> ITfLangBarItemButton {
    unsafe { manager.cast::<ITfLangBarItemMgr>().unwrap().GetItem(&GUID_LBI_INPUTMODE).unwrap().cast().unwrap() }
}

pub(crate) fn japanese(manager: &ITfThreadMgr) -> bool {
    unsafe { mode_button(manager).GetText() }.is_ok_and(|t| t == "あ")
}

pub(crate) fn set_compartment(compartments: &ITfCompartmentMgr, guid: &GUID, client: u32, value: i32) -> bool {
    unsafe { compartments.GetCompartment(guid).and_then(|c| c.SetValue(client, &VARIANT::from(value))) }.is_ok()
}

/// impl のシンク (TSF の代わりに直接呼ぶ)
pub(crate) struct Service {
    pub(crate) processor: ITfTextInputProcessorEx,
    pub(crate) keys: ITfKeyEventSink,
    pub(crate) documents: ITfThreadMgrEventSink,
    pub(crate) thread: ITfThreadFocusSink,
}

impl Service {
    pub(crate) fn create() -> Service {
        let mut raw = std::ptr::null_mut();
        let hr = unsafe { meltype_tip::MeltypeTipCreate(HWND::default(), &mut raw) };
        assert!(hr.is_ok(), "MeltypeTipCreate");
        let processor = unsafe { ITfTextInputProcessorEx::from_raw(raw) };
        Service { keys: processor.cast().unwrap(), documents: processor.cast().unwrap(), thread: processor.cast().unwrap(), processor }
    }

    pub(crate) fn key_down(&self, context: &ITfContext, vk: u32) -> bool {
        unsafe { self.keys.OnKeyDown(context, WPARAM(vk as usize), LPARAM(1)) }.is_ok_and(|e| e.as_bool())
    }

    pub(crate) fn test_key_down(&self, context: &ITfContext, vk: u32, lparam: isize) -> Option<bool> {
        unsafe { self.keys.OnTestKeyDown(context, WPARAM(vk as usize), LPARAM(lparam)) }.ok().map(|e| e.as_bool())
    }

    pub(crate) fn focus(&self, focus: Option<&ITfDocumentMgr>, previous: Option<&ITfDocumentMgr>) {
        let _ = unsafe { self.documents.OnSetFocus(focus, previous) };
    }

    pub(crate) fn key_focus(&self, foreground: bool) {
        let _ = unsafe { self.keys.OnSetFocus(foreground) };
    }

    pub(crate) fn kill_thread_focus(&self) {
        let _ = unsafe { self.thread.OnKillThreadFocus() };
    }

    pub(crate) fn set_thread_focus(&self) {
        let _ = unsafe { self.thread.OnSetThreadFocus() };
    }
}

pub(crate) fn create_document(manager: &ITfThreadMgr, client: u32, store: &ITextStoreACP) -> (ITfDocumentMgr, ITfContext) {
    unsafe {
        let document = manager.CreateDocumentMgr().unwrap();
        let mut context = None;
        let mut cookie = 0;
        document.CreateContext(client, 0, store, &mut context, &mut cookie).unwrap();
        let context = context.unwrap();
        document.Push(&context).unwrap();
        (document, context)
    }
}

pub(crate) fn window(
    class: PCWSTR,
    style: windows::Win32::UI::WindowsAndMessaging::WINDOW_STYLE,
    parent: Option<HWND>,
    rect: (i32, i32, i32, i32),
) -> HWND {
    let instance = unsafe { GetModuleHandleW(None) }.unwrap();
    unsafe {
        CreateWindowExW(
            if parent.is_none() { WS_EX_TOPMOST } else { WINDOW_EX_STYLE(0) },
            class,
            w!("Meltype IME input event test"),
            style,
            rect.0,
            rect.1,
            rect.2,
            rect.3,
            parent,
            None,
            Some(instance.into()),
            None,
        )
    }
    .unwrap()
}
