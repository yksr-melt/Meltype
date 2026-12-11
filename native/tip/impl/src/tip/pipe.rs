// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! Meltype.exe (TipServer) との名前付きパイプ `\\.\pipe\Meltype.Tip.<ユーザーの SID>` (テストは別の名前を渡す)。1 要求 1 応答で、待つのは決まった時間まで。

use std::time::{Duration, Instant};

use windows::Win32::Foundation::{
    ERROR_BROKEN_PIPE, ERROR_IO_PENDING, ERROR_MORE_DATA, ERROR_NO_DATA, ERROR_PIPE_BUSY, ERROR_PIPE_NOT_CONNECTED, GENERIC_READ, HANDLE, HLOCAL,
    LocalFree, WAIT_OBJECT_0, WIN32_ERROR,
};
use windows::Win32::Security::Authorization::{ConvertSidToStringSidW, GetSecurityInfo, SE_KERNEL_OBJECT};
use windows::Win32::Security::{
    EqualSid, GetTokenInformation, OWNER_SECURITY_INFORMATION, PSECURITY_DESCRIPTOR, PSID, TOKEN_QUERY, TOKEN_USER, TokenUser,
};
use windows::Win32::Storage::FileSystem::{
    CreateFileW, FILE_FLAG_OVERLAPPED, FILE_FLAGS_AND_ATTRIBUTES, FILE_SHARE_NONE, FILE_WRITE_ATTRIBUTES, FILE_WRITE_DATA, OPEN_EXISTING, ReadFile,
    SECURITY_IDENTIFICATION, SECURITY_SQOS_PRESENT, WriteFile,
};
use windows::Win32::System::IO::{CancelIoEx, GetOverlappedResult, OVERLAPPED};
use windows::Win32::System::Pipes::{GetNamedPipeServerProcessId, PIPE_READMODE_MESSAGE, SetNamedPipeHandleState, WaitNamedPipeW};
use windows::Win32::System::SystemServices::SECURITY_MANDATORY_MEDIUM_RID;
use windows::Win32::System::Threading::{
    CreateEventW, GetCurrentProcess, OpenProcess, OpenProcessToken, PROCESS_QUERY_LIMITED_INFORMATION, ResetEvent, WaitForSingleObject,
};
use windows::Win32::UI::WindowsAndMessaging::AllowSetForegroundWindow;
use windows::core::{HSTRING, PWSTR};

use crate::protocol::{Request, parse_accepted};

use super::handle::Owned;
use super::module::{implementation_id, integrity_of, log, own_integrity};

/// 応答の上限。超えたら読まずに切る (アプリのメモリを食いつぶさない)
const MAX_RESPONSE: usize = 1024 * 1024;

/// 応答を待つ時間と、時間切れの数え方
#[derive(Clone, Copy, Debug)]
pub enum Wait {
    /// 打鍵の応答。時間切れが続いたら、しばらくつながない
    Required(Duration),
    /// 失敗しても入力に困らない問い合わせ。待つ時間が短く時間切れになりやすいので、時間切れを数えない
    Optional(Duration),
}

impl Wait {
    fn timeout(self) -> Duration {
        match self {
            Wait::Required(timeout) | Wait::Optional(timeout) => timeout,
        }
    }
}

pub struct Pipe {
    /// つなぐ先のパイプの名前 (ふつうは meltype_exe())
    name: HSTRING,
    link: Link,
    /// 最後に時間切れになった時刻 (Wait::Optional の問い合わせは数えない)
    last_timeout: Option<Instant>,
}

enum Link {
    /// retry_after まではつなぎ直さない (Meltype.exe が動いていないときに、打鍵のたびに待たないように)
    Closed {
        retry_after: Option<Instant>,
    },
    Open {
        pipe: Owned,
        event: Owned,
    },
}

/// 送れなかった理由
enum Failure {
    /// 前のつながりが切れていた (Meltype.exe を起動し直した)。まだ何も届いていない
    Disconnected,
    TimedOut,
    Broken,
    /// つながらない (つなぎ直すまでの時間は open が決めた)
    Unreachable,
}

