// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

use windows::Win32::Foundation::{CloseHandle, HANDLE};

/// 閉じ忘れないカーネルのハンドル
pub struct Owned(pub HANDLE);

impl Drop for Owned {
    fn drop(&mut self) {
        if !self.0.is_invalid() {
            let _ = unsafe { CloseHandle(self.0) };
        }
    }
}

// カーネルのハンドルはどのスレッドからも使える (背景の変換の結果を待つスレッドにパイプを渡す)
unsafe impl Send for Owned {}
