// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard.view

import kotlin.math.roundToInt

/**
 * One source of truth for key and candidate geometry. Inputs are the actual
 * keyboard window width and the available display height in density-independent
 * pixels, not raw physical pixels or an assumed device model.
 */
object KeyboardHeights {
    data class Metrics(
        val rowDp: Int,
        val barDp: Int,
        val gapXDp: Int,
        val gapYDp: Int,
        val sideDp: Int,
        val topDp: Int,
        val bottomDp: Int,
    )

    fun forViewport(widthDp: Float, heightDp: Float): Metrics {
        val w = widthDp.takeIf { it.isFinite() && it > 0f } ?: 400f
        val h = heightDp.takeIf { it.isFinite() && it > 0f } ?: 800f
        // Square and portrait unfolded screens retain full-height touch targets;
        // only truly wide viewports use the compact landscape scale.
        val wide = w > h * 1.12f
        val unfolded = w >= 700f
        val row = if (wide) (h * 0.11f).roundToInt().coerceIn(46, 58)
                  else (h * 0.074f).roundToInt().coerceIn(54, 66)
        val bar = if (wide) (h * 0.082f).roundToInt().coerceIn(32, 44)
                  else if (unfolded) (h * 0.082f).roundToInt().coerceIn(48, 62)
                  else (h * 0.09f).roundToInt().coerceIn(70, 76)
        val side = when {
            wide -> 14
            unfolded -> 18
            w >= 480f -> 12
            else -> 10
        }
        val gapX = if (wide || unfolded) 6 else 7
        val gapY = if (wide) 6 else if (unfolded) 8 else 9
        val top = if (wide) 7 else if (unfolded) 10 else 11
        val bottom = if (wide) 7 else if (unfolded) 10 else 10
        return Metrics(row, bar, gapX, gapY, side, top, bottom)
    }
}
