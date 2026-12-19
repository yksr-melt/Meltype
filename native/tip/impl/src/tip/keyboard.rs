// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! キーボードの事実を読む・キーをアプリに送り直す。

use std::time::{Duration, Instant};

use windows::Win32::Foundation::{HWND, LPARAM, WPARAM};
use windows::Win32::System::Threading::GetCurrentThreadId;
use windows::Win32::UI::Input::KeyboardAndMouse::GetFocus;
use windows::Win32::UI::Input::KeyboardAndMouse::{
    GetKeyState, GetKeyboardLayout, INPUT, INPUT_0, INPUT_KEYBOARD, KEYBD_EVENT_FLAGS, KEYBDINPUT, KEYEVENTF_EXTENDEDKEY, KEYEVENTF_KEYUP,
    MAPVK_VK_TO_VSC, MAPVK_VSC_TO_VK_EX, MapVirtualKeyExW, MapVirtualKeyW, SendInput, ToUnicode, VIRTUAL_KEY, VK_CAPITAL, VK_CONTROL, VK_LMENU,
    VK_LSHIFT, VK_LWIN, VK_MENU, VK_RWIN, VK_SHIFT,
};
use windows::Win32::UI::WindowsAndMessaging::{
    GA_ROOT, GUI_INMENUMODE, GUI_POPUPMENUMODE, GUI_SYSTEMMENUMODE, GUITHREADINFO, GetAncestor, GetClassNameW, GetGUIThreadInfo, GetMessageExtraInfo,
    SendMessageW, WM_CHAR, WM_UNICHAR,
};

use crate::keys::{self, Focus, KeyFacts, Modifiers, ScanCode};

use super::module::log;

/// 送り直したキーに付ける印 (SendInput の dwExtraInfo)。'MLTP' (Meltype.exe のキーボードフックが送る印 'MELT' とは別にする。Meltype.exe のフックはこの印も通す: KeyboardMonitor.TipReinjectMarker)
const REINJECT_MARKER: usize = 0x4D4C5450;

pub fn down(vk: VIRTUAL_KEY) -> bool {
    (unsafe { GetKeyState(i32::from(vk.0)) } as u16) & 0x8000 != 0
}

pub fn caps_lock() -> bool {
    (unsafe { GetKeyState(i32::from(VK_CAPITAL.0)) } & 1) != 0
}

/// 押している修飾キー
pub fn held() -> Modifiers {
    Modifiers { shift: down(VK_SHIFT), ctrl: down(VK_CONTROL), alt: down(VK_MENU), win: down(VK_LWIN) || down(VK_RWIN) }
}

/// キーの通知の lParam。16〜23 ビットはスキャンコード、24 ビットは拡張キー、29 ビットは Alt を押したまま (context code)
#[derive(Clone, Copy)]
pub struct KeyParam(pub LPARAM);

impl KeyParam {
    pub fn scan(self) -> ScanCode {
        let bits = self.0.0 as usize;
        ScanCode { code: ((bits >> 16) & 0xFF) as u32, extended: (bits >> 24) & 1 != 0 }
    }

    pub fn alt_context(self) -> bool {
        (self.0.0 as usize >> 29) & 1 != 0
    }
}

/// 押している修飾キーに、Alt を押したまま届いたこと (lParam) も含めたもの。切り替えキーと照合する
pub fn shortcut_modifiers(param: KeyParam) -> Modifiers {
    let mut modifiers = held();
    modifiers.alt |= param.alt_context();
    modifiers
}

/// 配列を見て正規化した仮想キー (US 配列の Alt + ` を ` にする)
pub fn shortcut_key(vk: u8, param: KeyParam) -> u8 {
    let scan = param.scan();
    keys::normalize_shortcut(vk, scan, (scan.code == 0x29).then(grave_key).flatten())
}

/// 今の配列で、スキャンコード 0x29 のキーが出す仮想キー
pub fn grave_key() -> Option<u8> {
    u8::try_from(unsafe { MapVirtualKeyExW(0x29, MAPVK_VSC_TO_VK_EX, Some(GetKeyboardLayout(0))) }).ok()
}