impl Pipe {
    pub fn new(name: HSTRING) -> Self {
        Pipe { name, link: Link::Closed { retry_after: None }, last_timeout: None }
    }

    /// 要求を送って応答を待つ。つながらない・時間切れなら None (次の呼び出しでつなぎ直す)
    pub fn transact(&mut self, request: &str, wait: Wait) -> Option<Vec<u8>> {
        let deadline = Instant::now() + wait.timeout();
        // 前からのつながりを使う (Meltype.exe を起動し直していたら、書き込みで切れていたと分かる)
        let reused = matches!(self.link, Link::Open { .. });
        match self.exchange(request.as_bytes(), deadline) {
            Ok(response) => Some(response),
            // まだ何も送っていないので、つなぎ直して 1 回だけ送り直す。
            // 送り直さないと、起動し直した後の最初のキーが、応答が無いときと同じく打った文字のまま入る
            Err(Failure::Disconnected) if reused => {
                log!("前のパイプが切れていたので、つなぎ直して送り直します");
                self.close();
                self.exchange(request.as_bytes(), deadline).map_err(|f| self.failed(f, wait)).ok()
            }
            Err(failure) => {
                self.failed(failure, wait);
                None
            }
        }
    }

    /// Meltype.exe に設定画面を開かせる (開くのは Meltype.exe。この DLL からはプロセスを起動しない)。Meltype.exe が受け付けたら true
    pub fn open_settings(&mut self, timeout: Duration) -> bool {
        // 前面のアプリにいるこのプロセスから、Meltype.exe に「Meltype」を前に出す権利を渡す
        if let Some(pid) = self.server_process_id() {
            let _ = unsafe { AllowSetForegroundWindow(pid) };
        }
        self.transact(&Request::OpenSettings.to_json(implementation_id()), Wait::Optional(timeout)).is_some_and(|reply| parse_accepted(&reply))
    }

    /// つないだ Meltype.exe のプロセス ID
    pub fn server_process_id(&mut self) -> Option<u32> {
        let (pipe, _) = self.connect()?;
        let mut pid = 0u32;
        unsafe { GetNamedPipeServerProcessId(pipe, &mut pid) }.ok()?;
        Some(pid)
    }

    pub fn close(&mut self) {
        self.close_until(None);
    }

    fn close_until(&mut self, retry_after: Option<Instant>) {
        if let Link::Open { pipe, .. } = &self.link {
            let _ = unsafe { CancelIoEx(pipe.0, None) };
        }
        self.link = Link::Closed { retry_after };
    }

    /// 書き込み・読み取りが時間内に終わらなかった。閉じる (閉じないと、遅れて来た応答を次の要求の応答として読んでしまう)。
    /// 応答しない Meltype.exe を毎回待つと、どのアプリでも打鍵のたびに止まるので、5 秒以内にまた時間切れになったら 3 秒つながない。
    /// 1 回だけなら閉じるだけにする (Meltype.exe の画面のスレッドが少しふさがっただけで 3 秒つながないと、その間に打ったキーが打った文字のまま入る)。
    fn failed(&mut self, failure: Failure, wait: Wait) {
        let now = Instant::now();
        match failure {
            Failure::TimedOut if matches!(wait, Wait::Required(_)) => {
                let repeated = self.last_timeout.is_some_and(|last| now - last < Duration::from_secs(5));
                self.last_timeout = Some(now);
                self.close_until(repeated.then(|| now + Duration::from_secs(3)));
            }
            Failure::TimedOut | Failure::Disconnected => self.close(),
            // 切られた (Meltype.exe が終わった・つながりが多すぎて断られた): すぐにはつなぎ直さない
            Failure::Broken => self.close_until(Some(now + Duration::from_secs(2))),
            Failure::Unreachable => {}
        }
    }

