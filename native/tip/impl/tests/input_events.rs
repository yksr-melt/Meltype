// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! 実際の TSF のコンパートメント・入力欄・composition で、自動開閉・明示的な切り替え・キーの受け渡し・キャレットの通知・
//! 未確定入力のフォーカスの切り替えを確かめる。impl は MeltypeTipCreate で作り、シンクを TSF と同じ順番で呼ぶ。
//! Meltype.exe の代わりに、このプロセスが同じ名前のパイプのサーバーになる (impl とは本物のパイプとプロトコルでやり取りする。
//! 通常の Meltype・辞書・設定には接続しない)。タスクバーは、このプロセスに同じクラス名のウィンドウを作って再現する。
//! 前面に出せるデスクトップが要り、Meltype.exe が動いていると同じ名前のパイプを作れないので、CI では流さない:
//!   cargo test --test input_events -- --ignored --nocapture
#![cfg(windows)]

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
    GetKeyboardState, SetFocus as SetWindowFocus, SetKeyboardState, VK_ESCAPE, VK_NUMPAD5, VK_RETURN, VK_SPACE, VkKeyScanW,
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

// ---- Meltype.exe の代わり ----

/// 偽の Meltype.exe が受け取った出来事と、返す応答の決め方
#[derive(Default)]
struct Fake {
    toggle_requests: usize,
    /// Meltype.exe が受け持つか (一時停止していないか)
    handles_input: bool,
    revision: i64,
    caret_events: Vec<Value>,
    smooth_caret: bool,
    immediate_caret: Value,
    deferred_caret: Value,
    composing_test: bool,
    pending_text: String,
    committed_text: Vec<String>,
    composing_keys: Vec<bool>,
    /// 空でなければ、CommitRequested は表示中の文字ではなくこの文字を確定する (変換すると表示と確定が変わる場合)
    commit_result: String,
    app_commits: usize,
    /// CommitRequested が欄の事実を送ったか
    commit_fields: Vec<bool>,
    event_requests: usize,
}

type Shared = Arc<Mutex<Fake>>;

/// 開閉の事実をそのまま返し、toggle なら開閉を入れ替えて、入力モードの表示を求める
fn respond(fake: &Shared, request: &str) -> String {
    let Ok(message) = serde_json::from_str::<Value>(request) else { return "{}".into() };
    if message.get("wait").is_some() || message.get("openSettings").is_some() {
        return "{}".into();
    }
    let mut fake = fake.lock().unwrap();
    fake.event_requests += 1;
    let event = &message["event"];
    let kind = event["type"].as_str().unwrap_or_default();
    let vk = event["key"]["vk"].as_i64().unwrap_or(0);
    let mut commits = json!([]);
    let mut view = Value::Null;
    if fake.composing_test {
        if kind == "KeyPressed" && vk != 0xF3 {
            fake.composing_keys.push(event["field"]["composing"].as_bool().unwrap_or(false));
            if let Some(ch) = event["key"]["ch"].as_u64().and_then(|c| char::from_u32(c as u32)) {
                fake.pending_text.push(ch);
            }
        } else if kind == "CommitRequested" {
            let text = if fake.commit_result.is_empty() { fake.pending_text.clone() } else { fake.commit_result.clone() };
            fake.committed_text.push(text.clone());
            fake.commit_fields.push(!event["field"].is_null());
            commits = json!([{"text": text, "removeBefore": null, "currentWord": null, "moveCaretBack": 0, "insertByPaste": false}]);
            fake.pending_text.clear();
        } else if kind == "CommittedByApp" {
            fake.app_commits += 1;
            fake.pending_text.clear();
        }
        if !fake.pending_text.is_empty() {
            view = json!({"text": fake.pending_text, "converting": false, "clauses": [], "selectedClause": -1, "caretBack": 0, "hint": "",
                "spellingSuggestion": null, "typedKeys": null, "candidates": null});
        }
    }
    let toggle = kind == "ModeToggleRequested" || (kind == "KeyPressed" && vk == 0xF3);
    if toggle {
        fake.toggle_requests += 1;
    }
    if kind == "CaretMoved" {
        fake.caret_events.push(event["caret"].clone());
        fake.immediate_caret = message["caret"].clone();
    } else if event.is_null() {
        fake.deferred_caret = message["caret"].clone();
    }
    let open = event["imeOpen"].as_bool().unwrap_or(false) != toggle;
    fake.revision += 1;
    // l の打鍵は、アプリの編集からキャレットの通知を送るテストのためにアプリへ通す
    json!({
        "version": 1,
        "state": {"handlesInput": fake.handles_input, "imeOpen": open, "languageMode": if open { "Japanese" } else { "Alphanumeric" },
            "modeIndicatorMs": if toggle { 1200 } else { 0 },
            "capture": {"printableAscii": true, "printableAsciiExcept": "l", "kanaKeys": [], "shortcuts": [{"vk": 32, "modifiers": 0}],
                "ctrlKeysWhileComposing": [], "keyReleases": false, "altKeys": false},
            "revision": fake.revision},
        "result": {"consumed": true, "commits": commits, "view": view},
        "smoothCaret": fake.smooth_caret,
    })
    .to_string()
}

