// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard

import app.meltype.keyboard.view.FloatingMenuAction
import app.meltype.keyboard.view.floatingMenuItems
import app.meltype.keyboard.view.floatingMenuPlacement
import app.meltype.keyboard.view.isPointInsideAnchor
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class FloatingKeyboardMenuTest {
    @Test
    fun menuItemsRespectModeAndEmojiSetting() {
        val withoutEmoji = floatingMenuItems(japanese = true, emojiEnabled = false)
        assertEquals(
            listOf(
                FloatingMenuAction.TOGGLE_MODE,
                FloatingMenuAction.SHOW_SOFT_KEYBOARD,
                FloatingMenuAction.SHOW_SYMBOLS,
                FloatingMenuAction.OPEN_SETTINGS,
            ),
            withoutEmoji.map { it.action },
        )
        assertEquals("英数に切り替え", withoutEmoji.first().label)
        assertEquals("日本語", withoutEmoji.first().badge)

        val withEmoji = floatingMenuItems(japanese = false, emojiEnabled = true)
        assertEquals(
            listOf(
                FloatingMenuAction.TOGGLE_MODE,
                FloatingMenuAction.SHOW_SOFT_KEYBOARD,
                FloatingMenuAction.SHOW_SYMBOLS,
                FloatingMenuAction.SHOW_EMOJI,
                FloatingMenuAction.OPEN_SETTINGS,
            ),
            withEmoji.map { it.action },
        )
        assertEquals("日本語に切り替え", withEmoji.first().label)
        assertEquals("英数", withEmoji.first().badge)
    }

    @Test
    fun menuPlacementAlignsAboveAnchorAndClampsToScreenSize() {
        val normal = floatingMenuPlacement(
            anchorLeft = 36,
            anchorTop = 1800,
            anchorWidth = 144,
            menuWidth = 756,
            menuHeight = 600,
            screenWidth = 1080,
            screenHeight = 2400,
            marginPx = 36,
            gapPx = 18,
            tipEdgeInsetPx = 54f,
        )
        assertEquals(36, normal.left)
        assertEquals(1182, normal.top)
        assertEquals(600, normal.height)
        assertEquals(72f, normal.tipX)

        val shortLandscape = floatingMenuPlacement(
            anchorLeft = 900,
            anchorTop = 200,
            anchorWidth = 144,
            menuWidth = 756,
            menuHeight = 600,
            screenWidth = 1080,
            screenHeight = 480,
            marginPx = 36,
            gapPx = 18,
            tipEdgeInsetPx = 54f,
        )
        assertEquals(288, shortLandscape.left)
        assertEquals(36, shortLandscape.top)
        assertEquals(408, shortLandscape.height)
        assertTrue(shortLandscape.tipX in 54f..(756f - 54f))
    }

    @Test
    fun detectsTouchInsideAnchorBounds() {
        assertTrue(isPointInsideAnchor(50f, 100f, anchorLeft = 20, anchorTop = 80, anchorWidth = 48, anchorHeight = 48))
        assertFalse(isPointInsideAnchor(10f, 100f, anchorLeft = 20, anchorTop = 80, anchorWidth = 48, anchorHeight = 48))
        assertFalse(isPointInsideAnchor(50f, 140f, anchorLeft = 20, anchorTop = 80, anchorWidth = 48, anchorHeight = 48))
    }
}
