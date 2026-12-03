// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard

import android.Manifest
import android.app.Activity
import android.app.AlertDialog
import android.content.ComponentName
import android.content.Intent
import android.content.res.Configuration
import android.graphics.Color
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.os.Build
import android.os.Bundle
import android.provider.Settings as SystemSettings
import android.view.Gravity
import android.view.KeyEvent
import android.view.WindowInsets
import android.window.OnBackInvokedCallback
import android.window.OnBackInvokedDispatcher
import android.view.View
import android.view.ViewGroup
import android.view.inputmethod.InputMethodManager
import android.text.Editable
import android.text.TextWatcher
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.Switch
import android.widget.TextView
import app.meltype.keyboard.clipboard.ClipboardAccess
import app.meltype.keyboard.clipboard.RecentScreenshotSource
import app.meltype.keyboard.dictionary.TypedReading
import app.meltype.keyboard.dictionary.CoreUserDictionary
import app.meltype.keyboard.dictionary.UserWord
import app.meltype.keyboard.layout.LayoutId

/**
 * Settings screens inspired by the Android keyboard settings information
 * architecture. Only pending setup steps are shown; no tutorial or demo editor.
 */
class MainActivity : Activity() {
    private val settings by lazy { Settings(this) }
    private val density by lazy { resources.displayMetrics.density }
    private fun dp(n: Int) = (n * density + .5f).toInt()
    private enum class Page { HOME, LANGUAGES, GENERAL, CORRECTION, EMOJI, CLIPBOARD, DICTIONARY, WORD_EDIT }
    private var page = Page.HOME
    private val clipboardAccess by lazy { ClipboardAccess.get(this) }
    private val clipboardAccessListener: () -> Unit = { if (page == Page.CLIPBOARD) render() }
    /** 単語の画面で直している語。null なら新しく登録する。 */
    private var editingWord: UserWord? = null

    // Android 13+ gesture Back dispatches through this callback. Earlier
    // Android versions still call the onBackPressed() compatibility override.
    private var systemBackCallback: OnBackInvokedCallback? = null

    private fun navigateBack() {
        when (page) {
            Page.HOME -> finish()
            Page.WORD_EDIT -> navigate(Page.DICTIONARY)
            else -> navigate(Page.HOME)
        }
    }

