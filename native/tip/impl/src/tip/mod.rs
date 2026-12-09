// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

mod affine;
mod attributes;
mod candidates;
mod guard;
mod guids;
mod handle;
mod ime;
mod keyboard;
mod lang_bar;
mod module;
mod pipe;
mod service;
mod session;
mod tsf;

/// stub (MeltypeTip.dll) と impl の ABI。stub (native/tip/Globals.h の MeltypeTipAbiFn・MeltypeTipCreateFn) が呼ぶ
pub mod exports {
    use windows::Win32::Foundation::{E_INVALIDARG, HWND, S_OK};
    use windows::core::{HRESULT, Interface};

    use super::guids::STUB_IMPL_ABI;
    use super::service::TextService;

    /// どの版の stub からも呼ぶので、シグネチャを変えない
    #[unsafe(no_mangle)]
    pub extern "system" fn MeltypeTipAbi() -> u32 {
        STUB_IMPL_ABI
    }

    /// stub: STUB_IMPL_STALE の送り先のウィンドウ
    ///
    /// # Safety
    /// service は書き込める ITfTextInputProcessorEx* の置き場所 (stub が渡す)
    #[unsafe(no_mangle)]
    pub unsafe extern "system" fn MeltypeTipCreate(stub: HWND, service: *mut *mut core::ffi::c_void) -> HRESULT {
        let Some(service) = (unsafe { service.as_mut() }) else { return E_INVALIDARG };
        match super::guard::com(|| Ok(TextService::create(stub, super::pipe::meltype_exe()))) {
            Ok(created) => {
                *service = created.into_raw();
                S_OK
            }
            Err(e) => e.code(),
        }
    }
}

/// tests/input_events: Meltype.exe の代わりに、テストのプロセスが作った名前のパイプにつなぐ (Meltype.exe と同時に動かせる)
#[doc(hidden)]
pub fn create_with_pipe(pipe: &str) -> windows::Win32::UI::TextServices::ITfTextInputProcessorEx {
    service::TextService::create(windows::Win32::Foundation::HWND::default(), pipe.into())
}
