// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard.input

import android.content.res.Configuration
import android.text.InputType
import android.view.InputDevice
import android.view.KeyCharacterMap
import android.view.KeyEvent

/**
 * 物理キーボードの 1 回の押下を、Meltype の処理へ変換した結果。
 * Core へ渡す仮想キーコードは Windows の仮想キーコード (src/Meltype.Core/Ime/ImeProtocol.cs) に揃える。
 */
internal sealed interface HardwareKeyAction {
    /** IME では扱わず、OS・アプリへそのまま通す (修飾キー単独・メディアキー・ソフトキーボード由来の疑似キーなど)。 */
    data object PassThrough : HardwareKeyAction

    /** 押下を消費するだけで Core には送らない (言語切替キーの押しっぱなしリピートなど)。 */
    data object ConsumeOnly : HardwareKeyAction

    /** 日本語 ⇔ 英数を切り替える (KEYCODE_LANGUAGE_SWITCH など)。 */
    data object ModeToggle : HardwareKeyAction

    /** 左右の Alt の押下 (0xA4 / 0xA5)。設定「左 Alt で英数 / 右 Alt で日本語」向けに Core へ通知しつつアプリへも通す。 */
    data class AltKey(
        val vk: Int,
        val shift: Boolean,
        val ctrl: Boolean,
        val alt: Boolean,
        val command: Boolean,
        val repeat: Boolean,
    ) : HardwareKeyAction

    /** Core (ImeHost) の KeyPressed として送るキー。 */
    data class CoreKey(
        val vk: Int,
        val ch: Int,
        val scanCode: Int,
        val shift: Boolean,
        val ctrl: Boolean,
        val alt: Boolean,
        val command: Boolean,
        val capsLock: Boolean,
        val repeat: Boolean,
    ) : HardwareKeyAction
}

/**
 * Android の [KeyEvent] を Meltype Core 互換のキー入力へ変換する。
 * Android 固有の [KeyEvent] インスタンスに依存しない純粋な関数に分けて単体テストできるようにしている。
 */
internal object HardwareKeyMapper {
    const val VK_LMENU = 0xA4
    const val VK_RMENU = 0xA5

    /** 物理キーボードが接続され、使える状態にあるか ([Configuration.keyboard] と [Configuration.hardKeyboardHidden])。 */
    fun isHardwareKeyboardConnected(keyboard: Int, hardKeyboardHidden: Int): Boolean =
        keyboard != Configuration.KEYBOARD_NOKEYS && hardKeyboardHidden != Configuration.HARDKEYBOARDHIDDEN_YES

    /**
     * 物理フルキーボードからのイベントか。
     * ゲームパッド・TV リモコン・セルフィー棒・ソフトキーボード生成イベント・仮想入力デバイスを除外する。
     */
    fun isPhysicalAlphabeticKeyboard(
        flags: Int,
        source: Int,
        hasDevice: Boolean,
        isVirtual: Boolean,
        keyboardType: Int,
    ): Boolean {
        if ((flags and KeyEvent.FLAG_SOFT_KEYBOARD) != 0) return false
        if ((source and InputDevice.SOURCE_KEYBOARD) != InputDevice.SOURCE_KEYBOARD) return false
        if (!hasDevice || isVirtual) return false
        return keyboardType == InputDevice.KEYBOARD_TYPE_ALPHABETIC
    }

    /**
     * 入力欄が物理キーボードの IME 変換対象か。
     * [InputType.TYPE_NULL] は編集欄でない View のフォールバック接続 (ゲームの操作や画面スクロール等) に使われるため、
     * 物理キー入力を IME で横取りせずアプリへそのまま通す。
     */
    fun acceptsHardwareImeInput(inputType: Int): Boolean = inputType != InputType.TYPE_NULL

    /** [KeyEvent] を [HardwareKeyAction] へ変換する。 */
    fun map(event: KeyEvent): HardwareKeyAction {
        val device = event.device
        if (!isPhysicalAlphabeticKeyboard(
                flags = event.flags,
                source = event.source,
                hasDevice = device != null,
                isVirtual = device?.isVirtual ?: true,
                keyboardType = device?.keyboardType ?: InputDevice.KEYBOARD_TYPE_NONE,
            )
        ) {
            return HardwareKeyAction.PassThrough
        }
        return mapRaw(
            keyCode = event.keyCode,
            unicodeChar = event.unicodeChar,
            unmodifiedUnicodeChar = event.getUnicodeChar(0),
            scanCode = event.scanCode,
            metaState = event.metaState,
            repeatCount = event.repeatCount,
            flags = event.flags,
        )
    }

