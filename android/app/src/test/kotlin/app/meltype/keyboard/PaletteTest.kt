// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard

import android.content.res.Configuration
import app.meltype.keyboard.clipboard.clipboardKindColor
import app.meltype.keyboard.view.Palette
import app.meltype.keyboard.view.SettingsPalette
import kotlin.math.abs
import kotlin.math.pow
import kotlin.math.roundToInt
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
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

    /** 半透明の [foreground] を不透明の [background] の上に合成した色（ARGB）。 */
    private fun compositeOver(foreground: Int, background: Int): Int {
        val alpha = (foreground ushr 24 and 0xFF) / 255.0
        fun blend(fg: Int, bg: Int): Int = (fg * alpha + bg * (1.0 - alpha)).roundToInt().coerceIn(0, 255)
        val r = blend(foreground shr 16 and 0xFF, background shr 16 and 0xFF)
        val g = blend(foreground shr 8 and 0xFF, background shr 8 and 0xFF)
        val b = blend(foreground and 0xFF, background and 0xFF)
        return (0xFF shl 24) or (r shl 16) or (g shl 8) or b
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
            assertReadable("$name functionKeyPressed", p.text, p.functionKeyPressed)
            assertReadable("$name background", p.text, p.background)
            assertReadable("$name solidBackground", p.text, p.solidBackground)
            // 補助文字（スペースの「あ」、絵文字の空状態、候補ポップアップのガイド・注釈・フッター）。
            assertReadable("$name subText / key", p.subText, p.key)
            assertReadable("$name subText / functionKey", p.subText, p.functionKey)
            assertReadable("$name subText / solidBackground", p.subText, p.solidBackground)
            // 固定した ⇧、フリックの案内で選んでいる向き、言語メニューのホバー。
            assertReadable("$name accent", p.onAccent, p.accent)
            // 候補ポップアップの選択番号や退避 UI の操作リンク。
            assertReadable("$name accent / key", p.accent, p.key)
            assertReadable("$name accent / solidBackground", p.accent, p.solidBackground)
            // あa と確定キー、開いたフローティングボタン。
            assertReadable("$name pill", p.onPill, p.pill)
            assertReadable("$name pillPressed", p.onPill, p.pillPressed)
            // 候補バーの選択中候補（背景上に pill 色で描画）。
            assertReadable("$name pill / solidBackground", p.pill, p.solidBackground)
            // 候補ポップアップの選択行とフローティングメニューのバッジ（key 上に selectionTint を重ねた面）。
            val tintedSurface = compositeOver(p.selectionTint, p.key)
            assertReadable("$name text / selectionTint", p.text, tintedSurface)
            assertReadable("$name pill / selectionTint", p.pill, tintedSurface)
            assertReadable("$name accent / selectionTint", p.accent, tintedSurface)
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

    @Test fun dark_mode_uses_dark_surfaces_and_light_text_with_clear_elevation() {
        val light = Palette.light
        val dark = Palette.dark

        assertFalse(light.isDark)
        assertTrue(dark.isDark)

        // ライトは明るい背景 + 暗い文字、ダークは暗い背景 + 明るい文字。
        assertTrue(luminance(light.solidBackground) > 0.5, "light solidBackground should be light")
        assertTrue(luminance(dark.solidBackground) < 0.2, "dark solidBackground should be dark")
        assertTrue(luminance(light.text) < 0.2, "light text should be dark")
        assertTrue(luminance(dark.text) > 0.7, "dark text should be light")

        // ダークモードでは完全な純黒 (#000000) を避け、背景 < 機能キー < 文字キー < 押下状態 の明度階層を保つ。
        assertTrue(dark.solidBackground != 0xFF000000.toInt(), "avoid pure black keyboard surface")
        assertTrue(luminance(dark.solidBackground) < luminance(dark.functionKey), "functionKey rises above background")
        assertTrue(luminance(dark.functionKey) < luminance(dark.key), "key rises above functionKey")
        assertTrue(luminance(dark.key) < luminance(dark.keyPressed), "pressed key rises above resting key")
        assertTrue(luminance(dark.functionKey) < luminance(dark.functionKeyPressed), "pressed functionKey rises above resting functionKey")
        assertDistinct("dark key / background", dark.key, dark.solidBackground)
        assertDistinct("dark functionKey / background", dark.functionKey, dark.solidBackground)
        assertDistinct("dark key / functionKey", dark.key, dark.functionKey)

        // ダークモードの透過面は、背後に白画面があっても候補バー文字・選択候補の可読性を維持する。
        val overWhiteTop = compositeOver(dark.surfaceTop, compositeOver(dark.windowScrim, 0xFFFFFFFF.toInt()))
        val overWhiteBottom = compositeOver(dark.surfaceBottom, compositeOver(dark.windowScrim, 0xFFFFFFFF.toInt()))
        assertReadable("dark candidate text over white app (top)", dark.text, overWhiteTop)
        assertReadable("dark candidate text over white app (bottom)", dark.text, overWhiteBottom)
        assertReadable("dark selected candidate over white app (top)", dark.pill, overWhiteTop)
        assertReadable("dark selected candidate over white app (bottom)", dark.pill, overWhiteBottom)

        // ダークモードの上端ヘアラインはライトの白線より控えめにする。
        val darkEdgeAlpha = dark.topEdgeHighlight ushr 24 and 0xFF
        val lightEdgeAlpha = light.topEdgeHighlight ushr 24 and 0xFF
        assertTrue(darkEdgeAlpha in 0x10..0x40, "dark top edge alpha should be subtle: $darkEdgeAlpha")
        assertTrue(darkEdgeAlpha < lightEdgeAlpha, "dark top edge should be softer than light")
    }

    @Test fun settings_palette_meets_contrast_and_hierarchy_in_light_and_dark_modes() {
        for ((name, s) in listOf("light" to SettingsPalette.light, "dark" to SettingsPalette.dark)) {
            assertReadable("$name settings text / background", s.text, s.background)
            assertReadable("$name settings text / card", s.text, s.card)
            assertReadable("$name settings text / cardPressed", s.text, s.cardPressed)
            assertReadable("$name settings text / selectedRow", s.text, s.selectedRow)
            assertReadable("$name settings secondary / background", s.secondary, s.background)
            assertReadable("$name settings secondary / card", s.secondary, s.card)
            assertReadable("$name settings secondary / selectedRow", s.secondary, s.selectedRow)
            assertReadable("$name settings onAccent / accent", s.onAccent, s.accent)
            assertReadable("$name settings danger / background", s.danger, s.background)
            assertReadable("$name settings danger / card", s.danger, s.card)
            assertDistinct("$name settings card / cardPressed", s.card, s.cardPressed)
            assertDistinct("$name settings card / selectedRow", s.card, s.selectedRow)
        }

        val dark = SettingsPalette.dark
        val light = SettingsPalette.light
        assertFalse(light.isDark)
        assertTrue(dark.isDark)
        assertTrue(luminance(light.background) > 0.5)
        assertTrue(luminance(dark.background) < 0.2)
        // ダーク設定画面でも背景 < カード < 押下/選択行 の明度階層を保つ。
        assertTrue(luminance(dark.background) < luminance(dark.card))
        assertTrue(luminance(dark.card) < luminance(dark.cardPressed))
        assertTrue(luminance(dark.card) < luminance(dark.selectedRow))
    }

    @Test fun ui_mode_helpers_resolve_theme_and_detect_night_mode_changes() {
        val lightMode = Configuration.UI_MODE_NIGHT_NO or Configuration.UI_MODE_TYPE_NORMAL
        val darkMode = Configuration.UI_MODE_NIGHT_YES or Configuration.UI_MODE_TYPE_NORMAL
        val darkDeskMode = Configuration.UI_MODE_NIGHT_YES or Configuration.UI_MODE_TYPE_DESK
        val undefinedMode = Configuration.UI_MODE_NIGHT_UNDEFINED or Configuration.UI_MODE_TYPE_NORMAL

        assertFalse(Palette.isDarkUiMode(lightMode))
        assertFalse(Palette.isDarkUiMode(undefinedMode))
        assertTrue(Palette.isDarkUiMode(darkMode))
        assertTrue(Palette.isDarkUiMode(darkDeskMode))

        assertEquals(Palette.light, Palette.forUiMode(lightMode))
        assertEquals(Palette.light, Palette.forUiMode(undefinedMode))
        assertEquals(Palette.dark, Palette.forUiMode(darkMode))
        assertEquals(SettingsPalette.light, SettingsPalette.forUiMode(lightMode))
        assertEquals(SettingsPalette.dark, SettingsPalette.forUiMode(darkMode))

        assertTrue(Palette.nightModeChanged(lightMode, darkMode))
        assertTrue(Palette.nightModeChanged(darkMode, lightMode))
        assertTrue(Palette.nightModeChanged(undefinedMode, darkMode))
        assertFalse(Palette.nightModeChanged(darkMode, darkDeskMode))
        assertFalse(Palette.nightModeChanged(lightMode, lightMode))
    }

    @Test fun clipboard_panel_kind_colors_and_image_frame_are_readable_in_light_and_dark_modes() {
        for ((name, p) in listOf("light" to Palette.light, "dark" to Palette.dark)) {
            for (kind in listOf("text", "link", "image", "rich", "file")) {
                assertReadable("$name clipboard kind $kind / key", clipboardKindColor(kind, p), p.key)
            }
            assertTrue(luminance(p.solidBackground) < luminance(p.key), "$name clipboard image frame should sit below card")
        }
        assertTrue(luminance(Palette.dark.solidBackground) < 0.2, "dark clipboard image frame should be dark")
        assertDistinct("dark clipboard image frame / key", Palette.dark.solidBackground, Palette.dark.key)
    }

    /** 見分けがつく: 明るさの比が 1.12 以上あるか、色みがはっきり違う。 */
    private fun assertDistinct(name: String, a: Int, b: Int) {
        fun channels(c: Int) = listOf(c shr 16 and 0xFF, c shr 8 and 0xFF, c and 0xFF)
        val farthest = channels(a).zip(channels(b)).maxOf { (x, y) -> abs(x - y) }
        assertTrue(contrast(a, b) >= 1.12 || farthest >= 40, "$name: 比 %.2f、色の差 %d".format(contrast(a, b), farthest))
    }
}