fn pipe_name() -> String {
    unsafe {
        let mut token = HANDLE::default();
        OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &mut token).unwrap();
        let mut size = 0u32;
        let _ = GetTokenInformation(token, TokenUser, None, 0, &mut size);
        let mut buffer = vec![0u64; (size as usize).div_ceil(8)];
        GetTokenInformation(token, TokenUser, Some(buffer.as_mut_ptr().cast()), size, &mut size).unwrap();
        let mut sid = PWSTR::null();
        ConvertSidToStringSidW((*(buffer.as_ptr() as *const TOKEN_USER)).User.Sid, &mut sid).unwrap();
        format!(r"\\.\pipe\Meltype.Tip.{}", sid.to_string().unwrap())
    }
}

fn create_pipe(name: &str, first: bool) -> Option<HANDLE> {
    let open = if first { PIPE_ACCESS_DUPLEX | FILE_FLAG_FIRST_PIPE_INSTANCE } else { PIPE_ACCESS_DUPLEX };
    let name = windows::core::HSTRING::from(name);
    let pipe = unsafe {
        CreateNamedPipeW(&name, open, PIPE_TYPE_MESSAGE | PIPE_READMODE_MESSAGE | PIPE_WAIT, PIPE_UNLIMITED_INSTANCES, 1 << 20, 1 << 20, 0, None)
    };
    (!pipe.is_invalid()).then_some(pipe)
}

/// つながりごとにスレッドを立て、1 メッセージずつ応答する。impl は入力・キャレット・背景の変換の待ち合わせで 3 本までつなぐ
fn serve(name: String, first: HANDLE, fake: Shared) {
    let first = Local(first);
    std::thread::spawn(move || {
        let mut pipe = first;
        loop {
            let connected = unsafe { ConnectNamedPipe(pipe.0, None) };
            if connected.is_err() && connected.as_ref().err().map(|e| e.code()) != Some(ERROR_PIPE_CONNECTED.to_hresult()) {
                return;
            }
            let fake = fake.clone();
            let connection = pipe;
            std::thread::spawn(move || {
                let connection = connection;
                loop {
                    let mut request = Vec::new();
                    let mut buffer = vec![0u8; 64 * 1024];
                    loop {
                        let mut read = 0u32;
                        let result = unsafe { ReadFile(connection.0, Some(&mut buffer), Some(&mut read), None) };
                        request.extend_from_slice(&buffer[..read as usize]);
                        match result {
                            Ok(()) => break,
                            Err(e) if e.code() == ERROR_MORE_DATA.to_hresult() => continue,
                            Err(_) => return,
                        }
                    }
                    let response = respond(&fake, &String::from_utf8_lossy(&request));
                    if unsafe { WriteFile(connection.0, Some(response.as_bytes()), None, None) }.is_err() {
                        return;
                    }
                }
            });
            let Some(next) = create_pipe(&name, false) else { return };
            pipe = Local(next);
        }
    });
}

// ---- アプリの入力欄 ----

/// 文字・選択位置・編集ロックをアプリの側で持つ。実際の TSF が範囲と composition を管理する
struct Store {
    window: HWND,
    text: Vec<u16>,
    selection: TS_SELECTION_ACP,
    sink: Option<ITextStoreACPSink>,
    pending_lock: u32,
    block_writes: bool,
    block_reads: bool,
    fail_selection: bool,
    empty_selection: bool,
    caret_rect: Option<RECT>,
}

type StoreRef = Rc<RefCell<Store>>;

#[implement(ITextStoreACP)]
struct TextStore(Local<StoreRef>);

fn new_store(window: HWND) -> (StoreRef, ITextStoreACP) {
    let state = Rc::new(RefCell::new(Store {
        window,
        text: Vec::new(),
        selection: TS_SELECTION_ACP::default(),
        sink: None,
        pending_lock: 0,
        block_writes: false,
        block_reads: false,
        fail_selection: false,
        empty_selection: false,
        caret_rect: None,
    }));
    (state.clone(), TextStore(Local(state)).into())
}

fn text_of(store: &StoreRef) -> String {
    String::from_utf16_lossy(&store.borrow().text)
}

fn move_caret(store: &StoreRef, position: i32) {
    let sink = {
        let mut s = store.borrow_mut();
        s.selection =
            TS_SELECTION_ACP { acpStart: position, acpEnd: position, style: TS_SELECTIONSTYLE { ase: TS_AE_NONE, fInterimChar: false.into() } };
        s.sink.clone()
    };
    if let Some(sink) = sink {
        let _ = unsafe { sink.OnSelectionChange() };
    }
}

fn grant_pending_lock(store: &StoreRef) {
    let (flags, sink) = {
        let mut s = store.borrow_mut();
        (std::mem::take(&mut s.pending_lock), s.sink.clone())
    };
    if flags != 0
        && let Some(sink) = sink
    {
        let _ = unsafe { sink.OnLockGranted(TEXT_STORE_LOCK_FLAGS(flags)) };
    }
}

fn store_set_text(s: &mut Store, start: i32, end: i32, value: &[u16]) -> Result<TS_TEXTCHANGE> {
    if start < 0 || end < start || end as usize > s.text.len() {
        return Err(TS_E_INVALIDPOS.into());
    }
    s.text.splice(start as usize..end as usize, value.iter().copied());
    // 実際の入力欄と同じく、書き換えた範囲の後ろの選択位置は文字数の差だけずらす
    let delta = value.len() as i32 - (end - start);
    for anchor in [&mut s.selection.acpStart, &mut s.selection.acpEnd] {
        if *anchor > end || (*anchor == end && end > start) {
            *anchor += delta;
        }
    }
    Ok(TS_TEXTCHANGE { acpStart: start, acpOldEnd: end, acpNewEnd: start + value.len() as i32 })
}