    /** テスト用の生フィールド版マッパー。 */
    fun mapRaw(
        keyCode: Int,
        unicodeChar: Int,
        metaState: Int,
        repeatCount: Int,
        flags: Int,
        scanCode: Int = 0,
        unmodifiedUnicodeChar: Int = unicodeChar,
    ): HardwareKeyAction {
        // ソフトキーボード自身が sendDownUpKeyEvents 等で生成したキーイベントは物理入力として扱わない。
        if ((flags and KeyEvent.FLAG_SOFT_KEYBOARD) != 0) return HardwareKeyAction.PassThrough

        val shift = (metaState and KeyEvent.META_SHIFT_ON) != 0
        val ctrl = (metaState and KeyEvent.META_CTRL_ON) != 0
        val alt = (metaState and KeyEvent.META_ALT_ON) != 0
        val command = (metaState and KeyEvent.META_META_ON) != 0
        val capsLock = (metaState and KeyEvent.META_CAPS_LOCK_ON) != 0
        val repeat = repeatCount > 0

        // 左右の Alt は単独押し切替 (fcitx5 / Windows と同じ 0xA4 / 0xA5) のために Core へ知らせる。
        if (keyCode == KeyEvent.KEYCODE_ALT_LEFT || keyCode == KeyEvent.KEYCODE_ALT_RIGHT) {
            val altVk = if (keyCode == KeyEvent.KEYCODE_ALT_LEFT) VK_LMENU else VK_RMENU
            return HardwareKeyAction.AltKey(
                vk = altVk,
                shift = shift,
                ctrl = ctrl,
                alt = alt,
                command = command,
                repeat = repeat,
            )
        }

        if (isIgnoredKey(keyCode)) return HardwareKeyAction.PassThrough

        // 言語切替専用キー (OS が subtype 切替として消費せず IME へ直接届いた場合のフォールバック)
        if (keyCode == KeyEvent.KEYCODE_LANGUAGE_SWITCH || keyCode == KeyEvent.KEYCODE_SWITCH_CHARSET) {
            if (ctrl || alt || command) return HardwareKeyAction.PassThrough
            return if (repeat) HardwareKeyAction.ConsumeOnly else HardwareKeyAction.ModeToggle
        }

        // Android の配列によっては左 Alt+` で結合アクセントが返る。Core の切替キーとして先に照合する。
        // 右 Alt は AltGr によるアクセント入力として使われるため、ほかのデッドキーと同じくアプリへ通す。
        val altGraveShortcut = keyCode == KeyEvent.KEYCODE_GRAVE && alt && !shift && !ctrl && !command &&
            (metaState and KeyEvent.META_ALT_RIGHT_ON) == 0
        if (!altGraveShortcut && (unicodeChar and KeyCharacterMap.COMBINING_ACCENT) != 0) {
            return HardwareKeyAction.PassThrough
        }

        val plainModifiers = !ctrl && !alt && !command

        // 特殊キー・変換用キー・ファンクションキー・日本語専用キー (Windows / Mac / Linux と同じ仮想キーコード)
        val special = specialVirtualKey(keyCode)
        if (special != 0) {
            val ch = if (keyCode == KeyEvent.KEYCODE_SPACE && plainModifiers) ' '.code else 0
            return HardwareKeyAction.CoreKey(
                vk = special,
                ch = ch,
                scanCode = scanCode,
                shift = shift,
                ctrl = ctrl,
                alt = alt,
                command = command,
                capsLock = capsLock,
                repeat = repeat,
            )
        }

        // テンキー (Core が未変換時のテンキーをそのまま通すため、仮想キーコード 0x60〜0x6F と文字を一緒に渡す)
        val keypad = keypadVirtualKey(keyCode)
        if (keypad != 0) {
            val ch = if (plainModifiers && unicodeChar >= 0x20) unicodeChar else 0
            if (ch == 0 && plainModifiers) return HardwareKeyAction.PassThrough
            return HardwareKeyAction.CoreKey(
                vk = keypad,
                ch = ch,
                scanCode = scanCode,
                shift = shift,
                ctrl = ctrl,
                alt = alt,
                command = command,
                capsLock = capsLock,
                repeat = repeat,
            )
        }

        // 欧州配列の AltGr (右 Alt) などで修飾付きのまま印字文字が生成された場合は文字入力として扱う。
        if (!altGraveShortcut && alt && !ctrl && !command && unicodeChar >= 0x20 && unicodeChar != unmodifiedUnicodeChar) {
            return HardwareKeyAction.CoreKey(
                vk = 0,
                ch = unicodeChar,
                scanCode = scanCode,
                shift = shift,
                ctrl = false,
                alt = false,
                command = false,
                capsLock = capsLock,
                repeat = repeat,
            )
        }

        // Ctrl / Alt / Meta 付きのショートカット (Alt+` のデフォルト切替キー、Ctrl+H/U/I/O/P、未確定時の確定など)
        if (!plainModifiers) {
            val shortcutVk = shortcutVirtualKey(keyCode)
            val fallbackCh = if (shortcutVk == 0 && unmodifiedUnicodeChar >= 0x20) unmodifiedUnicodeChar else 0
            if (shortcutVk == 0 && fallbackCh == 0) return HardwareKeyAction.PassThrough
            return HardwareKeyAction.CoreKey(
                vk = shortcutVk,
                ch = fallbackCh,
                scanCode = scanCode,
                shift = shift,
                ctrl = ctrl,
                alt = alt,
                command = command,
                capsLock = capsLock,
                repeat = repeat,
            )
        }

        // 通常の文字入力キー: 文字コードと物理位置 (scanCode) を渡し、仮想キーコードは 0 (Core が文字から決める)。
        if (unicodeChar >= 0x20) {
            return HardwareKeyAction.CoreKey(
                vk = 0,
                ch = unicodeChar,
                scanCode = scanCode,
                shift = shift,
                ctrl = false,
                alt = false,
                command = false,
                capsLock = capsLock,
                repeat = repeat,
            )
        }

        return HardwareKeyAction.PassThrough
    }

