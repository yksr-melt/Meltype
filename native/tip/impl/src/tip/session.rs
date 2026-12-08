// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! 編集セッション (文書のロック) を関数で開く。

use std::cell::RefCell;

use windows::Win32::UI::TextServices::{
    ITfContext, ITfEditSession, ITfEditSession_Impl, TF_CONTEXT_EDIT_CONTEXT_FLAGS, TF_ES_ASYNC, TF_ES_ASYNCDONTCARE, TF_ES_READ, TF_ES_READWRITE,
    TF_ES_SYNC,
};
use windows::core::{Result, implement};

use super::affine::Affine;
use super::guard;

type Action<'a> = Box<dyn FnOnce(u32) + 'a>;

#[implement(ITfEditSession)]
struct EditSession(Affine<RefCell<Option<Action<'static>>>>);

impl ITfEditSession_Impl for EditSession_Impl {
    fn DoEditSession(&self, cookie: u32) -> Result<()> {
        guard::com(|| {
            // 取り出してから呼ぶ (中から TSF が別の編集セッションを要求しても、この RefCell を借りたままにしない)
            let action = self.0.get()?.borrow_mut().take();
            if let Some(action) = action {
                action(cookie);
            }
            Ok(())
        })
    }
}

#[derive(Clone, Copy)]
pub enum Access {
    Read,
    Write,
}

impl Access {
    fn flags(self) -> u32 {
        match self {
            Access::Read => TF_ES_READ.0,
            Access::Write => TF_ES_READWRITE.0,
        }
    }
}

#[derive(Clone, Copy)]
pub enum When {
    /// 今すぐ開けなければ開かない
    Async,
    /// 今すぐ開ければすぐ、開けなければ後で (TF_ES_ASYNCDONTCARE)
    Whenever,
}

/// 同期の編集セッション。開けなければ Err (アプリが文書をロックしている・アプリの側の都合で同期の編集を受け付けない)。
/// action は RequestEditSession の中でだけ呼ばれ、戻ったときに捨てる (TSF がセッションのオブジェクトを持ち続けても、もう呼べない)。
/// そのため action は呼び出し元の変数を借りてよい
pub fn now<R>(context: &ITfContext, client: u32, access: Access, action: impl FnOnce(u32) -> R) -> Result<R> {
    let mut result = None;
    {
        let slot = &mut result;
        let action: Action<'_> = Box::new(move |cookie| *slot = Some(action(cookie)));
        // SAFETY: 同期の編集セッションは RequestEditSession の中でだけ動き、戻った直後に action を捨てる (下の take)。
        // action が借りている result と呼び出し元の変数は、それより長く生きる
        let action: Action<'static> = unsafe { std::mem::transmute::<Action<'_>, Action<'static>>(action) };
        let session = EditSession(Affine::new(RefCell::new(Some(action))));
        let object = windows_core::ComObject::new(session);
        let interface: ITfEditSession = object.to_interface();
        let requested = unsafe { context.RequestEditSession(client, &interface, TF_ES_SYNC | TF_CONTEXT_EDIT_CONTEXT_FLAGS(access.flags())) };
        drop(object.0.get().ok().and_then(|slot| slot.borrow_mut().take()));
        requested?.ok()?;
    }
    result.ok_or_else(|| windows::core::Error::from(windows::Win32::Foundation::E_FAIL))
}

/// 非同期の編集セッション。実行されずに捨てられることもあり、実行されるときも要求した時点と状態が変わっていることがあるので、action は中で照合し直す
pub fn later(context: &ITfContext, client: u32, access: Access, when: When, action: impl FnOnce(u32) + 'static) {
    let when = match when {
        When::Async => TF_ES_ASYNC,
        When::Whenever => TF_ES_ASYNCDONTCARE,
    };
    let interface: ITfEditSession = EditSession(Affine::new(RefCell::new(Some(Box::new(action))))).into();
    let _ = unsafe { context.RequestEditSession(client, &interface, when | TF_CONTEXT_EDIT_CONTEXT_FLAGS(access.flags())) };
}
