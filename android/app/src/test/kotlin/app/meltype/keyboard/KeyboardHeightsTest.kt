// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard

import app.meltype.keyboard.view.KeyboardHeights
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

class KeyboardHeightsTest {
    // Pixel 10 Pro Fold の外画面 1080×2364、内画面 2076×2152。テスト用の論理密度は 408 / 373dpi。
    private val cover = KeyboardHeights.forViewport(424f, 927f)
    private val inner = KeyboardHeights.forViewport(891f, 923f)

    @Test fun openingFoldWidensMarginsAndLowersCandidateBar() {
        assertTrue(cover.sideDp < inner.sideDp)
        assertTrue(inner.barDp in 48 until cover.barDp)
        assertTrue(inner.rowDp >= cover.rowDp)
    }

    @Test fun rotatingNearlySquareScreenKeepsFullHeightKeys() {
        val rotated = KeyboardHeights.forViewport(923f, 891f)
        assertTrue(rotated.rowDp >= 54)
        assertEquals(inner.barDp, rotated.barDp)
    }

    @Test fun shortLandscapeKeepsTargetsAndLeavesRoomForEditor() {
        val short = KeyboardHeights.forViewport(800f, 360f)
        assertTrue(short.rowDp >= 48)
        assertTrue(short.barDp >= 48)
        assertTrue(short.rowDp * 4 + short.barDp + 2 * short.edgeDp < 250)
        assertTrue(short.rowDp < KeyboardHeights.forViewport(800f, 500f).rowDp)
    }

    @Test fun keyCornersUseMaterialSmallInLandscapeAndMediumOnSquareOrTallWindows() {
        assertEquals(8, KeyboardHeights.forViewport(927f, 424f).keyRadiusDp)
        assertEquals(12, cover.keyRadiusDp)
        assertEquals(12, inner.keyRadiusDp)
        assertEquals(12, KeyboardHeights.forViewport(923f, 891f).keyRadiusDp)
    }

    @Test fun portraitAndSquareWindowsKeepRoomForTheEditor() {
        val outside = KeyboardHeights.forViewport(443f, 970f)
        val inside = KeyboardHeights.forViewport(852f, 883f)
        assertEquals(listOf(59, 56, 8), listOf(outside.rowDp, outside.barDp, outside.edgeDp))
        assertEquals(listOf(58, 52, 8), listOf(inside.rowDp, inside.barDp, inside.edgeDp))
    }

    @Test fun wideTabletKeepsLandscapeRowAndBandHeights() {
        val tablet = KeyboardHeights.forViewport(1200f, 800f)
        assertEquals(58, tablet.rowDp)
        assertEquals(56, tablet.barDp)
        assertEquals(4, tablet.edgeDp)
    }

    @Test fun missingWindowDimensionsUsePhoneDefaults() {
        assertEquals(KeyboardHeights.forViewport(400f, 800f),
            KeyboardHeights.forViewport(Float.NaN, 0f))
    }
}