/// そのキーで入力される文字 (UTF-16 の 1 単位)。
/// スレッドのキーボード状態 (GetKeyboardState) は他モジュールが立てた VK_KANA などが混ざるため読まず (#3136)、
/// 文字に入れる状態 (Shift・CapsLock・Alt) だけを空の配列に立てて ToUnicode へ渡す。
pub fn char_of(vk: u8, param: KeyParam) -> Option<u16> {
    let mut state = [0u8; 256];
    if down(VK_SHIFT) {
        state[usize::from(VK_SHIFT.0)] = 0x80;
        state[usize::from(VK_LSHIFT.0)] = 0x80;
    }
    if caps_lock() {
        state[usize::from(VK_CAPITAL.0)] = 1;
    }
    if down(VK_MENU) {
        state[usize::from(VK_MENU.0)] = 0x80;
        state[usize::from(VK_LMENU.0)] = 0x80;
    }
    let mut buffer = [0u16; 8];
    // 4 = キーボードの状態 (デッドキー) を変えない (Windows 10 1607 以降)
    let count = unsafe { ToUnicode(u32::from(vk), param.scan().code, Some(&state), &mut buffer, 4) };
    (count == 1).then_some(buffer[0])
}

fn class_is(window: HWND, name: &str) -> bool {
    if window.is_invalid() {
        return false;
    }
    let mut buffer = [0u16; 32];
    let length = unsafe { GetClassNameW(window, &mut buffer) } as usize;
    length > 0 && String::from_utf16_lossy(&buffer[..length]) == name
}

/// このスレッドで Win32 のメニューを開いている (右クリックのメニュー・メニューバーなど: #862)。
/// メニューの間に打つキーはアクセスキーなので、入力欄の IME として受け取らない
pub fn in_menu() -> bool {
    let mut info = GUITHREADINFO { cbSize: size_of::<GUITHREADINFO>() as u32, ..Default::default() };
    unsafe { GetGUIThreadInfo(GetCurrentThreadId(), &mut info) }.is_ok()
        && info.flags.0 & (GUI_INMENUMODE.0 | GUI_POPUPMENUMODE.0 | GUI_SYSTEMMENUMODE.0) != 0
}

/// このスレッドのフォーカスがタスクバー (複数モニターでは Shell_SecondaryTrayWnd) のメニュー・ボタンにある。
/// タスクバーの XAML のメニュー (Win+X など) は Win32 のメニューのフラグを立てないので、フォーカスのルートのクラスで調べる。
/// キーを処理するスレッドのフォーカスを打鍵と同時に読むので、メニューを開いた直後の 1 打目にも間に合う。
/// タスクバーで文字を入力するのは Windows 10 のアドレス ツールバー (Edit) だけなので、Edit は除く
pub fn in_taskbar() -> bool {
    let focus = unsafe { GetFocus() };
    let root = unsafe { GetAncestor(focus, GA_ROOT) };
    (class_is(root, "Shell_TrayWnd") || class_is(root, "Shell_SecondaryTrayWnd")) && !class_is(focus, "Edit")
}

/// キーを押した時点の事実
pub fn facts(vk: u8, param: KeyParam) -> KeyFacts {
    let ch = char_of(vk, KeyParam(LPARAM(0))).and_then(|c| char::from_u32(u32::from(c)));
    let focus = if in_taskbar() {
        Focus::Taskbar
    } else if in_menu() {
        Focus::Menu
    } else {
        Focus::Window
    };
    KeyFacts { vk: shortcut_key(vk, param), modifiers: shortcut_modifiers(param), ch, focus }
}

/// ワークアラウンド: Tk (Python の IDLE など) は、IME が確定した文字のコードを仮想キーとしても引き、p〜~ (0x70〜0x7E) を
/// F1〜F15 のキーにする (IDLE では p でヘルプが開く: #1463)。そのため Tk の入力欄には、確定した文字をメッセージで送る。
/// Tk が直っても、直る前の Tk を同梱した Python が使われる間は消せない (永続)
pub fn is_tk(window: HWND) -> bool {
    class_is(window, "TkChild")
}

