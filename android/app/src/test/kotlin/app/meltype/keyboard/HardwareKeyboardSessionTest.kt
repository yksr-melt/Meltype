// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard

import app.meltype.keyboard.input.HardwareKeyboardSession
import app.meltype.keyboard.input.ImePresentation
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class HardwareKeyboardSessionTest {
    @Test
    fun withoutHardwareKeyboardAlwaysShowsSoftKeyboard() {
        val session = HardwareKeyboardSession(connected = false)
        session.onFieldStarted(restarting = false, connected = false)
        assertEquals(ImePresentation.SOFT_KEYBOARD, session.presentation)
        assertFalse(session.showCompositionPopup)

        session.onCompositionContentChanged(true)
        assertEquals(ImePresentation.SOFT_KEYBOARD, session.presentation)
        assertFalse(session.showCompositionPopup)
    }

    @Test
    fun showsSoftKeyboardUntilFirstHardwareKeyThenSwitchesToFloating() {
        val session = HardwareKeyboardSession(connected = true)
        session.onFieldStarted(restarting = false, connected = true)
        assertEquals(ImePresentation.SOFT_KEYBOARD, session.presentation)

        session.onHardwareKeyInput()
        assertEquals(ImePresentation.FLOATING_COMPACT, session.presentation)
        assertFalse(session.showCompositionPopup)

        session.onCompositionContentChanged(true)
        assertTrue(session.showCompositionPopup)

        session.onCompositionContentChanged(false)
        assertEquals(ImePresentation.FLOATING_COMPACT, session.presentation)
        assertFalse(session.showCompositionPopup)
    }

    @Test
    fun menuRequestReopensSoftKeyboardAndNextHardwareKeyHidesItAgain() {
        val session = HardwareKeyboardSession(connected = true)
        session.onFieldStarted(restarting = false, connected = true)
        session.onHardwareKeyInput()
        assertEquals(ImePresentation.FLOATING_COMPACT, session.presentation)

        session.onSoftKeyboardRequested()
        assertEquals(ImePresentation.SOFT_KEYBOARD, session.presentation)
        assertFalse(session.showCompositionPopup)

        session.onHardwareKeyInput()
        assertEquals(ImePresentation.FLOATING_COMPACT, session.presentation)
    }

    @Test
    fun restartingSameFieldPreservesFloatingStateWhileNewFieldShowsSoftKeyboard() {
        val session = HardwareKeyboardSession(connected = true)
        session.onFieldStarted(restarting = false, connected = true)
        session.onHardwareKeyInput()
        assertEquals(ImePresentation.FLOATING_COMPACT, session.presentation)

        // アプリが入力中に restartInput を呼んでも画面キーボードが急に飛び出さない。
        session.onFieldStarted(restarting = true, connected = true)
        assertEquals(ImePresentation.FLOATING_COMPACT, session.presentation)

        // 別の入力欄へ移ったら、キー入力があるまで画面キーボードを表示する。
        session.onFieldStarted(restarting = false, connected = true)
        assertEquals(ImePresentation.SOFT_KEYBOARD, session.presentation)
    }

    @Test
    fun disconnectingHardwareKeyboardRestoresSoftKeyboard() {
        val session = HardwareKeyboardSession(connected = true)
        session.onFieldStarted(restarting = false, connected = true)
        session.onHardwareKeyInput()
        assertEquals(ImePresentation.FLOATING_COMPACT, session.presentation)

        session.onHardwareConnectionChanged(false)
        assertEquals(ImePresentation.SOFT_KEYBOARD, session.presentation)
    }

    @Test
    fun hardwareKeyWorksEvenWhenConfigurationDidNotReportHardwareKeyboard() {
        val session = HardwareKeyboardSession(connected = false)
        session.onFieldStarted(restarting = false, connected = false)
        assertEquals(ImePresentation.SOFT_KEYBOARD, session.presentation)

        session.onHardwareKeyInput()
        assertEquals(ImePresentation.FLOATING_COMPACT, session.presentation)
    }
}
