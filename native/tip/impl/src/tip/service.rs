// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! TSF に渡すテキストサービスの COM オブジェクト。起動している間の Ime に渡すだけで、自分では状態を持たない。
//! stub (MeltypeTip.dll) が ITfTextInputProcessorEx・ITfDisplayAttributeProvider を委譲し、それ以外のインターフェース (ITfFnConfigure など) は
//! stub の QueryInterface がこのオブジェクトのものを返す。シンクはこのオブジェクトを TSF に直接渡す。

use std::cell::RefCell;
use std::rc::Rc;

use windows::Win32::Foundation::{E_FAIL, E_INVALIDARG, HWND, LPARAM, WPARAM};
use windows::Win32::UI::TextServices::{
    IEnumTfDisplayAttributeInfo, ITfCompartmentEventSink, ITfCompartmentEventSink_Impl, ITfComposition, ITfCompositionSink, ITfCompositionSink_Impl,
    ITfContext, ITfDisplayAttributeInfo, ITfDisplayAttributeProvider, ITfDisplayAttributeProvider_Impl, ITfDocumentMgr, ITfEditRecord,
    ITfFnConfigure, ITfFnConfigure_Impl, ITfFunction_Impl, ITfKeyEventSink, ITfKeyEventSink_Impl, ITfTextEditSink, ITfTextEditSink_Impl,
    ITfTextInputProcessor_Impl, ITfTextInputProcessorEx, ITfTextInputProcessorEx_Impl, ITfThreadFocusSink, ITfThreadFocusSink_Impl, ITfThreadMgr,
    ITfThreadMgrEventSink, ITfThreadMgrEventSink_Impl,
};
use windows::core::{BOOL, BSTR, GUID, HSTRING, Ref, Result, implement};
use windows_core::IUnknownImpl;

use super::affine::Affine;
use super::attributes::{Attribute, Enum};
use super::guard;
use super::ime::{Ime, Phase, Sinks};
use super::keyboard::KeyParam;
use super::module::log;
use super::pipe::Pipe;

// Agile = false: 作ったスレッドでだけ動く (Affine) ので、IAgileObject・IMarshal (free-threaded marshaler) に答えない。
// stub の QueryInterface は知らないインターフェースをこのオブジェクトに回すので、答えると COM が stub を別のアパートメントへ渡すときに
// このオブジェクトのポインターをそのまま渡し、呼び出しが RPC_E_WRONG_THREAD になる
#[implement(
    Agile = false,
    ITfTextInputProcessorEx,
    ITfThreadMgrEventSink,
    ITfThreadFocusSink,
    ITfKeyEventSink,
    ITfCompositionSink,
    ITfDisplayAttributeProvider,
    ITfCompartmentEventSink,
    ITfTextEditSink,
    ITfFnConfigure
)]
pub struct TextService(Affine<Inner>);

struct Inner {
    stub: HWND,
    /// Meltype.exe のパイプの名前
    endpoint: HSTRING,
    /// ActivateEx から Deactivate まで。Windows は、一度終えた IME を同じオブジェクトのまま起動し直すことがあり、起動ごとに作り直す
    ime: RefCell<Option<Rc<Ime>>>,
}

impl TextService {
    /// stub: stub のウィンドウ (STUB_IMPL_STALE の送り先)
    pub fn create(stub: HWND, endpoint: HSTRING) -> ITfTextInputProcessorEx {
        guard::install(&endpoint);
        TextService(Affine::new(Inner { stub, endpoint, ime: RefCell::new(None) })).into()
    }
}

impl TextService_Impl {
    fn ime(&self) -> Option<Rc<Ime>> {
        self.0.get().ok()?.ime.borrow().clone()
    }
}

fn eaten(eaten: bool) -> Result<BOOL> {
    Ok(eaten.into())
}

impl ITfTextInputProcessor_Impl for TextService_Impl {
    fn Activate(&self, thread: Ref<ITfThreadMgr>, client: u32) -> Result<()> {
        guard::com(|| self.ActivateEx(thread, client, 0))
    }

    fn Deactivate(&self) -> Result<()> {
        guard::com(|| {
            // 先に外す (終えるまでの間にシンクが呼ばれても、終えかけの Ime に触れない)
            let ime = self.0.get()?.ime.take();
            if let Some(ime) = ime {
                ime.stop();
            }
            Ok(())
        })
    }
}

