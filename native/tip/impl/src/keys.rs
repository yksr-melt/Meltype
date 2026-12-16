// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! キーを受け取るか (TSF の OnTestKeyDown で、本体の処理を待たずに決める)。OS から読んだ事実だけを受け取る純粋関数。
//! 受け取ったキーを本体が使わなければ SendInput で送り直すしかなく、送り直したキーは届かないアプリがあり、後から打ったキーと順番が入れ替わる。
//! そのため本体が先に知らせたキー (ImeCapture) だけを受け取り、それ以外はアプリに通す (docs/dev/TSF_DESIGN.md「キーの流れ」)。

use serde::Deserialize;

use crate::protocol::{Capture, Shortcut};

pub const VK_SPACE: u8 = 0x20;
pub const VK_CAPS_LOCK: u8 = 0x14;
/// 半角/全角。JIS の半角/全角キーは単独押しで 0xF3 の解放と 0xF4 の押下、Alt との組み合わせで 0x19 の押下を通知する。US の Alt+` も 0x19 になる
pub const VK_HANKAKU: u8 = 0x19;
pub const VK_GRAVE: u8 = 0xC0;
/// カタカナ/ひらがな キー。Windows は VK_OEM_COPY (0xF2)、ほかの OS のフロントは VK_KANA (0x15) で送るので 0x15 にそろえる
pub const VK_KANA: u8 = 0x15;
pub const VK_EISU: u8 = 0xF0;

/// 押している修飾キー。JSON では Meltype.Input.ShortcutModifiers のビット (Shift=1, Ctrl=2, Alt=4, Win=8)
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq, Deserialize)]
#[serde(try_from = "u8")]
pub struct Modifiers {
    pub shift: bool,
    pub ctrl: bool,
    pub alt: bool,
    pub win: bool,
}

impl Modifiers {
    pub const NONE: Modifiers = Modifiers { shift: false, ctrl: false, alt: false, win: false };
    pub const SHIFT: Modifiers = Modifiers { shift: true, ..Modifiers::NONE };
    pub const ALT: Modifiers = Modifiers { alt: true, ..Modifiers::NONE };

    /// Ctrl・Alt・Windows キーのどれかを押している (ショートカットとしてアプリに渡すキー)
    pub fn system(self) -> bool {
        self.ctrl || self.alt || self.win
    }

    /// TSF の修飾キー (TF_MOD_*: Alt=1, Ctrl=2, Shift=4)。Win は TSF では表せない
    fn tsf(self) -> u32 {
        u32::from(self.alt) | u32::from(self.ctrl) << 1 | u32::from(self.shift) << 2
    }
}

impl TryFrom<u8> for Modifiers {
    type Error = &'static str;

    fn try_from(bits: u8) -> Result<Self, Self::Error> {
        if bits > 0b1111 {
            return Err("修飾キーは Shift・Ctrl・Alt・Win の 4 ビット");
        }
        Ok(Modifiers { shift: bits & 1 != 0, ctrl: bits & 2 != 0, alt: bits & 4 != 0, win: bits & 8 != 0 })
    }
}

pub fn normalize(vk: u8) -> u8 {
    match vk {
        0xF3 | 0xF4 => VK_HANKAKU,
        0xF2 => VK_KANA,
        _ => vk,
    }
}

/// キーボードの物理キー
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct ScanCode {
    pub code: u32,
    pub extended: bool,
}

/// US 配列の Alt + ` は 0x19 で届くので、物理キー (スキャンコード 0x29 で、今の配列で修飾なしなら ` を出すキー) なら ` に戻す。
/// grave_key: 今の配列で、スキャンコード 0x29 のキーが出す仮想キー
pub fn normalize_shortcut(vk: u8, scan: ScanCode, grave_key: Option<u8>) -> u8 {
    let grave = scan == ScanCode { code: 0x29, extended: false } && grave_key == Some(VK_GRAVE);
    if grave && normalize(vk) == VK_HANKAKU { VK_GRAVE } else { normalize(vk) }
}

/// 修飾キーだけのキー (Shift・Ctrl・Alt・Windows キー)
pub fn is_modifier(vk: u8) -> bool {
    matches!(vk, 0x10..=0x12 | 0xA0..=0xA5 | 0x5B | 0x5C)
}

impl Shortcut {
    pub fn matches(&self, vk: u8, modifiers: Modifiers) -> bool {
        !is_modifier(self.vk) && self.modifiers == modifiers && normalize(vk) == normalize(self.vk)
    }
}

