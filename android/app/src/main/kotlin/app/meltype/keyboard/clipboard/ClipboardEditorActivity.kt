// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard.clipboard

import android.app.Activity
import android.content.res.Configuration
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.os.Build
import android.os.Bundle
import android.text.InputType
import android.view.Gravity
import android.view.View
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.TextView
import app.meltype.keyboard.applySystemBarTheme
import app.meltype.keyboard.padForSystemBars
import app.meltype.keyboard.view.SettingsPalette

/** クリップボードの履歴の文字を書き換える。キーボードの履歴の「編集」から開く。 */
class ClipboardEditorActivity : Activity() {
    private var editingSourcePackage: String? = null
    private var editorResumed = false
    private var theme: SettingsPalette = SettingsPalette.light
    private var outerView: View? = null
    private var rootView: View? = null
    private var titleView: TextView? = null
    private var editorView: EditText? = null
    private var errorView: TextView? = null
    private var cancelButton: TextView? = null
    private var saveButton: TextView? = null
    private val access by lazy { ClipboardAccess.get(this) }
    private val accessListener: () -> Unit = { if (access.state(false) != ClipboardAccessState.ALLOWED) finish() }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val clipId = intent.getLongExtra(EXTRA_ID, -1L)
        val permission = access.current
        if (!canUse(permission)) { finish(); return }
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            @Suppress("DEPRECATION")
            window.setDecorFitsSystemWindows(false)
        }
        theme = SettingsPalette.of(this)
        applySystemBarTheme(theme.background, theme.isDark)
        window.decorView.setBackgroundColor(theme.background)
        access.addListener(accessListener)
        access.execute {
            if (!canUse(permission)) return@execute
            val original = runCatching { access.core.get(clipId) }.getOrNull()
            runOnUiThread {
                if (isFinishing || isDestroyed) return@runOnUiThread
                if (original == null || original.isMedia || !canUse(permission, original)) finish()
                else showEditor(original, permission)
            }
        }
    }

    override fun onConfigurationChanged(newConfig: Configuration) {
        super.onConfigurationChanged(newConfig)
        theme = SettingsPalette.of(newConfig)
        applySystemBarTheme(theme.background, theme.isDark)
        window.decorView.setBackgroundColor(theme.background)
        applyTheme()
    }

    private fun canUse(permission: ClipboardState, clip: HistoryClip? = null): Boolean =
        access.current.generation == permission.generation && access.current.enabled == true && access.isOsAccessAllowed() &&
            (clip == null || clip.isRetained(System.currentTimeMillis(), access.current.retentionMs))

    private fun dp(n: Int) = (n * resources.displayMetrics.density + .5f).toInt()

    private fun rounded(color: Int) = GradientDrawable().apply {
        setColor(color)
        cornerRadius = dp(14).toFloat()
    }

    private fun applyTheme() {
        outerView?.setBackgroundColor(theme.background)
        rootView?.setBackgroundColor(theme.background)
        titleView?.setTextColor(theme.text)
        editorView?.apply {
            setTextColor(theme.text)
            setHintTextColor(theme.secondary)
            background = rounded(theme.card)
        }
        errorView?.setTextColor(theme.danger)
        cancelButton?.apply {
            setTextColor(theme.text)
            background = rounded(theme.card)
        }
        saveButton?.apply {
            setTextColor(theme.onAccent)
            background = rounded(theme.accent)
        }
    }

    private fun showEditor(original: HistoryClip, permission: ClipboardState) {
        editingSourcePackage = original.sourcePackage
        if (editorResumed) trackEditor()
        theme = SettingsPalette.of(this)
        applySystemBarTheme(theme.background, theme.isDark)

        val editor = EditText(this).apply {
            setText(original.text)
            inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_MULTI_LINE
            gravity = Gravity.TOP
            setPadding(dp(16), dp(13), dp(16), dp(13))
        }
        val error = TextView(this).apply {
            text = "空欄または重複する内容は保存できません。"
            visibility = View.GONE
        }
        fun button(label: String, action: () -> Unit) = TextView(this).apply {
            text = label
            textSize = 15f
            typeface = Typeface.create("sans-serif-medium", Typeface.NORMAL)
            gravity = Gravity.CENTER
            isClickable = true
            isFocusable = true
            setOnClickListener { action() }
        }
        val cancel = button("キャンセル") { finish() }
        val save = button("保存") {
            if (!canUse(permission, original)) { finish(); return@button }
            val value = editor.text.toString()
            access.execute {
                val saved = runCatching {
                    canUse(permission, original) && access.core.edit(original.id, value, permission.generation)
                }.getOrDefault(false)
                runOnUiThread {
                    if (isFinishing || isDestroyed) return@runOnUiThread
                    if (saved || !canUse(permission, original)) finish() else error.visibility = View.VISIBLE
                }
            }
        }
        val actions = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            addView(cancel, LinearLayout.LayoutParams(0, dp(52), 1f).apply { marginEnd = dp(8) })
            addView(save, LinearLayout.LayoutParams(0, dp(52), 1f))
        }
        val heading = TextView(this@ClipboardEditorActivity).apply {
            text = "クリップボードを編集"
            textSize = 20f
            typeface = Typeface.create("sans-serif-medium", Typeface.NORMAL)
        }
        val root = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(20), dp(20), dp(20), dp(20))
            addView(heading)
            addView(editor, LinearLayout.LayoutParams(-1, 0, 1f).apply { topMargin = dp(16); bottomMargin = dp(12) })
            addView(error, LinearLayout.LayoutParams(-1, -2).apply { bottomMargin = dp(12) })
            addView(actions)
        }
        val outer = LinearLayout(this).apply {
            addView(root, LinearLayout.LayoutParams(-1, -1))
            padForSystemBars()
        }
        outerView = outer
        rootView = root
        titleView = heading
        editorView = editor
        errorView = error
        cancelButton = cancel
        saveButton = save
        applyTheme()
        setContentView(outer)
    }

    override fun onResume() {
        super.onResume()
        editorResumed = true
        trackEditor()
    }

    private fun trackEditor() {
        val source = editingSourcePackage
        access.execute { access.core.enterEditor(source) }
    }

    override fun onPause() {
        editorResumed = false
        access.execute { access.core.leaveEditor() }
        super.onPause()
    }

    override fun onDestroy() {
        access.removeListener(accessListener)
        super.onDestroy()
    }

    companion object { const val EXTRA_ID = "clip_id" }
}
