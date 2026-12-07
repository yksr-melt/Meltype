// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! Meltype.exe (TipServer) とのパイプの 1 メッセージ = 1 JSON。
//! 要求は TipServer.cs の TipRequest、応答は src/Meltype.Core/Ime/ImeProtocol.cs の ImeOutput と SessionResult.ToJson が定義する。
//! 別ビルドの impl とは通信しない (Meltype.exe が `{"stale":true}` を返す) ので、後方互換性は要らない。

use serde::{Deserialize, Deserializer, Serialize};

use crate::text::Wide;

/// ImeHost.Version
const PROTOCOL_VERSION: u32 = 1;

/// 画面上の四角形 (物理ピクセル)。
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct Rect {
    pub left: i32,
    pub top: i32,
    pub right: i32,
    pub bottom: i32,
}

impl Rect {
    pub fn is_empty(&self) -> bool {
        self.bottom <= self.top
    }

    /// 入力位置として使える高さか。200 以上は、入力欄全体など、キャレットでない四角形を返すアプリがあるため使わない
    pub fn is_caret(&self) -> bool {
        !self.is_empty() && self.bottom.saturating_sub(self.top) < 200
    }
}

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
    /// 入力を覚えないように求める欄 (IS_PRIVATE)
    pub private: bool,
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
            #[serde(skip_serializing_if = "Option::is_none")]
            traits: Option<[&'a str; 1]>,
        }
        let json = match self {
            Field::Password => Json { before: None, after: None, composing: None, selection: None, traits: Some(["Password"]) },
            Field::PrivateUnread => Json { before: None, after: None, composing: None, selection: None, traits: Some(["Private"]) },
            Field::Read(text) => Json {
                before: text.surrounding.as_ref().map(|(before, _)| before.as_str()),
                after: text.surrounding.as_ref().map(|(_, after)| after.as_str()),
                composing: Some(text.composing),
                selection: text.selection.as_deref().filter(|s| !s.is_empty()),
                traits: text.private.then_some(["Private"]),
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
    pub fn windows(scan: u32, extended: bool) -> Self {
        Physical { kind: "Windows", scan, extended }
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
    /// クリック・別の入力欄への移動など、キーによらずキャレットが動いた
    pub fn moved(focus_left: bool) -> Self {
        Caret { moved: true, passed_key: Some(0), focus_left, ..Caret::default() }
    }
}

fn is_zero(value: &u32) -> bool {
    *value == 0
}

/// Meltype.exe の応答。
pub enum Response {
    Output(Box<Output>),
    /// この impl は Meltype.exe と別ビルド (stub に差し替えを求める)
    Stale,
}

impl Response {
    /// 読めなければ None (版の違う Meltype.exe・パースできない要求への `{"active":false}`)
    pub fn parse(json: &[u8]) -> Option<Self> {
        #[derive(Deserialize)]
        struct Stale {
            stale: bool,
        }
        if let Ok(output) = serde_json::from_slice::<Output>(json) {
            return Some(Response::Output(Box::new(output)));
        }
        serde_json::from_slice::<Stale>(json).ok().filter(|s| s.stale).map(|_| Response::Stale)
    }
}

/// 背景の変換の結果の世代 (`{"wait":…}` の応答)
pub fn parse_generation(json: &[u8]) -> Option<i64> {
    #[derive(Deserialize)]
    struct Generation {
        generation: i64,
    }
    serde_json::from_slice::<Generation>(json).ok().map(|g| g.generation)
}

// 応答 (FrontProtocolTests が、本体の出す項目とこのフィールド名を突き合わせる)

/// ImeOutput。version は読まない (別ビルドの Meltype.exe とは stale で分かれる)
#[derive(Deserialize, Clone, Debug)]
#[serde(rename_all = "camelCase")]
pub struct Output {
    pub state: State,
    pub result: Outcome,
    /// Meltype.exe の設定「スムーズカーソル」。TipServer が足す
    #[serde(default)]
    pub smooth_caret: bool,
}

/// ImeState。revision は読まない (要求と応答は 1 本のパイプで同期に 1 往復するので、古い状態が後から届かない)。
/// modeIndicatorMs は Meltype.exe (TipServer) が使う
#[derive(Deserialize, Clone, Debug, PartialEq)]
#[serde(rename_all = "camelCase")]
pub struct State {
    pub handles_input: bool,
    pub ime_open: bool,
    pub language_mode: LanguageMode,
    pub capture: Capture,
}

#[derive(Deserialize, Clone, Copy, Debug, PartialEq, Eq)]
pub enum LanguageMode {
    Japanese,
    Alphanumeric,
}

/// ImeCapture。altKeys・keyReleases は Meltype.exe (TipServer) が使う
#[derive(Deserialize, Clone, Debug, PartialEq)]
#[serde(rename_all = "camelCase")]
pub struct Capture {
    pub printable_ascii: bool,
    pub printable_ascii_except: String,
    pub kana_keys: Vec<u8>,
    pub shortcuts: Vec<Shortcut>,
    pub ctrl_keys_while_composing: Vec<Shortcut>,
}

/// ImeShortcut。modifiers は Shift=1, Ctrl=2, Alt=4, Win=8
#[derive(Deserialize, Clone, Copy, Debug, PartialEq, Eq)]
pub struct Shortcut {
    pub vk: u8,
    #[serde(deserialize_with = "modifier_bits")]
    pub modifiers: u8,
}

/// SessionResult。
#[derive(Deserialize, Clone, Debug, Default)]
#[serde(rename_all = "camelCase")]
pub struct Outcome {
    pub consumed: bool,
    pub commits: Vec<Commit>,
    pub view: Option<View>,
}

/// TextEdit。insertByPaste はキーを送って入れるフロント (Meltype キーボード) だけが使う
#[derive(Deserialize, Clone, Debug)]
#[serde(rename_all = "camelCase")]
pub struct Commit {
    pub text: Wide,
    pub remove_before: Option<Wide>,
    pub current_word: Option<Wide>,
    pub move_caret_back: usize,
}

/// CompositionView (SessionResult.ForFront)。
#[derive(Deserialize, Clone, Debug)]
#[serde(rename_all = "camelCase")]
pub struct View {
    pub text: Wide,
    pub converting: bool,
    pub clauses: Vec<Wide>,
    #[serde(deserialize_with = "index")]
    pub selected_clause: Option<usize>,
    pub caret_back: usize,
    pub hint: Wide,
    pub spelling_suggestion: Option<Wide>,
    pub typed_keys: Option<Wide>,
    /// Meltype.exe の設定「候補の文字の大きさ」「候補のフォント」。TipServer が Meltype IME への応答にだけ足す
    #[serde(default)]
    pub candidate_scale_percent: Option<u32>,
    #[serde(default)]
    pub candidate_font: Option<Wide>,
    pub candidates: Option<Candidates>,
}

#[derive(Deserialize, Clone, Debug, PartialEq)]
#[serde(rename_all = "camelCase")]
pub struct Candidates {
    pub items: Vec<Wide>,
    pub notes: Vec<Option<Wide>>,
    pub colors: Vec<Option<String>>,
    pub numbered: bool,
    #[serde(deserialize_with = "index")]
    pub selected: Option<usize>,
    pub selected_meaning: Option<Wide>,
    pub meaning_delay_ms: u32,
}

// 応答ここまで

/// -1 を「無し」として読む
fn index<'de, D: Deserializer<'de>>(deserializer: D) -> Result<Option<usize>, D::Error> {
    let value = i64::deserialize(deserializer)?;
    Ok(usize::try_from(value).ok())
}

fn modifier_bits<'de, D: Deserializer<'de>>(deserializer: D) -> Result<u8, D::Error> {
    let value = u8::deserialize(deserializer)?;
    if value > 15 {
        return Err(serde::de::Error::custom("修飾キーは Shift・Ctrl・Alt・Win の 4 ビット"));
    }
    Ok(value)
}

#[cfg(test)]
mod tests {
    use super::*;

    const OUTPUT: &str = r#"{"version":1,"state":{"handlesInput":true,"imeOpen":true,"languageMode":"Japanese","modeIndicatorMs":0,
        "capture":{"printableAscii":true,"printableAsciiExcept":"l","kanaKeys":[],"shortcuts":[{"vk":25,"modifiers":0},{"vk":32,"modifiers":1}],
        "ctrlKeysWhileComposing":[{"vk":72,"modifiers":2}],"keyReleases":false,"altKeys":false},"revision":3},
        "result":{"consumed":true,"commits":[{"text":"今日","removeBefore":null,"currentWord":null,"moveCaretBack":0,"insertByPaste":false}],
        "view":{"text":"は","converting":true,"clauses":["は"],"selectedClause":0,"caretBack":0,"hint":"","spellingSuggestion":null,"typedKeys":null,
        "candidates":{"items":["は","葉"],"notes":[null,"英訳"],"colors":[null,null],"numbered":true,"selected":-1,"selectedMeaning":null,"meaningDelayMs":1500}}},
        "smoothCaret":true}"#;

    #[test]
    fn reads_output() {
        let Some(Response::Output(output)) = Response::parse(OUTPUT.as_bytes()) else { panic!("読めない") };
        assert!(output.state.handles_input);
        assert_eq!(output.state.language_mode, LanguageMode::Japanese);
        assert_eq!(output.state.capture.shortcuts[1], Shortcut { vk: 32, modifiers: 1 });
        assert_eq!(output.result.commits[0].text, Wide::from("今日"));
        let view = output.result.view.unwrap();
        assert_eq!(view.selected_clause, Some(0));
        let candidates = view.candidates.unwrap();
        assert_eq!(candidates.selected, None);
        assert_eq!(candidates.notes[1], Some(Wide::from("英訳")));
        assert!(output.smooth_caret);
    }

    #[test]
    fn tells_stale_from_unreadable() {
        assert!(matches!(Response::parse(br#"{"stale":true}"#), Some(Response::Stale)));
        assert!(Response::parse(br#"{"active":false,"version":1}"#).is_none());
        assert!(Response::parse(b"not json").is_none());
    }

    #[test]
    fn rejects_modifiers_outside_four_bits() {
        let json = OUTPUT.replace(r#"{"vk":25,"modifiers":0}"#, r#"{"vk":25,"modifiers":16}"#);
        assert!(Response::parse(json.as_bytes()).is_none());
    }

    #[test]
    fn writes_key_event_with_anchor() {
        let field = Field::Read(FieldText { surrounding: Some(("前".into(), "後".into())), composing: false, selection: None, private: true });
        let key = Key { vk: 0x41, ch: 'a' as u32, physical: Some(Physical::windows(0x1E, false)), ..Key::default() };
        let event = Event::new("1-2-3", true, Some(&field), EventKind::KeyPressed { key });
        let anchor = Rect { left: 10, top: 20, right: 11, bottom: 40 };
        let json = Request::Event { thread: 7, anchor: Some(anchor), event }.to_json("ABC");
        assert_eq!(
            json,
            r#"{"impl":"ABC","thread":7,"x":10,"y":44,"caret":[10,20,11,40],"event":{"version":1,"instance":"1-2-3","imeOpen":true,"field":{"before":"前","after":"後","composing":false,"traits":["Private"]},"type":"KeyPressed","key":{"vk":65,"ch":97,"physical":{"type":"Windows","scan":30,"extended":false},"shift":false,"ctrl":false,"alt":false,"command":false}}}"#
        );
    }

    #[test]
    fn omits_anchor_that_is_not_a_caret() {
        let event = Event::new("i", false, Some(&Field::Password), EventKind::StateRequested);
        let tall = Rect { left: 0, top: 0, right: 100, bottom: 400 };
        let json = Request::Event { thread: 1, anchor: Some(tall), event }.to_json("A");
        assert_eq!(
            json,
            r#"{"impl":"A","thread":1,"event":{"version":1,"instance":"i","imeOpen":false,"field":{"traits":["Password"]},"type":"StateRequested"}}"#
        );
    }

    #[test]
    fn writes_caret_moved_by_focus() {
        let event = Event::new("i", true, None, EventKind::CommitRequested { caret: Some(Caret::moved(true)) });
        let json = Request::Event { thread: 1, anchor: None, event }.to_json("A");
        assert!(json.ends_with(r#""type":"CommitRequested","caret":{"moved":true,"passedKey":0,"focusLeft":true}}}"#), "{json}");
    }

    #[test]
    fn writes_control_requests() {
        assert_eq!(Request::Wait { generation: -1 }.to_json("A"), r#"{"impl":"A","wait":-1}"#);
        assert_eq!(Request::OpenSettings.to_json("A"), r#"{"impl":"A","openSettings":true}"#);
        assert_eq!(parse_generation(br#"{"generation":4}"#), Some(4));
    }
}