    fn connect(&mut self) -> Option<(HANDLE, HANDLE)> {
        if let Link::Closed { retry_after } = self.link {
            if retry_after.is_some_and(|at| Instant::now() < at) {
                return None;
            }
            match open(&self.name) {
                Ok((pipe, event)) => self.link = Link::Open { pipe, event },
                Err(retry) => {
                    self.link = Link::Closed { retry_after: Some(Instant::now() + retry) };
                    return None;
                }
            }
        }
        match &self.link {
            Link::Open { pipe, event } => Some((pipe.0, event.0)),
            Link::Closed { .. } => None,
        }
    }

    fn exchange(&mut self, request: &[u8], deadline: Instant) -> Result<Vec<u8>, Failure> {
        let (pipe, event) = self.connect().ok_or(Failure::Unreachable)?;
        let remaining = || deadline.saturating_duration_since(Instant::now());
        let mut overlapped = OVERLAPPED { hEvent: event, ..Default::default() };
        let _ = unsafe { ResetEvent(event) };
        if let Err(e) = unsafe { WriteFile(pipe, Some(request), None, Some(&mut overlapped)) }
            && e.code() != ERROR_IO_PENDING.to_hresult()
        {
            log!("パイプに書けません: {e}");
            return Err(if disconnected(e.code()) { Failure::Disconnected } else { Failure::Broken });
        }
        // WriteFile は ERROR_IO_PENDING を返し、切れていたことは終わるのを待って分かることが多い (#1112)
        finish(pipe, event, &mut overlapped, remaining()).map_err(|stall| match stall {
            Stall::Failed(code) if disconnected(code) => Failure::Disconnected,
            _ => {
                log!("パイプへの書き込みが終わりません");
                Failure::TimedOut
            }
        })?;

        let mut response = Vec::new();
        let mut buffer = vec![0u8; 16 * 1024];
        loop {
            let mut overlapped = OVERLAPPED { hEvent: event, ..Default::default() };
            let _ = unsafe { ResetEvent(event) };
            if let Err(e) = unsafe { ReadFile(pipe, Some(&mut buffer), None, Some(&mut overlapped)) }
                && e.code() != ERROR_IO_PENDING.to_hresult()
                && e.code() != ERROR_MORE_DATA.to_hresult()
            {
                log!("パイプから読めません: {e}");
                return Err(Failure::Broken);
            }
            let chunk = finish(pipe, event, &mut overlapped, remaining()).map_err(|_| {
                log!("Meltype.exe の応答が時間内に来ません");
                Failure::TimedOut
            })?;
            let (Chunk::Last(read) | Chunk::More(read)) = chunk;
            response.extend_from_slice(&buffer[..read as usize]);
            if response.len() > MAX_RESPONSE {
                log!("応答が大きすぎます");
                return Err(Failure::Broken);
            }
            if let Chunk::Last(_) = chunk {
                return Ok(response);
            }
        }
    }
}

fn disconnected(code: windows::core::HRESULT) -> bool {
    [ERROR_NO_DATA, ERROR_BROKEN_PIPE, ERROR_PIPE_NOT_CONNECTED].iter().any(|e| e.to_hresult() == code)
}

/// 非同期の読み書きで転送したバイト数
#[derive(Clone, Copy)]
enum Chunk {
    Last(u32),
    /// メッセージに続きがある (ERROR_MORE_DATA)
    More(u32),
}

/// 非同期の読み書きが終わらなかった
enum Stall {
    /// 時間内に終わらず、取り消した
    TimedOut,
    /// 時間内に失敗で終わった
    Failed(windows::core::HRESULT),
}

/// 非同期の読み書きが終わるのを待つ
fn finish(pipe: HANDLE, event: HANDLE, overlapped: &mut OVERLAPPED, timeout: Duration) -> Result<Chunk, Stall> {
    let mut transferred = 0u32;
    let millis = u32::try_from(timeout.as_millis()).unwrap_or(u32::MAX);
    if unsafe { WaitForSingleObject(event, millis) } != WAIT_OBJECT_0 {
        let _ = unsafe { CancelIoEx(pipe, Some(overlapped)) };
        // 取り消しが終わるまで待つ (overlapped と buffer をこの後で解放するため)
        let _ = unsafe { GetOverlappedResult(pipe, overlapped, &mut transferred, true) };
        return Err(Stall::TimedOut);
    }
    match unsafe { GetOverlappedResult(pipe, overlapped, &mut transferred, false) } {
        Ok(()) => Ok(Chunk::Last(transferred)),
        Err(e) if e.code() == ERROR_MORE_DATA.to_hresult() => Ok(Chunk::More(transferred)),
        Err(e) => Err(Stall::Failed(e.code())),
    }
}

