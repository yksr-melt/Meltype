// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! Meltype.exe への要求 (TipServer.cs の TipRequest と、その中の ImeEvent)。

use std::ops::BitOr;

use serde::Serialize;

use super::Rect;
use crate::keys::ScanCode;
/// ImeHost.Version
const PROTOCOL_VERSION: u32 = 1;

/// Meltype.exe への要求。どの要求にも、この impl の SHA-256 (impl のフォルダー名) を付ける (TipBuild.Matches が照合する)
pub enum Request<'a> {
    /// 出来事 (ImeEvent)。thread は入力スレッド。anchor は入力モードを表示する位置で、Meltype.exe が使い、本体には渡さない
    Event { thread: u32, anchor: Option<Rect>, event: Event<'a> },
    /// スムーズカーソル: 編集後のキャレットの位置だけ
    Caret { thread: u32, caret: Rect },
    /// タスクバーのボタンの右クリック: Meltype.exe が「Meltype」を開く
    OpenSettings,
    /// 背景の変換の結果を、世代が generation から変わるまで待つ (未取得なら -1)
    Wait { generation: i64 },
    /// impl が panic した (message は場所と内容)。Meltype.exe がログに書き、通知を出す
    Panic { message: &'a str },
}

impl Request<'_> {
    pub fn to_json(&self, implementation: &str) -> String {
        #[derive(Serialize)]
        struct Envelope<'a, T: Serialize> {
            #[serde(rename = "impl")]
            implementation: &'a str,
            #[serde(flatten)]
            body: T,
        }
        #[derive(Serialize)]
        struct EventBody<'a> {
            thread: u32,
            #[serde(skip_serializing_if = "Option::is_none")]
            x: Option<i32>,
            #[serde(skip_serializing_if = "Option::is_none")]
            y: Option<i32>,
            #[serde(skip_serializing_if = "Option::is_none")]
            caret: Option<[i32; 4]>,
            event: &'a Event<'a>,
        }
        #[derive(Serialize)]
        struct CaretBody {
            thread: u32,
            caret: [i32; 4],
        }
        #[derive(Serialize)]
        #[serde(rename_all = "camelCase")]
        struct OpenSettingsBody {
            open_settings: bool,
        }
        #[derive(Serialize)]
        struct WaitBody {
            wait: i64,
        }
        #[derive(Serialize)]
        struct PanicBody<'a> {
            panic: &'a str,
        }
        let corners = |r: &Rect| [r.left, r.top, r.right, r.bottom];
        let json = match self {
            Request::Event { thread, anchor, event } => {
                let anchor = anchor.filter(Rect::is_caret);
                serde_json::to_string(&Envelope {
                    implementation,
                    body: EventBody {
                        thread: *thread,
                        // 入力モードの表示は、キャレットの左下から少し離す
                        x: anchor.map(|a| a.left),
                        y: anchor.map(|a| a.bottom.saturating_add(4)),
                        caret: anchor.as_ref().map(corners),
                        event,
                    },
                })
            }
            Request::Caret { thread, caret } => {
                serde_json::to_string(&Envelope { implementation, body: CaretBody { thread: *thread, caret: corners(caret) } })
            }
            Request::OpenSettings => serde_json::to_string(&Envelope { implementation, body: OpenSettingsBody { open_settings: true } }),
            Request::Wait { generation } => serde_json::to_string(&Envelope { implementation, body: WaitBody { wait: *generation } }),
            Request::Panic { message } => serde_json::to_string(&Envelope { implementation, body: PanicBody { panic: message } }),
        };
        // 文字列・数・真偽値だけなので、書き出しは失敗しない
        json.unwrap_or_default()
    }
}

/// ImeEvent。
#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Event<'a> {
    version: u32,
    instance: &'a str,
    ime_open: bool,
    #[serde(skip_serializing_if = "Option::is_none")]
    field: Option<&'a Field>,
    #[serde(flatten)]
    kind: EventKind,
}

impl<'a> Event<'a> {
    pub fn new(instance: &'a str, ime_open: bool, field: Option<&'a Field>, kind: EventKind) -> Self {
        Event { version: PROTOCOL_VERSION, instance, ime_open, field, kind }
    }
}

#[derive(Serialize)]
#[serde(tag = "type")]
pub enum EventKind {
    KeyPressed {
        key: Key,
    },
    KeyReleased {
        key: KeyRelease,
    },
    ModeToggleRequested,
    CommitRequested {
        #[serde(skip_serializing_if = "Option::is_none")]
        caret: Option<Caret>,
    },
    CommittedByApp {
        caret: Caret,
    },
    CandidateClicked {
        index: usize,
    },
    ConversionFinished,
    CaretMoved {
        caret: Caret,
    },
    StateRequested,
    InstanceDestroyed,
}

/// ImeField。
#[derive(Clone, Debug, PartialEq)]
pub enum Field {
    /// パスワード・暗証番号の欄。周辺の文字は読まない
    Password,
    /// 欄の種類を読めなかった。周辺の文字は送らず、学習だけを止める
    PrivateUnread,
    Read(FieldText),
}

#[derive(Clone, Debug, Default, PartialEq)]
pub struct FieldText {
    /// キャレット (変換中なら変換中の文字) の前と後ろ。読めなければ None (空の前は、本体は行の頭とみなす)
    pub surrounding: Option<(String, String)>,
    pub composing: bool,
    pub selection: Option<String>,
    pub traits: Traits,
}

