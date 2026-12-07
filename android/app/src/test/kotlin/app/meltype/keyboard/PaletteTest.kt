// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard

import app.meltype.keyboard.view.Palette
import kotlin.math.pow
import kotlin.test.Test
import kotlin.test.assertTrue

class PaletteTest {
    /** WCAG 2 の相対輝度。 */
    private fun luminance(color: Int): Double {
        fun channel(v: Int): Double {
            val c = v / 255.0
            return if (c <= 0.03928) c / 12.92 else ((c + 0.055) / 1.055).pow(2.4)
        }
        return 0.2126 * channel(color shr 16 and 0xFF) + 0.7152 * channel(color shr 8 and 0xFF) +
            0.0722 * channel(color and 0xFF)
    }

    private fun contrast(a: Int, b: Int): Double {
        val (hi, lo) = listOf(luminance(a), luminance(b)).sortedDescending()
        return (hi + 0.05) / (lo + 0.05)
    }

    private fun assertReadable(name: String, text: Int, background: Int) {
        val ratio = contrast(text, background)
        assertTrue(ratio >= 4.5, "$name: コントラスト比 %.2f".format(ratio))
    }

    @Test fun text_is_readable_on_every_surface_it_is_drawn_on() {
        for ((name, p) in listOf("light" to Palette.light, "dark" to Palette.dark)) {
            assertReadable("$name key", p.text, p.key)
            assertReadable("$name functionKey", p.text, p.functionKey)
            assertReadable("$name keyPressed", p.text, p.keyPressed)
            assertReadable("$name background", p.text, p.background)
            // 固定した ⇧、フリックの案内で選んでいる向き、選択中の候補、導入画面の目立たせたボタン。
            assertReadable("$name accent", p.onAccent, p.accent)
            assertReadable("$name functionKeyPressed", p.text, p.functionKeyPressed)
            // あa と確定キー。
            assertReadable("$name pill", p.onPill, p.pill)
            assertReadable("$name pillPressed", p.onPill, p.pillPressed)
            // フリックの案内の、選んでいない向き。
            assertReadable("$name popup", p.text, p.popup)
        }
    }

    @Test fun a_pressed_key_differs_from_the_same_key_at_rest() {
        for ((name, p) in listOf("light" to Palette.light, "dark" to Palette.dark)) {
            assertDistinct("$name key", p.key, p.keyPressed)
            assertDistinct("$name functionKey", p.functionKey, p.functionKeyPressed)
            assertDistinct("$name pill", p.pill, p.pillPressed)
        }
    }

    @Test fun the_flick_popup_does_not_look_like_a_key() {
        for ((name, p) in listOf("light" to Palette.light, "dark" to Palette.dark)) {
            for ((surface, color) in listOf("key" to p.key, "functionKey" to p.functionKey, "background" to p.background, "keyPressed" to p.keyPressed)) {
                assertDistinct("$name popup / $surface", p.popup, color)
            }
            // ふちの線は、案内の中の色とも、まわりのキーや背景とも、はっきり違う。
            for ((surface, color) in listOf("popup" to p.popup, "key" to p.key, "functionKey" to p.functionKey, "background" to p.background)) {
                val ratio = contrast(p.popupOutline, color)
                assertTrue(ratio >= 1.8, "$name popupOutline / $surface: %.2f".format(ratio))
            }
            assertDistinct("$name accent / popup", p.accent, p.popup)
        }
    }

    @Test fun dark_mode_has_its_own_palette_and_high_contrast_surfaces() {
        kotlin.test.assertNotEquals(Palette.light.background, Palette.dark.background)
        kotlin.test.assertNotEquals(Palette.light.key, Palette.dark.key)
        kotlin.test.assertNotEquals(Palette.light.pill, Palette.dark.pill)
        kotlin.test.assertNotEquals(Palette.light.text, Palette.dark.text)
        val d = Palette.dark
        assertTrue(luminance(d.background) < luminance(Palette.light.background))
        assertTrue(luminance(d.key) < luminance(Palette.light.key))
        kotlin.test.assertEquals(0xFF0069D9.toInt(), Palette.light.pill)
        kotlin.test.assertEquals(0xFFFFFFFF.toInt(), Palette.light.onPill)
        kotlin.test.assertEquals(0xFFFFFFFF.toInt(), Palette.light.key)
    }


    /** 見分けがつく: 明るさの比が 1.12 以上あるか、色みがはっきり違う。 */
    private fun assertDistinct(name: String, a: Int, b: Int) {
        fun channels(c: Int) = listOf(c shr 16 and 0xFF, c shr 8 and 0xFF, c and 0xFF)
        val farthest = channels(a).zip(channels(b)).maxOf { (x, y) -> kotlin.math.abs(x - y) }
        assertTrue(contrast(a, b) >= 1.12 || farthest >= 40, "$name: 比 %.2f、色の差 %d".format(contrast(a, b), farthest))
    }
}