/// 応答がまだ無い・つながらないときに受け取るキー: 日本語入力として文字と、入力モードのキー
/// (半角/全角・US 配列の Alt + `・JIS の半角/全角の 2 つのコード・英数・かな・Shift+Space)
pub fn fallback_capture() -> Capture {
    let shortcut = |vk, modifiers| Shortcut { vk, modifiers };
    Capture {
        printable_ascii: true,
        printable_ascii_except: String::new(),
        kana_keys: Vec::new(),
        shortcuts: vec![
            shortcut(VK_HANKAKU, Modifiers::NONE),
            shortcut(VK_GRAVE, Modifiers::ALT),
            shortcut(0xF3, Modifiers::NONE),
            shortcut(0xF4, Modifiers::NONE),
            shortcut(VK_EISU, Modifiers::NONE),
            shortcut(VK_KANA, Modifiers::NONE),
            shortcut(VK_SPACE, Modifiers::SHIFT),
        ],
        ctrl_keys_while_composing: Vec::new(),
    }
}

pub fn captures(capture: &Capture, vk: u8, modifiers: Modifiers) -> bool {
    capture.shortcuts.iter().any(|s| s.matches(vk, modifiers))
}

/// ITfKeystrokeMgr::PreserveKey に登録するキー
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct PreservedKey {
    pub vk: u8,
    pub edge: Edge,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Edge {
    Down(Modifiers),
    /// 受け取った主キーの解放。Alt を先に離しても対にするので、修飾キーによらない
    Up,
}

impl PreservedKey {
    /// TF_PRESERVEDKEY の uModifiers
    pub fn tsf_modifiers(&self) -> u32 {
        const TF_MOD_ON_KEYUP: u32 = 0x0200;
        const TF_MOD_IGNORE_ALL_MODIFIER: u32 = 0x0400;
        match self.edge {
            Edge::Down(modifiers) => modifiers.tsf(),
            Edge::Up => TF_MOD_ON_KEYUP | TF_MOD_IGNORE_ALL_MODIFIER,
        }
    }
}

/// 修飾キー付きの切り替えキー (Ctrl+Space など)。TSF に登録しないと IME に届かない。
/// grave_key: 今の配列で、スキャンコード 0x29 のキーが出す仮想キー (US 配列の Alt + ` は 0x19 で届く)
pub fn preserved_keys(shortcuts: &[Shortcut], grave_key: Option<u8>) -> Vec<PreservedKey> {
    let mut keys: Vec<PreservedKey> = Vec::new();
    // TSF は Win を表す修飾キーを持たないので、Win を含む組み合わせは通常のキーの通知で受け取る。
    // CapsLock は Meltype.exe のフックが止めて知らせる (TSF に届いた時点で OS がロックを切り替えている)
    for shortcut in shortcuts.iter().filter(|s| s.modifiers != Modifiers::NONE && !s.modifiers.win && !is_modifier(s.vk) && s.vk != VK_CAPS_LOCK) {
        let mut codes = vec![shortcut.vk];
        if normalize(shortcut.vk) == VK_HANKAKU || (shortcut.vk == VK_GRAVE && grave_key == Some(VK_GRAVE)) {
            codes.extend([VK_HANKAKU, 0xF3, 0xF4]);
        }
        if normalize(shortcut.vk) == VK_KANA {
            codes.push(0xF2);
        }
        for vk in codes {
            for edge in [Edge::Down(shortcut.modifiers), Edge::Up] {
                let key = PreservedKey { vk, edge };
                if !keys.contains(&key) {
                    keys.push(key);
                }
            }
        }
    }
    keys
}

/// アプリに通す理由
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Pass {
    Disabled,
    NotHandled,
    Menu,
    Shortcut,
    NoField,
    Numpad,
    NotCaptured,
}

/// 変換していないときのキーの扱い
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Idle {
    /// 受け取るように言われたキー (Space・入力モードのキーなど)。意味は本体が決める
    Shortcut,
    /// 受け取る文字。パスワード欄でなければ受け取る
    Text,
    Pass(Pass),
}

/// 変換中のキーの扱い
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Composing {
    Eat,
    /// Ctrl・Alt・Windows キーとの組み合わせ (Ctrl + S など): その場で確定してアプリに通す
    /// (受け取ってから送り直すと、送り直しが届かないアプリでキーが消える)。確定できなければ受け取り、キーの処理で確定してから送り直す
    CommitAndPass,
}

/// キーを押した時点の、このスレッドのフォーカス
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum Focus {
    #[default]
    Window,
    /// タスクバーのメニュー・ボタン (InTaskbar)
    Taskbar,
    /// Win32 のメニューを開いている
    Menu,
}

/// OS から読んだ、キーを押した時点の事実
#[derive(Clone, Copy, Debug, Default)]
pub struct KeyFacts {
    /// 正規化した仮想キー (normalize_shortcut)
    pub vk: u8,
    /// 押している修飾キー。alt は lParam の context code (Alt を押したまま届いた) も含む
    pub modifiers: Modifiers,
    /// そのキーで入力される文字 (Ctrl を除いて ToUnicode)
    pub ch: Option<char>,
    pub focus: Focus,
}

/// Meltype.exe がこの入力欄を受け持つか
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Server {
    /// まだ応答が無い・つながらない
    Unknown,
    Handles,
    /// 一時停止中・アプリ別設定で OFF など
    Ignores,
}

/// キーが届いた文書
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Document {
    /// 文書が無い (編集できないので、半角/全角 などで開閉だけを切り替える)
    Absent,
    /// IME を使わない文書 (ブラウザーの入力欄でない要素など)
    ImeDisabled,
    Editable,
}

/// タスクバーの XAML メニュー (Win+X など) のアクセスキーと Space による選択を、メニューに渡す (#2000)。
/// Space を入力モードのキーに割り当てていてもメニューを優先するので、ほかの判定より先に調べる
pub fn taskbar_key(key: &KeyFacts) -> bool {
    key.focus == Focus::Taskbar && key.modifiers == Modifiers::NONE && (key.vk == VK_SPACE || key.ch.is_some_and(|c| c.is_ascii_graphic()))
}

pub fn idle(capture: &Capture, server: Server, key: &KeyFacts, document: Document) -> Idle {
    // IME を使わない文書では、受け取るように言われたキーも通す。
    // 受け取っても本体に送らずにアプリへ送り直すだけで、送り直したキーは押したままの扱い (repeat) になり、離したことが二重に届く
    if document == Document::ImeDisabled {
        return Idle::Pass(Pass::Disabled);
    }
    if captures(capture, key.vk, key.modifiers) {
        return Idle::Shortcut;
    }
    if server == Server::Ignores {
        return Idle::Pass(Pass::NotHandled);
    }
    if key.focus == Focus::Menu {
        return Idle::Pass(Pass::Menu);
    }
    if key.modifiers.system() {
        return Idle::Pass(Pass::Shortcut);
    }
    if document == Document::Absent {
        return Idle::Pass(Pass::NoField);
    }
    // テンキーは ImeCapture の契約で受け取らない (受け取ってから入れ直すと、ファイル保存ダイアログのファイル名欄で数字が消える: #2388)
    if (0x60..=0x6F).contains(&key.vk) {
        return Idle::Pass(Pass::Numpad);
    }
    let kana = capture.kana_keys.contains(&key.vk);
    let text = capture.printable_ascii && key.ch.is_some_and(|c| c.is_ascii_graphic() && !capture.printable_ascii_except.contains(c));
    if kana || text { Idle::Text } else { Idle::Pass(Pass::NotCaptured) }
}

/// held: 実際に押している修飾キー (lParam の context code を含まない)
pub fn composing(capture: &Capture, key: &KeyFacts, held: Modifiers) -> Composing {
    if captures(capture, key.vk, key.modifiers) {
        return Composing::Eat;
    }
    // 変換中に本体が使う Ctrl+Enter・Ctrl+英字 (ctrlKeysWhileComposing) は送る
    let used = held.ctrl && !held.alt && !held.win && capture.ctrl_keys_while_composing.iter().any(|s| s.vk == key.vk);
    if held.system() && !used { Composing::CommitAndPass } else { Composing::Eat }
}

#[cfg(test)]
mod tests {
    use super::*;

    const CTRL: Modifiers = Modifiers { ctrl: true, ..Modifiers::NONE };
    const WIN: Modifiers = Modifiers { win: true, ..Modifiers::NONE };

    fn key(vk: u8, ch: Option<char>) -> KeyFacts {
        KeyFacts { vk, ch, ..KeyFacts::default() }
    }

    fn capture() -> Capture {
        Capture {
            printable_ascii: true,
            printable_ascii_except: "l".into(),
            kana_keys: vec![0xBF],
            shortcuts: vec![Shortcut { vk: VK_SPACE, modifiers: Modifiers::NONE }, Shortcut { vk: VK_SPACE, modifiers: CTRL }],
            ctrl_keys_while_composing: vec![Shortcut { vk: 0x48, modifiers: CTRL }],
        }
    }

    fn idle_in_field(key: &KeyFacts) -> Idle {
        idle(&capture(), Server::Handles, key, Document::Editable)
    }

    #[test]
    fn captures_printable_text_except_listed() {
        assert_eq!(idle_in_field(&key(0x41, Some('a'))), Idle::Text);
        assert_eq!(idle_in_field(&key(0x4C, Some('l'))), Idle::Pass(Pass::NotCaptured));
        assert_eq!(idle_in_field(&key(0x0D, Some('\r'))), Idle::Pass(Pass::NotCaptured));
    }

    #[test]
    fn captures_kana_keys_without_ascii() {
        // JIS 配列の Shift+0 (を) は ASCII の文字を出さない (#2703)
        assert_eq!(idle_in_field(&key(0xBF, None)), Idle::Text);
    }

    #[test]
    fn passes_numpad_digits() {
        assert_eq!(idle_in_field(&key(0x61, Some('1'))), Idle::Pass(Pass::Numpad));
    }

    #[test]
    fn shortcuts_win_over_not_handled_but_not_over_disabled() {
        let space = key(VK_SPACE, Some(' '));
        assert_eq!(idle(&capture(), Server::Ignores, &space, Document::Editable), Idle::Shortcut);
        assert_eq!(idle(&capture(), Server::Ignores, &key(0x41, Some('a')), Document::Editable), Idle::Pass(Pass::NotHandled));
        assert_eq!(idle(&capture(), Server::Handles, &space, Document::ImeDisabled), Idle::Pass(Pass::Disabled));
    }

    #[test]
    fn passes_ctrl_combinations_unless_listed() {
        let ctrl_s = KeyFacts { modifiers: CTRL, ..key(0x53, Some('s')) };
        assert_eq!(idle_in_field(&ctrl_s), Idle::Pass(Pass::Shortcut));
        let ctrl_space = KeyFacts { modifiers: CTRL, ..key(VK_SPACE, Some(' ')) };
        assert_eq!(idle_in_field(&ctrl_space), Idle::Shortcut);
    }

    #[test]
    fn commits_and_passes_ctrl_keys_while_composing() {
        let ctrl_s = KeyFacts { modifiers: CTRL, ..key(0x53, None) };
        assert_eq!(composing(&capture(), &ctrl_s, CTRL), Composing::CommitAndPass);
        let ctrl_h = KeyFacts { modifiers: CTRL, ..key(0x48, None) };
        assert_eq!(composing(&capture(), &ctrl_h, CTRL), Composing::Eat);
        assert_eq!(composing(&capture(), &key(0x0D, None), Modifiers::NONE), Composing::Eat);
    }

    #[test]
    fn taskbar_menu_gets_unmodified_text_and_space() {
        let a = KeyFacts { focus: Focus::Taskbar, ..key(0x41, Some('a')) };
        assert!(taskbar_key(&a));
        assert!(taskbar_key(&KeyFacts { focus: Focus::Taskbar, ..key(VK_SPACE, Some(' ')) }));
        assert!(!taskbar_key(&KeyFacts { modifiers: Modifiers::SHIFT, ..a }));
    }

    #[test]
    fn hankaku_codes_match_one_shortcut() {
        let hankaku = Shortcut { vk: VK_HANKAKU, modifiers: Modifiers::NONE };
        assert!(hankaku.matches(0xF3, Modifiers::NONE));
        assert!(hankaku.matches(0xF4, Modifiers::NONE));
        let grave_position = ScanCode { code: 0x29, extended: false };
        assert_eq!(normalize_shortcut(VK_HANKAKU, grave_position, Some(VK_GRAVE)), VK_GRAVE);
        assert_eq!(normalize_shortcut(VK_HANKAKU, grave_position, Some(0xF3)), VK_HANKAKU);
    }

    #[test]
    fn reads_modifier_bits() {
        assert_eq!(Modifiers::try_from(0b1010), Ok(Modifiers { ctrl: true, win: true, ..Modifiers::NONE }));
        assert!(Modifiers::try_from(16).is_err());
    }

    #[test]
    fn preserves_modified_shortcuts_with_their_key_ups() {
        let shortcuts = [
            Shortcut { vk: VK_SPACE, modifiers: CTRL },
            Shortcut { vk: VK_SPACE, modifiers: Modifiers::NONE },
            Shortcut { vk: 0x41, modifiers: WIN },
            Shortcut { vk: VK_CAPS_LOCK, modifiers: Modifiers::SHIFT },
        ];
        let keys = preserved_keys(&shortcuts, None);
        assert_eq!(keys, vec![PreservedKey { vk: VK_SPACE, edge: Edge::Down(CTRL) }, PreservedKey { vk: VK_SPACE, edge: Edge::Up }]);
        assert_eq!(keys.iter().map(PreservedKey::tsf_modifiers).collect::<Vec<_>>(), vec![2, 0x0600]);
        let alt_grave = preserved_keys(&[Shortcut { vk: VK_GRAVE, modifiers: Modifiers::ALT }], Some(VK_GRAVE));
        let downs: Vec<u8> = alt_grave.iter().filter(|k| k.edge != Edge::Up).map(|k| k.vk).collect();
        assert_eq!(downs, vec![VK_GRAVE, VK_HANKAKU, 0xF3, 0xF4]);
    }
}