    /** OS のシステム操作・メディア・修飾キー単独など、IME が介入しないキー。 */
    private fun isIgnoredKey(keyCode: Int): Boolean = when (keyCode) {
        KeyEvent.KEYCODE_UNKNOWN,
        KeyEvent.KEYCODE_BACK,
        KeyEvent.KEYCODE_HOME,
        KeyEvent.KEYCODE_APP_SWITCH,
        KeyEvent.KEYCODE_MENU,
        KeyEvent.KEYCODE_POWER,
        KeyEvent.KEYCODE_SLEEP,
        KeyEvent.KEYCODE_WAKEUP,
        KeyEvent.KEYCODE_VOLUME_UP,
        KeyEvent.KEYCODE_VOLUME_DOWN,
        KeyEvent.KEYCODE_VOLUME_MUTE,
        KeyEvent.KEYCODE_MUTE,
        KeyEvent.KEYCODE_BRIGHTNESS_UP,
        KeyEvent.KEYCODE_BRIGHTNESS_DOWN,
        KeyEvent.KEYCODE_CAMERA,
        KeyEvent.KEYCODE_CALL,
        KeyEvent.KEYCODE_ENDCALL,
        KeyEvent.KEYCODE_HEADSETHOOK,
        KeyEvent.KEYCODE_ASSIST,
        KeyEvent.KEYCODE_VOICE_ASSIST,
        KeyEvent.KEYCODE_SEARCH,
        KeyEvent.KEYCODE_NOTIFICATION,
        KeyEvent.KEYCODE_SHIFT_LEFT,
        KeyEvent.KEYCODE_SHIFT_RIGHT,
        KeyEvent.KEYCODE_CTRL_LEFT,
        KeyEvent.KEYCODE_CTRL_RIGHT,
        KeyEvent.KEYCODE_META_LEFT,
        KeyEvent.KEYCODE_META_RIGHT,
        KeyEvent.KEYCODE_SYM,
        KeyEvent.KEYCODE_FUNCTION,
        KeyEvent.KEYCODE_NUM_LOCK,
        KeyEvent.KEYCODE_SCROLL_LOCK,
        KeyEvent.KEYCODE_MEDIA_PLAY,
        KeyEvent.KEYCODE_MEDIA_PAUSE,
        KeyEvent.KEYCODE_MEDIA_PLAY_PAUSE,
        KeyEvent.KEYCODE_MEDIA_STOP,
        KeyEvent.KEYCODE_MEDIA_NEXT,
        KeyEvent.KEYCODE_MEDIA_PREVIOUS,
        KeyEvent.KEYCODE_MEDIA_REWIND,
        KeyEvent.KEYCODE_MEDIA_FAST_FORWARD -> true
        else -> false
    }

