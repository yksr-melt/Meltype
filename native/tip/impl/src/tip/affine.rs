// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! 作ったスレッドでだけ使える値。TSF のオブジェクトは、作ったスレッド (アプリの UI スレッド) でだけ呼ばれる (apartment threaded)。
//! windows-rs の #[implement] は、ほかのスレッドから呼ばれても安全なように Send + Sync を求めるので、
//! 状態をこれに入れ、ほかのスレッドからの呼び出しでは状態に触れずに失敗させる。

use std::mem::ManuallyDrop;

use windows::Win32::Foundation::RPC_E_WRONG_THREAD;
use windows::Win32::System::Threading::GetCurrentThreadId;

pub struct Affine<T> {
    thread: u32,
    value: ManuallyDrop<T>,
}

// SAFETY: value には、作ったスレッドからしか触れない (get が照合する)。ほかのスレッドで捨てるときは解放しない (Drop)
unsafe impl<T> Send for Affine<T> {}
unsafe impl<T> Sync for Affine<T> {}

impl<T> Affine<T> {
    pub fn new(value: T) -> Self {
        Affine { thread: unsafe { GetCurrentThreadId() }, value: ManuallyDrop::new(value) }
    }

    pub fn get(&self) -> windows::core::Result<&T> {
        if unsafe { GetCurrentThreadId() } == self.thread { Ok(&self.value) } else { Err(RPC_E_WRONG_THREAD.into()) }
    }
}

impl<T> Drop for Affine<T> {
    fn drop(&mut self) {
        // ほかのスレッドが最後の参照を解放した: 中身 (Rc など) をそのスレッドで解放すると壊れるので、解放せずに残す
        if unsafe { GetCurrentThreadId() } == self.thread {
            unsafe { ManuallyDrop::drop(&mut self.value) };
        }
    }
}
