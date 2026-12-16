// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard.view

import android.content.Context
import android.content.res.Configuration

data class Palette(
    val background: Int,
    val key: Int,
    val functionKey: Int,
    val keyPressed: Int,
    val functionKeyPressed: Int,
    /** あa と確定キー（両端が半円のキー）の色と、その上に描く文字や絵の色。 */
    val pill: Int,
    val pillPressed: Int,
    val onPill: Int,
    /** フリックの案内の中の色と、ふちの線の色。キーと見分けがつく色にする。 */
    val popup: Int,
    val popupOutline: Int,
    val text: Int,
    val subText: Int,
    val accent: Int,
    /** [accent] で塗った上に書く文字の色。 */
    val onAccent: Int,
    val isDark: Boolean = false,
    /** 退避 UI やナビゲーションバーの輝度判定に使う不透明な背景色。 */
    val solidBackground: Int = background or 0xFF000000.toInt(),
    /** IME ウィンドウ自体の透過背景色。 */
    val windowScrim: Int = if (isDark) 0xCC14161B.toInt() else 0x66F4F4F4,
    /** キーボード面の上端グラデーション色。 */
    val surfaceTop: Int = if (isDark) 0xBF181A20.toInt() else 0x55F4F4F4,
    /** キーボード面の下端グラデーション色。 */
    val surfaceBottom: Int = if (isDark) 0xD914161B.toInt() else 0x77F4F4F4,
    /** キーボード上端のヘアラインの色。 */
    val topEdgeHighlight: Int = if (isDark) 0x26E6ECF5 else 0xBFFFFFFF.toInt(),
    /** ポップアップやフローティングボタンの輪郭線。 */
    val outline: Int = if (isDark) 0x4DB2B8C4 else (subText and 0x00FFFFFF) or 0x2E000000,
    /** ポップアップ内の区切り線。 */
    val divider: Int = if (isDark) 0x38B2B8C4 else (subText and 0x00FFFFFF) or 0x24000000,
    /** 候補ポップアップの選択行やメニューバッジに敷く薄い強調色。 */
    val selectionTint: Int = if (isDark) 0x298AC0FF else (pill and 0x00FFFFFF) or 0x1A000000,
    /** 変換中の選択文節に敷く背景色。 */
    val clauseHighlight: Int = (accent and 0x00FFFFFF) or 0x59000000,
) {
    companion object {
        private fun create(dark: Boolean): Palette = if (dark) {
            Palette(
                background = 0xE616181D.toInt(),
                key = 0xFF2E3138.toInt(),
                functionKey = 0xFF23262C.toInt(),
                keyPressed = 0xFF464B55.toInt(),
                functionKeyPressed = 0xFF393E47.toInt(),
                pill = 0xFF8AC0FF.toInt(),
                pillPressed = 0xFF69A8F5.toInt(),
                onPill = 0xFF0A1B33.toInt(),
                popup = 0xFF213C66.toInt(),
                popupOutline = 0xFF83ABE8.toInt(),
                text = 0xFFF2F4F8.toInt(),
                subText = 0xFFB2B8C4.toInt(),
                accent = 0xFF8AC0FF.toInt(),
                onAccent = 0xFF0A1B33.toInt(),
                isDark = true,
                solidBackground = 0xFF16181D.toInt(),
                windowScrim = 0xCC14161B.toInt(),
                surfaceTop = 0xBF181A20.toInt(),
                surfaceBottom = 0xD914161B.toInt(),
                topEdgeHighlight = 0x26E6ECF5,
                outline = 0x4DB2B8C4,
                divider = 0x38B2B8C4,
                selectionTint = 0x298AC0FF,
                clauseHighlight = 0x598AC0FF,
            )
        } else {
            Palette(
                background = 0xB8F4F4F4.toInt(),
                key = 0xFFFFFFFF.toInt(),
                functionKey = 0xFFFFFFFF.toInt(),
                keyPressed = 0xFFE4E4E6.toInt(),
                functionKeyPressed = 0xFFE4E4E6.toInt(),
                pill = 0xFF0069D9.toInt(),
                pillPressed = 0xFF0056B8.toInt(),
                onPill = 0xFFFFFFFF.toInt(),
                popup = 0xFFA2B8DE.toInt(),
                popupOutline = 0xFF3154A1.toInt(),
                text = 0xFF1B1D21.toInt(),
                subText = 0xFF636A78.toInt(),
                accent = 0xFF1368D3.toInt(),
                onAccent = 0xFFFFFFFF.toInt(),
                isDark = false,
                solidBackground = 0xFFF4F4F4.toInt(),
                windowScrim = 0x66F4F4F4,
                surfaceTop = 0x55F4F4F4,
                surfaceBottom = 0x77F4F4F4,
                topEdgeHighlight = 0xBFFFFFFF.toInt(),
                outline = 0x2E636A78,
                divider = 0x24636A78,
                selectionTint = 0x1A0069D9,
                clauseHighlight = 0x591368D3,
            )
        }

        internal val light by lazy { create(false) }
        internal val dark by lazy { create(true) }

        fun isDarkUiMode(uiMode: Int): Boolean =
            (uiMode and Configuration.UI_MODE_NIGHT_MASK) == Configuration.UI_MODE_NIGHT_YES

        fun nightModeChanged(previousUiMode: Int, newUiMode: Int): Boolean =
            (previousUiMode and Configuration.UI_MODE_NIGHT_MASK) !=
                (newUiMode and Configuration.UI_MODE_NIGHT_MASK)

        fun forUiMode(uiMode: Int): Palette = if (isDarkUiMode(uiMode)) dark else light

        fun of(config: Configuration): Palette = forUiMode(config.uiMode)

        fun of(context: Context): Palette = of(context.resources.configuration)
    }
}

