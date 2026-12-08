// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard

import android.app.Activity
import android.content.res.Configuration
import android.graphics.Typeface
import android.os.Build
import android.os.Bundle
import android.widget.ScrollView
import android.widget.TextView
import app.meltype.keyboard.view.SettingsPalette

/** ライセンスの表示。長いので、読み込みは別のスレッドで行う。 */
class LicensesActivity : Activity() {
    private lateinit var scrollView: ScrollView
    private lateinit var text: TextView

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            @Suppress("DEPRECATION")
            window.setDecorFitsSystemWindows(false)
        }
        val palette = SettingsPalette.of(this)
        applySystemBarTheme(palette.background, palette.isDark)
        val pad = (16 * resources.displayMetrics.density).toInt()
        text = TextView(this).apply {
            typeface = Typeface.MONOSPACE
            textSize = 12f
            setTextColor(palette.text)
            setPadding(pad, pad, pad, pad)
            setTextIsSelectable(true)
            this.text = getString(R.string.licenses_loading)
        }
        scrollView = ScrollView(this).apply {
            setBackgroundColor(palette.background)
            addView(text)
            padForSystemBars()
        }
        setContentView(scrollView)
        title = getString(R.string.licenses_link)
        val assets = applicationContext.assets
        Thread {
            val all = FILES.joinToString("\n\n") { name ->
                "==== $name ====\n" + try {
                    assets.open(name).bufferedReader(Charsets.UTF_8).use { it.readText() }
                } catch (e: java.io.IOException) {
                    "(読み込めませんでした)"
                }
            }
            runOnUiThread { if (!isDestroyed) text.text = all }
        }.start()
    }

    override fun onConfigurationChanged(newConfig: Configuration) {
        super.onConfigurationChanged(newConfig)
        val palette = SettingsPalette.of(newConfig)
        applySystemBarTheme(palette.background, palette.isDark)
        scrollView.setBackgroundColor(palette.background)
        text.setTextColor(palette.text)
    }

    companion object {
        private val FILES = listOf("THIRD-PARTY-NOTICES.md", "LICENSE", "MOZC_NOTICES.txt")
    }
}
