// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

use super::*;
use crate::text::Wide;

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
    assert_eq!(output.state.capture.shortcuts[1], Shortcut { vk: 32, modifiers: crate::keys::Modifiers::SHIFT });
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
fn tells_accepted_from_refused() {
    assert!(parse_accepted(b"{}"));
    assert!(!parse_accepted(br#"{"stale":true}"#));
    assert!(!parse_accepted(br#"{"active":false,"consumed":false,"commits":[],"view":null}"#));
    assert!(!parse_accepted(b"not json"));
}

#[test]
fn rejects_modifiers_outside_four_bits() {
    let json = OUTPUT.replace(r#"{"vk":25,"modifiers":0}"#, r#"{"vk":25,"modifiers":16}"#);
    assert!(Response::parse(json.as_bytes()).is_none());
}

#[test]
fn writes_key_event_with_anchor() {
    let field = Field::Read(FieldText {
        surrounding: Some(("前".into(), "後".into())),
        composing: false,
        selection: None,
        traits: Traits { private: true, ..Traits::default() },
    });
    let key = Key { vk: 0x41, ch: 'a' as u32, physical: Physical::windows(crate::keys::ScanCode { code: 0x1E, extended: false }), ..Key::default() };
    let event = Event::new("1-2-3", true, Some(&field), EventKind::KeyPressed { key });
    let anchor = Rect { left: 10, top: 20, right: 11, bottom: 40 };
    let json = Request::Event { thread: 7, anchor: Some(anchor), event }.to_json("ABC");
    assert_eq!(
        json,
        r#"{"impl":"ABC","thread":7,"x":10,"y":44,"caret":[10,20,11,40],"event":{"version":1,"instance":"1-2-3","imeOpen":true,"field":{"before":"前","after":"後","composing":false,"traits":["Private"]},"type":"KeyPressed","key":{"vk":65,"ch":97,"physical":{"type":"Windows","scan":30,"extended":false},"shift":false,"ctrl":false,"alt":false,"command":false}}}"#
    );
}

#[test]
fn writes_numeric_and_email_traits() {
    let field = Field::Read(FieldText { traits: Traits { numeric: true, email: true, ..Traits::default() }, ..FieldText::default() });
    let json = serde_json::to_string(&field).unwrap();
    assert_eq!(json, r#"{"composing":false,"traits":["Numeric","Email"]}"#);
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
    let event = Event::new("i", true, None, EventKind::CommitRequested { caret: Some(Caret::left_field()) });
    let json = Request::Event { thread: 1, anchor: None, event }.to_json("A");
    assert!(json.ends_with(r#""type":"CommitRequested","caret":{"moved":true,"passedKey":0,"focusLeft":true}}}"#), "{json}");
}

#[test]
fn writes_control_requests() {
    assert_eq!(Request::Wait { generation: -1 }.to_json("A"), r#"{"impl":"A","wait":-1}"#);
    assert_eq!(Request::OpenSettings.to_json("A"), r#"{"impl":"A","openSettings":true}"#);
    assert_eq!(Request::Panic { message: "panicked at a.rs:1:1:\n\"x\"" }.to_json("A"), r#"{"impl":"A","panic":"panicked at a.rs:1:1:\n\"x\""}"#);
    assert_eq!(parse_generation(br#"{"generation":4}"#), Some(4));
}