impl ITfTextInputProcessorEx_Impl for TextService_Impl {
    fn ActivateEx(&self, thread: Ref<ITfThreadMgr>, client: u32, flags: u32) -> Result<()> {
        guard::com(|| {
            let thread = thread.ok()?.clone();
            self.Deactivate()?;
            let object = self.to_object();
            let sinks = Sinks {
                thread_mgr: object.to_interface::<ITfThreadMgrEventSink>(),
                thread_focus: object.to_interface::<ITfThreadFocusSink>(),
                key: object.to_interface::<ITfKeyEventSink>(),
                composition: object.to_interface::<ITfCompositionSink>(),
                compartment: object.to_interface::<ITfCompartmentEventSink>(),
                text_edit: object.to_interface::<ITfTextEditSink>(),
            };
            let inner = self.0.get()?;
            let ime = Ime::new(thread, client, flags, inner.stub, inner.endpoint.clone(), sinks);
            inner.ime.replace(Some(ime.clone()));
            ime.start();
            Ok(())
        })
    }
}

impl ITfThreadMgrEventSink_Impl for TextService_Impl {
    fn OnInitDocumentMgr(&self, _: Ref<ITfDocumentMgr>) -> Result<()> {
        guard::com(|| Ok(()))
    }

    fn OnUninitDocumentMgr(&self, _: Ref<ITfDocumentMgr>) -> Result<()> {
        guard::com(|| Ok(()))
    }

    fn OnSetFocus(&self, focus: Ref<ITfDocumentMgr>, _: Ref<ITfDocumentMgr>) -> Result<()> {
        guard::com(|| {
            if let Some(ime) = self.ime() {
                ime.on_set_focus(focus.as_ref());
            }
            Ok(())
        })
    }

    fn OnPushContext(&self, _: Ref<ITfContext>) -> Result<()> {
        guard::com(|| Ok(()))
    }

    fn OnPopContext(&self, context: Ref<ITfContext>) -> Result<()> {
        guard::com(|| {
            if let (Some(ime), Some(context)) = (self.ime(), context.as_ref()) {
                ime.on_pop_context(context);
            }
            Ok(())
        })
    }
}

/// 別アプリへの移動は、文書フォーカスが null になっただけでは区別できない
impl ITfThreadFocusSink_Impl for TextService_Impl {
    fn OnSetThreadFocus(&self) -> Result<()> {
        guard::com(|| {
            if let Some(ime) = self.ime() {
                ime.on_set_thread_focus();
            }
            Ok(())
        })
    }

    /// Excel の実機ログでは、文書フォーカスを失った後のアプリの切り替えで、キーの OnSetFocus(FALSE) が届いていない。
    /// この通知でも null の間に保持した入力だけを区切る
    fn OnKillThreadFocus(&self) -> Result<()> {
        guard::com(|| {
            if let Some(ime) = self.ime() {
                ime.on_background();
            }
            Ok(())
        })
    }
}

impl ITfKeyEventSink_Impl for TextService_Impl {
    fn OnSetFocus(&self, foreground: BOOL) -> Result<()> {
        guard::com(|| {
            if let Some(ime) = self.ime() {
                if foreground.as_bool() { ime.on_foreground() } else { ime.on_background() }
            }
            Ok(())
        })
    }

    fn OnTestKeyDown(&self, context: Ref<ITfContext>, wparam: WPARAM, lparam: LPARAM) -> Result<BOOL> {
        guard::com(|| eaten(self.ime().is_some_and(|ime| ime.on_test_key_down(context.as_ref(), wparam.0 as u32, KeyParam(lparam)))))
    }

    fn OnTestKeyUp(&self, _: Ref<ITfContext>, wparam: WPARAM, lparam: LPARAM) -> Result<BOOL> {
        guard::com(|| eaten(self.ime().is_some_and(|ime| ime.on_key_up(wparam.0 as u32, KeyParam(lparam), Phase::Test))))
    }

