// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! stub (C++) と共有する値。stub の native/tip/Globals.h と同じ値にする (別の言語なので、片方を変えたらもう片方も変える)。

use windows::Win32::UI::WindowsAndMessaging::WM_APP;
use windows::core::GUID;

/// テキストサービスの CLSID {417D801B-A9BD-4C26-BD16-356A825A6998}
pub const CLSID_TEXT_SERVICE: GUID = GUID::from_u128(0x417d801b_a9bd_4c26_bd16_356a825a6998);

/// stub と impl の ABI の版 (kStubImplAbi)。MeltypeTipCreate のシグネチャ・STUB_IMPL_STALE を変えたら上げる
pub const STUB_IMPL_ABI: u32 = 1;

/// impl が stub のウィンドウに PostMessage する (kStubImplStale): Meltype.exe が {"stale":true} を返した
pub const STUB_IMPL_STALE: u32 = WM_APP + 1;
