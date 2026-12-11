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
    ) {
        // Pixel 10 Pro Fold 相当の外画面・内画面では、キー面の高さの約 1/5 を角丸にする。
        // 低い横画面でも Material の small (8dp) から medium (12dp) の範囲に収める。
        val keyRadiusDp = ((rowDp - GAP_DP) / 5f).coerceIn(8f, 12f)
    }

    // キー面の間には 8dp 空ける。タップの判定には隙間も含めたセル全体を使う。
    const val GAP_DP = 8

    fun forViewport(widthDp: Float, heightDp: Float): Metrics {
        val w = widthDp.takeIf { it.isFinite() && it > 0f } ?: 400f
        val h = heightDp.takeIf { it.isFinite() && it > 0f } ?: 800f
        // 展開した Fold は回してもほぼ正方形。縦横が 12% を超えて横長のときだけ行を詰める。
        val wide = w > h * 1.12f
        val row = if (wide) (h * 0.11f).roundToInt().coerceIn(48, 58)
                  else (h * 0.074f).roundToInt().coerceIn(54, 66)
        // 横長のときは入力欄に高さを残す。候補はどの向きでも 48dp 以上の高さで押せる。
        // 短辺がタブレット幅 (600dp) に達したら、横に候補を多く並べられる分、高さを抑える。
        val maxBar = if (minOf(w, h) >= 600f) 56 else 64
        val bar = (h * 0.07f).roundToInt().coerceIn(48, maxBar)
        // 左右は表示幅の約 2%。狭い外画面でキーを削りすぎず、大画面でも親指が端から届く幅にする。
        val side = (w * 0.02f).roundToInt().coerceIn(8, 20)
        return Metrics(row, bar, side, if (wide) 4 else 10)
    }
}