    private fun specialVirtualKey(keyCode: Int): Int = when (keyCode) {
        KeyEvent.KEYCODE_ENTER, KeyEvent.KEYCODE_NUMPAD_ENTER -> 0x0D
        KeyEvent.KEYCODE_TAB -> 0x09
        KeyEvent.KEYCODE_SPACE -> 0x20
        KeyEvent.KEYCODE_DEL -> 0x08
        KeyEvent.KEYCODE_FORWARD_DEL -> 0x2E
        KeyEvent.KEYCODE_ESCAPE -> 0x1B
        KeyEvent.KEYCODE_DPAD_LEFT -> 0x25
        KeyEvent.KEYCODE_DPAD_UP -> 0x26
        KeyEvent.KEYCODE_DPAD_RIGHT -> 0x27
        KeyEvent.KEYCODE_DPAD_DOWN -> 0x28
        KeyEvent.KEYCODE_MOVE_HOME -> 0x24
        KeyEvent.KEYCODE_MOVE_END -> 0x23
        KeyEvent.KEYCODE_PAGE_UP -> 0x21
        KeyEvent.KEYCODE_PAGE_DOWN -> 0x22
        // F6〜F10 の変換種別切替に加え、ユーザーが config.json で切替キーに割り当て得る F1〜F12 も Windows と揃えて渡す。
        KeyEvent.KEYCODE_F1 -> 0x70
        KeyEvent.KEYCODE_F2 -> 0x71
        KeyEvent.KEYCODE_F3 -> 0x72
        KeyEvent.KEYCODE_F4 -> 0x73
        KeyEvent.KEYCODE_F5 -> 0x74
        KeyEvent.KEYCODE_F6 -> 0x75
        KeyEvent.KEYCODE_F7 -> 0x76
        KeyEvent.KEYCODE_F8 -> 0x77
        KeyEvent.KEYCODE_F9 -> 0x78
        KeyEvent.KEYCODE_F10 -> 0x79
        KeyEvent.KEYCODE_F11 -> 0x7A
        KeyEvent.KEYCODE_F12 -> 0x7B
        // 日本語キーボードの入力モード切替キー (Windows / Mac / Linux と同じ仮想キーコード)
        KeyEvent.KEYCODE_ZENKAKU_HANKAKU -> 0x19
        KeyEvent.KEYCODE_EISU -> 0xF0
        KeyEvent.KEYCODE_KANA, KeyEvent.KEYCODE_KATAKANA_HIRAGANA -> 0x15
        KeyEvent.KEYCODE_HENKAN -> 0x1C
        KeyEvent.KEYCODE_MUHENKAN -> 0x1D
        KeyEvent.KEYCODE_CAPS_LOCK -> 0x14
        else -> 0
    }

    private fun keypadVirtualKey(keyCode: Int): Int = when (keyCode) {
        in KeyEvent.KEYCODE_NUMPAD_0..KeyEvent.KEYCODE_NUMPAD_9 ->
            0x60 + (keyCode - KeyEvent.KEYCODE_NUMPAD_0)
        KeyEvent.KEYCODE_NUMPAD_MULTIPLY -> 0x6A
        KeyEvent.KEYCODE_NUMPAD_ADD -> 0x6B
        KeyEvent.KEYCODE_NUMPAD_COMMA -> 0x6C
        KeyEvent.KEYCODE_NUMPAD_SUBTRACT -> 0x6D
        KeyEvent.KEYCODE_NUMPAD_DOT -> 0x6E
        KeyEvent.KEYCODE_NUMPAD_DIVIDE -> 0x6F
        else -> 0
    }

    /** 修飾キー併用時のショートカット判定用仮想キーコード。 */
    private fun shortcutVirtualKey(keyCode: Int): Int = when (keyCode) {
        in KeyEvent.KEYCODE_A..KeyEvent.KEYCODE_Z -> 0x41 + (keyCode - KeyEvent.KEYCODE_A)
        in KeyEvent.KEYCODE_0..KeyEvent.KEYCODE_9 -> 0x30 + (keyCode - KeyEvent.KEYCODE_0)
        // Alt + ` (Core のデフォルト切替キー ToggleShortcut.Grave = 0xC0)
        KeyEvent.KEYCODE_GRAVE, KeyEvent.KEYCODE_AT -> 0xC0
        KeyEvent.KEYCODE_SEMICOLON -> 0xBA
        KeyEvent.KEYCODE_EQUALS, KeyEvent.KEYCODE_PLUS -> 0xBB
        KeyEvent.KEYCODE_COMMA -> 0xBC
        KeyEvent.KEYCODE_MINUS -> 0xBD
        KeyEvent.KEYCODE_PERIOD -> 0xBE
        KeyEvent.KEYCODE_SLASH -> 0xBF
        KeyEvent.KEYCODE_LEFT_BRACKET -> 0xDB
        KeyEvent.KEYCODE_BACKSLASH, KeyEvent.KEYCODE_YEN -> 0xDC
        KeyEvent.KEYCODE_RIGHT_BRACKET -> 0xDD
        KeyEvent.KEYCODE_APOSTROPHE -> 0xDE
        KeyEvent.KEYCODE_RO -> 0xE2
        else -> 0
    }
}
