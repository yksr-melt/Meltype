// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! Meltype.exe の応答 (ImeOutput・SessionResult.ToJson)。
//! FrontProtocolTests が、本体の出す項目とこのファイルの pub のフィールド名を突き合わせる。

use serde::{Deserialize, Deserializer};

use crate::text::Wide;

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