/// \\.\pipe\Meltype.Tip.<ユーザーの SID> (TipServer.PipeName と同じ)
pub fn meltype_exe() -> HSTRING {
    let sid = own_user().and_then(|user| {
        let mut text = PWSTR::null();
        unsafe { ConvertSidToStringSidW(user.sid(), &mut text) }.ok()?;
        let sid = unsafe { text.to_string() }.ok();
        unsafe { LocalFree(Some(HLOCAL(text.0.cast()))) };
        sid
    });
    HSTRING::from(format!(r"\\.\pipe\Meltype.Tip.{}", sid.as_deref().unwrap_or("user")))
}

/// つなぐ。失敗したら、つなぎ直すまでの時間
fn open(name: &HSTRING) -> Result<(Owned, Owned), Duration> {
    // GENERIC_WRITE には FILE_APPEND_DATA (パイプでは「パイプを増やす」権限) が含まれ、ストアアプリにはその権限を渡していないので
    // 開けなくなる。読み書きと、メッセージ単位の読み取りにする (SetNamedPipeHandleState) のに要る権限だけにする
    let access = GENERIC_READ.0 | FILE_WRITE_DATA.0 | FILE_WRITE_ATTRIBUTES.0;
    // サーバーには、こちらの身元を確かめることだけを許す (なりすまして動くことはさせない)
    let flags = FILE_FLAGS_AND_ATTRIBUTES(FILE_FLAG_OVERLAPPED.0 | SECURITY_SQOS_PRESENT.0 | SECURITY_IDENTIFICATION.0);
    let create = || unsafe { CreateFileW(name, access, FILE_SHARE_NONE, None, OPEN_EXISTING, flags, None) };
    let pipe = match create() {
        Err(e) if e.code() == ERROR_PIPE_BUSY.to_hresult() && unsafe { WaitNamedPipeW(name, 100) }.as_bool() => create(),
        other => other,
    }
    .map_err(|e| {
        log!("パイプにつながりません: {e}");
        Duration::from_secs(2)
    })?;
    let pipe = Owned(pipe);
    match trusted(pipe.0) {
        Trust::Trusted => {}
        // 権限の違いは Meltype.exe を起動し直すまで変わらないので、しばらくつなぎ直さない
        Trust::Lower => {
            log!("このアプリは Meltype.exe より高い権限 (管理者など) で動いているので、つなぎません");
            return Err(Duration::from_secs(60));
        }
        Trust::Unknown => {
            log!("パイプの相手が Meltype.exe と確かめられないので、つなぎません (ほかのユーザーのプロセスか、このアプリより高い権限のプロセス)");
            return Err(Duration::from_secs(5));
        }
    }
    let mode = PIPE_READMODE_MESSAGE;
    let _ = unsafe { SetNamedPipeHandleState(pipe.0, Some(&mode), None, None) };
    let event = unsafe { CreateEventW(None, true, false, None) }.map_err(|_| Duration::from_secs(2))?;
    Ok((pipe, Owned(event)))
}

enum Trust {
    Trusted,
    /// 相手が自分より低い権限 (自分が管理者として動いている)
    Lower,
    Unknown,
}

