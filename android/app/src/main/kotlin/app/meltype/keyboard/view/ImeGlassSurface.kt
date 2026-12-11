// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard.view

import android.content.Context
import android.graphics.Color
import android.graphics.drawable.ColorDrawable
import android.graphics.drawable.GradientDrawable
import android.os.Build
import android.view.Window
import android.view.WindowManager

/**
 * Translucent rounded IME surface. Cross-window blur-behind is deliberately
 * forbidden because it blurs the app under the keyboard as well as the IME.
 * Real wallpaper-through transparency depends on OEM compositor behavior.
 */
internal object ImeGlassSurface {
    // ウィンドウ・キー面・上辺の光を、同じ円弧に重ねる。
    const val CORNER_DP = 24f

    fun configureWindow(window: Window?, context: Context, palette: Palette = Palette.of(context)) {
        val ime = window ?: return
        val d = context.resources.displayMetrics.density
        val corner = CORNER_DP * d
        ime.setBackgroundDrawable(GradientDrawable().apply {
            setColor(palette.windowScrim)
            cornerRadii = floatArrayOf(corner, corner, corner, corner, 0f, 0f, 0f, 0f)
        })
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
            ime.setBackgroundBlurRadius((36f * d).toInt())
        }
        ime.clearFlags(
            WindowManager.LayoutParams.FLAG_BLUR_BEHIND or
                WindowManager.LayoutParams.FLAG_DIM_BEHIND,
        )
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
            val params = ime.attributes
            params.blurBehindRadius = 0
            params.dimAmount = 0f
            ime.attributes = params
        }
    }

    /** フローティング UI のみ表示するときに、背後のアプリがそのまま透けて見えるよう IME ウィンドウ背景を消す。 */
    fun clearWindow(window: Window?) {
        val ime = window ?: return
        ime.setBackgroundDrawable(ColorDrawable(Color.TRANSPARENT))
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            ime.isNavigationBarContrastEnforced = false
        }
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
            ime.setBackgroundBlurRadius(0)
        }
    }

    fun keyboardBackground(context: Context, palette: Palette = Palette.of(context)): GradientDrawable {
        val corner = CORNER_DP * context.resources.displayMetrics.density
        return GradientDrawable(
            GradientDrawable.Orientation.TOP_BOTTOM,
            intArrayOf(palette.surfaceTop, palette.surfaceBottom),
        ).apply {
            cornerRadii = floatArrayOf(corner, corner, corner, corner, 0f, 0f, 0f, 0f)
        }
    }
}
