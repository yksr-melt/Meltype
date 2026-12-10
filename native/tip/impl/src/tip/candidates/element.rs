// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! 候補の一覧の UI Element。

use super::super::guard;
use super::*;

/// 候補の一覧の UI Element。中身は窓と同じ今の候補をそのまま読む (写しを持たない)。CandidateWindow が先に消えたら空
#[implement(ITfCandidateListUIElement)]
pub(super) struct Element(pub(super) Affine<Weak<Shared>>);

impl Element_Impl {
    fn with<R>(&self, read: impl FnOnce(&Shared, &State) -> R) -> Option<R> {
        let shared = self.0.get().ok()?.upgrade()?;
        let state = shared.state.try_borrow().ok()?;
        Some(read(&shared, &state))
    }

    fn count(&self) -> usize {
        self.with(|_, s| s.layout.as_ref().map_or(0, |l| l.view.candidates.len())).unwrap_or(0)
    }

    fn selected(&self) -> usize {
        self.with(|_, s| s.layout.as_ref().and_then(|l| l.view.selected)).flatten().unwrap_or(0)
    }
}

impl ITfUIElement_Impl for Element_Impl {
    fn GetDescription(&self) -> Result<BSTR> {
        guard::com(|| Ok(BSTR::from("Meltype の候補")))
    }

    fn GetGUID(&self) -> Result<GUID> {
        guard::com(|| Ok(GUID::from_u128(0x0ebef5fc_6c4d_49e1_ac64_9f16d8014a47)))
    }

    fn Show(&self, show: BOOL) -> Result<()> {
        guard::com(|| {
            if let Some(shared) = self.0.get().ok().and_then(Weak::upgrade) {
                shared.set_drawer(Drawer::from_show(show));
            }
            Ok(())
        })
    }

    fn IsShown(&self) -> Result<BOOL> {
        guard::com(|| Ok(self.with(|_, s| s.drawer == Drawer::Meltype).unwrap_or(false).into()))
    }
}

impl ITfCandidateListUIElement_Impl for Element_Impl {
    fn GetUpdatedFlags(&self) -> Result<u32> {
        guard::com(|| {
            // 変わったところを覚えずに、毎回すべて読み直してもらう
            Ok(TF_CLUIE_DOCUMENTMGR | TF_CLUIE_COUNT | TF_CLUIE_SELECTION | TF_CLUIE_STRING | TF_CLUIE_PAGEINDEX | TF_CLUIE_CURRENTPAGE)
        })
    }

    fn GetDocumentMgr(&self) -> Result<ITfDocumentMgr> {
        guard::com(|| {
            let thread = self.with(|shared, _| shared.thread.clone()).ok_or(E_FAIL)?;
            unsafe { thread.GetFocus() }
        })
    }

    fn GetCount(&self) -> Result<u32> {
        guard::com(|| Ok(self.count() as u32))
    }

    fn GetSelection(&self) -> Result<u32> {
        guard::com(|| Ok(self.selected() as u32))
    }

    fn GetString(&self, index: u32) -> Result<BSTR> {
        guard::com(|| {
            self.with(|_, s| s.layout.as_ref().and_then(|l| l.view.candidates.get(index as usize)).map(|c| BSTR::from_wide(c.as_slice())))
                .flatten()
                .ok_or_else(|| E_INVALIDARG.into())
        })
    }

    /// ページは窓と同じく 9 個ずつ
    fn GetPageIndex(&self, index: *mut u32, size: u32, pages: *mut u32) -> Result<()> {
        guard::com(|| {
            let pages = unsafe { pages.as_mut() }.ok_or(E_INVALIDARG)?;
            let count = self.count().div_ceil(PAGE) as u32;
            *pages = count;
            if index.is_null() {
                return Ok(());
            }
            for i in 0..count.min(size) {
                unsafe { index.add(i as usize).write(i * PAGE as u32) };
            }
            if size < count { Err(S_FALSE.into()) } else { Ok(()) }
        })
    }

    /// ページの区切りは Meltype が決める
    fn SetPageIndex(&self, _: *const u32, _: u32) -> Result<()> {
        guard::com(|| Err(E_NOTIMPL.into()))
    }

    fn GetCurrentPage(&self) -> Result<u32> {
        guard::com(|| Ok((self.selected() / PAGE) as u32))
    }
}
