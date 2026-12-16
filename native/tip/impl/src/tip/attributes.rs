// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! 変換中の文字の下線の種類 (ITfDisplayAttributeProvider)。色はアプリの文字の色のまま (TF_CT_NONE) で、下線の形だけで区別する。

use std::sync::atomic::{AtomicUsize, Ordering};

use windows::Win32::Foundation::{E_INVALIDARG, E_NOTIMPL, S_FALSE};
use windows::Win32::UI::TextServices::{
    IEnumTfDisplayAttributeInfo, IEnumTfDisplayAttributeInfo_Impl, ITfDisplayAttributeInfo, ITfDisplayAttributeInfo_Impl, TF_ATTR_CONVERTED,
    TF_ATTR_INPUT, TF_ATTR_TARGET_CONVERTED, TF_DA_ATTR_INFO, TF_DA_LINESTYLE, TF_DISPLAYATTRIBUTE, TF_LS_DOT, TF_LS_SOLID,
};
use windows::core::{BSTR, GUID, Result, implement};

use super::guard;

/// 打っている途中・変換した文節・選んでいる文節。{C8107D36-…}・{E17AA399-…}・{CEF94813-…}
#[derive(Clone, Copy, PartialEq, Eq)]
pub enum Attribute {
    Input,
    Converted,
    Target,
}

impl Attribute {
    pub const ALL: [Attribute; 3] = [Attribute::Input, Attribute::Converted, Attribute::Target];

    pub fn guid(self) -> GUID {
        match self {
            Attribute::Input => GUID::from_u128(0xc8107d36_2806_4d8f_a183_fd0aeb8ed862),
            Attribute::Converted => GUID::from_u128(0xe17aa399_c5eb_42e6_be45_c44f0651f2e2),
            Attribute::Target => GUID::from_u128(0xcef94813_c47f_48c1_b4ef_d4582d5d4054),
        }
    }

    fn description(self) -> &'static str {
        match self {
            Attribute::Input => "Meltype: 入力中",
            Attribute::Converted => "Meltype: 変換した文節",
            Attribute::Target => "Meltype: 選んでいる文節",
        }
    }

    /// 打っている途中は点線、変換した文節は細線、選んでいる文節は太線
    fn style(self) -> (TF_DA_LINESTYLE, bool, TF_DA_ATTR_INFO) {
        match self {
            Attribute::Input => (TF_LS_DOT, false, TF_ATTR_INPUT),
            Attribute::Converted => (TF_LS_SOLID, false, TF_ATTR_CONVERTED),
            Attribute::Target => (TF_LS_SOLID, true, TF_ATTR_TARGET_CONVERTED),
        }
    }

    pub fn info(guid: &GUID) -> Result<ITfDisplayAttributeInfo> {
        Attribute::ALL.into_iter().find(|a| a.guid() == *guid).map(|a| Info(a).into()).ok_or_else(|| E_INVALIDARG.into())
    }
}

#[implement(ITfDisplayAttributeInfo)]
struct Info(Attribute);

impl ITfDisplayAttributeInfo_Impl for Info_Impl {
    fn GetGUID(&self) -> Result<GUID> {
        guard::com(|| Ok(self.0.guid()))
    }

    fn GetDescription(&self) -> Result<BSTR> {
        guard::com(|| Ok(BSTR::from(self.0.description())))
    }

    fn GetAttributeInfo(&self, attribute: *mut TF_DISPLAYATTRIBUTE) -> Result<()> {
        guard::com(|| {
            let attribute = unsafe { attribute.as_mut() }.ok_or(E_INVALIDARG)?;
            let (line, bold, info) = self.0.style();
            // TF_CT_NONE は 0
            *attribute = TF_DISPLAYATTRIBUTE { lsStyle: line, fBoldLine: bold.into(), bAttr: info, ..Default::default() };
            Ok(())
        })
    }

    fn SetAttributeInfo(&self, _: *const TF_DISPLAYATTRIBUTE) -> Result<()> {
        guard::com(|| Err(E_NOTIMPL.into()))
    }

    fn Reset(&self) -> Result<()> {
        guard::com(|| Ok(()))
    }
}

#[implement(IEnumTfDisplayAttributeInfo)]
pub struct Enum(AtomicUsize);

impl Enum {
    pub fn create() -> IEnumTfDisplayAttributeInfo {
        Enum(AtomicUsize::new(0)).into()
    }
}

impl IEnumTfDisplayAttributeInfo_Impl for Enum_Impl {
    fn Clone(&self) -> Result<IEnumTfDisplayAttributeInfo> {
        guard::com(|| Ok(Enum(AtomicUsize::new(self.0.load(Ordering::Relaxed))).into()))
    }

    fn Next(&self, count: u32, infos: *mut Option<ITfDisplayAttributeInfo>, fetched: *mut u32) -> Result<()> {
        guard::com(|| {
            if infos.is_null() {
                return Err(E_INVALIDARG.into());
            }
            let mut n = 0usize;
            while n < count as usize && self.0.load(Ordering::Relaxed) < Attribute::ALL.len() {
                unsafe { infos.add(n).write(Some(Info(Attribute::ALL[self.0.load(Ordering::Relaxed)]).into())) };
                self.0.fetch_add(1, Ordering::Relaxed);
                n += 1;
            }
            if let Some(fetched) = unsafe { fetched.as_mut() } {
                *fetched = n as u32;
            }
            if n == count as usize { Ok(()) } else { Err(S_FALSE.into()) }
        })
    }

    fn Reset(&self) -> Result<()> {
        guard::com(|| {
            self.0.store(0, Ordering::Relaxed);
            Ok(())
        })
    }

    fn Skip(&self, count: u32) -> Result<()> {
        guard::com(|| {
            let next = (self.0.load(Ordering::Relaxed) + count as usize).min(Attribute::ALL.len());
            self.0.store(next, Ordering::Relaxed);
            if next < Attribute::ALL.len() { Ok(()) } else { Err(S_FALSE.into()) }
        })
    }
}
