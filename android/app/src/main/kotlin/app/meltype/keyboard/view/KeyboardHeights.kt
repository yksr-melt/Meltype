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
        val gapDp: Int,
    )

    // 縦の寸法は指の大きさで決まるので、画面の高さに比例させず一定の dp にする。
    // 基準は Pixel 10 Pro Fold の外画面 (443 × 970dp) の行 59dp・候補帯 56dp、短辺 600dp 以上の候補帯 52dp。
    private const val ROW_DP = 59
    private const val BAR_DP = 56
    private const val TABLET_BAR_DP = 52
    private const val EDGE_DP = 8
    // 分割画面などで画面が低いときは、入力欄が残るように候補帯と 4 行を縮め、上下余白 (8dp のまま) を含めて画面高の 45% 以内にする。
    private const val MAX_HEIGHT_RATIO = 0.45f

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
            return Metrics(row, bar, side, edgeDp = 4, keyRadiusDp = 8, gapDp = 8)
        }
        // キー面の間の隙間。タップの判定には隙間も含めたセル全体を使う。
        // 横は 10 列で表示幅を使い切るので、Fold の外画面 (443dp で 8dp) と同じ比率で幅に比例させる。
        // 幅 360dp で 8dp を空けると、キー面が 26dp まで細る。広い画面では 8dp より広げない。
        val gap = (8f * w / 443f).roundToInt().coerceIn(6, 8)
        val baseBar = if (tablet) TABLET_BAR_DP else BAR_DP
        val budget = h * MAX_HEIGHT_RATIO - 2 * EDGE_DP
        val scale = (budget / (baseBar + 4 * ROW_DP)).coerceAtMost(1f)
        // 縮めるときも、候補と各行は 48dp 以上で押せるようにする。候補帯が 48dp に切り上がった分は行で吸収する。
        val bar = (baseBar * scale).toInt().coerceAtLeast(48)
        val row = minOf((ROW_DP * scale).toInt(), ((budget - bar) / 4f).toInt()).coerceAtLeast(48)
        return Metrics(row, bar, side, edgeDp = EDGE_DP, keyRadiusDp = 12, gapDp = gap)
    }
}
