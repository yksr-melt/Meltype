// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! この DLL (impl) 自身と、デバッグ用のログ。

use std::io::Write;
use std::sync::OnceLock;

use windows::Win32::Foundation::{HANDLE, HINSTANCE, HMODULE};
use windows::Win32::Security::{GetTokenInformation, TOKEN_MANDATORY_LABEL, TOKEN_QUERY, TokenIntegrityLevel};
use windows::Win32::System::LibraryLoader::{
    GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS, GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT, GetModuleFileNameW, GetModuleHandleExW,
};
use windows::Win32::System::SystemServices::SECURITY_MANDATORY_MEDIUM_RID;
use windows::Win32::System::Threading::{GetCurrentProcess, GetCurrentThreadId, OpenProcessToken};
use windows::core::PCWSTR;

use super::handle::Owned;

/// この DLL。impl は FreeLibrary されない (stub が差し替えても前の impl はプロセスの終了まで残る) ので、ウィンドウクラスもこれで登録したまま解除しない
pub fn instance() -> HINSTANCE {
    static MODULE: OnceLock<isize> = OnceLock::new();
    let module = *MODULE.get_or_init(|| {
        let mut module = HMODULE::default();
        // この関数のアドレスを含むモジュール
        let address = PCWSTR(instance as *const () as *const u16);
        // 失敗すると null (アプリの exe) になり、ウィンドウクラスの登録に失敗する
        let _ = unsafe {
            GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT, address, &mut module)
        };
        module.0 as isize
    });
    HINSTANCE(module as *mut _)
}

fn module_path(module: Option<HMODULE>) -> String {
    let mut buffer = vec![0u16; 1024];
    let length = unsafe { GetModuleFileNameW(module, &mut buffer) } as usize;
    String::from_utf16_lossy(&buffer[..length.min(buffer.len())])
}

/// この impl があるフォルダーの名前。Register-Tip.ps1 が impl の SHA-256 にし、Meltype.exe (TipBuild) が同梱の impl と照合する
pub fn implementation_id() -> &'static str {
    static ID: OnceLock<String> = OnceLock::new();
    ID.get_or_init(|| {
        let path = module_path(Some(HMODULE(instance().0)));
        let mut parts = path.rsplit('\\');
        parts.next();
        parts.next().unwrap_or_default().to_owned()
    })
}

/// アプリの実行ファイル名 (拡張子なし)
pub fn process_name() -> String {
    let path = module_path(None);
    let name = path.rsplit('\\').next().unwrap_or_default();
    match name.len().checked_sub(4) {
        Some(stem) if name.get(stem..).is_some_and(|e| e.eq_ignore_ascii_case(".exe")) => name[..stem].to_owned(),
        _ => name.to_owned(),
    }
}

/// トークンの整合性レベル (SECURITY_MANDATORY_*_RID)。読めなければ None
pub fn integrity_of(token: HANDLE) -> Option<u32> {
    let mut size = 0u32;
    let _ = unsafe { GetTokenInformation(token, TokenIntegrityLevel, None, 0, &mut size) };
    let mut buffer = vec![0u64; (size as usize).div_ceil(8)];
    unsafe { GetTokenInformation(token, TokenIntegrityLevel, Some(buffer.as_mut_ptr().cast()), size, &mut size) }.ok()?;
    let label = unsafe { &*(buffer.as_ptr() as *const TOKEN_MANDATORY_LABEL) };
    let sid = label.Label.Sid;
    unsafe {
        let count = *windows::Win32::Security::GetSidSubAuthorityCount(sid);
        Some(*windows::Win32::Security::GetSidSubAuthority(sid, u32::from(count).checked_sub(1)?))
    }
}

/// 自分 (IME を読み込んだアプリ) の整合性レベル
pub fn own_integrity() -> Option<u32> {
    let mut token = HANDLE::default();
    unsafe { OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &mut token) }.ok()?;
    let token = Owned(token);
    integrity_of(token.0)
}

/// %LOCALAPPDATA%\Meltype\tip.log に書けるか。
/// 管理者として動くアプリは、ふつうの権限のプログラムがジャンクションで向けた先にログを作ってしまうので書かない
fn log_allowed() -> bool {
    static ALLOWED: OnceLock<bool> = OnceLock::new();
    *ALLOWED.get_or_init(|| own_integrity().is_some_and(|level| level <= SECURITY_MANDATORY_MEDIUM_RID as u32))
}

/// tip.log に経過を書くか。環境変数 MELTYPE_TIP_LOG=1 か、データフォルダーに tip-log という空のファイルがあるとき
fn log_enabled() -> bool {
    static ENABLED: OnceLock<bool> = OnceLock::new();
    *ENABLED.get_or_init(|| {
        log_allowed()
            && (std::env::var("MELTYPE_TIP_LOG").is_ok_and(|v| v.starts_with('1'))
                || std::env::var_os("LOCALAPPDATA").is_some_and(|dir| std::path::Path::new(&dir).join(r"Meltype\tip-log").exists()))
    })
}

pub fn write_log(message: std::fmt::Arguments) {
    if log_enabled() {
        append(message);
    }
}

/// tip-log の設定にかかわらず tip.log に書く (panic など、後から調べる手がかりが要るもの)
pub fn write_error(message: std::fmt::Arguments) {
    if log_allowed() {
        append(message);
    }
}

fn append(message: std::fmt::Arguments) {
    let Some(dir) = std::env::var_os("LOCALAPPDATA") else { return };
    let Ok(mut file) = std::fs::OpenOptions::new().append(true).create(true).open(std::path::Path::new(&dir).join(r"Meltype\tip.log")) else {
        return;
    };
    let now = unsafe { windows::Win32::System::SystemInformation::GetLocalTime() };
    let _ = writeln!(
        file,
        "{:02}:{:02}:{:02}.{:03} [{} {}] {}\r",
        now.wHour,
        now.wMinute,
        now.wSecond,
        now.wMilliseconds,
        process_name(),
        unsafe { GetCurrentThreadId() },
        message
    );
}

macro_rules! log {
    ($($arg:tt)*) => { $crate::tip::module::write_log(format_args!($($arg)*)) };
}
pub(crate) use log;
