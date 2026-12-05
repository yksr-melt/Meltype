// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard

import android.text.InputType
import android.view.inputmethod.EditorInfo
import app.meltype.keyboard.clipboard.ClipboardFieldSession
import app.meltype.keyboard.clipboard.clipboardField
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue
import kotlin.test.assertNull
import kotlin.test.assertSame

class ClipboardFieldAccessTest {
    @Test fun noFieldStillIdentifiesTheCopySource() {
        val field = clipboardField(InputType.TYPE_NULL, 0, "test.browser", 8)
        assertEquals("test.browser", field.packageName)
        assertEquals(8L, field.editorId)
        assertTrue(field.isNoField)
        assertFalse(field.isBlocked)
    }

    @Test fun passwordAndPrivateFlagsStayDistinctIncludingInNoField() {
        val textPassword = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_PASSWORD
        val numberPassword = InputType.TYPE_CLASS_NUMBER or InputType.TYPE_NUMBER_VARIATION_PASSWORD
        for (input in listOf(textPassword, numberPassword)) {
            val field = clipboardField(input, 0, "test.editor", 1)
            assertTrue(field.isPassword)
            assertFalse(field.isPrivate)
            }
        val private = clipboardField(InputType.TYPE_NULL, EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING, "test.editor", 2)
        assertTrue(private.isPrivate)
        assertTrue(private.isNoField)
        assertTrue(private.isBlocked)
        assertFalse(private.isPassword)
    }


    @Test fun typeNullShowsButtonOnlyWhileInputViewIsActive() {
        val session = ClipboardFieldSession()
        session.onStartInput(InputType.TYPE_NULL, 0, "test.editor", restarting = false)
        val field = session.field
        assertFalse(session.showsClipboardButton)
        assertTrue(session.onStartInputView(InputType.TYPE_NULL, 0, "test.editor", restarting = false).activatedView)
        assertTrue(session.showsClipboardButton)
        assertSame(field, session.viewField)
        assertTrue(session.field!!.isNoField)
        session.onFinishInputView()
        assertNull(session.viewField)
        assertSame(field, session.field)
    }

    @Test fun allUnprotectedEditorTypesShowTheButtonAndProtectedTypesHideIt() {
        val types = listOf(InputType.TYPE_NULL, InputType.TYPE_CLASS_TEXT, InputType.TYPE_CLASS_NUMBER,
            InputType.TYPE_CLASS_PHONE, InputType.TYPE_CLASS_DATETIME,
            InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_URI,
            InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_EMAIL_ADDRESS,
            InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_WEB_EDIT_TEXT,
            InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_SHORT_MESSAGE,
            InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_FILTER)
        val private = EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING
        for (type in types) {
            val session = ClipboardFieldSession()
            session.onStartInputView(type, 0, "test.editor", restarting = false)
            assertTrue(session.showsClipboardButton, "inputType=$type")
            session.onStartInputView(type, private, "test.editor", restarting = true)
            assertNull(session.viewField)
            assertTrue(session.field!!.isBlocked)
        }
        for (type in listOf(
            InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_PASSWORD,
            InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_VISIBLE_PASSWORD,
            InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_WEB_PASSWORD,
            InputType.TYPE_CLASS_NUMBER or InputType.TYPE_NUMBER_VARIATION_PASSWORD,
        )) {
            val session = ClipboardFieldSession()
            session.onStartInputView(type, 0, "test.editor", restarting = false)
            assertFalse(session.showsClipboardButton)
            assertTrue(session.field!!.isBlocked)
        }
    }

    @Test fun startInputViewRestoresTheFieldEvenWithoutStartInputAndResyncsProtectedFields() {
        val session = ClipboardFieldSession()
        session.onFinishInput()
        val normal = InputType.TYPE_CLASS_TEXT
        val password = normal or InputType.TYPE_TEXT_VARIATION_PASSWORD
        session.onStartInputView(normal, 0, "test.editor", restarting = false)
        assertTrue(session.showsClipboardButton)
        session.onStartInput(password, 0, "test.editor", restarting = false)
        assertTrue(session.onStartInputView(normal, 0, "test.editor", restarting = false).leftBlockedField)
        assertTrue(session.showsClipboardButton)
        assertTrue(session.onStartInputView(password, 0, "test.editor", restarting = true).clearTransientUi)
        assertFalse(session.showsClipboardButton)
    }

    @Test fun aRestartKeepsTheButtonAndIdentityForTheSameEditorButNotForADifferentView() {
        val session = ClipboardFieldSession()
        val normal = InputType.TYPE_CLASS_TEXT
        session.onStartInputView(normal, 0, "test.editor", restarting = false, viewId = 8)
        val field = session.field
        val restart = session.onStartInput(normal, 0, "test.editor", restarting = true, viewId = 8)
        assertTrue(session.showsClipboardButton)
        assertFalse(restart.fieldChanged)
        assertFalse(restart.clearTransientUi)
        assertSame(field, session.field)
        assertTrue(session.onStartInput(normal, 0, "test.editor", restarting = true, viewId = 9).fieldChanged)
        assertTrue(session.field!!.editorId != field!!.editorId)
        val password = normal or InputType.TYPE_TEXT_VARIATION_PASSWORD
        session.onStartInput(password, 0, "test.editor", restarting = true, viewId = 9)
        assertFalse(session.showsClipboardButton)
        assertTrue(session.onStartInput(normal, 0, "test.editor", restarting = true, viewId = 9).leftBlockedField)
        assertTrue(session.showsClipboardButton)
    }

    @Test fun viewRecreationAndWindowShownDeriveVisibilityFromTheSameState() {
        val session = ClipboardFieldSession()
        val type = InputType.TYPE_NULL
        session.onStartInputView(type, 0, "test.editor", restarting = false)
        session.onStartInput(type, 0, "test.editor", restarting = true)
        session.onStartInputView(type, 0, "test.editor", restarting = true)
        assertTrue(session.showsClipboardButton)
        session.onFinishInputView()
        assertFalse(session.onWindowShown(false, type, 0, "test.editor").activatedView)
        assertFalse(session.showsClipboardButton)
        assertTrue(session.onWindowShown(true, type, 0, "test.editor").activatedView)
        assertTrue(session.showsClipboardButton)
        session.onFinishInput()
        val protected = session.onWindowShown(true, type, EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING, "test.editor")
        assertTrue(protected.clearTransientUi)
        assertFalse(session.showsClipboardButton)
    }
}
