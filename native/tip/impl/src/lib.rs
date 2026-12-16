// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! Meltype IME の impl (MeltypeTipImpl.dll)。stub (MeltypeTip.dll・C++) がロードし、MeltypeTipAbi を確かめてから MeltypeTipCreate を呼ぶ。
//! OS から読んだ事実を Meltype.exe に送り、返ってきた指示を入力欄に反映するだけで、入力の判断は持たない。
//! OS に依存しない部分 (protocol・keys・text) は Linux でもテストする。

// Windows 以外では、OS に依存しない部分をテストからだけ使う
#![cfg_attr(not(windows), allow(dead_code, unused_imports))]

mod keys;
mod protocol;
mod text;

#[cfg(windows)]
mod tip;

#[cfg(windows)]
pub use tip::{create_with_pipe, exports::*};