/** 設定画面・単語編集画面・ライセンス画面で共有するテーマ配色。 */
data class SettingsPalette(
    val isDark: Boolean,
    val background: Int,
    val card: Int,
    val cardPressed: Int,
    val selectedRow: Int,
    val text: Int,
    val secondary: Int,
    val line: Int,
    val accent: Int,
    val onAccent: Int,
    val danger: Int,
) {
    companion object {
        internal val light by lazy {
            SettingsPalette(
                isDark = false,
                background = 0xFFF5F5F8.toInt(),
                card = 0xFFFFFFFF.toInt(),
                cardPressed = 0xFFEAECEF.toInt(),
                selectedRow = 0xFFE8EDF6.toInt(),
                text = 0xFF1A1A20.toInt(),
                secondary = 0xFF686872.toInt(),
                line = 0xFFE5E5EA.toInt(),
                accent = 0xFF0069D9.toInt(),
                onAccent = 0xFFFFFFFF.toInt(),
                danger = 0xFFC62828.toInt(),
            )
        }

        internal val dark by lazy {
            SettingsPalette(
                isDark = true,
                background = 0xFF14161A.toInt(),
                card = 0xFF22252B.toInt(),
                cardPressed = 0xFF32363F.toInt(),
                selectedRow = 0xFF28374E.toInt(),
                text = 0xFFF2F4F8.toInt(),
                secondary = 0xFFB2B8C4.toInt(),
                line = 0xFF353942.toInt(),
                accent = 0xFF8AC0FF.toInt(),
                onAccent = 0xFF0A1B33.toInt(),
                danger = 0xFFFF8A80.toInt(),
            )
        }

        fun forUiMode(uiMode: Int): SettingsPalette = if (Palette.isDarkUiMode(uiMode)) dark else light

        fun of(config: Configuration): SettingsPalette = forUiMode(config.uiMode)

        fun of(context: Context): SettingsPalette = of(context.resources.configuration)
    }
}