    fn OnKeyDown(&self, context: Ref<ITfContext>, wparam: WPARAM, lparam: LPARAM) -> Result<BOOL> {
        guard::com(|| eaten(self.ime().is_some_and(|ime| ime.on_key_down(context.as_ref(), wparam.0 as u32, KeyParam(lparam)))))
    }

    fn OnKeyUp(&self, _: Ref<ITfContext>, wparam: WPARAM, lparam: LPARAM) -> Result<BOOL> {
        guard::com(|| eaten(self.ime().is_some_and(|ime| ime.on_key_up(wparam.0 as u32, KeyParam(lparam), Phase::Handle))))
    }

    fn OnPreservedKey(&self, context: Ref<ITfContext>, guid: *const GUID) -> Result<BOOL> {
        guard::com(|| {
            let guid = unsafe { guid.as_ref() }.ok_or(E_INVALIDARG)?;
            eaten(self.ime().is_some_and(|ime| ime.on_preserved_key(context.as_ref(), guid)))
        })
    }
}

/// アプリの側が変換中の文字を確定した
impl ITfCompositionSink_Impl for TextService_Impl {
    fn OnCompositionTerminated(&self, cookie: u32, composition: Ref<ITfComposition>) -> Result<()> {
        guard::com(|| {
            if let (Some(ime), Some(composition)) = (self.ime(), composition.as_ref()) {
                // WM_IME_STARTCOMPOSITION 中の取り消しで、停止したのが終了処理の中か呼び出し元かを区別する (#1937)。
                log!("OnCompositionTerminated 開始");
                ime.on_composition_terminated(cookie, composition);
                log!("OnCompositionTerminated 終了");
            }
            Ok(())
        })
    }
}

impl ITfDisplayAttributeProvider_Impl for TextService_Impl {
    fn EnumDisplayAttributeInfo(&self) -> Result<IEnumTfDisplayAttributeInfo> {
        guard::com(|| Ok(Enum::create()))
    }

    fn GetDisplayAttributeInfo(&self, guid: *const GUID) -> Result<ITfDisplayAttributeInfo> {
        guard::com(|| Attribute::info(unsafe { guid.as_ref() }.ok_or(E_INVALIDARG)?))
    }
}

/// 日本語 ⇔ 英数 (IME の開閉)
impl ITfCompartmentEventSink_Impl for TextService_Impl {
    fn OnChange(&self, guid: *const GUID) -> Result<()> {
        guard::com(|| {
            if let (Some(ime), Some(guid)) = (self.ime(), unsafe { guid.as_ref() }) {
                ime.on_change(guid);
            }
            Ok(())
        })
    }
}

/// 別の入力欄へ移った・キャレットが変換中の文字の外に出た・変換していないときにキャレットが動いた
impl ITfTextEditSink_Impl for TextService_Impl {
    fn OnEndEdit(&self, context: Ref<ITfContext>, cookie: u32, record: Ref<ITfEditRecord>) -> Result<()> {
        guard::com(|| {
            if let (Some(ime), Some(context), Some(record)) = (self.ime(), context.as_ref(), record.as_ref()) {
                ime.on_end_edit(context, cookie, record);
            }
            Ok(())
        })
    }
}

/// 設定画面。IME を一覧するアプリなどが、IME を起動せずにこのオブジェクトを CoCreateInstance で作って呼ぶ。
/// 言語バーの右クリックと同じく Meltype.exe に開かせる。Meltype.exe が受け付けなければ失敗を返す (呼んだ側が代わりの画面を出せる)
impl ITfFnConfigure_Impl for TextService_Impl {
    fn Show(&self, _: HWND, _: u16, _: *const GUID) -> Result<()> {
        guard::com(|| {
            let mut pipe = Pipe::new(self.0.get()?.endpoint.clone());
            if pipe.open_settings(SETTINGS_TIMEOUT) { Ok(()) } else { Err(E_FAIL.into()) }
        })
    }
}

impl ITfFunction_Impl for TextService_Impl {
    fn GetDisplayName(&self) -> Result<BSTR> {
        guard::com(|| Ok(BSTR::from("Meltype")))
    }
}

/// 設定画面を開く要求の応答を待つ時間。Meltype.exe は開くのを待たずに応答する
const SETTINGS_TIMEOUT: std::time::Duration = std::time::Duration::from_millis(800);
