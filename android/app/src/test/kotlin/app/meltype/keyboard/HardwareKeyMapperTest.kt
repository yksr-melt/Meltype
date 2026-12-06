// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard

import android.content.res.Configuration
import android.text.InputType
import android.view.InputDevice
import android.view.KeyCharacterMap
import android.view.KeyEvent
import app.meltype.keyboard.input.HardwareKeyAction
import app.meltype.keyboard.input.HardwareKeyMapper
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class HardwareKeyMapperTest {
    @Test
    fun detectsConnectedHardwareKeyboard() {
        assertTrue(HardwareKeyMapper.isHardwareKeyboardConnected(Configuration.KEYBOARD_QWERTY, Configuration.HARDKEYBOARDHIDDEN_NO))
        assertTrue(HardwareKeyMapper.isHardwareKeyboardConnected(Configuration.KEYBOARD_QWERTY, Configuration.HARDKEYBOARDHIDDEN_UNDEFINED))
        assertFalse(HardwareKeyMapper.isHardwareKeyboardConnected(Configuration.KEYBOARD_QWERTY, Configuration.HARDKEYBOARDHIDDEN_YES))
        assertFalse(HardwareKeyMapper.isHardwareKeyboardConnected(Configuration.KEYBOARD_NOKEYS, Configuration.HARDKEYBOARDHIDDEN_NO))
    }

    @Test
    fun filtersPhysicalAlphabeticKeyboardsAndEditableFields() {
        assertTrue(
            HardwareKeyMapper.isPhysicalAlphabeticKeyboard(
                flags = 0,
                source = InputDevice.SOURCE_KEYBOARD,
                hasDevice = true,
                isVirtual = false,
                keyboardType = InputDevice.KEYBOARD_TYPE_ALPHABETIC,
            ),
        )
        // ソフトキーボード疑似キー・仮想デバイス・ゲームパッド・リモコン (NON_ALPHABETIC)・不明デバイスを除外
        assertFalse(
            HardwareKeyMapper.isPhysicalAlphabeticKeyboard(
                flags = KeyEvent.FLAG_SOFT_KEYBOARD,
                source = InputDevice.SOURCE_KEYBOARD,
                hasDevice = true,
                isVirtual = false,
                keyboardType = InputDevice.KEYBOARD_TYPE_ALPHABETIC,
            ),
        )
        assertFalse(
            HardwareKeyMapper.isPhysicalAlphabeticKeyboard(
                flags = 0,
                source = InputDevice.SOURCE_KEYBOARD,
                hasDevice = true,
                isVirtual = true,
                keyboardType = InputDevice.KEYBOARD_TYPE_ALPHABETIC,
            ),
        )
        assertFalse(
            HardwareKeyMapper.isPhysicalAlphabeticKeyboard(
                flags = 0,
                source = InputDevice.SOURCE_GAMEPAD,
                hasDevice = true,
                isVirtual = false,
                keyboardType = InputDevice.KEYBOARD_TYPE_ALPHABETIC,
            ),
        )
        assertFalse(
            HardwareKeyMapper.isPhysicalAlphabeticKeyboard(
                flags = 0,
                source = InputDevice.SOURCE_KEYBOARD,
                hasDevice = true,
                isVirtual = false,
                keyboardType = InputDevice.KEYBOARD_TYPE_NON_ALPHABETIC,
            ),
        )
        assertFalse(
            HardwareKeyMapper.isPhysicalAlphabeticKeyboard(
                flags = 0,
                source = InputDevice.SOURCE_KEYBOARD,
                hasDevice = false,
                isVirtual = false,
                keyboardType = InputDevice.KEYBOARD_TYPE_ALPHABETIC,
            ),
        )

        assertFalse(HardwareKeyMapper.acceptsHardwareImeInput(InputType.TYPE_NULL))
        assertTrue(HardwareKeyMapper.acceptsHardwareImeInput(InputType.TYPE_CLASS_TEXT))
    }

    @Test
    fun softKeyboardSynthesizedEventsPassThrough() {
        val action = HardwareKeyMapper.mapRaw(
            keyCode = KeyEvent.KEYCODE_DEL,
            unicodeChar = 0,
            metaState = 0,
            repeatCount = 0,
            flags = KeyEvent.FLAG_SOFT_KEYBOARD,
        )
        assertEquals(HardwareKeyAction.PassThrough, action)
    }

    @Test
    fun languageSwitchKeyTogglesModeAndSwallowsRepeat() {
        val press = HardwareKeyMapper.mapRaw(KeyEvent.KEYCODE_LANGUAGE_SWITCH, 0, 0, repeatCount = 0, flags = 0)
        assertEquals(HardwareKeyAction.ModeToggle, press)

        val repeat = HardwareKeyMapper.mapRaw(KeyEvent.KEYCODE_LANGUAGE_SWITCH, 0, 0, repeatCount = 1, flags = 0)
        assertEquals(HardwareKeyAction.ConsumeOnly, repeat)

        val charset = HardwareKeyMapper.mapRaw(KeyEvent.KEYCODE_SWITCH_CHARSET, 0, 0, repeatCount = 0, flags = 0)
        assertEquals(HardwareKeyAction.ModeToggle, charset)

        val modified = HardwareKeyMapper.mapRaw(KeyEvent.KEYCODE_LANGUAGE_SWITCH, 0, KeyEvent.META_CTRL_ON, repeatCount = 0, flags = 0)
        assertEquals(HardwareKeyAction.PassThrough, modified)
    }

    @Test
    fun leftAndRightAltMapToAltKeyAction() {
        val left = HardwareKeyMapper.mapRaw(
            KeyEvent.KEYCODE_ALT_LEFT, 0, KeyEvent.META_ALT_ON or KeyEvent.META_ALT_LEFT_ON, 0, 0,
        ) as HardwareKeyAction.AltKey
        assertEquals(HardwareKeyMapper.VK_LMENU, left.vk)
        assertTrue(left.alt)

        val right = HardwareKeyMapper.mapRaw(
            KeyEvent.KEYCODE_ALT_RIGHT, 0, KeyEvent.META_ALT_ON or KeyEvent.META_ALT_RIGHT_ON, 0, 0,
        ) as HardwareKeyAction.AltKey
        assertEquals(HardwareKeyMapper.VK_RMENU, right.vk)
        assertTrue(right.alt)
    }

    @Test
    fun japaneseDedicatedKeysMapToDesktopVirtualKeys() {
        val cases = listOf(
            KeyEvent.KEYCODE_ZENKAKU_HANKAKU to 0x19,
            KeyEvent.KEYCODE_EISU to 0xF0,
            KeyEvent.KEYCODE_KANA to 0x15,
            KeyEvent.KEYCODE_KATAKANA_HIRAGANA to 0x15,
            KeyEvent.KEYCODE_HENKAN to 0x1C,
            KeyEvent.KEYCODE_MUHENKAN to 0x1D,
            KeyEvent.KEYCODE_CAPS_LOCK to 0x14,
        )
        for ((keyCode, expectedVk) in cases) {
            val action = HardwareKeyMapper.mapRaw(keyCode, 0, 0, 0, 0) as HardwareKeyAction.CoreKey
            assertEquals(expectedVk, action.vk, "keyCode=$keyCode")
            assertEquals(0, action.ch)
        }
    }

    @Test
    fun altGraveMapsToCoreDefaultToggleShortcut() {
        val graveAccent = KeyCharacterMap.COMBINING_ACCENT or 0x0300
        val action = HardwareKeyMapper.mapRaw(
            keyCode = KeyEvent.KEYCODE_GRAVE,
            unicodeChar = graveAccent,
            metaState = KeyEvent.META_ALT_ON or KeyEvent.META_ALT_LEFT_ON,
            repeatCount = 0,
            flags = 0,
        ) as HardwareKeyAction.CoreKey
        assertEquals(0xC0, action.vk)
        assertEquals(0, action.ch)
        assertTrue(action.alt)
        assertFalse(action.ctrl)

        val altGr = HardwareKeyMapper.mapRaw(
            keyCode = KeyEvent.KEYCODE_GRAVE,
            unicodeChar = graveAccent,
            metaState = KeyEvent.META_ALT_ON or KeyEvent.META_ALT_RIGHT_ON,
            repeatCount = 0,
            flags = 0,
        )
        assertEquals(HardwareKeyAction.PassThrough, altGr)
    }

    @Test
    fun conversionAndNavigationKeysMatchDesktopVirtualKeys() {
        val cases = listOf(
            KeyEvent.KEYCODE_ENTER to 0x0D,
            KeyEvent.KEYCODE_NUMPAD_ENTER to 0x0D,
            KeyEvent.KEYCODE_TAB to 0x09,
            KeyEvent.KEYCODE_DEL to 0x08,
            KeyEvent.KEYCODE_FORWARD_DEL to 0x2E,
            KeyEvent.KEYCODE_ESCAPE to 0x1B,
            KeyEvent.KEYCODE_DPAD_LEFT to 0x25,
            KeyEvent.KEYCODE_DPAD_UP to 0x26,
            KeyEvent.KEYCODE_DPAD_RIGHT to 0x27,
            KeyEvent.KEYCODE_DPAD_DOWN to 0x28,
            KeyEvent.KEYCODE_MOVE_HOME to 0x24,
            KeyEvent.KEYCODE_MOVE_END to 0x23,
            KeyEvent.KEYCODE_PAGE_UP to 0x21,
            KeyEvent.KEYCODE_PAGE_DOWN to 0x22,
            KeyEvent.KEYCODE_F6 to 0x75,
            KeyEvent.KEYCODE_F7 to 0x76,
            KeyEvent.KEYCODE_F8 to 0x77,
            KeyEvent.KEYCODE_F9 to 0x78,
            KeyEvent.KEYCODE_F10 to 0x79,
        )
        for ((keyCode, expectedVk) in cases) {
            val action = HardwareKeyMapper.mapRaw(keyCode, 0, 0, 0, 0) as HardwareKeyAction.CoreKey
            assertEquals(expectedVk, action.vk, "keyCode=$keyCode")
            assertEquals(0, action.ch)
        }
    }

    @Test
    fun spaceAndShiftSpaceSendSpaceCharacterAndVk() {
        val plain = HardwareKeyMapper.mapRaw(KeyEvent.KEYCODE_SPACE, ' '.code, 0, 0, 0) as HardwareKeyAction.CoreKey
        assertEquals(0x20, plain.vk)
        assertEquals(' '.code, plain.ch)
        assertFalse(plain.shift)

        val shifted = HardwareKeyMapper.mapRaw(
            KeyEvent.KEYCODE_SPACE, ' '.code, KeyEvent.META_SHIFT_ON, 0, 0,
        ) as HardwareKeyAction.CoreKey
        assertEquals(0x20, shifted.vk)
        assertEquals(' '.code, shifted.ch)
        assertTrue(shifted.shift)

        val ctrlSpace = HardwareKeyMapper.mapRaw(
            KeyEvent.KEYCODE_SPACE, 0, KeyEvent.META_CTRL_ON, 0, 0,
        ) as HardwareKeyAction.CoreKey
        assertEquals(0x20, ctrlSpace.vk)
        assertEquals(0, ctrlSpace.ch)
        assertTrue(ctrlSpace.ctrl)
    }

    @Test
    fun ctrlCombosAndAltGrCharactersWorkProperly() {
        val ctrlH = HardwareKeyMapper.mapRaw(KeyEvent.KEYCODE_H, 0, KeyEvent.META_CTRL_ON, 0, 0) as HardwareKeyAction.CoreKey
        assertEquals(0x48, ctrlH.vk)
        assertEquals(0, ctrlH.ch)
        assertTrue(ctrlH.ctrl)

        val ctrlSemicolon = HardwareKeyMapper.mapRaw(
            KeyEvent.KEYCODE_SEMICOLON, 0, KeyEvent.META_CTRL_ON, 0, 0, unmodifiedUnicodeChar = ';'.code,
        ) as HardwareKeyAction.CoreKey
        assertEquals(0xBA, ctrlSemicolon.vk)
        assertTrue(ctrlSemicolon.ctrl)

        // 欧州配列の AltGr + Q -> '@' のように Alt 付きで別文字が出る場合は文字入力として扱う。
        val altGrAt = HardwareKeyMapper.mapRaw(
            keyCode = KeyEvent.KEYCODE_Q,
            unicodeChar = '@'.code,
            metaState = KeyEvent.META_ALT_ON or KeyEvent.META_ALT_RIGHT_ON,
            repeatCount = 0,
            flags = 0,
            scanCode = 16,
            unmodifiedUnicodeChar = 'q'.code,
        ) as HardwareKeyAction.CoreKey
        assertEquals(0, altGrAt.vk)
        assertEquals('@'.code, altGrAt.ch)
        assertEquals(16, altGrAt.scanCode)
        assertFalse(altGrAt.alt)
    }

    @Test
    fun printableCharactersPassUnicodeScanCodeAndModifiers() {
        val lower = HardwareKeyMapper.mapRaw(
            KeyEvent.KEYCODE_A, 'a'.code, 0, 0, 0, scanCode = 30,
        ) as HardwareKeyAction.CoreKey
        assertEquals(0, lower.vk)
        assertEquals('a'.code, lower.ch)
        assertEquals(30, lower.scanCode)
        assertFalse(lower.shift)
        assertFalse(lower.capsLock)

        val caps = HardwareKeyMapper.mapRaw(
            KeyEvent.KEYCODE_A, 'A'.code, KeyEvent.META_CAPS_LOCK_ON, 0, 0, scanCode = 30,
        ) as HardwareKeyAction.CoreKey
        assertEquals(0, caps.vk)
        assertEquals('A'.code, caps.ch)
        assertTrue(caps.capsLock)
    }

    @Test
    fun numpadKeysSendNumpadVirtualKeyWithCharacter() {
        val num5 = HardwareKeyMapper.mapRaw(KeyEvent.KEYCODE_NUMPAD_5, '5'.code, 0, 0, 0) as HardwareKeyAction.CoreKey
        assertEquals(0x65, num5.vk)
        assertEquals('5'.code, num5.ch)

        val add = HardwareKeyMapper.mapRaw(KeyEvent.KEYCODE_NUMPAD_ADD, '+'.code, 0, 0, 0) as HardwareKeyAction.CoreKey
        assertEquals(0x6B, add.vk)
        assertEquals('+'.code, add.ch)
    }

    @Test
    fun loneNonAltModifiersSystemKeysAndDeadKeysPassThrough() {
        val ignored = listOf(
            KeyEvent.KEYCODE_SHIFT_LEFT,
            KeyEvent.KEYCODE_CTRL_LEFT,
            KeyEvent.KEYCODE_META_LEFT,
            KeyEvent.KEYCODE_BACK,
            KeyEvent.KEYCODE_HOME,
            KeyEvent.KEYCODE_VOLUME_UP,
            KeyEvent.KEYCODE_MEDIA_PLAY_PAUSE,
        )
        for (keyCode in ignored) {
            assertEquals(HardwareKeyAction.PassThrough, HardwareKeyMapper.mapRaw(keyCode, 0, 0, 0, 0), "keyCode=$keyCode")
        }

        val deadKey = HardwareKeyMapper.mapRaw(
            keyCode = KeyEvent.KEYCODE_E,
            unicodeChar = KeyCharacterMap.COMBINING_ACCENT or 0x0301,
            metaState = KeyEvent.META_ALT_ON,
            repeatCount = 0,
            flags = 0,
        )
        assertEquals(HardwareKeyAction.PassThrough, deadKey)
    }
}
