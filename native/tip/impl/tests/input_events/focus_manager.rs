// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! 文書なしの通知。

use super::*;

/// 文書なしの通知は SetFocus(null) では作れないので、impl に渡す ITfThreadMgr の GetFocus の結果だけを固定する。
/// ほかは実際の manager に任せる (impl が使うインターフェースを転送する)
#[implement(ITfThreadMgr, ITfSource, ITfKeystrokeMgr, ITfCompartmentMgr, ITfLangBarItemMgr, ITfUIElementMgr)]
pub(crate) struct FocusManager(pub(crate) Local<(ITfThreadMgr, Rc<std::cell::Cell<bool>>)>);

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