impl ITextStoreACP_Impl for TextStore_Impl {
    fn AdviseSink(&self, riid: *const GUID, sink: Ref<IUnknown>, _: u32) -> Result<()> {
        if unsafe { *riid } != ITextStoreACPSink::IID {
            return Err(E_NOINTERFACE.into());
        }
        self.0.0.borrow_mut().sink = Some(sink.ok()?.cast()?);
        Ok(())
    }
    fn UnadviseSink(&self, _: Ref<IUnknown>) -> Result<()> {
        self.0.0.borrow_mut().sink = None;
        Ok(())
    }
    fn RequestLock(&self, flags: u32) -> Result<HRESULT> {
        let write = flags & TS_LF_READWRITE.0 == TS_LF_READWRITE.0;
        let sink = {
            let mut s = self.0.0.borrow_mut();
            let Some(sink) = s.sink.clone() else { return Err(windows::Win32::Foundation::E_UNEXPECTED.into()) };
            if (s.block_writes && write) || (s.block_reads && !write) {
                if flags & TS_LF_SYNC != 0 {
                    return Ok(TS_E_SYNCHRONOUS);
                }
                s.pending_lock = flags;
                return Ok(TS_S_ASYNC);
            }
            sink
        };
        Ok(match unsafe { sink.OnLockGranted(TEXT_STORE_LOCK_FLAGS(flags)) } {
            Ok(()) => S_OK,
            Err(e) => e.code(),
        })
    }
    fn GetStatus(&self) -> Result<TS_STATUS> {
        Ok(TS_STATUS { dwDynamicFlags: 0, dwStaticFlags: TS_SS_NOHIDDENTEXT })
    }
    fn QueryInsert(&self, start: i32, end: i32, _: u32, first: *mut i32, last: *mut i32) -> Result<()> {
        if start < 0 || end < start || end as usize > self.0.0.borrow().text.len() {
            return Err(TS_E_INVALIDPOS.into());
        }
        unsafe {
            *first = start;
            *last = end;
        }
        Ok(())
    }
    fn GetSelection(&self, _: u32, count: u32, selection: *mut TS_SELECTION_ACP, fetched: *mut u32) -> Result<()> {
        let s = self.0.0.borrow();
        if s.fail_selection {
            return Err(E_FAIL.into());
        }
        let n = u32::from(count != 0 && !s.empty_selection);
        unsafe {
            *fetched = n;
            if n != 0 {
                *selection = s.selection;
            }
        }
        Ok(())
    }
    fn SetSelection(&self, count: u32, selection: *const TS_SELECTION_ACP) -> Result<()> {
        if count != 1 {
            return Err(E_INVALIDARG.into());
        }
        self.0.0.borrow_mut().selection = unsafe { *selection };
        Ok(())
    }
    fn GetText(
        &self,
        start: i32,
        end: i32,
        buffer: PWSTR,
        capacity: u32,
        copied: *mut u32,
        runs: *mut TS_RUNINFO,
        run_capacity: u32,
        run_count: *mut u32,
        next: *mut i32,
    ) -> Result<()> {
        let s = self.0.0.borrow();
        let end = if end == -1 { s.text.len() as i32 } else { end };
        if start < 0 || end < start || end as usize > s.text.len() {
            return Err(TS_E_INVALIDPOS.into());
        }
        let length = ((end - start) as u32).min(capacity);
        unsafe {
            if !buffer.is_null() && length > 0 {
                std::ptr::copy_nonoverlapping(s.text.as_ptr().add(start as usize), buffer.0, length as usize);
            }
            *copied = length;
            *run_count = u32::from(run_capacity != 0 && end > start);
            if *run_count != 0 {
                *runs = TS_RUNINFO { uCount: if capacity != 0 { length } else { (end - start) as u32 }, r#type: TS_RT_PLAIN };
            }
            *next = start + if capacity != 0 { length as i32 } else { end - start };
        }
        Ok(())
    }
    fn SetText(&self, _: u32, start: i32, end: i32, text: &PCWSTR, length: u32) -> Result<TS_TEXTCHANGE> {
        let value = unsafe { std::slice::from_raw_parts(text.0, length as usize) }.to_vec();
        store_set_text(&mut self.0.0.borrow_mut(), start, end, &value)
    }
    fn GetFormattedText(&self, _: i32, _: i32) -> Result<IDataObject> {
        Err(E_NOTIMPL.into())
    }
    fn GetEmbedded(&self, _: i32, _: *const GUID, _: *const GUID) -> Result<IUnknown> {
        Err(E_NOTIMPL.into())
    }
    fn QueryInsertEmbedded(&self, _: *const GUID, _: *const FORMATETC) -> Result<BOOL> {
        Ok(false.into())
    }
    fn InsertEmbedded(&self, _: u32, _: i32, _: i32, _: Ref<IDataObject>) -> Result<TS_TEXTCHANGE> {
        Err(E_NOTIMPL.into())
    }
    fn InsertTextAtSelection(
        &self,
        flags: u32,
        text: &PCWSTR,
        length: u32,
        start: *mut i32,
        end: *mut i32,
        change: *mut TS_TEXTCHANGE,
    ) -> Result<()> {
        let mut s = self.0.0.borrow_mut();
        let (first, last) = (s.selection.acpStart, s.selection.acpEnd);
        unsafe {
            if !start.is_null() {
                *start = first;
            }
            if !end.is_null() {
                *end = last;
            }
        }
        if flags & TS_IAS_QUERYONLY != 0 {
            return Ok(());
        }
        let value = unsafe { std::slice::from_raw_parts(text.0, length as usize) }.to_vec();
        let changed = store_set_text(&mut s, first, last, &value)?;
        unsafe {
            if !change.is_null() {
                *change = changed;
            }
            if !end.is_null() {
                *end = changed.acpNewEnd;
            }
        }
        s.selection = TS_SELECTION_ACP { acpStart: changed.acpNewEnd, acpEnd: changed.acpNewEnd, style: TS_SELECTIONSTYLE::default() };
        Ok(())
    }
    fn InsertEmbeddedAtSelection(&self, _: u32, _: Ref<IDataObject>, _: *mut i32, _: *mut i32, _: *mut TS_TEXTCHANGE) -> Result<()> {
        Err(E_NOTIMPL.into())
    }
    fn RequestSupportedAttrs(&self, _: u32, _: u32, _: *const GUID) -> Result<()> {
        Ok(())
    }
    fn RequestAttrsAtPosition(&self, _: i32, _: u32, _: *const GUID, _: u32) -> Result<()> {
        Ok(())
    }
    fn RequestAttrsTransitioningAtPosition(&self, _: i32, _: u32, _: *const GUID, _: u32) -> Result<()> {
        Ok(())
    }
    fn FindNextAttrTransition(
        &self,
        _: i32,
        halt: i32,
        _: u32,
        _: *const GUID,
        _: u32,
        next: *mut i32,
        found: *mut BOOL,
        offset: *mut i32,
    ) -> Result<()> {
        unsafe {
            *next = halt;
            *found = false.into();
            *offset = 0;
        }
        Ok(())
    }
    fn RetrieveRequestedAttrs(&self, _: u32, _: *mut TS_ATTRVAL, fetched: *mut u32) -> Result<()> {
        unsafe { *fetched = 0 };
        Ok(())
    }
    fn GetEndACP(&self) -> Result<i32> {
        Ok(self.0.0.borrow().text.len() as i32)
    }
    fn GetActiveView(&self) -> Result<u32> {
        Ok(1)
    }
    fn GetACPFromPoint(&self, _: u32, _: *const POINT, _: u32) -> Result<i32> {
        Err(E_NOTIMPL.into())
    }
    fn GetTextExt(&self, _: u32, _: i32, _: i32, rect: *mut RECT, clipped: *mut BOOL) -> Result<()> {
        let s = self.0.0.borrow();
        unsafe {
            match s.caret_rect {
                Some(caret) => *rect = caret,
                None => GetWindowRect(s.window, rect)?,
            }
            *clipped = false.into();
        }
        Ok(())
    }
    fn GetScreenExt(&self, _: u32) -> Result<RECT> {
        let mut rect = RECT::default();
        unsafe { GetWindowRect(self.0.0.borrow().window, &mut rect)? };
        Ok(rect)
    }
    fn GetWnd(&self, _: u32) -> Result<HWND> {
        Ok(self.0.0.borrow().window)
    }
}

// ---- 文書なしの通知 ----

/// 文書なしの通知は SetFocus(null) では作れないので、impl に渡す ITfThreadMgr の GetFocus の結果だけを固定する。
/// ほかは実際の manager に任せる (impl が使うインターフェースを転送する)
#[implement(ITfThreadMgr, ITfSource, ITfKeystrokeMgr, ITfCompartmentMgr, ITfLangBarItemMgr, ITfUIElementMgr)]
struct FocusManager(Local<(ITfThreadMgr, Rc<std::cell::Cell<bool>>)>);

impl FocusManager_Impl {
    fn real(&self) -> &ITfThreadMgr {
        &self.0.0.0
    }
    fn cast<T: Interface>(&self) -> T {
        self.real().cast().unwrap()
    }
}

impl ITfThreadMgr_Impl for FocusManager_Impl {
    fn Activate(&self) -> Result<u32> {
        unsafe { self.real().Activate() }
    }
    fn Deactivate(&self) -> Result<()> {
        unsafe { self.real().Deactivate() }
    }
    fn CreateDocumentMgr(&self) -> Result<ITfDocumentMgr> {
        unsafe { self.real().CreateDocumentMgr() }
    }
    fn EnumDocumentMgrs(&self) -> Result<IEnumTfDocumentMgrs> {
        unsafe { self.real().EnumDocumentMgrs() }
    }
    fn GetFocus(&self) -> Result<ITfDocumentMgr> {
        if self.0.0.1.get() {
            return Err(E_FAIL.into());
        }
        unsafe { self.real().GetFocus() }
    }
    fn SetFocus(&self, document: Ref<ITfDocumentMgr>) -> Result<()> {
        unsafe { self.real().SetFocus(document.as_ref()) }
    }
    fn AssociateFocus(&self, window: HWND, document: Ref<ITfDocumentMgr>) -> Result<ITfDocumentMgr> {
        unsafe { self.real().AssociateFocus(window, document.as_ref()) }
    }
    fn IsThreadFocus(&self) -> Result<BOOL> {
        unsafe { self.real().IsThreadFocus() }
    }
    fn GetFunctionProvider(&self, clsid: *const GUID) -> Result<ITfFunctionProvider> {
        unsafe { self.real().GetFunctionProvider(clsid) }
    }
    fn EnumFunctionProviders(&self) -> Result<IEnumTfFunctionProviders> {
        unsafe { self.real().EnumFunctionProviders() }
    }
    fn GetGlobalCompartment(&self) -> Result<ITfCompartmentMgr> {
        unsafe { self.real().GetGlobalCompartment() }
    }
}

impl ITfSource_Impl for FocusManager_Impl {
    fn AdviseSink(&self, riid: *const GUID, sink: Ref<IUnknown>) -> Result<u32> {
        unsafe { self.cast::<ITfSource>().AdviseSink(riid, sink.as_ref()) }
    }
    fn UnadviseSink(&self, cookie: u32) -> Result<()> {
        unsafe { self.cast::<ITfSource>().UnadviseSink(cookie) }
    }
}

impl ITfKeystrokeMgr_Impl for FocusManager_Impl {
    fn AdviseKeyEventSink(&self, client: u32, sink: Ref<ITfKeyEventSink>, foreground: BOOL) -> Result<()> {
        unsafe { self.cast::<ITfKeystrokeMgr>().AdviseKeyEventSink(client, sink.as_ref(), foreground.as_bool()) }
    }
    fn UnadviseKeyEventSink(&self, client: u32) -> Result<()> {
        unsafe { self.cast::<ITfKeystrokeMgr>().UnadviseKeyEventSink(client) }
    }
    fn GetForeground(&self) -> Result<GUID> {
        unsafe { self.cast::<ITfKeystrokeMgr>().GetForeground() }
    }
    fn TestKeyDown(&self, wparam: WPARAM, lparam: LPARAM) -> Result<BOOL> {
        unsafe { self.cast::<ITfKeystrokeMgr>().TestKeyDown(wparam, lparam) }
    }
    fn TestKeyUp(&self, wparam: WPARAM, lparam: LPARAM) -> Result<BOOL> {
        unsafe { self.cast::<ITfKeystrokeMgr>().TestKeyUp(wparam, lparam) }
    }
    fn KeyDown(&self, wparam: WPARAM, lparam: LPARAM) -> Result<BOOL> {
        unsafe { self.cast::<ITfKeystrokeMgr>().KeyDown(wparam, lparam) }
    }
    fn KeyUp(&self, wparam: WPARAM, lparam: LPARAM) -> Result<BOOL> {
        unsafe { self.cast::<ITfKeystrokeMgr>().KeyUp(wparam, lparam) }
    }
    fn GetPreservedKey(&self, context: Ref<ITfContext>, key: *const TF_PRESERVEDKEY) -> Result<GUID> {
        unsafe { self.cast::<ITfKeystrokeMgr>().GetPreservedKey(context.as_ref(), key) }
    }
    fn IsPreservedKey(&self, guid: *const GUID, key: *const TF_PRESERVEDKEY) -> Result<BOOL> {
        unsafe { self.cast::<ITfKeystrokeMgr>().IsPreservedKey(guid, key) }
    }
    fn PreserveKey(&self, client: u32, guid: *const GUID, key: *const TF_PRESERVEDKEY, description: &PCWSTR, length: u32) -> Result<()> {
        let description = if length == 0 { &[][..] } else { unsafe { std::slice::from_raw_parts(description.0, length as usize) } };
        unsafe { self.cast::<ITfKeystrokeMgr>().PreserveKey(client, guid, key, description) }
    }
    fn UnpreserveKey(&self, guid: *const GUID, key: *const TF_PRESERVEDKEY) -> Result<()> {
        unsafe { self.cast::<ITfKeystrokeMgr>().UnpreserveKey(guid, key) }
    }
    fn SetPreservedKeyDescription(&self, guid: *const GUID, description: &PCWSTR, length: u32) -> Result<()> {
        let description = if length == 0 { &[][..] } else { unsafe { std::slice::from_raw_parts(description.0, length as usize) } };
        unsafe { self.cast::<ITfKeystrokeMgr>().SetPreservedKeyDescription(guid, description) }
    }
    fn GetPreservedKeyDescription(&self, guid: *const GUID) -> Result<windows::core::BSTR> {
        unsafe { self.cast::<ITfKeystrokeMgr>().GetPreservedKeyDescription(guid) }
    }
    fn SimulatePreservedKey(&self, context: Ref<ITfContext>, guid: *const GUID) -> Result<BOOL> {
        unsafe { self.cast::<ITfKeystrokeMgr>().SimulatePreservedKey(context.as_ref(), guid) }
    }
}

impl ITfCompartmentMgr_Impl for FocusManager_Impl {
    fn GetCompartment(&self, guid: *const GUID) -> Result<ITfCompartment> {
        unsafe { self.cast::<ITfCompartmentMgr>().GetCompartment(guid) }
    }
    fn ClearCompartment(&self, client: u32, guid: *const GUID) -> Result<()> {
        unsafe { self.cast::<ITfCompartmentMgr>().ClearCompartment(client, guid) }
    }
    fn EnumCompartments(&self) -> Result<windows::Win32::System::Com::IEnumGUID> {
        unsafe { self.cast::<ITfCompartmentMgr>().EnumCompartments() }
    }
}

impl ITfLangBarItemMgr_Impl for FocusManager_Impl {
    fn EnumItems(&self) -> Result<IEnumTfLangBarItems> {
        unsafe { self.cast::<ITfLangBarItemMgr>().EnumItems() }
    }
    fn GetItem(&self, guid: *const GUID) -> Result<ITfLangBarItem> {
        unsafe { self.cast::<ITfLangBarItemMgr>().GetItem(guid) }
    }
    fn AddItem(&self, item: Ref<ITfLangBarItem>) -> Result<()> {
        unsafe { self.cast::<ITfLangBarItemMgr>().AddItem(item.as_ref()) }
    }
    fn RemoveItem(&self, item: Ref<ITfLangBarItem>) -> Result<()> {
        unsafe { self.cast::<ITfLangBarItemMgr>().RemoveItem(item.as_ref()) }
    }
    fn AdviseItemSink(&self, sink: Ref<ITfLangBarItemSink>, cookie: *mut u32, guid: *const GUID) -> Result<()> {
        unsafe { self.cast::<ITfLangBarItemMgr>().AdviseItemSink(sink.as_ref(), cookie, guid) }
    }
    fn UnadviseItemSink(&self, cookie: u32) -> Result<()> {
        unsafe { self.cast::<ITfLangBarItemMgr>().UnadviseItemSink(cookie) }
    }
    fn GetItemFloatingRect(&self, thread: u32, guid: *const GUID) -> Result<RECT> {
        unsafe { self.cast::<ITfLangBarItemMgr>().GetItemFloatingRect(thread, guid) }
    }
    fn GetItemsStatus(&self, count: u32, guids: *const GUID, status: *mut u32) -> Result<()> {
        unsafe { self.cast::<ITfLangBarItemMgr>().GetItemsStatus(count, guids, status) }
    }
    fn GetItemNum(&self) -> Result<u32> {
        unsafe { self.cast::<ITfLangBarItemMgr>().GetItemNum() }
    }
    fn GetItems(&self, _: u32, _: windows_core::OutRef<ITfLangBarItem>, _: *mut TF_LANGBARITEMINFO, _: *mut u32, _: *mut u32) -> Result<()> {
        Err(E_NOTIMPL.into())
    }
    fn AdviseItemsSink(&self, count: u32, sinks: *const Option<ITfLangBarItemSink>, guids: *const GUID, cookies: *mut u32) -> Result<()> {
        unsafe { self.cast::<ITfLangBarItemMgr>().AdviseItemsSink(count, sinks, guids, cookies) }
    }
    fn UnadviseItemsSink(&self, count: u32, cookies: *const u32) -> Result<()> {
        let cookies = unsafe { std::slice::from_raw_parts(cookies, count as usize) };
        unsafe { self.cast::<ITfLangBarItemMgr>().UnadviseItemsSink(cookies) }
    }
}

impl ITfUIElementMgr_Impl for FocusManager_Impl {
    fn BeginUIElement(&self, element: Ref<ITfUIElement>, show: *mut BOOL, id: *mut u32) -> Result<()> {
        unsafe { self.cast::<ITfUIElementMgr>().BeginUIElement(element.as_ref(), show, id) }
    }
    fn UpdateUIElement(&self, id: u32) -> Result<()> {
        unsafe { self.cast::<ITfUIElementMgr>().UpdateUIElement(id) }
    }
    fn EndUIElement(&self, id: u32) -> Result<()> {
        unsafe { self.cast::<ITfUIElementMgr>().EndUIElement(id) }
    }
    fn GetUIElement(&self, id: u32) -> Result<ITfUIElement> {
        unsafe { self.cast::<ITfUIElementMgr>().GetUIElement(id) }
    }
    fn EnumUIElements(&self) -> Result<IEnumTfUIElements> {
        unsafe { self.cast::<ITfUIElementMgr>().EnumUIElements() }
    }
}

// ---- 手順 ----

type Action = Box<dyn FnOnce(u32) -> Result<()>>;

#[implement(ITfEditSession)]
struct Session(Local<RefCell<Option<Action>>>);

impl ITfEditSession_Impl for Session_Impl {
    fn DoEditSession(&self, cookie: u32) -> Result<()> {
        let action = self.0.0.borrow_mut().take();
        action.map_or(Ok(()), |action| action(cookie))
    }
}

/// 同期の読み書きの編集セッション (アプリの編集の代わり)
fn edit(context: &ITfContext, client: u32, action: impl FnOnce(u32) -> Result<()> + 'static) -> Result<()> {
    let session: ITfEditSession = Session(Local(RefCell::new(Some(Box::new(action))))).into();
    unsafe { context.RequestEditSession(client, &session, TF_ES_SYNC | TF_ES_READWRITE)?.ok() }
}

fn select(context: &ITfContext, cookie: u32, range: &ITfRange) -> Result<()> {
    let selection =
        [TF_SELECTION { range: ManuallyDrop::new(Some(range.clone())), style: TF_SELECTIONSTYLE { ase: TF_AE_NONE, fInterimChar: false.into() } }];
    let result = unsafe { context.SetSelection(cookie, &selection) };
    let [selection] = selection;
    drop(ManuallyDrop::into_inner(selection.range));
    result
}

/// 入力欄の文字をすべて text にし、キャレットを末尾に置く
fn replace_all(context: &ITfContext, client: u32, text: &str) -> Result<()> {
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

unsafe extern "system" fn default_proc(window: HWND, message: u32, wparam: WPARAM, lparam: LPARAM) -> windows::Win32::Foundation::LRESULT {
    unsafe { DefWindowProcW(window, message, wparam, lparam) }
}

fn pump() {
    let mut message = MSG::default();
    while unsafe { PeekMessageW(&mut message, None, 0, 0, PM_REMOVE) }.as_bool() {
        unsafe {
            let _ = TranslateMessage(&message);
            DispatchMessageW(&message);
        }
    }
}

struct Checks(usize);

impl Checks {
    fn check(&mut self, condition: bool, name: &str) {
        println!("{} {name}", if condition { "PASS" } else { "FAIL" });
        if !condition {
            self.0 += 1;
        }
    }
}

/// 入力モードのボタン (タスクバーの「あ / A」)
fn mode_button(manager: &ITfThreadMgr) -> ITfLangBarItemButton {
    unsafe { manager.cast::<ITfLangBarItemMgr>().unwrap().GetItem(&GUID_LBI_INPUTMODE).unwrap().cast().unwrap() }
}

fn japanese(manager: &ITfThreadMgr) -> bool {
    unsafe { mode_button(manager).GetText() }.is_ok_and(|t| t == "あ")
}

fn set_compartment(compartments: &ITfCompartmentMgr, guid: &GUID, client: u32, value: i32) -> bool {
    unsafe { compartments.GetCompartment(guid).and_then(|c| c.SetValue(client, &VARIANT::from(value))) }.is_ok()
}

/// impl のシンク (TSF の代わりに直接呼ぶ)
struct Service {
    processor: ITfTextInputProcessorEx,
    keys: ITfKeyEventSink,
    documents: ITfThreadMgrEventSink,
    thread: ITfThreadFocusSink,
}

impl Service {
    fn create() -> Service {
        let mut raw = std::ptr::null_mut();
        let hr = unsafe { meltype_tip::MeltypeTipCreate(HWND::default(), &mut raw) };
        assert!(hr.is_ok(), "MeltypeTipCreate");
        let processor = unsafe { ITfTextInputProcessorEx::from_raw(raw) };
        Service { keys: processor.cast().unwrap(), documents: processor.cast().unwrap(), thread: processor.cast().unwrap(), processor }
    }

    fn key_down(&self, context: &ITfContext, vk: u32) -> bool {
        unsafe { self.keys.OnKeyDown(context, WPARAM(vk as usize), LPARAM(1)) }.is_ok_and(|e| e.as_bool())
    }

    fn test_key_down(&self, context: &ITfContext, vk: u32, lparam: isize) -> Option<bool> {
        unsafe { self.keys.OnTestKeyDown(context, WPARAM(vk as usize), LPARAM(lparam)) }.ok().map(|e| e.as_bool())
    }

    fn focus(&self, focus: Option<&ITfDocumentMgr>, previous: Option<&ITfDocumentMgr>) {
        let _ = unsafe { self.documents.OnSetFocus(focus, previous) };
    }

    fn key_focus(&self, foreground: bool) {
        let _ = unsafe { self.keys.OnSetFocus(foreground) };
    }

    fn kill_thread_focus(&self) {
        let _ = unsafe { self.thread.OnKillThreadFocus() };
    }

    fn set_thread_focus(&self) {
        let _ = unsafe { self.thread.OnSetThreadFocus() };
    }
}

fn create_document(manager: &ITfThreadMgr, client: u32, store: &ITextStoreACP) -> (ITfDocumentMgr, ITfContext) {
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

fn window(class: PCWSTR, style: windows::Win32::UI::WindowsAndMessaging::WINDOW_STYLE, parent: Option<HWND>, rect: (i32, i32, i32, i32)) -> HWND {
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
    unsafe { service.processor.ActivateEx(&focus_manager, client, 0) }.unwrap();

    // ---- 自動開閉 ----
    let automatic = |checks: &mut Checks, open: bool| {
        set_compartment(&compartments, &GUID_COMPARTMENT_KEYBOARD_OPENCLOSE, client, i32::from(open));
        pump();
        checks.check(japanese(&manager) == open, "automatic change reaches the real OnChange callback and Meltype.exe");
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

    // ---- 未確定入力とフォーカス ----
    let (store, store_com) = new_store(normal);
    let (document, context) = create_document(&manager, client, &store_com);
    let (other_store, other_com) = new_store(normal);
    let (other_document, other_context) = create_document(&manager, client, &other_com);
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

    reset_input(&mut checks, "");
    press('T');
    service.focus(None, Some(&document));
    store.borrow_mut().block_reads = true;
    service.focus(Some(&document), None);
    checks
        .check(f().committed_text.is_empty() && f().pending_text == "t", "an unavailable read lock during focus restoration does not force a commit");
    store.borrow_mut().block_reads = false;
    press('E');
    checks.check(last_composing() && text_of(&store) == "te", "the next key validates and continues input after the read lock becomes available");

    reset_input(&mut checks, "");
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

    reset_input(&mut checks, "");
    press('T');
    store.borrow_mut().fail_selection = true;
    press('E');
    press('S');
    checks.check(
        f().committed_text.is_empty() && f().pending_text == "tes" && text_of(&store) == "tes" && f().composing_keys[1] && f().composing_keys[2],
        "repeated selection failures without any focus change keep input continuous",
    );
    store.borrow_mut().fail_selection = false;

    reset_input(&mut checks, "");
    press('T');
    store.borrow_mut().empty_selection = true;
    press('E');
    checks.check(
        f().committed_text.is_empty() && f().pending_text == "te" && text_of(&store) == "te" && last_composing(),
        "an unavailable selection without an error also keeps input continuous",
    );
    store.borrow_mut().empty_selection = false;

    reset_input(&mut checks, "");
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

    reset_input(&mut checks, "xx");
    press('T');
    service.focus(None, Some(&document));
    move_caret(&store, 0);
    service.focus(Some(&document), None);
    checks.check(f().committed_text == ["t"], "moving outside the composing range commits input even in the same context");
    press('E');
    checks.check(!last_composing() && f().pending_text == "e" && text_of(&store) == "exxt", "input at the new caret does not join the old range");

    // 旧欄を同期編集できない間に離れた: Core の確定は離れたときに 1 回だけ求め、旧欄には表示ではなく Core の確定の文字を入れる。
    // 偽の Core は表示 (t) と違う文字 (と) を確定する
    reset_input(&mut checks, "");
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
    clear_other(&mut checks);

    // A → B → A と戻り、旧欄の非同期の編集より先に打つ: 打鍵の編集セッションで先に旧範囲を確定し、新しい入力は後ろに続ける
    reset_input(&mut checks, "");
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
    reset_input(&mut checks, "");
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
    reset_input(&mut checks, "");
    press('T');
    store.borrow_mut().block_writes = true;
    service.focus(Some(&other_document), Some(&document));
    store.borrow_mut().block_writes = false;
    let _ = replace_all(&context, client, "x");
    grant_pending_lock(&store);
    pump();
    checks.check(text_of(&store) == "x" && f().committed_text.len() == 1, "an application-rewritten old range keeps the application's text");
    f().commit_result.clear();

    reset_input(&mut checks, "");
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
    reset_input(&mut checks, "");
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
    clear_other(&mut checks);
    reset_input(&mut checks, "");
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

    // ---- キーの受け渡し ----
    let takes_key = |checks: &mut Checks, vk: u32| {
        let eaten = service.test_key_down(&context, vk, 1);
        checks.check(eaten.is_some(), "TSF key test succeeds");
        eaten == Some(true)
    };
    let ordinary = takes_key(&mut checks, 'U' as u32);
    checks.check(ordinary, "ordinary input receives U");
    let space = takes_key(&mut checks, u32::from(VK_SPACE.0));
    checks.check(space, "ordinary input captures Space as an input-mode shortcut");
    let numpad = takes_key(&mut checks, u32::from(VK_NUMPAD5.0));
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
    let first = takes_key(&mut checks, 'U' as u32);
    checks.check(!first, "the first letter after the taskbar menu takes focus goes to the menu");
    let next = takes_key(&mut checks, 'U' as u32);
    checks.check(!next, "the next submenu access key also goes to the menu");
    let digit = takes_key(&mut checks, '1' as u32);
    checks.check(!digit, "a digit goes to the taskbar menu");
    let menu_space = takes_key(&mut checks, u32::from(VK_SPACE.0));
    checks.check(!menu_space, "Space goes to the taskbar menu even when configured as a shortcut");
    let ate = service.key_down(&context, u32::from(VK_SPACE.0));
    checks.check(!ate && f().toggle_requests == 0, "the actual Space key does not toggle the input mode in a menu");
    unsafe {
        let _ = SetWindowFocus(Some(address));
    }
    let address_key = takes_key(&mut checks, 'U' as u32);
    checks.check(address_key, "the address toolbar of the taskbar receives U as an input field");
    unsafe {
        let _ = SetForegroundWindow(top);
        let _ = SetWindowFocus(Some(normal));
    }
    let back = takes_key(&mut checks, 'U' as u32);
    checks.check(back, "ordinary input receives U again after leaving the taskbar");
    let back_space = takes_key(&mut checks, u32::from(VK_SPACE.0));
    checks.check(back_space, "ordinary input captures Space again after leaving the taskbar");
    let _ = unsafe { DestroyWindow(taskbar) };
    // IME を使わない文書 (ブラウザーの入力欄でない要素): 受け取ると送り直しの押下に repeat が付き、
    // YouTube のプレイヤーが Space を長押しとみなす (#1947)
    let context_compartments: ITfCompartmentMgr = context.cast().unwrap();
    assert!(set_compartment(&context_compartments, &GUID_COMPARTMENT_KEYBOARD_DISABLED, client, 1));
    let disabled_space = takes_key(&mut checks, u32::from(VK_SPACE.0));
    checks.check(!disabled_space, "Space goes to a document without IME even when configured as a shortcut");
    let requests_before = f().event_requests;
    let ate = service.key_down(&context, u32::from(VK_SPACE.0));
    checks
        .check(!ate && f().event_requests == requests_before, "the actual Space key reaches a document without IME without a request to Meltype.exe");
    assert!(set_compartment(&context_compartments, &GUID_COMPARTMENT_KEYBOARD_DISABLED, client, 0));
    let enabled_space = takes_key(&mut checks, u32::from(VK_SPACE.0));
    checks.check(enabled_space, "ordinary input captures Space again after IME is enabled");
    let _ = unsafe { document.Pop(TF_POPF_ALL) };

    // ---- 明示的な切り替え (タスクバーのボタン) ----
    for i in 1..=5 {
        let was = japanese(&manager);
        let _ = unsafe { mode_button(&manager).OnClick(TF_LBI_CLK_LEFT, POINT::default(), &RECT::default()) };
        pump();
        checks.check(japanese(&manager) != was, "explicit toggle changes the input mode");
        checks.check(f().toggle_requests == i, "each explicit toggle is sent once (Meltype.exe shows the indicator)");
    }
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

fn check_caret_notifications(context: &ITfContext, client: u32, service: &Service, store: &StoreRef, fake: &Shared, checks: &mut Checks) {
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
            println!("  edit: {edited:?}, caret notifications: {}", events.len());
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
