// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard

import android.app.Activity
import android.graphics.Rect
import android.os.Build
import android.view.View
import android.view.ViewGroup
import android.view.WindowInsets
import android.view.WindowInsetsController

/**
 * ステータスバーとナビゲーションバーの色およびアイコン明暗をテーマに合わせる。
 * API 30 以降は WindowInsetsController を使い、ライト / ダーク両方向へ確実に切り替える。
 */
fun Activity.applySystemBarTheme(backgroundColor: Int, dark: Boolean) {
    @Suppress("DEPRECATION")
    window.statusBarColor = backgroundColor
    @Suppress("DEPRECATION")
    window.navigationBarColor = backgroundColor
    if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
        window.isNavigationBarContrastEnforced = false
    }
    if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
        val mask = WindowInsetsController.APPEARANCE_LIGHT_STATUS_BARS or
            WindowInsetsController.APPEARANCE_LIGHT_NAVIGATION_BARS
        val appearance = if (dark) 0 else mask
        // setContentView より前に呼ばれると PhoneWindow の mDecor が未生成で insetsController が NPE を投げるため、先に decorView を初期化する。
        val decor = window.decorView
        val controller = window.insetsController
        if (controller != null) {
            controller.setSystemBarsAppearance(appearance, mask)
        } else {
            decor.post {
                window.insetsController?.setSystemBarsAppearance(appearance, mask)
            }
        }
    } else {
        @Suppress("DEPRECATION")
        val lightFlags = View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR or View.SYSTEM_UI_FLAG_LIGHT_NAVIGATION_BAR
        @Suppress("DEPRECATION")
        window.decorView.systemUiVisibility = if (dark) {
            window.decorView.systemUiVisibility and lightFlags.inv()
        } else {
            window.decorView.systemUiVisibility or lightFlags
        }
    }
}

/**
 * 端末の端までの描画になるので、ステータスバーとナビゲーションバーの分を空ける。
 * キーボードが出ているあいだは、その高さだけ View を縮め、入力中の欄が見える位置へ送る
 * （空けるだけでは、ScrollView は欄が隠れていることに気づかない）。
 */
fun View.padForSystemBars() {
    setOnApplyWindowInsetsListener { v, insets ->
        @Suppress("DEPRECATION")
        val top = insets.systemWindowInsetTop
        @Suppress("DEPRECATION")
        val bars = insets.systemWindowInsetBottom
        // Android 10 以前は、画面のほうがキーボードの分だけ縮む（adjustResize）。
        val keyboard = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            insets.getInsets(WindowInsets.Type.ime()).bottom
        } else {
            0
        }
        v.setPadding(0, top, 0, if (keyboard > 0) 0 else bars)
        val params = v.layoutParams as? ViewGroup.MarginLayoutParams
        if (params != null && params.bottomMargin != keyboard) {
            params.bottomMargin = keyboard
            v.layoutParams = params
            // 縮んだあとの配置が済んでから送る（その前だと、前の大きさで位置を決めてしまう）。
            v.addOnLayoutChangeListener(object : View.OnLayoutChangeListener {
                override fun onLayoutChange(
                    view: View, l: Int, t: Int, r: Int, b: Int, ol: Int, ot: Int, or: Int, ob: Int,
                ) {
                    view.removeOnLayoutChangeListener(this)
                    val focused = view.findFocus() ?: return
                    focused.requestRectangleOnScreen(Rect(0, 0, focused.width, focused.height), true)
                }
            })
        }
        insets
    }
}
