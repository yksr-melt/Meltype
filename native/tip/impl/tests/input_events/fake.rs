// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! Meltype.exe の代わり。

use super::*;

/// 偽の Meltype.exe が受け取った出来事と、返す応答の決め方
#[derive(Default)]
pub(crate) struct Fake {
    pub(crate) toggle_requests: usize,
    /// Meltype.exe が受け持つか (一時停止していないか)
    pub(crate) handles_input: bool,
    pub(crate) revision: i64,
    pub(crate) caret_events: Vec<Value>,
    pub(crate) smooth_caret: bool,
    pub(crate) immediate_caret: Value,
    pub(crate) deferred_caret: Value,
    pub(crate) composing_test: bool,
    pub(crate) pending_text: String,
    pub(crate) committed_text: Vec<String>,
    pub(crate) composing_keys: Vec<bool>,
    /// 空でなければ、CommitRequested は表示中の文字ではなくこの文字を確定する (変換すると表示と確定が変わる場合)
    pub(crate) commit_result: String,
    pub(crate) app_commits: usize,
    /// CommitRequested が欄の事実を送ったか
    pub(crate) commit_fields: Vec<bool>,
    pub(crate) event_requests: usize,
}

pub(crate) type Shared = Arc<Mutex<Fake>>;

/// 開閉の事実をそのまま返し、toggle なら開閉を入れ替えて、入力モードの表示を求める
pub(crate) fn respond(fake: &Shared, request: &str) -> String {
    let Ok(message) = serde_json::from_str::<Value>(request) else { return "{}".into() };
    if message.get("wait").is_some() || message.get("openSettings").is_some() {
        return "{}".into();
    }
    let mut fake = fake.lock().unwrap();
    fake.event_requests += 1;
    let event = &message["event"];
    let kind = event["type"].as_str().unwrap_or_default();
    let vk = event["key"]["vk"].as_i64().unwrap_or(0);
    let mut commits = json!([]);
    let mut view = Value::Null;
    if fake.composing_test {
        if kind == "KeyPressed" && vk != 0xF3 {
            fake.composing_keys.push(event["field"]["composing"].as_bool().unwrap_or(false));
            if let Some(ch) = event["key"]["ch"].as_u64().and_then(|c| char::from_u32(c as u32)) {
                fake.pending_text.push(ch);
            }
        } else if kind == "CommitRequested" {
            let text = if fake.commit_result.is_empty() { fake.pending_text.clone() } else { fake.commit_result.clone() };
            fake.committed_text.push(text.clone());
            fake.commit_fields.push(!event["field"].is_null());
            commits = json!([{"text": text, "removeBefore": null, "currentWord": null, "moveCaretBack": 0, "insertByPaste": false}]);
            fake.pending_text.clear();
        } else if kind == "CommittedByApp" {
            fake.app_commits += 1;
            fake.pending_text.clear();
        }
        if !fake.pending_text.is_empty() {
            view = json!({"text": fake.pending_text, "converting": false, "clauses": [], "selectedClause": -1, "caretBack": 0, "hint": "",
                "spellingSuggestion": null, "typedKeys": null, "candidates": null});
        }
    }
    let toggle = kind == "ModeToggleRequested" || (kind == "KeyPressed" && vk == 0xF3);
    if toggle {
        fake.toggle_requests += 1;
    }
    if kind == "CaretMoved" {
        fake.caret_events.push(event["caret"].clone());
        fake.immediate_caret = message["caret"].clone();
    } else if event.is_null() {
        fake.deferred_caret = message["caret"].clone();
    }
    let open = event["imeOpen"].as_bool().unwrap_or(false) != toggle;
    fake.revision += 1;
    // l の打鍵は、アプリの編集からキャレットの通知を送るテストのためにアプリへ通す
    json!({
        "version": 1,
        "state": {"handlesInput": fake.handles_input, "imeOpen": open, "languageMode": if open { "Japanese" } else { "Alphanumeric" },
            "modeIndicatorMs": if toggle { 1200 } else { 0 },
            "capture": {"printableAscii": true, "printableAsciiExcept": "l", "kanaKeys": [], "shortcuts": [{"vk": 32, "modifiers": 0}],
                "ctrlKeysWhileComposing": [], "keyReleases": false, "altKeys": false},
            "revision": fake.revision},
        "result": {"consumed": true, "commits": commits, "view": view},
        "smoothCaret": fake.smooth_caret,
    })
    .to_string()
}

pub(crate) fn pipe_name() -> String {
    unsafe {
        let mut token = HANDLE::default();
        OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &mut token).unwrap();
        let mut size = 0u32;
        let _ = GetTokenInformation(token, TokenUser, None, 0, &mut size);
        let mut buffer = vec![0u64; (size as usize).div_ceil(8)];
        GetTokenInformation(token, TokenUser, Some(buffer.as_mut_ptr().cast()), size, &mut size).unwrap();
        let mut sid = PWSTR::null();
        ConvertSidToStringSidW((*(buffer.as_ptr() as *const TOKEN_USER)).User.Sid, &mut sid).unwrap();
        format!(r"\\.\pipe\Meltype.Tip.{}", sid.to_string().unwrap())
    }
}

pub(crate) fn create_pipe(name: &str, first: bool) -> Option<HANDLE> {
    let open = if first { PIPE_ACCESS_DUPLEX | FILE_FLAG_FIRST_PIPE_INSTANCE } else { PIPE_ACCESS_DUPLEX };
    let name = windows::core::HSTRING::from(name);
    let pipe = unsafe {
        CreateNamedPipeW(&name, open, PIPE_TYPE_MESSAGE | PIPE_READMODE_MESSAGE | PIPE_WAIT, PIPE_UNLIMITED_INSTANCES, 1 << 20, 1 << 20, 0, None)
    };
    (!pipe.is_invalid()).then_some(pipe)
}

/// つながりごとにスレッドを立て、1 メッセージずつ応答する。impl は入力・キャレット・背景の変換の待ち合わせで 3 本までつなぐ
pub(crate) fn serve(name: String, first: HANDLE, fake: Shared) {
    let first = Local(first);
    std::thread::spawn(move || {
        let mut pipe = first;
        loop {
            let connected = unsafe { ConnectNamedPipe(pipe.0, None) };
            if connected.is_err() && connected.as_ref().err().map(|e| e.code()) != Some(ERROR_PIPE_CONNECTED.to_hresult()) {
                return;
            }
            let fake = fake.clone();
            let connection = pipe;
            std::thread::spawn(move || {
                let connection = connection;
                loop {
                    let mut request = Vec::new();
                    let mut buffer = vec![0u8; 64 * 1024];
                    loop {
                        let mut read = 0u32;
                        let result = unsafe { ReadFile(connection.0, Some(&mut buffer), Some(&mut read), None) };
                        request.extend_from_slice(&buffer[..read as usize]);
                        match result {
                            Ok(()) => break,
                            Err(e) if e.code() == ERROR_MORE_DATA.to_hresult() => continue,
                            Err(_) => return,
                        }
                    }
                    let response = respond(&fake, &String::from_utf8_lossy(&request));
                    if unsafe { WriteFile(connection.0, Some(response.as_bytes()), None, None) }.is_err() {
                        return;
                    }
                }
            });
            let Some(next) = create_pipe(&name, false) else { return };
            pipe = Local(next);
        }
    });
}
