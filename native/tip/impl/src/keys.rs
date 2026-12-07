// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! キーを受け取るか (TSF の OnTestKeyDown で、本体の処理を待たずに決める)。OS から読んだ事実だけを受け取る純粋関数。
//! 受け取ったキーを本体が使わなければ SendInput で送り直すしかなく、送り直したキーは届かないアプリがあり、後から打ったキーと順番が入れ替わる。
//! そのため本体が先に知らせたキー (ImeCapture) だけを受け取り、それ以外はアプリに通す (docs/dev/TSF_DESIGN.md「キーの流れ」)。

use crate::protocol::{Capture, Shortcut};

pub const VK_SPACE: u8 = 0x20;
/// 半角/全角。JIS の半角/全角キーは単独押しで 0xF3 の解放と 0xF4 の押下、Alt との組み合わせで 0x19 の押下を通知する。US の Alt+` も 0x19 になる
pub const VK_HANKAKU: u8 = 0x19;
pub const VK_GRAVE: u8 = 0xC0;
/// カタカナ/ひらがな キー。Windows は VK_OEM_COPY (0xF2)、ほかの OS のフロントは VK_KANA (0x15) で送るので 0x15 にそろえる
pub const VK_KANA: u8 = 0x15;
pub const VK_EISU: u8 = 0xF0;

/// Meltype の修飾キーのビット (Meltype.Input.ShortcutModifiers): Shift=1, Ctrl=2, Alt=4, Win=8
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct Modifiers {
    pub shift: bool,
    pub ctrl: bool,
    pub alt: bool,
    pub win: bool,
}

impl Modifiers {
    pub fn bits(self) -> u8 {
        u8::from(self.shift) | u8::from(self.ctrl) << 1 | u8::from(self.alt) << 2 | u8::from(self.win) << 3
    }

    /// Ctrl・Alt・Windows キーのどれかを押している (ショートカットとしてアプリに渡すキー)
    pub fn system(self) -> bool {
        self.ctrl || self.alt || self.win
    }
}

pub fn normalize(vk: u8) -> u8 {
    match vk {
        0xF3 | 0xF4 => VK_HANKAKU,
        0xF2 => VK_KANA,
        _ => vk,
    }
}

/// US 配列の Alt + ` は 0x19 で届くので、物理キー (スキャンコード 0x29 で、修飾なしの仮想キーが `) で ` に戻す。
/// unmodified は今の配列でスキャンコード 0x29 が出す仮想キー
pub fn normalize_shortcut(vk: u8, scan: u32, extended: bool, unmodified: Option<u8>) -> u8 {
    if scan == 0x29 && !extended && unmodified == Some(VK_GRAVE) && normalize(vk) == VK_HANKAKU { VK_GRAVE } else { normalize(vk) }
}

/// 修飾キーだけのキー (Shift・Ctrl・Alt・Windows キー)
pub fn is_modifier(vk: u8) -> bool {
    matches!(vk, 0x10..=0x12 | 0xA0..=0xA5 | 0x5B | 0x5C)
}

impl Shortcut {
    pub fn matches(&self, vk: u8, modifiers: Modifiers) -> bool {
        !is_modifier(self.vk) && self.modifiers == modifiers.bits() && normalize(vk) == normalize(self.vk)
    }

    /// TSF の修飾キー (TF_MOD_*: Alt=1, Ctrl=2, Shift=4)。Win は TSF では表せない
    fn tsf_modifiers(&self) -> u32 {
        u32::from(self.modifiers & 4 != 0) | u32::from(self.modifiers & 2 != 0) << 1 | u32::from(self.modifiers & 1 != 0) << 2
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
            shortcut(VK_HANKAKU, 0),
            shortcut(VK_GRAVE, 4),
            shortcut(0xF3, 0),
            shortcut(0xF4, 0),
            shortcut(VK_EISU, 0),
            shortcut(VK_KANA, 0),
            shortcut(VK_SPACE, 1),
        ],
        ctrl_keys_while_composing: Vec::new(),
    }
}

pub fn captures(capture: &Capture, vk: u8, modifiers: Modifiers) -> bool {
    capture.shortcuts.iter().any(|s| s.matches(vk, modifiers))
}

const TF_MOD_ON_KEYUP: u32 = 0x0200;
const TF_MOD_IGNORE_ALL_MODIFIER: u32 = 0x0400;

/// ITfKeystrokeMgr::PreserveKey に登録するキー
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct PreservedKey {
    pub vk: u8,
    pub modifiers: u32,
}

