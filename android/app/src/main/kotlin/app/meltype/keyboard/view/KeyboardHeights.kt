// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard.view

import kotlin.math.roundToInt

/** IME の表示幅とウィンドウの高さから、キーと候補バーに共通の寸法を dp で求める。 */
object KeyboardHeights {
    data class Metrics(
        val rowDp: Int,
        val barDp: Int,
        val sideDp: Int,
        val edgeDp: Int,
        val keyRadiusDp: Int,
    )

    // キー面の間には 8dp 空ける。タップの判定には隙間も含めたセル全体を使う。
    const val GAP_DP = 8

    fun forViewport(widthDp: Float, heightDp: Float): Metrics {
        val w = widthDp.takeIf { it.isFinite() && it > 0f } ?: 400f
        val h = heightDp.takeIf { it.isFinite() && it > 0f } ?: 800f
        // 展開した Fold は回してもほぼ正方形。縦横が 12% を超えて横長のときだけ行を詰める。
        val wide = w > h * 1.12f
        // 左右は表示幅の約 2%。狭い外画面でキーを削りすぎず、大画面でも親指が端から届く幅にする。
        val side = (w * 0.02f).roundToInt().coerceIn(8, 20)
        val tablet = minOf(w, h) >= 600f
        // 横長では入力欄の高さが限られるので、キー・候補とも従来の横向き寸法を使う。
        if (wide) {
            val row = (h * 0.11f).roundToInt().coerceIn(48, 58)
            val bar = (h * 0.07f).roundToInt().coerceIn(48, if (tablet) 56 else 64)
            return Metrics(row, bar, side, edgeDp = 4, keyRadiusDp = 8)
        }
        // 縦と展開した Fold では入力面の高さを約 1 割抑え、各行と候補は 48dp 以上を確保する。
        val row = (h * 0.066f).roundToInt().coerceIn(48, 59)
        val bar = (h * 0.06f).roundToInt().coerceIn(48, if (tablet) 52 else 56)
        return Metrics(row, bar, side, edgeDp = 8, keyRadiusDp = 12)
    }
}
