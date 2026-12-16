// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! アプリの入力欄。

use super::*;

/// 文字・選択位置・編集ロックをアプリの側で持つ。実際の TSF が範囲と composition を管理する
pub(crate) struct Store {
    pub(crate) window: HWND,
    pub(crate) text: Vec<u16>,
    pub(crate) selection: TS_SELECTION_ACP,
    pub(crate) sink: Option<ITextStoreACPSink>,
    pub(crate) pending_lock: u32,
    pub(crate) block_writes: bool,
    pub(crate) block_reads: bool,
    pub(crate) fail_selection: bool,
    pub(crate) empty_selection: bool,
    pub(crate) caret_rect: Option<RECT>,
}

pub(crate) type StoreRef = Rc<RefCell<Store>>;

#[implement(ITextStoreACP)]
pub(crate) struct TextStore(pub(crate) Local<StoreRef>);

pub(crate) fn new_store(window: HWND) -> (StoreRef, ITextStoreACP) {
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

pub(crate) fn text_of(store: &StoreRef) -> String {
    String::from_utf16_lossy(&store.borrow().text)
}

pub(crate) fn move_caret(store: &StoreRef, position: i32) {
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

pub(crate) fn grant_pending_lock(store: &StoreRef) {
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

pub(crate) fn store_set_text(s: &mut Store, start: i32, end: i32, value: &[u16]) -> Result<TS_TEXTCHANGE> {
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