impl PreservedKey {
    pub fn on_key_up(&self) -> bool {
        self.modifiers & TF_MOD_ON_KEYUP != 0
    }
}

/// 修飾キー付きの切り替えキー (Ctrl+Space など)。TSF に登録しないと IME に届かない。
/// grave_position: 今の配列の、スキャンコード 0x29 のキーが ` か (US 配列の Alt + ` が 0x19 で届く)
pub fn preserved_keys(shortcuts: &[Shortcut], grave_position: bool) -> Vec<PreservedKey> {
    let mut keys: Vec<PreservedKey> = Vec::new();
    // TSF は Win を表す修飾キーを持たないので、Win を含む組み合わせは通常のキーの通知で受け取る
    for shortcut in shortcuts.iter().filter(|s| s.modifiers != 0 && s.modifiers & 8 == 0 && !is_modifier(s.vk)) {
        let mut codes = vec![shortcut.vk];
        if normalize(shortcut.vk) == VK_HANKAKU || (shortcut.vk == VK_GRAVE && grave_position) {
            codes.extend([VK_HANKAKU, 0xF3, 0xF4]);
        }
        if normalize(shortcut.vk) == VK_KANA {
            codes.push(0xF2);
        }
        for vk in codes {
            // Alt を先に離しても、受け取った主キーの解放を対にする
            for modifiers in [shortcut.tsf_modifiers(), TF_MOD_ON_KEYUP | TF_MOD_IGNORE_ALL_MODIFIER] {
                let key = PreservedKey { vk, modifiers };
                if !keys.contains(&key) {
                    keys.push(key);
                }
            }
        }
    }
    keys
}

/// アプリに通す理由 (tip.log に書く)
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

/// OS から読んだ、キーを押した時点の事実
#[derive(Clone, Copy, Debug, Default)]
pub struct KeyFacts {
    /// 正規化した仮想キー (normalize_shortcut)
    pub vk: u8,
    /// 押している修飾キー。alt は lParam の context code (Alt を押したまま届いた) も含む
    pub modifiers: Modifiers,
    /// そのキーで入力される文字 (Ctrl を除いて ToUnicode。無ければ None)
    pub ch: Option<char>,
    /// フォーカスがタスクバーのメニュー・ボタンにある (InTaskbar)
    pub taskbar: bool,
    /// このスレッドで Win32 のメニューを開いている
    pub menu: bool,
}

/// タスクバーの XAML メニュー (Win+X など) のアクセスキーと Space による選択を、メニューに渡す (#2000)。
/// Space を入力モードのキーに割り当てていてもメニューを優先するので、ほかの判定より先に調べる
pub fn taskbar_key(key: &KeyFacts) -> bool {
    key.taskbar && key.modifiers == Modifiers::default() && (key.vk == VK_SPACE || key.ch.is_some_and(|c| c.is_ascii_graphic()))
}

