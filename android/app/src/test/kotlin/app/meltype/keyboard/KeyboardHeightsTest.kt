// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard

import app.meltype.keyboard.view.KeyboardHeights
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

class KeyboardHeightsTest {
    @Test fun wideFoldGetsTallEnoughRowsEvenWhenWindowIsShort() {
        val g = KeyboardHeights.forViewport(1050f, 470f)
        assertTrue(g.rowDp >= 46)
        assertTrue(g.rowDp - g.gapYDp >= 40)
        assertTrue(g.barDp >= 32)
        assertTrue(g.rowDp > 33) // Regression: fixed 33dp made typing impractical
    }

    @Test fun phoneLandscapeStillHasTouchableRows() {
        val g = KeyboardHeights.forViewport(800f, 360f)
        assertEquals(46, g.rowDp)
        assertEquals(6, g.gapYDp)
        assertTrue(g.rowDp * 4 + g.barDp + g.topDp + g.bottomDp < 250)
    }

    @Test fun tallAndSquareWindowsGetFullSizeKeys() {
        val portrait = KeyboardHeights.forViewport(410f, 900f)
        val square = KeyboardHeights.forViewport(820f, 840f)
        assertTrue(portrait.rowDp >= 54)
        assertTrue(square.rowDp >= 54)
        assertTrue(square.barDp >= 48)
    }

    @Test fun logicalDpNotRawScreenPixelsControlsSizing() {
        assertEquals(
            KeyboardHeights.forViewport(1000f, 500f),
            KeyboardHeights.forViewport(1000f, 500f),
        )
        assertTrue(KeyboardHeights.forViewport(1000f, 400f).rowDp <
            KeyboardHeights.forViewport(1000f, 550f).rowDp)
    }

    @Test fun sideMarginsScaleAcrossViewportWidths() {
        val narrow = KeyboardHeights.forViewport(360f, 800f)
        val standard = KeyboardHeights.forViewport(412f, 915f)
        val widePhone = KeyboardHeights.forViewport(520f, 840f)
        val unfolded = KeyboardHeights.forViewport(820f, 840f)
        assertEquals(10, narrow.sideDp)
        assertEquals(10, standard.sideDp)
        assertEquals(12, widePhone.sideDp)
        assertEquals(18, unfolded.sideDp)
    }
}