    /**
     * Android 15+ enforces edge-to-edge. Keep all settings content below the
     * status bar / display cutout and above the system navigation bar.
     * Apply insets to the top-level view only, including the split fold UI.
     */
    private fun protectSystemBars(root: View): View {
        // Some OEM edge-to-edge windows dispatch consumed (zero) insets to
        // Activity content even though the status bar is visibly overlaying it.
        // Use the actual window insets where available and the platform bar
        // dimensions as a fallback, rather than assuming a zero top inset.
        fun platformBarHeight(name: String): Int {
            val id = resources.getIdentifier(name, "dimen", "android")
            return if (id != 0) resources.getDimensionPixelSize(id) else 0
        }
        fun applyBars(insets: WindowInsets?) {
            @Suppress("DEPRECATION")
            val reportedTop = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
                insets?.getInsetsIgnoringVisibility(
                    WindowInsets.Type.statusBars() or WindowInsets.Type.displayCutout())?.top ?: 0
            } else insets?.systemWindowInsetTop ?: 0
            @Suppress("DEPRECATION")
            val reportedBottom = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
                insets?.getInsets(WindowInsets.Type.navigationBars())?.bottom ?: 0
            } else insets?.systemWindowInsetBottom ?: 0
            // Legacy and synthetic window-inset dispatch can carry dimensions
            // not populated in the newer typed accessors (also true on OEMs).
            // Keep the larger nonzero reported value so no page enters the bars.
            @Suppress("DEPRECATION")
            val legacyTop = insets?.systemWindowInsetTop ?: 0
            @Suppress("DEPRECATION")
            val legacyBottom = insets?.systemWindowInsetBottom ?: 0
            val top = maxOf(reportedTop, legacyTop, platformBarHeight("status_bar_height"))
            val bottom = maxOf(reportedBottom, legacyBottom, platformBarHeight("navigation_bar_height"))
            if (root.paddingTop != top || root.paddingBottom != bottom) {
                root.setPadding(0, top, 0, bottom)
            }
        }
        root.setOnApplyWindowInsetsListener { _, insets ->
            applyBars(insets)
            insets
        }
        root.addOnAttachStateChangeListener(object : View.OnAttachStateChangeListener {
            override fun onViewAttachedToWindow(view: View) {
                // Initial content insets can be zero before the first traversal.
                applyBars(window.decorView.rootWindowInsets)
                view.requestApplyInsets()
            }
            override fun onViewDetachedFromWindow(view: View) = Unit
        })
        // Protect the very first rendered frame, before Android delivers insets.
        applyBars(window.decorView.rootWindowInsets)
        return root
    }

    private data class Theme(val background: Int, val card: Int, val text: Int,
                             val secondary: Int, val line: Int)
    private val theme by lazy {
        if (resources.configuration.uiMode and Configuration.UI_MODE_NIGHT_MASK ==
            Configuration.UI_MODE_NIGHT_YES) Theme(
            0xFF1D1D1F.toInt(), 0xFF39393C.toInt(), Color.WHITE,
            0xFFC4C4CA.toInt(), 0xFF505055.toInt()
        ) else Theme(
            0xFFF5F5F8.toInt(), Color.WHITE, 0xFF1A1A20.toInt(),
            0xFF686872.toInt(), 0xFFE5E5EA.toInt()
        )
    }

    override fun onCreate(state: Bundle?) {
        super.onCreate(state)
        page = state?.getString("page")?.let { runCatching { Page.valueOf(it) }.getOrNull() } ?: Page.HOME
        // 直していた語は覚えていないので、作り直された画面では一覧に戻る。
        if (page == Page.WORD_EDIT) page = Page.DICTIONARY
        // Let our root own *all* bar insets. Android 15+ is edge-to-edge
        // regardless of target window flags; explicitly match that behavior
        // on Android 11-14 so our layout receives unconsumed status insets.
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            window.setDecorFitsSystemWindows(false)
        }
        window.statusBarColor = theme.background
        window.navigationBarColor = theme.background
        if (resources.configuration.uiMode and Configuration.UI_MODE_NIGHT_MASK !=
            Configuration.UI_MODE_NIGHT_YES) {
            @Suppress("DEPRECATION")
            // Keep LAYOUT_FULLSCREEN / LAYOUT_HIDE_NAVIGATION flags installed
            // by setDecorFitsSystemWindows(false); replacing all flags here
            // would silently undo the edge-to-edge layout policy.
            window.decorView.systemUiVisibility =
                window.decorView.systemUiVisibility or
                View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR or View.SYSTEM_UI_FLAG_LIGHT_NAVIGATION_BAR
        }
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            val callback = OnBackInvokedCallback { navigateBack() }
            systemBackCallback = callback
            onBackInvokedDispatcher.registerOnBackInvokedCallback(
                OnBackInvokedDispatcher.PRIORITY_DEFAULT, callback)
        }
        clipboardAccess.addListener(clipboardAccessListener)
        render()
    }

    override fun onDestroy() {
        clipboardAccess.removeListener(clipboardAccessListener)
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            systemBackCallback?.let(onBackInvokedDispatcher::unregisterOnBackInvokedCallback)
            systemBackCallback = null
        }
        super.onDestroy()
    }

    override fun onSaveInstanceState(state: Bundle) {
        state.putString("page", page.name)
        super.onSaveInstanceState(state)
    }
    override fun onResume() { super.onResume(); render() }
    @Deprecated("Android 13+ uses the registered platform callback")
    override fun onBackPressed() = navigateBack()

    // Handle a hardware/adb Back key as one complete DOWN+UP interaction.
    // Navigating on DOWN makes an unmatched UP escape to Android's predictive
    // back dispatcher, which can close Settings immediately after returning
    // to HOME. Back gestures still use the OnBackInvokedCallback above.
    private var backKeyCaptured = false

    override fun dispatchKeyEvent(event: KeyEvent): Boolean {
        if (event.keyCode == KeyEvent.KEYCODE_BACK) {
            when (event.action) {
                KeyEvent.ACTION_DOWN -> if (page != Page.HOME || backKeyCaptured) {
                    backKeyCaptured = true
                    return true
                }
                KeyEvent.ACTION_UP -> if (backKeyCaptured) {
                    backKeyCaptured = false
                    if (!event.isCanceled) navigateBack()
                    return true
                }
            }
        }
        return super.dispatchKeyEvent(event)
    }
    private fun navigate(next: Page) { page = next; render() }
    private fun background(color: Int) = GradientDrawable().apply {
        setColor(color)
        cornerRadius = dp(22).toFloat()
    }
    private fun text(value: String, size: Float, muted: Boolean = false, strong: Boolean = false) =
        TextView(this).apply {
            text = value; textSize = size
            setTextColor(if (muted) theme.secondary else theme.text)
            if (strong) typeface = Typeface.create("sans-serif-medium", Typeface.NORMAL)
        }

    private fun LinearLayout.divider() {
        addView(View(this@MainActivity).apply { setBackgroundColor(theme.line) },
            LinearLayout.LayoutParams(-1, dp(1)).apply {
                marginStart = dp(18); marginEnd = dp(18)
            })
    }

    private fun LinearLayout.entry(
        title: String, detail: String? = null, symbol: String? = null,
        checked: Boolean? = null, onToggle: ((Boolean) -> Unit)? = null,
        selected: Boolean = false, action: (() -> Unit)? = null
    ) {
        val row = LinearLayout(this@MainActivity).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            setPadding(dp(18), dp(10), dp(18), dp(10))
            minimumHeight = dp(if (detail == null) 68 else 84)
            if (selected) setBackgroundColor(
                if (theme.background == 0xFF1D1D1F.toInt()) 0xFF25252A.toInt()
                else 0xFFE8EDF6.toInt()
            )
        }
        if (symbol != null) row.addView(text(symbol, 21f, muted = true).apply {
            gravity = Gravity.CENTER
        }, LinearLayout.LayoutParams(dp(35), dp(40)).apply { marginEnd = dp(14) })
        val labels = LinearLayout(this@MainActivity).apply { orientation = LinearLayout.VERTICAL }
        labels.addView(text(title, 16f, strong = true))
        if (detail != null) labels.addView(text(detail, 13f, muted = true),
            LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(4) })
        row.addView(labels, LinearLayout.LayoutParams(0, -2, 1f))
        if (checked != null) {
            val toggle = Switch(this@MainActivity).apply {
                isChecked = checked
                contentDescription = title
                setOnCheckedChangeListener { _, value -> onToggle?.invoke(value) }
            }
            row.addView(toggle, LinearLayout.LayoutParams(-2, -2).apply { marginStart = dp(12) })
            row.setOnClickListener { toggle.isChecked = !toggle.isChecked }
            row.isFocusable = true
        } else if (action != null) {
            row.addView(text("›", 26f, muted = true).apply { gravity = Gravity.CENTER },
                LinearLayout.LayoutParams(dp(25), -2))
            row.setOnClickListener { action() }
            row.isFocusable = true
        }
        addView(row)
    }

    private fun card(container: LinearLayout, heading: String? = null, items: LinearLayout.() -> Unit) {
        if (heading != null) container.addView(text(heading, 13f, strong = true),
            LinearLayout.LayoutParams(-1, -2).apply {
                marginStart = dp(8); topMargin = dp(16); bottomMargin = dp(10)
            })
        val group = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            background = background(theme.card)
            clipToOutline = true
            items()
        }
        container.addView(group, LinearLayout.LayoutParams(-1, -2).apply { bottomMargin = dp(17) })
    }

    private fun title(container: LinearLayout, value: String) {
        container.addView(text(value, 32f, strong = true),
            LinearLayout.LayoutParams(-1, -2).apply {
                marginStart = dp(6); topMargin = dp(45); bottomMargin = dp(24)
            })
    }

    private fun hint(container: LinearLayout, value: String) {
        container.addView(text(value, 13f, muted = true),
            LinearLayout.LayoutParams(-1, -2).apply {
                marginStart = dp(8); marginEnd = dp(8)
            })
    }

    private fun choose(title: String, selected: Int, values: List<Pair<String, () -> Unit>>) {
        AlertDialog.Builder(this).setTitle(title)
            .setSingleChoiceItems(values.map { it.first }.toTypedArray(), selected) { dialog, index ->
                values[index].second()
                dialog.dismiss()
                render()
            }.setNegativeButton(android.R.string.cancel, null).show()
    }

    /** Remains accessible from the launcher even when the IME process crashes. */
    private fun showSystemKeyboardPicker() {
        try {
            (getSystemService(INPUT_METHOD_SERVICE) as InputMethodManager).showInputMethodPicker()
        } catch (error: RuntimeException) {
            android.util.Log.e("Meltype", "Android IME picker unavailable", error)
        }
    }

    private fun showSystemKeyboardSettings() {
        startActivity(Intent(SystemSettings.ACTION_INPUT_METHOD_SETTINGS))
    }

    private fun setupStatus(): Int {
        val imm = getSystemService(INPUT_METHOD_SERVICE) as InputMethodManager
        val id = ComponentName(this, KeyboardService::class.java).flattenToShortString()
        if (imm.enabledInputMethodList.none { it.id == id }) return 1
        val selected = SystemSettings.Secure.getString(
            contentResolver, SystemSettings.Secure.DEFAULT_INPUT_METHOD)
        return if (selected == id) 0 else 2
    }

    /**
     * Phones show one screen at a time. Expanded foldables keep the category
     * list and selected section visible side-by-side, like Gboard.
     */
    private fun render() {
        val expanded = resources.configuration.screenWidthDp >= 700
        if (!expanded) {
            setContentView(protectSystemBars(pane(page)))
            return
        }

        val active = if (page == Page.HOME) Page.GENERAL else page
        val split = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            setBackgroundColor(theme.background)
            addView(pane(Page.HOME, active), LinearLayout.LayoutParams(0, -1, 1f))
            addView(View(this@MainActivity).apply { setBackgroundColor(theme.line) },
                LinearLayout.LayoutParams(dp(1), -1))
            addView(pane(active), LinearLayout.LayoutParams(0, -1, 1f))
        }
        setContentView(protectSystemBars(split))
    }

    private fun pane(target: Page, selected: Page? = null): ScrollView {
        val content = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(21), dp(10), dp(21), dp(40))
        }
        val top = LinearLayout(this).apply {
            gravity = Gravity.CENTER_VERTICAL
            minimumHeight = dp(56)
        }
        if (target != Page.HOME) {
            val back = text("‹", 31f).apply {
                gravity = Gravity.CENTER
                contentDescription = "戻る"
                background = GradientDrawable().apply {
                    setColor(theme.card)
                    shape = GradientDrawable.OVAL
                }
                setOnClickListener { navigateBack() }
                isFocusable = true
                isClickable = true
                importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_YES
            }
            top.addView(back, LinearLayout.LayoutParams(dp(44), dp(44)).apply {
                marginEnd = dp(16)
            })
        }
        top.addView(text(if (target == Page.HOME) "Meltype の設定" else "設定",
            19f, strong = true))
        content.addView(top)
        when (target) {
            Page.HOME -> home(content, selected)
            Page.LANGUAGES -> languages(content)
            Page.GENERAL -> general(content)
            Page.CORRECTION -> correction(content)
            Page.EMOJI -> emoji(content)
            Page.CLIPBOARD -> clipboard(content)
            Page.DICTIONARY -> dictionary(content)
            Page.WORD_EDIT -> wordEditor(content)
        }
        return ScrollView(this).apply {
            isFillViewport = true
            setBackgroundColor(theme.background)
            addView(content)
        }
    }

    private fun home(content: LinearLayout, selected: Page? = null) {
        content.addView(View(this), LinearLayout.LayoutParams(1, dp(14)))
        when (setupStatus()) {
            1 -> card(content) {
                entry("Meltypeを有効にする", "Androidのキーボード設定を開く", "⌨") {
                    startActivity(Intent(SystemSettings.ACTION_INPUT_METHOD_SETTINGS))
                }
            }
            2 -> card(content) {
                entry("Meltypeを選択する", "入力方法として有効にする", "⌨") {
                    (getSystemService(INPUT_METHOD_SERVICE) as InputMethodManager).showInputMethodPicker()
                }
            }
        }
        // Never hide the emergency exits behind IME enable/selection state.
        card(content, "緊急時の切り替え") {
            entry("別のキーボードに切り替える",
                "Meltypeが動かない場合もAndroidの切替画面を開く", "⌨") {
                showSystemKeyboardPicker()
            }
         }
        card(content) {
            entry("言語", "日本語・English", "◎", selected = selected == Page.LANGUAGES) { navigate(Page.LANGUAGES) }
            divider()
            entry("設定", "スペース・振動・キー操作", "☷", selected = selected == Page.GENERAL) { navigate(Page.GENERAL) }
        }
        card(content) {
            entry("修正と候補", "ライブ変換・入力候補", "✓", selected = selected == Page.CORRECTION) { navigate(Page.CORRECTION) }
            divider()
            entry("絵文字", if (settings.emojiEnabled) "有効" else "無効", "☺", selected = selected == Page.EMOJI) {
                navigate(Page.EMOJI)
            }
        }
        card(content) {
            entry("ユーザー辞書", "読みから変換する単語の一覧と登録", "✎",
                selected = selected == Page.DICTIONARY || selected == Page.WORD_EDIT) { navigate(Page.DICTIONARY) }
            divider()
            entry("クリップボード", "履歴の保存期間・スクリーンショット", "❐", selected = selected == Page.CLIPBOARD) {
                navigate(Page.CLIPBOARD)
            }
        }
        card(content) {
            entry("ライセンス", "オープンソースに関する情報", "ⓘ") {
                startActivity(Intent(this@MainActivity, LicensesActivity::class.java))
            }
        }
    }

    private fun languages(content: LinearLayout) {
        title(content, "言語")
        card(content, "入力レイアウト") {
            // Japanese and English are QWERTY-only in #1149. Flick design is tracked in #1885.
            entry("日本語", "QWERTY（ローマ字）")
            divider()
            entry("English", "QWERTY")
        }
        hint(content, "日本語QWERTYでは、入力内容から日本語と英語を自動判別する。")
    }

    private fun general(content: LinearLayout) {
        title(content, "設定")
        card(content, "キー") {
            entry("日本語入力時のスペース", if (settings.japaneseSpaceFullWidth) "全角" else "半角") {
                choose("日本語入力時のスペース", if (settings.japaneseSpaceFullWidth) 0 else 1,
                    listOf("全角" to { settings.japaneseSpaceFullWidth = true },
                        "半角" to { settings.japaneseSpaceFullWidth = false }))
            }
            divider()
            entry("キー入力時に振動", "キーを押したときの触覚フィードバック",
                checked = settings.hapticEnabled,
                onToggle = { settings.hapticEnabled = it })
        }
    }

    private fun correction(content: LinearLayout) {
        title(content, "修正と候補")
        card(content, "変換") {
            entry("ライブ変換", "入力途中に漢字・かなの変換候補を更新する",
                checked = settings.liveConversionEnabled,
                onToggle = { settings.liveConversionEnabled = it })
        }
        hint(content, "日英自動判別と予測候補は、ライブ変換とは独立して動作する。")
    }

    private fun emoji(content: LinearLayout) {
        title(content, "絵文字")
        card(content) {
            entry("絵文字を使う", "絵文字キー・パネル・候補の表示",
                checked = settings.emojiEnabled,
                onToggle = { settings.emojiEnabled = it })
        }
    }

    private fun clipboard(content: LinearLayout) {
        clipboardAccess.initialize()
        val state = clipboardAccess.current
        val enabled = state.enabled
        title(content, "クリップボード")
        card(content) {
            entry(
                "クリップボードへのアクセス",
                if (enabled == null) "履歴を確認中…" else "コピーした内容を履歴に保存する",
                checked = enabled,
                onToggle = { clipboardAccess.setEnabled(it) },
            )
            divider()
            val days = state.retentionDays
            val options = state.retentionOptions
            entry("履歴の保存期間", if (options.isEmpty()) "履歴を確認中…" else "${days}日") {
                if (options.isNotEmpty()) choose("履歴の保存期間", options.indexOf(days),
                    options.map { count -> "${count}日" to { clipboardAccess.setRetention(count) } })
            }
            val source = RecentScreenshotSource(this@MainActivity)
            divider()
            if (source.hasFullImageAccess()) {
                entry("最近のスクリーンショット", "候補バーから貼り付ける",
                    checked = source.enabled(), onToggle = source::setEnabled)
            } else {
                entry("最近のスクリーンショット",
                    "写真へのアクセスを許可すると、最近のスクリーンショットを候補に出す") {
                    configureScreenshotSuggestions()
                }
            }
        }
        hint(content, "コピーした文字と画像を端末の中に残し、キーボードのクリップボードのボタンから貼り付ける。" +
            "保存期間を短くすると、期限を過ぎた履歴と画像は削除される。")
    }

    /** 写真へのアクセスは、この行をタップしたときだけ求める。 */
    private fun configureScreenshotSuggestions() {
        val source = RecentScreenshotSource(this)
        if (source.hasFullImageAccess()) {
            source.setEnabled(true)
            render()
            return
        }
        requestPermissions(RecentScreenshotSource.requiredPermissions(), SCREENSHOT_ACCESS_REQUEST)
    }

    override fun onRequestPermissionsResult(requestCode: Int, permissions: Array<out String>, grantResults: IntArray) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults)
        if (requestCode != SCREENSHOT_ACCESS_REQUEST) return
        // 最初の結果だけで決めない。Android 14 では、選んだ写真だけを許可でき、そのときはこれからのスクリーンショットを読めない。
        val source = RecentScreenshotSource(this)
        source.setEnabled(source.hasFullImageAccess())
        render()
    }

    private fun dictionary(content: LinearLayout) {
        title(content, "ユーザー辞書")
        card(content) {
            entry("単語を登録", "読みと単語を入力する", "+") {
                editingWord = null
                navigate(Page.WORD_EDIT)
            }
        }
        // 読めなければ words が null で、一覧の代わりに理由を出す
        val listed = CoreUserDictionary.list(this)
        val words = listed.words
        card(content, "登録した単語") {
            val empty = when {
                words == null -> listed.error ?: "ユーザー辞書を読み込めませんでした"
                words.isEmpty() -> "登録した単語はありません"
                else -> null
            }
            if (empty != null) addView(text(empty, 14f, muted = true).apply { setPadding(dp(18), dp(18), dp(18), dp(18)) })
            // 設定アプリ (Windows・Mac・Linux) と同じく、新しく登録したものから
            words.orEmpty().asReversed().forEachIndexed { index, word ->
                if (index > 0) divider()
                entry(word.word, if (word.pos == UserWord.NOUN) word.reading else word.reading + "・" + word.pos) {
                    editingWord = word
                    navigate(Page.WORD_EDIT)
                }
            }
        }
        hint(content, "登録した単語は、読みを入力すると変換候補に出る。ほかの端末やクラウドには送らない。")
    }

    private fun inputField(container: LinearLayout, label: String, value: String, example: String): EditText {
        container.addView(text(label, 13f, muted = true), LinearLayout.LayoutParams(-1, -2).apply {
            marginStart = dp(18); topMargin = dp(14)
        })
        val input = EditText(this).apply {
            setText(value)
            hint = example
            setSingleLine(true)
            setTextColor(theme.text)
            setHintTextColor(theme.secondary)
        }
        container.addView(input, LinearLayout.LayoutParams(-1, -2).apply {
            marginStart = dp(14); marginEnd = dp(14); bottomMargin = dp(8)
        })
        return input
    }

    private fun button(container: LinearLayout, label: String, action: (TextView) -> Unit) {
        container.addView(text(label, 16f, strong = true).apply {
            gravity = Gravity.CENTER
            background = this@MainActivity.background(theme.card)
            isClickable = true
            isFocusable = true
            setOnClickListener { action(this) }
        }, LinearLayout.LayoutParams(-1, dp(52)).apply { topMargin = dp(10) })
    }

    private fun wordEditor(content: LinearLayout) {
        val original = editingWord
        title(content, if (original == null) "単語を登録" else "単語を編集")
        lateinit var reading: EditText
        lateinit var word: EditText
        card(content) {
            setPadding(0, 0, 0, dp(8))
            reading = inputField(this, "読み", original?.reading.orEmpty(), "めるたいぷ (ローマ字でも可)")
            // ローマ字で打ったら、登録する読み (ひらがな) を出す。設定アプリと同じ
            val preview = text("", 13f, muted = true).apply { visibility = View.GONE }
            addView(preview, LinearLayout.LayoutParams(-1, -2).apply { marginStart = dp(18) })
            reading.addTextChangedListener(object : TextWatcher {
                override fun beforeTextChanged(s: CharSequence?, start: Int, count: Int, after: Int) {}
                override fun onTextChanged(s: CharSequence?, start: Int, before: Int, count: Int) {}
                override fun afterTextChanged(s: Editable?) {
                    val typed = s?.toString().orEmpty()
                    val hasLetters = typed.any { it in 'a'..'z' || it in 'A'..'Z' }
                    val kana = if (hasLetters) TypedReading.toHiragana(this@MainActivity, typed) else null
                    preview.text = if (kana != null) "→ " + kana else ""
                    preview.visibility = if (kana != null) View.VISIBLE else View.GONE
                }
            })
            word = inputField(this, "単語", original?.word.orEmpty(), "Meltype")
        }
        val error = text("", 13f, muted = true).apply { visibility = View.GONE }
        content.addView(error, LinearLayout.LayoutParams(-1, -2).apply { marginStart = dp(8) })
        fun failed(message: String) {
            error.text = message
            error.visibility = View.VISIBLE
        }
        button(content, "保存") {
            // 英字の読みをひらがなにできなければ、登録しない (英字のまま残ると変換に出ない)
            val kana = TypedReading.toHiragana(this@MainActivity, reading.text.toString())
            if (kana == null) {
                failed(CoreUserDictionary.UNAVAILABLE)
                return@button
            }
            // 登録できない理由 (読みの先頭の # など) は Core が返す。設定アプリと同じ文
            val result = if (original == null) CoreUserDictionary.add(this@MainActivity, kana, word.text.toString())
                else CoreUserDictionary.edit(this@MainActivity, original, kana, word.text.toString())
            val problem = result.error
            if (problem == null) navigate(Page.DICTIONARY) else failed(problem)
        }
        if (original != null) {
            // 確かめの画面を出さず、2 回目のタップで消す。
            var confirming = false
            button(content, "削除") { label ->
                if (!confirming) {
                    confirming = true
                    label.text = "もう一度タップして削除"
                } else {
                    val problem = CoreUserDictionary.remove(this@MainActivity, original).error
                    if (problem == null) navigate(Page.DICTIONARY) else failed(problem)
                }
            }
        }
        button(content, "キャンセル") { navigate(Page.DICTIONARY) }
    }

    private companion object {
        const val SCREENSHOT_ACCESS_REQUEST = 7214
    }
}