/// つないだパイプのサーバーが、自分と同じユーザーの、整合性レベル Medium 以上で、自分より低くないプロセスか。
/// (Meltype.exe が動いていない間に、権限の低いプログラムが同じ名前のパイプを作って打鍵を受け取るのを防ぐ。
///  管理者として動いているアプリの打鍵を、ふつうの権限で動く Meltype.exe に渡さない。UAC を切っていて、
///  アプリも Meltype.exe も管理者として動いている PC では使える)
/// 自分が Low (ストアアプリ・サンドボックス) のときは、ほかのプロセスを調べられないので、パイプの所有者が自分と同じユーザーかだけを確かめる。
/// このときは、Meltype.exe が動いていない間に同じユーザーの Low のプロセスが同じ名前のパイプを作ると見分けられない (SECURITY.md)
fn trusted(pipe: HANDLE) -> Trust {
    let mut pid = 0u32;
    if unsafe { GetNamedPipeServerProcessId(pipe, &mut pid) }.is_err() {
        return Trust::Unknown;
    }
    let own = own_integrity().unwrap_or(0);
    let Ok(process) = (unsafe { OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid) }) else {
        return if own < SECURITY_MANDATORY_MEDIUM_RID as u32 && pipe_owned_by_self(pipe) { Trust::Trusted } else { Trust::Unknown };
    };
    let process = Owned(process);
    let mut token = HANDLE::default();
    // 相手の権限を調べられない (ほかのユーザーのプロセスか、このアプリより権限の高いプロセス。
    // UAC が有効な PC で Meltype.exe を管理者として動かすと、ふつうのアプリからはこうなる)。確かめられない相手にはつながない
    if unsafe { OpenProcessToken(process.0, TOKEN_QUERY, &mut token) }.is_err() {
        return Trust::Unknown;
    }
    let token = Owned(token);
    let same_user = match (user_of(token.0), own_user()) {
        (Some(theirs), Some(mine)) => unsafe { EqualSid(theirs.sid(), mine.sid()) }.is_ok(),
        _ => false,
    };
    let level = if same_user { integrity_of(token.0).unwrap_or(0) } else { 0 };
    let medium = SECURITY_MANDATORY_MEDIUM_RID as u32;
    if level >= medium && level >= own {
        Trust::Trusted
    } else if level >= medium {
        Trust::Lower
    } else {
        Trust::Unknown
    }
}

/// パイプの所有者が自分と同じユーザーか。所有者は Meltype.exe が自分のユーザーにして作り (TipServer.CreateSecurity)、ほかのユーザーは自分の SID を所有者にできない。
/// 整合性レベルの印は、Meltype.exe もストアアプリのために Low にしているので見ない。
/// 読むのに要る READ_CONTROL は、つなぐときの GENERIC_READ と、Meltype.exe がストアアプリに渡す権限に含まれる
fn pipe_owned_by_self(pipe: HANDLE) -> bool {
    let mut owner = PSID::default();
    let mut descriptor = PSECURITY_DESCRIPTOR::default();
    let status =
        unsafe { GetSecurityInfo(pipe, SE_KERNEL_OBJECT, OWNER_SECURITY_INFORMATION, Some(&mut owner), None, None, None, Some(&mut descriptor)) };
    if status != WIN32_ERROR(0) {
        return false;
    }
    let same = !owner.is_invalid() && own_user().is_some_and(|user| unsafe { EqualSid(owner, user.sid()) }.is_ok());
    unsafe { LocalFree(Some(HLOCAL(descriptor.0))) };
    same
}

/// トークンのユーザー (TOKEN_USER の入ったバッファー)
struct User(Vec<u64>);

impl User {
    fn sid(&self) -> PSID {
        unsafe { (*(self.0.as_ptr() as *const TOKEN_USER)).User.Sid }
    }
}

fn user_of(token: HANDLE) -> Option<User> {
    let mut size = 0u32;
    let _ = unsafe { GetTokenInformation(token, TokenUser, None, 0, &mut size) };
    let mut buffer = vec![0u64; (size as usize).div_ceil(8)];
    unsafe { GetTokenInformation(token, TokenUser, Some(buffer.as_mut_ptr().cast()), size, &mut size) }.ok()?;
    Some(User(buffer))
}

fn own_user() -> Option<User> {
    let mut token = HANDLE::default();
    unsafe { OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &mut token) }.ok()?;
    let token = Owned(token);
    user_of(token.0)
}
