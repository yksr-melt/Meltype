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

    @Test fun portraitAndSquareWindowsUseTheFoldCoverHeightsOnEveryPhone() {
        // 縦の寸法は機種によらず Fold 外画面 (0.1.40) の行 59dp・候補帯 56dp。短辺 600dp 以上の候補帯は 52dp。
        for ((w, h) in listOf(443f to 970f, 411f to 923f, 360f to 780f, 360f to 880f, 384f to 832f, 369f to 905f)) {
            val m = KeyboardHeights.forViewport(w, h)
            assertEquals(listOf(59, 56, 8), listOf(m.rowDp, m.barDp, m.edgeDp), "$w×$h")
        }
        for ((w, h) in listOf(852f to 883f, 883f to 852f, 707f to 823f)) {
            val m = KeyboardHeights.forViewport(w, h)
            assertEquals(listOf(59, 52, 8), listOf(m.rowDp, m.barDp, m.edgeDp), "$w×$h")
        }
    }

    private fun total(m: KeyboardHeights.Metrics) = m.barDp + 4 * m.rowDp + 2 * m.edgeDp

    @Test fun lowPortraitWindowLeavesMoreThanHalfForTheEditor() {
        // 縦・正方形の画面は、候補帯＋4 行＋上下余白が画面高の 45% を超えるときだけ候補帯と行を縮める。
        // スマホは 56 + 4×59 + 16 = 308dp なので 685dp から、短辺 600dp 以上は 52 + 236 + 16 = 304dp なので 676dp から縮めない。
        assertEquals(listOf(59, 56), KeyboardHeights.forViewport(411f, 685f).let { listOf(it.rowDp, it.barDp) })
        assertTrue(KeyboardHeights.forViewport(411f, 684f).rowDp < 59)
        assertEquals(listOf(59, 52), KeyboardHeights.forViewport(650f, 676f).let { listOf(it.rowDp, it.barDp) })
        assertTrue(KeyboardHeights.forViewport(650f, 675f).rowDp < 59)
        // 候補帯が 48dp に切り上がる高さでも、行で吸収して 45% 以内に収める。
        for ((w, h) in listOf(411f to 575f, 411f to 576f, 411f to 577f, 411f to 586f, 411f to 600f,
                650f to 600f, 650f to 604f, 650f to 611f, 650f to 622f)) {
            val m = KeyboardHeights.forViewport(w, h)
            assertTrue(total(m) <= h * 0.45f, "$w×$h: $m")
            assertTrue(m.rowDp >= 48 && m.barDp >= 48, "$w×$h: $m")
        }
    }

    @Test fun veryLowPortraitWindowStopsShrinkingAt48dp() {
        // 300 × 300dp は横長ではない (縦横比 1.12 以下) ので、縦の規則で 48dp の下限に当たる。
        val m = KeyboardHeights.forViewport(300f, 300f)
        assertEquals(listOf(48, 48, 8, 12), listOf(m.rowDp, m.barDp, m.edgeDp, m.keyRadiusDp))
    }

    @Test fun portraitGapIs18PercentOfTheKeyPitch() {
        // 隙間は 10 列の 1 キー分の間隔 (表示幅 − 左右余白) ÷ 10 の 18%。dp の端数は丸めない。
        val expected = mapOf(
            360f to 6.2f, // Galaxy S24・Z Flip6
            369f to 6.4f, // Galaxy Z Fold6 の外画面
            384f to 6.6f, // Galaxy S24 Ultra
            411f to 7.1f, // Pixel 9・10a
            427f to 7.4f, // Pixel 10 Pro
            443f to 7.65f, // Pixel 10 Pro Fold の外画面
            448f to 7.7f, // Pixel 9 Pro XL
        )
        for ((w, gap) in expected) {
            val m = KeyboardHeights.forViewport(w, 1000f)
            assertEquals(gap, m.gapDp, 0.05f, "$w")
            assertEquals(0.18f, m.gapDp / ((w - 2 * m.sideDp) / 10f), 0.0001f, "$w")
        }
        // 正方形に近い内画面は 8dp で止める。
        for ((w, h) in listOf(852f to 883f, 883f to 852f, 707f to 823f)) {
            assertEquals(8f, KeyboardHeights.forViewport(w, h).gapDp, "$w×$h")
        }
    }

    @Test fun veryNarrowPortraitWindowKeepsA4dpGap() {
        // 18% では 4dp を下回る幅 (小さなフリーフォームのウィンドウなど) でも、キー面どうしが接しないようにする。
        for (w in listOf(100f, 200f, 220f)) {
            assertEquals(4f, KeyboardHeights.forViewport(w, 1000f).gapDp, "$w")
        }
    }

    @Test fun narrowGalaxyKeysAreNoLongerThinAndShort() {
        // Galaxy S24 (360 × 780dp) は、隙間 8dp・行 51dp でキー面が 26.4 × 43dp だった (0.1.40)。
        val m = KeyboardHeights.forViewport(360f, 780f)
        val faceWidth = (360f - 2 * m.sideDp) / 10 - m.gapDp
        assertTrue(faceWidth >= 28f, "$faceWidth")
        assertTrue(m.rowDp - m.gapDp >= 52.5f, "$m")
    }

    @Test fun wideWindowsKeepTheLandscapeGap() {
        for ((w, h) in listOf(970f to 443f, 923f to 411f, 800f to 360f, 780f to 360f)) {
            assertEquals(8f, KeyboardHeights.forViewport(w, h).gapDp)
        }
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