/// 通常の入力欄の種類のうち、Core に知らせるもの (ImeTrait)。受け持つかは Core が決める
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct Traits {
    /// 入力を覚えないように求める欄 (IS_PRIVATE。ブラウザーのシークレット / InPrivate ウィンドウ)
    pub private: bool,
    /// 数字・電話番号の欄 (ブラウザーの type=number・type=tel・inputmode=numeric。確認コードの欄など)
    pub numeric: bool,
    /// メールアドレスの欄 (ブラウザーの type=email)
    pub email: bool,
}

/// ImeTrait のうち、DLL が送るもの
#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize)]
enum ImeTrait {
    Password,
    Private,
    Numeric,
    Email,
}

impl Traits {
    pub fn is_empty(self) -> bool {
        self == Traits::default()
    }

    fn iter(self) -> impl Iterator<Item = ImeTrait> {
        [(self.private, ImeTrait::Private), (self.numeric, ImeTrait::Numeric), (self.email, ImeTrait::Email)]
            .into_iter()
            .filter_map(|(has, ime_trait)| has.then_some(ime_trait))
    }
}

impl BitOr for Traits {
    type Output = Traits;

    fn bitor(self, other: Traits) -> Traits {
        Traits { private: self.private || other.private, numeric: self.numeric || other.numeric, email: self.email || other.email }
    }
}

impl Field {
    pub fn is_password(&self) -> bool {
        matches!(self, Field::Password)
    }
}

impl Serialize for Field {
    fn serialize<S: serde::Serializer>(&self, serializer: S) -> Result<S::Ok, S::Error> {
        #[derive(Serialize)]
        #[serde(rename_all = "camelCase")]
        struct Json<'a> {
            #[serde(skip_serializing_if = "Option::is_none")]
            before: Option<&'a str>,
            #[serde(skip_serializing_if = "Option::is_none")]
            after: Option<&'a str>,
            #[serde(skip_serializing_if = "Option::is_none")]
            composing: Option<bool>,
            #[serde(skip_serializing_if = "Option::is_none")]
            selection: Option<&'a str>,
            #[serde(skip_serializing_if = "Vec::is_empty")]
            traits: Vec<ImeTrait>,
        }
        let json = match self {
            Field::Password => Json { before: None, after: None, composing: None, selection: None, traits: vec![ImeTrait::Password] },
            Field::PrivateUnread => Json { before: None, after: None, composing: None, selection: None, traits: vec![ImeTrait::Private] },
            Field::Read(text) => Json {
                before: text.surrounding.as_ref().map(|(before, _)| before.as_str()),
                after: text.surrounding.as_ref().map(|(_, after)| after.as_str()),
                composing: Some(text.composing),
                selection: text.selection.as_deref().filter(|s| !s.is_empty()),
                traits: text.traits.iter().collect(),
            },
        };
        json.serialize(serializer)
    }
}

/// ImeKey。
#[derive(Serialize, Default)]
#[serde(rename_all = "camelCase")]
pub struct Key {
    pub vk: u32,
    pub ch: u32,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub physical: Option<Physical>,
    pub shift: bool,
    pub ctrl: bool,
    pub alt: bool,
    pub command: bool,
    #[serde(skip_serializing_if = "std::ops::Not::not")]
    pub caps_lock: bool,
    #[serde(skip_serializing_if = "std::ops::Not::not")]
    pub repeat: bool,
}

/// PhysicalKey (Windows のスキャンコード)。
#[derive(Serialize)]
pub struct Physical {
    #[serde(rename = "type")]
    kind: &'static str,
    scan: u32,
    extended: bool,
}

impl Physical {
    /// スキャンコードの無いキー (ほかのソフトが送り込んだキーなど) は None
    pub fn windows(scan: ScanCode) -> Option<Self> {
        (scan.code != 0).then_some(Physical { kind: "Windows", scan: scan.code, extended: scan.extended })
    }
}

/// ImeKeyRelease。
#[derive(Serialize)]
pub struct KeyRelease {
    pub vk: u32,
    pub interrupted: bool,
}

/// ImeCaret。
#[derive(Serialize, Default, Clone, Copy)]
#[serde(rename_all = "camelCase")]
pub struct Caret {
    pub moved: bool,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub passed_key: Option<u32>,
    #[serde(skip_serializing_if = "is_zero")]
    pub passed_char: u32,
    #[serde(skip_serializing_if = "std::ops::Not::not")]
    pub ctrl: bool,
    #[serde(skip_serializing_if = "std::ops::Not::not")]
    pub focus_entered: bool,
    #[serde(skip_serializing_if = "std::ops::Not::not")]
    pub focus_left: bool,
}

impl Caret {
    /// クリックなど、キーによらずキャレットが動いた
    pub fn moved() -> Self {
        Caret { moved: true, passed_key: Some(0), ..Caret::default() }
    }

    /// 入力欄から離れた
    pub fn left_field() -> Self {
        Caret { focus_left: true, ..Caret::moved() }
    }

    /// 入力欄に入った
    pub fn entered_field() -> Self {
        Caret { focus_entered: true, ..Caret::moved() }
    }
}

fn is_zero(value: &u32) -> bool {
    *value == 0
}
