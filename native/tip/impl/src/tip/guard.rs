// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! TSF・Windows から呼ばれる入口 (#[implement] の COM のメソッドとウィンドウプロシージャ) で panic を止める。
//! impl は入力先のアプリのプロセスで動くので、panic を外へ出すと (extern "system" を越える unwind は abort になる) アプリごと落ちる。
//! panic したことは、hook が tip.log に書き (tip-log の設定にかかわらず)、Meltype.exe に知らせる (Meltype.exe がログに書き、通知を出す)。
//! 止めるだけだと気付かれないため。

use std::panic::{AssertUnwindSafe, catch_unwind};
use std::sync::Once;
use std::time::Duration;

use windows::Win32::Foundation::{E_FAIL, HWND, LPARAM, LRESULT, WPARAM};
use windows::Win32::UI::WindowsAndMessaging::DefWindowProcW;
use windows::core::{HSTRING, Result};

use super::module::{implementation_id, write_error};
use super::pipe::{Pipe, Wait};
use crate::protocol::Request;

/// COM のメソッドの入口。panic したら E_FAIL を返す
pub fn com<T>(f: impl FnOnce() -> Result<T>) -> Result<T> {
    catch_unwind(AssertUnwindSafe(f)).unwrap_or_else(|_| Err(E_FAIL.into()))
}

/// ウィンドウプロシージャの入口。panic したら既定の処理に任せる
pub fn window(hwnd: HWND, message: u32, wparam: WPARAM, lparam: LPARAM, f: impl FnOnce() -> LRESULT) -> LRESULT {
    catch_unwind(AssertUnwindSafe(f)).unwrap_or_else(|_| unsafe { DefWindowProcW(hwnd, message, wparam, lparam) })
}

/// panic を tip.log に書き、Meltype.exe (endpoint のパイプ) に知らせる hook を入れる。プロセスで最初の 1 回だけ入れる
/// (std はこの DLL に静的にリンクしているので、アプリや、ほかの Rust の DLL の hook とは別)
pub fn install(endpoint: &HSTRING) {
    static INSTALL: Once = Once::new();
    INSTALL.call_once(|| {
        let endpoint = endpoint.clone();
        let previous = std::panic::take_hook();
        std::panic::set_hook(Box::new(move |info| {
            let message = info.to_string();
            write_error(format_args!("{message}"));
            let request = Request::Panic { message: &message }.to_json(implementation_id());
            let _ = Pipe::new(endpoint.clone()).transact(&request, Wait::Optional(Duration::from_millis(200)));
            previous(info);
        }));
    });
}