/// - ASCII は WM_CHAR で送る (WM_UNICHAR だと、IME の確定と同じく仮想キーとしても引かれる)。
///   それ以外は WM_UNICHAR で送る (WM_CHAR だと、U+0080〜U+00FF を今のコード ページのバイトとして読み、× が ﾗ になる)
/// - SendMessage にするのは、Tk がその場で自分の列に積むため。ポストすると、キーを処理する Tk に ANSI で取り出されて文字が欠けることがあり、
///   フォーカスの移動より後に処理されると移った先に入る (Tk は文字を、届いた窓でなくそのときのフォーカスに入れる)。
///   SendInput だと、すでに打った次のキーより後に届く
pub fn send_text_to_tk(window: HWND, text: &[u16]) {
    for code in char::decode_utf16(text.iter().copied()).map(|c| c.map_or(0xFFFD, u32::from)) {
        let message = if code < 0x80 { WM_CHAR } else { WM_UNICHAR };
        unsafe { SendMessageW(window, message, Some(WPARAM(code as usize)), Some(LPARAM(1))) };
    }
}

fn keyboard_input(vk: u16, scan: u16, flags: KEYBD_EVENT_FLAGS) -> INPUT {
    INPUT {
        r#type: INPUT_KEYBOARD,
        Anonymous: INPUT_0 { ki: KEYBDINPUT { wVk: VIRTUAL_KEY(vk), wScan: scan, dwFlags: flags, time: 0, dwExtraInfo: REINJECT_MARKER } },
    }
}

/// Alt・Windows キーを押したまま主キーだけを受け取ると、アプリには修飾キーの単独押しに見える (Alt ならメニューバーに移る)。
/// 割り当ての無い 0xE8 を送って、単独押しにしない
pub fn mask_system_modifier() {
    if !down(VK_MENU) && !down(VK_LWIN) && !down(VK_RWIN) {
        return;
    }
    let inputs = [keyboard_input(0xE8, 0, KEYBD_EVENT_FLAGS(0)), keyboard_input(0xE8, 0, KEYEVENTF_KEYUP)];
    unsafe { SendInput(&inputs, size_of::<INPUT>() as i32) };
}

/// 送り直して、まだ届いていないキー
#[derive(Clone, Copy)]
struct Pending {
    vk: u8,
    at: Instant,
}

/// 受け取ったのに本体が使わなかったキーを、アプリに送り直す。送り直したキーは TSF からもう一度届くので、1 回だけ素通しする
#[derive(Default)]
pub struct Reinjector {
    pending: [Option<Pending>; 4],
    /// このアプリには送り直しの印 (dwExtraInfo) が届く。届くと分かったら時刻では見分けない
    /// (送り直しが届く前に同じキーを打ったとき、そのキーを素通ししないように)
    marker_seen: bool,
    /// 同じキーを続けて送り直した回数 (自分の送り直しを受け取っては送り直すのが止まらなくなるのを防ぐ)
    repeated: Option<Repeated>,
}

struct Repeated {
    vk: u8,
    since: Instant,
    count: u32,
}

impl Reinjector {
    /// 送り直したキーが届いた。印は前のメッセージのものが残っていることがあるので、送り直してまだ届いていないキーと同じキーのときだけ見る。
    /// 印が届かないアプリのために、時刻でも見分ける (2 秒経っても届かなければ忘れる。押しっぱなしの次のキーを素通ししないように)
    pub fn arrived(&mut self, vk: u8) -> bool {
        let now = Instant::now();
        let marked = unsafe { GetMessageExtraInfo() }.0 as usize == REINJECT_MARKER;
        for slot in &mut self.pending {
            if let Some(p) = *slot
                && now - p.at > Duration::from_secs(2)
            {
                // 届かなかった (印の付かない経路で届いたのかもしれない): 時刻でも見分けるのに戻す
                *slot = None;
                self.marker_seen = false;
            }
            let Some(p) = *slot else { continue };
            if p.vk != vk {
                continue;
            }
            if marked {
                self.marker_seen = true;
            } else if self.marker_seen {
                continue;
            }
            *slot = None;
            return marked || now - p.at < Duration::from_millis(500);
        }
        false
    }