/// handles: 本体が受け持つか (応答が無ければ None)。field_disabled: IME を使わない文書。has_field: 文書がある
pub fn idle(capture: &Capture, handles: Option<bool>, key: &KeyFacts, field_disabled: bool, has_field: bool) -> Idle {
    // IME を使わない文書 (ブラウザーの入力欄でない要素など) では、受け取るように言われたキーも通す。
    // 受け取っても本体に送らずにアプリへ送り直すだけで、送り直したキーは押したままの扱い (repeat) になり、離したことが二重に届く。
    // 文書が無いときは受け取る (編集できないので、半角/全角 などで開閉だけを切り替える)
    if field_disabled {
        return Idle::Pass(Pass::Disabled);
    }
    if captures(capture, key.vk, key.modifiers) {
        return Idle::Shortcut;
    }
    if handles == Some(false) {
        return Idle::Pass(Pass::NotHandled);
    }
    if key.menu {
        return Idle::Pass(Pass::Menu);
    }
    if key.modifiers.system() {
        return Idle::Pass(Pass::Shortcut);
    }
    if !has_field {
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

    fn key(vk: u8, ch: Option<char>) -> KeyFacts {
        KeyFacts { vk, ch, ..KeyFacts::default() }
    }

    fn capture() -> Capture {
        Capture {
            printable_ascii: true,
            printable_ascii_except: "l".into(),
            kana_keys: vec![0xBF],
            shortcuts: vec![Shortcut { vk: VK_SPACE, modifiers: 0 }, Shortcut { vk: VK_SPACE, modifiers: 2 }],
            ctrl_keys_while_composing: vec![Shortcut { vk: 0x48, modifiers: 2 }],
        }
    }

    #[test]
    fn captures_printable_text_except_listed() {
        assert_eq!(idle(&capture(), Some(true), &key(0x41, Some('a')), false, true), Idle::Text);
        assert_eq!(idle(&capture(), Some(true), &key(0x4C, Some('l')), false, true), Idle::Pass(Pass::NotCaptured));
        assert_eq!(idle(&capture(), Some(true), &key(0x0D, Some('\r')), false, true), Idle::Pass(Pass::NotCaptured));
    }

    #[test]
    fn captures_kana_keys_without_ascii() {
        // JIS 配列の Shift+0 (を) は ASCII の文字を出さない (#2703)
        assert_eq!(idle(&capture(), Some(true), &key(0xBF, None), false, true), Idle::Text);
    }

    #[test]
    fn passes_numpad_digits() {
        assert_eq!(idle(&capture(), Some(true), &key(0x61, Some('1')), false, true), Idle::Pass(Pass::Numpad));
    }

    #[test]
    fn shortcuts_win_over_not_handled_but_not_over_disabled() {
        let space = key(VK_SPACE, Some(' '));
        assert_eq!(idle(&capture(), Some(false), &space, false, true), Idle::Shortcut);
        assert_eq!(idle(&capture(), Some(false), &key(0x41, Some('a')), false, true), Idle::Pass(Pass::NotHandled));
        assert_eq!(idle(&capture(), Some(true), &space, true, true), Idle::Pass(Pass::Disabled));
    }

    #[test]
    fn passes_ctrl_combinations_unless_listed() {
        let mut ctrl_s = key(0x53, Some('s'));
        ctrl_s.modifiers.ctrl = true;
        assert_eq!(idle(&capture(), Some(true), &ctrl_s, false, true), Idle::Pass(Pass::Shortcut));
        let mut ctrl_space = key(VK_SPACE, Some(' '));
        ctrl_space.modifiers.ctrl = true;
        assert_eq!(idle(&capture(), Some(true), &ctrl_space, false, true), Idle::Shortcut);
    }

    #[test]
    fn commits_and_passes_ctrl_keys_while_composing() {
        let held = Modifiers { ctrl: true, ..Modifiers::default() };
        let mut ctrl_s = key(0x53, None);
        ctrl_s.modifiers = held;
        assert_eq!(composing(&capture(), &ctrl_s, held), Composing::CommitAndPass);
        let mut ctrl_h = key(0x48, None);
        ctrl_h.modifiers = held;
        assert_eq!(composing(&capture(), &ctrl_h, held), Composing::Eat);
        assert_eq!(composing(&capture(), &key(0x0D, None), Modifiers::default()), Composing::Eat);
    }

    #[test]
    fn taskbar_menu_gets_unmodified_text_and_space() {
        let mut a = key(0x41, Some('a'));
        a.taskbar = true;
        assert!(taskbar_key(&a));
        let mut space = key(VK_SPACE, Some(' '));
        space.taskbar = true;
        assert!(taskbar_key(&space));
        a.modifiers.shift = true;
        assert!(!taskbar_key(&a));
    }

    #[test]
    fn hankaku_codes_match_one_shortcut() {
        let hankaku = Shortcut { vk: VK_HANKAKU, modifiers: 0 };
        assert!(hankaku.matches(0xF3, Modifiers::default()));
        assert!(hankaku.matches(0xF4, Modifiers::default()));
        assert_eq!(normalize_shortcut(VK_HANKAKU, 0x29, false, Some(VK_GRAVE)), VK_GRAVE);
        assert_eq!(normalize_shortcut(VK_HANKAKU, 0x29, false, Some(0xF3)), VK_HANKAKU);
    }

    #[test]
    fn preserves_modified_shortcuts_with_their_key_ups() {
        let keys = preserved_keys(
            &[Shortcut { vk: VK_SPACE, modifiers: 2 }, Shortcut { vk: VK_SPACE, modifiers: 0 }, Shortcut { vk: 0x41, modifiers: 8 }],
            false,
        );
        assert_eq!(keys, vec![PreservedKey { vk: VK_SPACE, modifiers: 2 }, PreservedKey { vk: VK_SPACE, modifiers: 0x0600 }]);
        let alt_grave = preserved_keys(&[Shortcut { vk: VK_GRAVE, modifiers: 4 }], true);
        assert_eq!(alt_grave.iter().filter(|k| !k.on_key_up()).map(|k| k.vk).collect::<Vec<_>>(), vec![VK_GRAVE, VK_HANKAKU, 0xF3, 0xF4]);
    }
}