    pub fn send(&mut self, vk: u8) -> bool {
        let now = Instant::now();
        // 前に送り直した同じキーがまだ届いていない (見分けられずに受け取ってしまった) のに、また送り直そうとしている。
        // 1 秒の間に 3 回を超えたら、アプリが固まらないように送り直すのをやめる (人が同じキーを続けて打ったときは、前の送り直しは届いて見分けられている)
        let previous = self.pending.iter().flatten().any(|p| p.vk == vk && now - p.at < Duration::from_secs(2));
        if !previous || self.repeated.as_ref().is_none_or(|r| r.vk != vk || now - r.since > Duration::from_secs(1)) {
            self.repeated = Some(Repeated { vk, since: now, count: 0 });
        }
        if previous && let Some(repeated) = &mut self.repeated {
            repeated.count += 1;
            if repeated.count > 3 {
                log!("同じキーの送り直しが続くので、やめます");
                return false;
            }
        }
        // 空きが無ければ一番古いものを捨てる
        let index = self
            .pending
            .iter()
            .position(Option::is_none)
            .or_else(|| (0..self.pending.len()).min_by_key(|&i| self.pending[i].map(|p| p.at)))
            .unwrap_or(0);
        self.pending[index] = Some(Pending { vk, at: now });
        let extended = matches!(vk, 0x21..=0x28 | 0x2D | 0x2E);
        let flags = if extended { KEYEVENTF_EXTENDEDKEY } else { KEYBD_EVENT_FLAGS(0) };
        let scan = unsafe { MapVirtualKeyW(u32::from(vk), MAPVK_VK_TO_VSC) } as u16;
        let inputs = [keyboard_input(u16::from(vk), scan, flags), keyboard_input(u16::from(vk), scan, flags | KEYEVENTF_KEYUP)];
        // 送り込みを許されていないとき (UIPI) は、失敗しても分からないことがある。分かったときだけログに書く
        if unsafe { SendInput(&inputs, size_of::<INPUT>() as i32) } != 2 {
            self.pending[index] = None;
            log!("キーをアプリに送り直せません: {}", windows::core::Error::from_thread());
            return false;
        }
        true
    }
}

#[cfg(test)]
mod tests {
    use windows::Win32::UI::Input::KeyboardAndMouse::{SetKeyboardState, VK_KANA, VK_LCONTROL, VK_RCONTROL};

    use super::*;

    /// テスト専用スレッドのキーボード状態を差し替えて `char_of` を呼ぶ。
    /// SetKeyboardState はスレッド単位なので、他の並列テストへ影響しない。
    fn char_with_thread_state(vk: u8, thread_state: [u8; 256]) -> Option<u16> {
        std::thread::spawn(move || {
            unsafe { SetKeyboardState(&thread_state) }.expect("テストスレッドのキーボード状態を設定できる");
            char_of(vk, KeyParam(LPARAM(0)))
        })
        .join()
        .expect("テストスレッドがパニックしない")
    }

    #[test]
    fn char_of_ignores_vk_kana_and_ctrl_in_thread_keyboard_state() {
        let mut state = [0u8; 256];
        state[usize::from(VK_KANA.0)] = 0x01;
        state[usize::from(VK_CONTROL.0)] = 0x80;
        state[usize::from(VK_LCONTROL.0)] = 0x80;
        state[usize::from(VK_RCONTROL.0)] = 0x80;

        // VK_KANA や Ctrl がスレッド状態に立っていても半角カタカナ ('ﾁ') や制御文字にならず 'a' を返す (#3136)
        assert_eq!(char_with_thread_state(b'A', state), Some(u16::from(b'a')));
    }

    #[test]
    fn kana_lock_does_not_change_romaji_or_modifiers() {
        // かなロックだけでローマ字入力が変わらず、Shift と CapsLock は引き続き効く (#2620)。
        for (shift, caps, expected) in [(0, 0, b'k'), (0x80, 0, b'K'), (0, 1, b'K'), (0x80, 1, b'k')] {
            let mut state = [0u8; 256];
            state[usize::from(VK_KANA.0)] = 1;
            state[usize::from(VK_SHIFT.0)] = shift;
            state[usize::from(VK_CAPITAL.0)] = caps;
            assert_eq!(char_with_thread_state(b'K', state), Some(u16::from(expected)));
        }
    }

    #[test]
    fn char_of_applies_shift_and_caps_lock() {
        let mut shift = [0u8; 256];
        shift[usize::from(VK_SHIFT.0)] = 0x80;
        assert_eq!(char_with_thread_state(b'A', shift), Some(u16::from(b'A')));

        let mut caps = [0u8; 256];
        caps[usize::from(VK_CAPITAL.0)] = 0x01;
        assert_eq!(char_with_thread_state(b'A', caps), Some(u16::from(b'A')));

        let mut both = [0u8; 256];
        both[usize::from(VK_SHIFT.0)] = 0x80;
        both[usize::from(VK_CAPITAL.0)] = 0x01;
        assert_eq!(char_with_thread_state(b'A', both), Some(u16::from(b'a')));
    }
}
