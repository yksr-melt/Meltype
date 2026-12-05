// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard

import android.content.ClipData
import android.content.ClipDescription
import android.app.AppOpsManager
import android.content.ClipboardManager
import android.content.Context
import android.content.SharedPreferences
import android.database.ContentObserver
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.net.Uri
import android.provider.MediaStore
import android.provider.Settings as SystemSettings
import android.view.inputmethod.InputConnection
import android.view.inputmethod.InputContentInfo
import android.widget.Toast
import android.graphics.Color
import android.content.Intent
import android.widget.TextView
import java.lang.ref.WeakReference
import kotlin.math.abs
import android.inputmethodservice.InputMethodService
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.os.PersistableBundle
import android.os.SystemClock
import android.util.Log
import android.view.KeyEvent
import android.view.View
import android.view.ViewConfiguration
import android.view.ViewTreeObserver
import android.view.WindowInsets
import android.view.WindowInsetsController
import android.text.InputType
import android.view.inputmethod.EditorInfo
import android.view.inputmethod.InputMethodManager
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.view.Gravity
import app.meltype.keyboard.clipboard.ClipboardAccess
import app.meltype.keyboard.clipboard.ClipboardAccessState
import app.meltype.keyboard.clipboard.ClipboardCleanupJob
import app.meltype.keyboard.clipboard.ClipboardContentProvider
import app.meltype.keyboard.clipboard.ClipboardEditorActivity
import app.meltype.keyboard.clipboard.ClipboardFieldState
import app.meltype.keyboard.clipboard.ClipboardMedia
import app.meltype.keyboard.clipboard.ClipboardState
import app.meltype.keyboard.clipboard.ClipboardFieldSession
import app.meltype.keyboard.clipboard.ClipboardHistoryCache
import app.meltype.keyboard.clipboard.ClipboardIconView
import app.meltype.keyboard.clipboard.ClipboardPanelView
import app.meltype.keyboard.clipboard.ClipboardPermissionActivity
import app.meltype.keyboard.clipboard.ClipboardPill
import app.meltype.keyboard.clipboard.ClipboardPillGate
import app.meltype.keyboard.clipboard.ClipboardPreviewGeneration
import app.meltype.keyboard.clipboard.ClipboardPreviewScope
import app.meltype.keyboard.clipboard.HistoryClip
import app.meltype.keyboard.clipboard.RecentScreenshotSource
import app.meltype.keyboard.clipboard.resolveClipboardAccessState
import app.meltype.keyboard.clipboard.shouldLaunchPhotoPermissionDialog
import app.meltype.keyboard.clipboard.clipboardPillThumbnailPx
import app.meltype.keyboard.clipboard.decodeClipboardThumbnail
import app.meltype.keyboard.core.CaretWatch
import app.meltype.keyboard.core.CoreInputAdapter
import app.meltype.keyboard.core.CoreMozcCallbacks
import app.meltype.keyboard.core.ImeFieldFacts
import app.meltype.keyboard.core.ImeJson
import app.meltype.keyboard.core.ImeView
import app.meltype.keyboard.core.MeltypeCoreHost
import app.meltype.keyboard.core.coreDataDirectory
import app.meltype.keyboard.emoji.EmojiCatalog
import app.meltype.keyboard.emoji.EmojiPanelView
import app.meltype.keyboard.emoji.EmojiRecentsStore
import app.meltype.keyboard.emoji.PrefsStore
import app.meltype.keyboard.input.Direction
import app.meltype.keyboard.input.EditorBridge
import app.meltype.keyboard.input.FieldPolicy
import app.meltype.keyboard.input.ShiftState
import app.meltype.keyboard.input.enterAction
import app.meltype.keyboard.input.enterKind
import app.meltype.keyboard.input.fieldPolicy
import app.meltype.keyboard.layout.KeyAction
import app.meltype.keyboard.layout.LayoutId
import app.meltype.keyboard.layout.LayoutNavigator
import app.meltype.keyboard.layout.Layouts
import app.meltype.keyboard.layout.withoutEmoji
import app.meltype.keyboard.layout.ScreenCoordinator
import app.meltype.keyboard.view.BottomInsets
import app.meltype.keyboard.view.CandidateBarView
import app.meltype.keyboard.view.KeyListener
import app.meltype.keyboard.view.KeyboardView
import app.meltype.keyboard.view.LanguagePickerPopup
import app.meltype.keyboard.view.ImeGlassSurface
import app.meltype.keyboard.view.KeyboardTopEdgeHighlight
import app.meltype.keyboard.view.Palette
import app.meltype.keyboard.view.bottomPaddingPx
import app.meltype.keyboard.mozc.MozcBackend
import app.meltype.keyboard.mozc.MozcConverter
import app.meltype.keyboard.mozc.MozcEngine
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.ThreadPoolExecutor
import java.util.concurrent.TimeUnit
import java.util.UUID

/**
 * Android の入力フロント。日本語 QWERTY の入力判断は Meltype.Core/Ime が行う。
 * Android は入力欄の情報を送信し、Core の操作指示を反映する。
 *
 * 変換以外はすべて画面のスレッドで動く。
 */
class KeyboardService : InputMethodService(), KeyListener {
    /** Mozc を開く1本のスレッド。止めたあとに来た依頼は黙って捨てる。 */
    private val worker = ThreadPoolExecutor(
        1, 1, 0L, TimeUnit.MILLISECONDS, LinkedBlockingQueue(), ThreadPoolExecutor.DiscardPolicy(),
    )
    private val mainHandler = Handler(Looper.getMainLooper())
    private val bridge = EditorBridge { currentInputConnection }
    /** Where the Core's edits leave the caret; any other move is reported to the Core (CaretMoved). */
    private val caretWatch = CaretWatch()
    // 変換中に選んでいる文節には、キーボードの強調の色を薄く敷く (区切りを伸び縮みさせると、どこまでかが見える)。
    private val coreInput = CoreInputAdapter(caretWatch, { currentInputConnection }) {
        (Palette.of(this).accent and 0x00FFFFFF) or 0x59000000
    }
    private var core: MeltypeCoreHost? = null
    private var nativeCoreUnavailable = false

    /** The shared Core (ImeHost) takes every key, as on Windows/Mac/Linux. Null once it has failed. */
    private fun coreHost(): MeltypeCoreHost? {
        if (nativeCoreUnavailable) return null
        core?.let { return it }
        return try {
            MeltypeCoreHost.open(coreDataDirectory(this), coreCallbacks(this)).also { core = it }
        } catch (error: RuntimeException) {
            enterEmergencyMode(error)
            null
        } catch (error: LinkageError) {
            enterEmergencyMode(error)
            null
        }
    }

    /** What the editor tells about itself (ImeTrait names). Facts only: no keyboard policy. */
    private var fieldTraits: List<String> = emptyList()

    /** The editor's app (EditorInfo.packageName), the name app rules use. */
    private var fieldApp: String? = null

    /** False for an editor without text of its own (TYPE_NULL): what it returns is not the app's text. */
    private var fieldReadable = true

    private fun fieldFacts(): ImeFieldFacts {
        val start = System.nanoTime()
        // パスワード欄の文字は読まない (Core はパスワード欄を受け持たず、文字も使わない)。
        return coreInput.field(fieldTraits, fieldApp, fieldReadable && !policy.isPassword, selected = selStart != selEnd).also {
            if (PerfLog.enabled) PerfLog.event("field", (System.nanoTime() - start) / 1000, it.before?.length ?: -1)
        }
    }

    /**
     * The Core already knows that the caret may have moved (the last event said so and no key came
     * since). Further moves tell it nothing new, so they are not sent again (the Kotlin input path
     * moves the caret on every key).
     */
    private var coreKnowsMoved = false

    /** Caret moves by the user or the app seen so far (smoke test only). */
    private var outsideCaretMoves = 0

    /** Sends one event to the Core and applies the response. Returns whether the Core consumed it. */
    private fun coreSend(instance: MeltypeCoreHost, event: String, moved: Boolean = false): Boolean {
        coreKnowsMoved = moved
        return try {
            val response = instance.handle(event)
                ?: throw IllegalStateException("Native Core returned no output")
            val consumed = coreInput.apply(response)
            candidateBar?.show(coreInput.candidates, coreInput.selected)
            // The letters page shows the Core's language mode.
            if (nav.japanese != coreInput.japanese) {
                nav.japanese = coreInput.japanese
                renderKeys()
            }
            consumed
        } catch (error: RuntimeException) {
            enterEmergencyMode(error)
            false
        } catch (error: LinkageError) {
            enterEmergencyMode(error)
            false
        }
    }

    /** A key that types [ch]. The Core decides its virtual key from the character. A key the Core passes on goes into the editor. */
    private fun typeCharacter(ch: Int, shift: Boolean = false) {
        val instance = coreHost() ?: return
        val consumed = coreSend(instance, ImeJson.characterKey(ch, shift, fieldFacts()))
        if (core != null && !consumed) insertPassed(String(Character.toChars(ch)))
    }

    /** A key without a character (Back 0x08, Enter 0x0D, ← 0x25, → 0x27). Returns whether the Core consumed it. */
    private fun coreVirtualKey(vk: Int, shift: Boolean = false): Boolean {
        val instance = coreHost() ?: return false
        return coreSend(instance, ImeJson.virtualKey(vk, fieldFacts(), shift))
    }

    /** An event that changes the language mode (あa, the language menu). */
    private fun coreMode(event: (ImeFieldFacts) -> String) {
        val instance = coreHost() ?: return
        coreSend(instance, event(fieldFacts()))
    }

    /** The Core's converter finished in the background: the Core redraws the composing text with the result. */
    private fun coreConversionFinished() {
        val instance = core ?: return
        if (currentInputConnection == null || !coreInput.composing) return
        coreSend(instance, ImeJson.conversionFinished(fieldFacts()))
    }

    private fun commitCore() {
        val instance = core ?: return
        if (coreInput.composing) coreSend(instance, ImeJson.commitRequested(fieldFacts()), moved = true)
    }

    /**
     * The editor keeps the composing text as shown (finishComposingText, or the editor itself
     * when it loses focus): the Core takes it as committed by the app (CommittedByApp), as IBus
     * does. Without composing text, the Core still commits what it may hold (CommitRequested).
     * Either way the caret may be elsewhere next time. [field] is false when the editor is going
     * away: the Core then keeps the facts it last had.
     */
    private fun leaveCore(focusLeft: Boolean, field: Boolean = false) {
        val instance = core
        val composing = coreInput.composing
        coreInput.clear()
        if (instance == null) return
        val facts = if (field) fieldFacts() else null
        val event = if (composing) ImeJson.committedByApp(facts, focusLeft) else ImeJson.commitRequested(facts, focusLeft)
        coreSend(instance, event, moved = true)
    }

    /**
     * The user or the app moved the caret (a tap, the arrow keys, an edit by the app or by the
     * Kotlin input path). Composing text stays where it is, committed as shown; otherwise the
     * Core learns that the caret moved, so it does not re-commit the previous word there.
     */
    private fun caretMovedOutside() {
        outsideCaretMoves++
        val instance = core ?: return
        if (coreInput.composing) {
            currentInputConnection?.finishComposingText()
            leaveCore(focusLeft = false, field = true)
        } else if (!coreKnowsMoved) {
            coreSend(instance, ImeJson.caretMoved(fieldFacts()), moved = true)
        }
    }

    /**
     * A send button outside the IME can empty the editor without a focus change.
     * The editor's old composing text is gone; do not finish or reinsert it.
     * Notify the Core that its composition was handled by the app, without
     * generating an editor commit. Only a readable, completely empty editor
     * qualifies; a normal caret move must keep its existing behavior.
     */
    private fun forgetCompositionIfEditorWasCleared(): Boolean {
        if (!coreInput.composing || !fieldReadable) return false
        val input = currentInputConnection ?: return false
        if (input.getTextBeforeCursor(1, 0)?.isEmpty() != true ||
            input.getTextAfterCursor(1, 0)?.isEmpty() != true) return false
        leaveCore(focusLeft = false, field = true)
        dropComposition()
        caretWatch.reset(selStart, selEnd)
        return true
    }

    /** Inserts a character the Core passed on (did not consume), as the app would for a hardware key. */
    private fun insertPassed(text: String) {
        insert(text)
        caretWatch.replaced(0, text.length)
    }

    private fun discardCore() {
        core?.close()
        core = null
        coreInput.clear()
    }

    /** One Japanese engine only. Preserve existing text, then offer a system-level IME escape. */
    private fun enterEmergencyMode(error: Throwable) {
        Log.e(TAG, "Shared Core unavailable; opening emergency IME selector", error)
        try {
            currentInputConnection?.finishComposingText()
        } catch (cleanupError: RuntimeException) {
            Log.e(TAG, "Could not finish composing before emergency switch", cleanupError)
        }
        nativeCoreUnavailable = true
        try {
            discardCore()
        } catch (cleanupError: Throwable) {
            Log.e(TAG, "Could not dispose failed Core", cleanupError)
            core = null
            coreInput.clear()
        }
        setInputView(buildEmergencyKeyboardView())
    }

    /** True once the Japanese QWERTY path has really gone through the native Core (smoke test only). */
    internal fun nativeCoreActiveForSmokeTest(): Boolean = core != null && !nativeCoreUnavailable

    /** How many caret moves were taken as made by the user or the app (smoke test only). */
    internal fun outsideCaretMovesForSmokeTest(): Int = outsideCaretMoves

    /** The Core's last view (smoke test only). */
    internal fun coreViewForSmokeTest(): ImeView? = coreInput.view

    /** The candidate bar, to tap a candidate as a finger would (smoke test only). */
    internal fun candidateBarForSmokeTest(): CandidateBarView? = candidateBar

    private val languagePopup by lazy { LanguagePickerPopup(this) }
    private var keyboardView: KeyboardView? = null
    private var candidateBar: CandidateBarView? = null
    private var emojiPanel: EmojiPanelView? = null

    private var normalKeyboard: View? = null
    private var keyboardSurface: View? = null
    private var clipboardPanel: ClipboardPanelView? = null
    private val clipboardCache = ClipboardHistoryCache<Bitmap>()
    private val clipboardAccess by lazy { ClipboardAccess.get(this) }
    @Volatile private var clipboardOsDenied = false
    @Volatile private var clipboardSecurityDenied = false
    @Volatile private var clipboardOsGeneration = 0L
    @Volatile private var clipboardDestroyed = false
    private var clipboardOpening = 0
    private val clipboardAccessListener: () -> Unit = ::clipboardAccessChanged
    private val clipboardOsListener = AppOpsManager.OnOpChangedListener { _, _ ->
        mainHandler.post {
            if (!clipboardDestroyed) {
                clipboardOsGeneration++
                clipboardOsDenied = !clipboardAccess.isOsAccessAllowed()
                clipboardSecurityDenied = false
                clipboardAccessChanged()
            }
        }
    }
    private var clipboardButton: View? = null
    // onStartInput は onStartInputView より先に来る。履歴の通知はその間にも届くので、Core の表示用の欄とは別に追う。
    private val clipboardFieldSession = ClipboardFieldSession()
    private val clipboardField get() = clipboardFieldSession.field
    private var screenshotsAllowedFromMs = 0L
    private val clipboardPillGate = ClipboardPillGate()
    private val clipboardPillExpiry = Runnable { refreshClipboardPill() }
    private val emojiRecents by lazy { EmojiRecentsStore(PrefsStore(this, "emoji")) }

    private var policy = FieldPolicy(emptyList(), symbols = false)
    private var imeOptions = 0
    /** いまのページと、?123・絵文字・戻るキーの行き先。文字のページの言語は Core の言語モード。 */
    private val nav = LayoutNavigator()
    private val noEmojiLayouts = mutableMapOf<LayoutId, app.meltype.keyboard.layout.KeyboardLayout>()

    /** 配列の切り替えと、絵文字の画面の開け閉め。どの順で確定して何を出すかは [ScreenCoordinator] が決める。 */
    private val screens = ScreenCoordinator(nav, object : ScreenCoordinator.Screen {
        override fun showKeyboard() = showLayout()
        override fun releaseShift() = setShift(ShiftState.Off)
        override fun showEmojiPanel(pressedAtMs: Long) = openEmojiPanel(pressedAtMs)
    })
    private var shift: ShiftState = ShiftState.Off

    private var selStart = 0
    private var selEnd = 0

    /** 空白キーの長押しで動かしているあいだの、カーソルの位置。入力欄からの知らせは遅れて届くので、自分で数える。 */
    private var cursorPosition: Int? = null

    /** キーボードの画面の根と、その中の候補バーとキーの列。下の余白は列に付ける。 */
    private var inputRoot: View? = null
    private var keyColumn: View? = null

    private var createdAtNanos = 0L

    /** Exposes the displayed IME keys to real touch-injection tests. */
    internal fun activeKeysForSmokeTest(): KeyboardView? =
        keyboardView?.takeIf { it.isAttachedToWindow && it.isShown && it.width > 0 && it.height > 0 }

    override fun onCreate() {
        super.onCreate()
        activeForSmokeTest = WeakReference(this)
        createdAtNanos = System.nanoTime()
        active = WeakReference(this)
        clipboardAccess.addListener(clipboardAccessListener)
        clipboardAccess.watchOsPermission(clipboardOsListener)
        clipboardOsDenied = !clipboardAccess.isOsAccessAllowed()
        clipboardAccess.initialize()
        clipboardManager = getSystemService(ClipboardManager::class.java)
        clipboardManager?.addPrimaryClipChangedListener(clipboardListener)
        ClipboardCleanupJob.ensureScheduled(this)
        updateLatestClipboard()
        Settings(this).registerChangeListener(settingsListener)
        // 辞書を写すので時間がかかる。開き終わるまで、Core の変換は待つ。
        val mozc = mozc(this)
        worker.execute { mozc.value }
    }

    // 設定が変わったら、開いているキーボードにもすぐ効かせる。弱い参照で持たれるので、フィールドで握る。
    private val settingsListener = SharedPreferences.OnSharedPreferenceChangeListener { _, _ ->
        showLayout()
    }

    override fun onDestroy() {
        if (activeForSmokeTest?.get() === this) activeForSmokeTest = null
        if (active?.get() === this) active = null
        clipboardDestroyed = true
        clipboardAccess.removeListener(clipboardAccessListener)
        clipboardAccess.stopWatchingOsPermission(clipboardOsListener)
        applyClipboardFieldTransition(clipboardFieldSession.onFinishInput())
        clipboardManager?.removePrimaryClipChangedListener(clipboardListener)
        Settings(this).unregisterChangeListener(settingsListener)
        languagePopup.dismiss()
        discardCore()
        worker.shutdown()
        super.onDestroy()
    }

    /** 横向きでも入力欄を全画面にしない（アプリの画面を見ながら打てるようにする）。 */
    override fun onEvaluateFullscreenMode(): Boolean = false

    override fun onCreateInputView(): View = try {
        if (nativeCoreUnavailable) buildEmergencyKeyboardView() else buildNormalKeyboardView()
    } catch (error: Exception) {
        Log.e(TAG, "Keyboard UI failed; opening emergency selector", error)
        buildEmergencyKeyboardView()
    } catch (error: LinkageError) {
        Log.e(TAG, "Keyboard native dependency failed; opening emergency selector", error)
        buildEmergencyKeyboardView()
    }

    /** Use Android's system picker; never require launching our settings Activity to escape. */
    private fun showSystemImePicker() {
        try {
            (getSystemService(INPUT_METHOD_SERVICE) as InputMethodManager).showInputMethodPicker()
        } catch (error: RuntimeException) {
            // An IME cannot force the system picker when Android refuses this request.
            Log.e(TAG, "Android input method picker unavailable", error)
        }
    }

    /** No native converter or keyboard assets are used in this emergency UI. */
    internal fun emergencyKeyboardForSmokeTest(): View = buildEmergencyKeyboardView()

    private fun buildEmergencyKeyboardView(): View {
        val pad = (16 * resources.displayMetrics.density).toInt()
        return LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(pad, pad, pad, pad)
            setBackgroundColor(Color.WHITE)
            addView(TextView(this@KeyboardService).apply {
                text = "Meltype を起動できませんでした"
                textSize = 16f
                setTextColor(Color.BLACK)
            })
            addView(TextView(this@KeyboardService).apply {
                text = "別のキーボードに切り替える"
                contentDescription = text
                gravity = Gravity.CENTER
                textSize = 16f
                setTextColor(Color.BLUE)
                minimumHeight = (48 * resources.displayMetrics.density).toInt()
                isClickable = true
                isFocusable = true
                setOnClickListener { showSystemImePicker() }
            })
        }
    }

    private fun buildNormalKeyboardView(): View {
        val start = System.nanoTime()
        val bar = CandidateBarView(this).apply {
            onPick = { index ->
                val instance = core
                val choice = coreInput.choices.getOrNull(index)
                if (instance != null && choice != null) coreSend(instance, ImeJson.candidateClicked(choice.nativeIndex, fieldFacts()))
                clipboardPillGate.edited()
                refreshClipboardPill()
            }
            onClipboardPick = { clipboardCache.latest?.first?.let(::pasteClipboardItem) }
        }
        val keys = KeyboardView(this).also { it.listener = this }
        // 絵文字の画面は、開いているあいだ、候補バーとキーの代わりに同じ場所に出る（高さは同じ）。
        val emoji = EmojiPanelView(this).also {
            it.keys.listener = this; it.recents = { emojiRecents.list }; it.onPick = ::onEmojiPicked; it.visibility = View.GONE
        }
        EmojiCatalog.load(this)   // 端末で描ける絵文字を、別のスレッドで調べておく
        candidateBar = bar
        keyboardView = keys
        emojiPanel = emoji
        showLayout()
        val background = Palette.of(this).background
        styleNavigationBar(background)
        ImeGlassSurface.configureWindow(window?.window, this)
        val density = resources.displayMetrics.density
        fun dp(number: Int) = (number * density + 0.5f).toInt()
        val clipboardButtonLayout = LinearLayout.LayoutParams(dp(50), dp(46)).apply {
            gravity = Gravity.CENTER_VERTICAL
        }
        val row = object : LinearLayout(this) {
            override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
                // ボタンの表示で候補の幅が変わっても、高さはキーと同じキーボード全幅を基準にする。
                bar.layoutParams.height = keys.candidateBarHeightPx(MeasureSpec.getSize(widthMeasureSpec))
                super.onMeasure(widthMeasureSpec, heightMeasureSpec)
            }
        }.apply {
            orientation = LinearLayout.HORIZONTAL
            addView(bar, LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f))
            addView(ClipboardIconView(this@KeyboardService, "clipboard", Palette.of(this@KeyboardService).text).apply {
                contentDescription = "クリップボード履歴"
                isClickable = true
                isFocusable = true
                visibility = if (clipboardFieldSession.showsClipboardButton) View.VISIBLE else View.GONE
                setOnClickListener { openClipboardPanel() }
                clipboardButton = this
            }, clipboardButtonLayout)
        }
        // 履歴を閉じるボタンも、候補バーで開くボタンと同じ位置と大きさにする。
        val clipboard = ClipboardPanelView(this, LinearLayout.LayoutParams(clipboardButtonLayout)).apply {
            visibility = View.GONE
            onClose = ::closeClipboardPanel
            onPick = { if (visibility == View.VISIBLE) pasteClipboardItem(it) }
            onAction = ::clipboardAction
            onRequestPermission = ::requestClipboardPermission
            previewScope = {
                val operation = clipboardOperation()
                if (!clipboardAllowed(operation)) null else ClipboardPreviewScope(
                    ClipboardPreviewGeneration(operation.permission.generation, operation.osGeneration,
                        operation.permissionRevision),
                ) { clipboardAllowed(operation) }
            }
        }
        clipboardPanel = clipboard
        val normal = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            addView(row, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT))
            addView(keys, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT))
        }
        normalKeyboard = normal
        // 構成変更で onStartInputView の後からビューだけ作り直されても、候補とボタンを取り残さない。
        bar.show(coreInput.candidates, coreInput.selected)
        refreshClipboardPill()
        syncClipboardButtonVisibility()
        val surface = object : FrameLayout(this) {
            override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
                // 履歴に切り替えた最初の計測から、現在の候補バーとキーで外寸を決める。
                normal.measure(widthMeasureSpec, heightMeasureSpec)
                setMeasuredDimension(normal.measuredWidthAndState, normal.measuredHeightAndState)
                if (clipboard.visibility == View.VISIBLE) {
                    clipboard.alignToKeyboard(row.measuredHeight, keys.keySideInsetPx)
                    clipboard.measure(
                        MeasureSpec.makeMeasureSpec(measuredWidth, MeasureSpec.EXACTLY),
                        MeasureSpec.makeMeasureSpec(measuredHeight, MeasureSpec.EXACTLY),
                    )
                }
            }
        }
        surface.addView(normal)
        surface.addView(clipboard)
        keyboardSurface = surface
        val column = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            addView(surface, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT))
            addView(emoji, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT))
        }
        keyColumn = column
        return FrameLayout(this).apply {
            inputRoot = this
            this.background = ImeGlassSurface.keyboardBackground(this@KeyboardService)
            addView(column, FrameLayout.LayoutParams(FrameLayout.LayoutParams.MATCH_PARENT, FrameLayout.LayoutParams.WRAP_CONTENT))
            // Top-only, anti-aliased 1dp hairline follows the keyboard's 28dp
            // rounded shoulders, like the user's iOS reference screenshot.
            // Decorative: does not consume touches or focus.
            addView(
                KeyboardTopEdgeHighlight(this@KeyboardService),
                FrameLayout.LayoutParams(
                    FrameLayout.LayoutParams.MATCH_PARENT,
                    (30f * resources.displayMetrics.density).toInt(),
                    Gravity.TOP,
                ),
            )
            // 端末が下に描くもの（ナビゲーションバー、「閉じる」と切り替えのボタン）と重ならないよう、下を空ける。
            // 空けるのは候補バーとキーの下。案内の View は、この余白にも重なる。
            setOnApplyWindowInsetsListener { _, insets ->
                applyBottomPadding(insets)
                insets
            }
            // 作り直した画面には、端末からの知らせがもう来ないことがある（ライトとダークの切り替えのあとなど）。
            // 窓に付いたところで、そのときの値で合わせ、知らせも頼んでおく。
            addOnAttachStateChangeListener(object : View.OnAttachStateChangeListener {
                override fun onViewAttachedToWindow(view: View) = applyCurrentInsets()
                override fun onViewDetachedFromWindow(view: View) = Unit
            })
            if (PerfLog.enabled) logFirstDraw(this, start)
        }
    }

    /** [view] が最初に描かれたときに、[start] からと、サービスができてからの時間を出す。 */
    private fun logFirstDraw(view: View, start: Long) {
        view.viewTreeObserver.addOnPreDrawListener(object : ViewTreeObserver.OnPreDrawListener {
            override fun onPreDraw(): Boolean {
                view.viewTreeObserver.removeOnPreDrawListener(this)
                // この描画が終わったところで測る。
                view.post {
                    val now = System.nanoTime()
                    PerfLog.event("first-draw", (now - start) / 1000)
                    PerfLog.event("first-draw-since-create", (now - createdAtNanos) / 1000)
                }
                return true
            }
        })
    }

    /** ナビゲーション領域に端末が描くボタン（閉じる、キーボードの切り替え）が、背景の上で見えるようにする。 */
    private fun styleNavigationBar(background: Int) {
        val imeWindow = window?.window ?: return
        val light = Color.luminance(background) > 0.5f
        // 3ボタンのバーに端末が重ねる薄い幕をやめて、バーの後ろもキーボードの背景色のままにする（ボタンの色は下で合わせる）。
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) imeWindow.isNavigationBarContrastEnforced = false
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            val flag = WindowInsetsController.APPEARANCE_LIGHT_NAVIGATION_BARS
            imeWindow.insetsController?.setSystemBarsAppearance(if (light) flag else 0, flag)
        } else {
            val decor = imeWindow.decorView
            @Suppress("DEPRECATION")
            decor.systemUiVisibility = if (light) {
                decor.systemUiVisibility or View.SYSTEM_UI_FLAG_LIGHT_NAVIGATION_BAR
            } else {
                decor.systemUiVisibility and View.SYSTEM_UI_FLAG_LIGHT_NAVIGATION_BAR.inv()
            }
        }
    }

    private fun applyBottomPadding(insets: WindowInsets) {
        val bottom = bottomPaddingPx(Build.VERSION.SDK_INT, bottomInsets(insets))
        keyColumn?.let { if (it.paddingBottom != bottom) it.setPadding(0, 0, 0, bottom) }
    }

    /** いま窓が持っている値で下の余白を合わせ、端末にも知らせを頼む。 */
    private fun applyCurrentInsets() {
        val root = inputRoot ?: return
        root.rootWindowInsets?.let(::applyBottomPadding)
        root.requestApplyInsets()
    }

    /** 端末が知らせてきた値から、下の端の分だけを取り出す。どれだけ空けるかは [bottomPaddingPx] が決める。 */
    private fun bottomInsets(insets: WindowInsets): BottomInsets {
        @Suppress("DEPRECATION")
        val legacy = insets.systemWindowInsetBottom
        return if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            BottomInsets(
                navigationBars = insets.getInsets(WindowInsets.Type.navigationBars()).bottom,
                tappableElement = insets.getInsets(WindowInsets.Type.tappableElement()).bottom,
                systemBars = insets.getInsets(WindowInsets.Type.systemBars()).bottom,
                legacy = legacy,
            )
        } else {
            BottomInsets(navigationBars = 0, tappableElement = 0, systemBars = 0, legacy = legacy)
        }
    }

    override fun onStartInput(info: EditorInfo, restarting: Boolean) {
        clipboardPillGate.cancelEmptyCheck()
        // 入力欄の無い画面 (NO_FIELD) でも packageName を保持し、そこでのコピーにコピー元アプリを残す。
        val transition = clipboardFieldSession.onStartInput(
            info.inputType, info.imeOptions, info.packageName, restarting, info.fieldId,
        )
        applyClipboardFieldTransition(transition)
        if (transition.fieldChanged && clipboardViewField() != null) {
            startScreenshotObserver()
            updateLatestClipboard()
        }
        super.onStartInput(info, restarting)
    }

    override fun onStartInputView(info: EditorInfo, restarting: Boolean) {
        // 退避キーボードを出すときも、先に保護欄の事実をコピー通知へ反映させる。
        applyClipboardFieldTransition(clipboardFieldSession.onStartInputView(
            info.inputType, info.imeOptions, info.packageName, restarting, info.fieldId,
        ))
        if (nativeCoreUnavailable) {
            super.onStartInputView(info, restarting)
            setInputView(buildEmergencyKeyboardView())
            return
        }
        try {
            startNormalInputView(info, restarting)
        } catch (error: Exception) {
            Log.e(TAG, "Keyboard start failed; opening emergency selector", error)
            setInputView(buildEmergencyKeyboardView())
        } catch (error: LinkageError) {
            Log.e(TAG, "Keyboard native startup failed; opening emergency selector", error)
            setInputView(buildEmergencyKeyboardView())
        }
    }

    private fun startNormalInputView(info: EditorInfo, restarting: Boolean) {
        super.onStartInputView(info, restarting)
        // A restart after an external send must not revive a composition the app deleted.
        forgetCompositionIfEditorWasCleared()
        // Also refresh this on every editor focus, not only layout changes.
        keyboardView?.hapticEnabled = Settings(this).hapticEnabled
        // 同じ入力欄のまま始め直されることがある（アプリが作り直されない画面の回転など）。そのとき入力欄には
        // 未確定文字が残っていて、何もしないと次の1文字がそれを置き換えて消してしまう。先に確定させる。
        // 新しい入力欄では、何も書き込まない。
        currentInputConnection?.finishComposingText()
        dropComposition()
        // Restarted in the same editor without finishing it: the editor kept the composing text.
        if (coreInput.composing) leaveCore(focusLeft = false)
        policy = fieldPolicy(info.inputType, info.imeOptions)
        imeOptions = info.imeOptions
        fieldTraits = policy.traits
        fieldApp = info.packageName
        fieldReadable = info.inputType != InputType.TYPE_NULL
        selStart = info.initialSelStart
        selEnd = info.initialSelEnd
        caretWatch.reset(selStart, selEnd)
        coreHost()?.let { instance -> coreSend(instance, ImeJson.focusEntered(fieldFacts()), moved = true) }
        coreInField = true
        screens.fieldStarted(policy.symbols)
        applyCurrentInsets()
        if (clipboardViewField() != null) {
            clipboardPillGate.opened(restarting)
            startScreenshotObserver()
            updateLatestClipboard()
        }
    }

    override fun onFinishInputView(finishingInput: Boolean) {
        clipboardPillGate.closed()
        applyClipboardFieldTransition(clipboardFieldSession.onFinishInputView())
        keyboardView?.cancelTouch()
        languagePopup.dismiss()
        emojiPanel?.cancelTouch()
        dropComposition()
        leaveField()
        super.onFinishInputView(finishingInput)
    }

    override fun onFinishInput() {
        clipboardPillGate.closed()
        applyClipboardFieldTransition(clipboardFieldSession.onFinishInput())
        keyboardView?.cancelTouch()
        emojiPanel?.cancelTouch()
        dropComposition()
        leaveField()
        super.onFinishInput()
    }

    /** Between onStartInputView and leaving it (both onFinishInputView and onFinishInput come). */
    private var coreInField = false

    /** The keyboard leaves the editor: the editor keeps the composing text as shown (focusLeft). */
    private fun leaveField() {
        if (!coreInField) return
        coreInField = false
        if (coreInput.composing) currentInputConnection?.finishComposingText()
        leaveCore(focusLeft = true)
    }

    override fun onUpdateSelection(
        oldSelStart: Int, oldSelEnd: Int, newSelStart: Int, newSelEnd: Int, candidatesStart: Int, candidatesEnd: Int,
    ) {
        super.onUpdateSelection(oldSelStart, oldSelEnd, newSelStart, newSelEnd, candidatesStart, candidatesEnd)
        selStart = newSelStart
        selEnd = newSelEnd
        // An app-level send can clear the entire editor while leaving IME focus here.
        if (forgetCompositionIfEditorWasCleared()) return
        // Core の書き換えでないキャレットの移動は、Core に知らせる（変換中なら、出ている文字のまま確定させる）。
        if (!caretWatch.isOwn(newSelStart, newSelEnd, candidatesEnd, coreInput.composing)) caretMovedOutside()
    }

    /** Core owns composition; the view merely forgets stale candidate presentation. */
    private fun dropComposition() {
        candidateBar?.show(emptyList(), null)
    }

    override fun onKey(action: KeyAction, direction: Direction, timeMs: Long) {
        // Some editors do not deliver a selection callback when their Send button clears text.
        forgetCompositionIfEditorWasCleared()
        // 1つのキーで確定と入力の両方が起きることがある。入力欄には、まとめて1回の操作として届ける。
        val connection = currentInputConnection
        val field = clipboardViewField()
        val start = System.nanoTime()
        connection?.beginBatchEdit()
        try {
            // 文字・空白・確定・変換は、コピーしたものを出すのをやめる。出し直すのは、削除で入力欄が空になったときだけ。
            if (field != null && action != KeyAction.Delete && action != KeyAction.Shift) clipboardPillGate.edited()
            handleKey(action, direction, timeMs)
        } finally {
            connection?.endBatchEdit()
        }
        refreshClipboardPill()
        if (PerfLog.enabled) {
            // key: 指を離した（または繰り返しが起きた）ときから、入力欄への書き込みを呼び終えるまで。
            PerfLog.event("key", (SystemClock.uptimeMillis() - timeMs) * 1000)
            // キーの種類（kana、delete など）まで。どの文字かは出さない。
            PerfLog.event("key-handling:${perfKind(action)}", (System.nanoTime() - start) / 1000)
        }
    }

    private fun handleKey(action: KeyAction, direction: Direction, timeMs: Long) {
        // An error has already put the editor into emergency mode. Never keep typing into it
        // from queued touch events, and never silently fall back to raw/Kotlin input.
        if (nativeCoreUnavailable) return
        when (action) {
            is KeyAction.Text -> {
                val typed = if (nav.current == LayoutId.QWERTY) shift.apply(action.text) else action.text
                for (ch in typed) {
                    typeCharacter(ch.code)
                    if (core == null) return
                }
                if (nav.current == LayoutId.QWERTY) setShift(shift.onCharTyped())
            }
            is KeyAction.Romaji -> {
                val shifted = shift != ShiftState.Off
                typeCharacter((if (shifted) action.char.uppercaseChar() else action.char).code, shift = shifted)
                setShift(shift.onCharTyped())
            }
            KeyAction.Delete -> {
                clipboardPillGate.cancelEmptyCheck()
                val wasComposing = coreInput.composing
                val mayHaveEmptied = if (coreVirtualKey(0x08)) {
                    wasComposing && !coreInput.composing
                } else if (core != null) {
                    val mayHaveEmptied = if (selStart != selEnd) {
                        sendDownUpKeyEvents(KeyEvent.KEYCODE_DEL)
                        true
                    } else bridge.deleteBeforeCursor()
                    caretWatch.lose()
                    mayHaveEmptied
                } else false
                // 選択通知を省く入力先もある。バッチ編集が終わった後にこの削除の結果を一度だけ照会する。
                if (mayHaveEmptied) checkClipboardPillAfterEdit()
            }
            KeyAction.Space -> typeCharacter(' '.code)
            KeyAction.Enter -> if (!coreVirtualKey(ImeJson.VK_RETURN) && core != null) {
                caretWatch.lose()
                val editorAction = enterAction(imeOptions)
                if (editorAction != null) currentInputConnection?.performEditorAction(editorAction)
                else sendDownUpKeyEvents(KeyEvent.KEYCODE_ENTER)
            }
            // 連打の間隔は Android の既定のダブルタップの間隔 (ふつう 300ms) に合わせる。
            KeyAction.Shift -> setShift(shift.onShiftPressed(timeMs, ViewConfiguration.getDoubleTapTimeout()))
            KeyAction.Language -> coreMode(ImeJson::modeToggleRequested)
            is KeyAction.Switch -> screens.switchTo(action.to)
            KeyAction.Emoji -> if (Settings(this).emojiEnabled) screens.openEmoji(timeMs)
            KeyAction.Back -> screens.back()
        }
    }

    /** 候補バーとキーを、絵文字の画面に入れ替える。戻るキー、空白、削除、確定は、いまの配列のものとして働く。 */
    private fun openEmojiPanel(timeMs: Long): Boolean {
        if (!Settings(this).emojiEnabled) return false
        val panel = emojiPanel ?: return false
        keyboardView?.cancelTouch()   // 絵文字キーから別のキーへ指を移していても、隠れるキーボードには入力させない
        closeClipboardPanel()
        // パスワードの欄では、覚えてある絵文字を見せない（spec 04・09）。
        panel.open(nav.current, enterKind(imeOptions), policy.showsRecentEmoji, timeMs)
        swapEmojiPanel(panel, open = true)
        return true
    }

    private fun closeEmojiPanel() {
        val panel = emojiPanel ?: return
        if (panel.visibility != View.VISIBLE) return
        panel.cancelTouch()
        swapEmojiPanel(panel, open = false)
    }

    private fun swapEmojiPanel(panel: EmojiPanelView, open: Boolean) {
        panel.visibility = if (open) View.VISIBLE else View.GONE
        keyboardSurface?.visibility = if (open) View.GONE else View.VISIBLE
    }

    /** 絵文字の画面で選ばれた絵文字を入れる。「最近使ったもの」に足すかどうかは、入力欄の種類で決まる（spec 04・09）。 */
    private fun onEmojiPicked(emoji: String) {
        val connection = currentInputConnection
        connection?.beginBatchEdit()
        try {
            commitComposing()
            insert(emoji)
        } finally {
            connection?.endBatchEdit()
        }
        emojiRecents.used(emoji, policy.recordsEmoji)
        clipboardPillGate.edited()
        refreshClipboardPill()
    }

    private fun editorIsCompletelyEmpty(): Boolean {
        val connection = currentInputConnection ?: return false
        return connection.getTextBeforeCursor(1, 0)?.isEmpty() == true &&
            connection.getTextAfterCursor(1, 0)?.isEmpty() == true &&
            !coreInput.composing
    }

    private fun clipboardEmptyCheckCandidate(operation: ClipboardOperation): HistoryClip? {
        val clip = clipboardCache.latest?.first ?: return null
        if (nativeCoreUnavailable || clipboardPillGate.visible() || coreInput.composing ||
            !canUseClipboardItem(clip, operation) || !editorAcceptsClipboard(clip) ||
            !clipboardPillGate.hasCandidate(clip.id, clip.createdAt, System.currentTimeMillis(),
                operation.permission.pillMaxOfferAgeMs)) return null
        return clip
    }

    private fun checkClipboardPillAfterEdit(copiedAt: Long? = null) {
        val operation = clipboardOperation()
        val field = clipboardViewField() ?: return
        val candidate = clipboardEmptyCheckCandidate(operation) ?: return
        if (copiedAt != null && candidate.createdAt != copiedAt) return
        val connection = currentInputConnection ?: return
        val ticket = clipboardPillGate.beginEmptyCheck()
        mainHandler.post {
            clipboardTask {
                    fun active() = clipboardPillGate.isPending(ticket) && clipboardAllowed(operation) &&
                        clipboardViewField() === field
                    // 先頭への移動や全選択と空欄を区別する。同期 IPC は打鍵スレッドから外す。
                    val empty = active() && runCatching {
                        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
                            connection.getSurroundingText(1, 1, 0)?.let { return@runCatching it.text.isEmpty() }
                        }
                        if (!active() || !connection.getSelectedText(0).isNullOrEmpty() || !active()) return@runCatching false
                        connection.getTextBeforeCursor(1, 0)?.isEmpty() == true && active() &&
                            connection.getTextAfterCursor(1, 0)?.isEmpty() == true
                    }.getOrDefault(false)
                    mainHandler.post {
                        val stillCurrent = active() && clipboardEmptyCheckCandidate(operation) == candidate
                        if (clipboardPillGate.finishEmptyCheck(ticket, empty && stillCurrent)) refreshClipboardPill()
                    }
            }
        }
    }

    private fun applyClipboardFieldTransition(transition: ClipboardFieldSession.Transition) {
        if (transition.fieldChanged) clipboardPillGate.cancelEmptyCheck()
        if (transition.leftBlockedField) {
            // MediaStore の登録時刻は秒単位。保護欄を離れた秒までに撮られた画像は候補に出さない。
            screenshotsAllowedFromMs = System.currentTimeMillis() / 1000 * 1000 + 1000
        }
        if (transition.clearTransientUi) clearClipboardView()
        syncClipboardButtonVisibility()
    }

    private fun clearClipboardView() {
        stopScreenshotObserver()
        clipboardCache.latest = null
        refreshClipboardPill()
        closeClipboardPanel()
    }

    private fun syncClipboardButtonVisibility() {
        clipboardButton?.visibility = if (clipboardFieldSession.showsClipboardButton) View.VISIBLE else View.GONE
    }

    private fun clipboardViewField(): ClipboardFieldState? = clipboardFieldSession.viewField

    private fun editorAcceptsClipboard(clip: HistoryClip): Boolean =
        !clip.isMedia || currentInputEditorInfo?.contentMimeTypes.orEmpty().any { ClipDescription.compareMimeTypes(clip.mime, it) }

    /** コピーしてから 5 分以内で、まだ打っていない (または消して空にした) 入力欄なら、候補バーにコピーしたものを出す。 */
    private fun refreshClipboardPill() {
        val bar = candidateBar ?: return
        val latest = clipboardCache.latest
        val clip = latest?.first
        val pill = if (clip == null || !canUseClipboardItem(clip) || selStart != selEnd || coreInput.composing ||
            !editorAcceptsClipboard(clip) ||
            !clipboardPillGate.canOffer(clip.id, clip.createdAt, System.currentTimeMillis(), clipboardAccess.current.pillMaxOfferAgeMs)) null
        else ClipboardPill(clip.text.take(70), clip.kind == "image", latest.second)
        bar.showClipboard(pill)
        mainHandler.removeCallbacks(clipboardPillExpiry)
        if (pill != null && clip != null) {
            val remaining = clip.createdAt + clipboardAccess.current.pillMaxOfferAgeMs - System.currentTimeMillis()
            if (remaining > 0) mainHandler.postDelayed(clipboardPillExpiry, remaining)
        }
    }

    private fun loadPillThumbnail(clip: HistoryClip?): Bitmap? =
        if (clip?.kind == "image") {
            clipboardMedia.mediaFile(clip)?.absolutePath?.let {
                val size = clipboardPillThumbnailPx(resources.displayMetrics.density)
                decodeClipboardThumbnail(size, size) { options -> BitmapFactory.decodeFile(it, options) }
            }
        } else null

    private data class ClipboardOperation(
        val permission: ClipboardState,
        val osGeneration: Long,
        val permissionRevision: Int,
        val opening: Int,
    )

    private fun clipboardOperation() = ClipboardOperation(
        clipboardAccess.current, clipboardOsGeneration, clipboardAccess.permissionRevision, clipboardOpening,
    )

    private fun clipboardOsAllowed(operation: ClipboardOperation): Boolean =
        !clipboardDestroyed && operation.osGeneration == clipboardOsGeneration &&
            operation.permissionRevision == clipboardAccess.permissionRevision &&
            !clipboardSecurityDenied && !clipboardOsDenied

    private fun clipboardAllowed(operation: ClipboardOperation): Boolean =
        operation.permission.enabled == true && operation.permission.generation == clipboardAccess.current.generation &&
            clipboardAccess.current.enabled == true &&
            clipboardOsAllowed(operation)

    private fun canUseClipboardItem(clip: HistoryClip, operation: ClipboardOperation = clipboardOperation()): Boolean =
        clipboardViewField() != null && clipboardAllowed(operation) && clip.isRetained(
            System.currentTimeMillis(), clipboardAccess.current.retentionMs,
        )

    private fun showClipboardHistory() {
        val access = resolveClipboardAccessState(clipboardAccess.current.enabled, !clipboardOsDenied, clipboardSecurityDenied)
        clipboardPanel?.takeIf { it.visibility == View.VISIBLE }?.display(
            if (access == ClipboardAccessState.ALLOWED) {
                clipboardCache.snapshot(System.currentTimeMillis(), clipboardAccess.current.retentionMs)
            } else null,
            permissionRequired = access == ClipboardAccessState.APP_DISABLED || access == ClipboardAccessState.OS_DENIED,
        )
    }

    private fun clipboardAccessChanged() {
        clipboardPillGate.cancelEmptyCheck()
        clipboardPillGate.restoreConsumedCopyToken(clipboardAccess.current.consumedCopyToken)
        clipboardCache.clear()
        refreshClipboardPill()
        if (clipboardPanel?.visibility != View.VISIBLE) clipboardPanel?.display(null)
        showClipboardHistory()
        updateLatestClipboard()
    }

    private fun refreshClipboardOsPermission(): Boolean {
        val denied = !clipboardAccess.isOsAccessAllowed()
        if (clipboardOsDenied != denied) {
            clipboardOsGeneration++
            clipboardOsDenied = denied
            clipboardSecurityDenied = false
            clipboardAccessChanged()
        }
        return !denied
    }

    private fun updateLatestClipboard() {
        val operation = clipboardOperation()
        if (!clipboardAllowed(operation)) return
        val field = clipboardViewField()
        clipboardTask {
            if (!clipboardAllowed(operation)) return@clipboardTask
            clipboardChanged(field, operation)
        }
    }

    /** 履歴の I/O とコピー通知を同じキューで処理する。 */
    private fun clipboardTask(task: () -> Unit) {
        clipboardAccess.execute { if (!clipboardDestroyed) task() }
    }

    private val clipboardCore get() = clipboardAccess.core
    private val clipboardMedia by lazy { ClipboardMedia(applicationContext) }
    private val screenshots by lazy { RecentScreenshotSource(applicationContext) }
    private var lastScreenshotId = -1L
    private var lastScreenshotAt = 0L
    private var screenshotObserverRegistered = false
    private val screenshotObserver by lazy {
        object : ContentObserver(mainHandler) {
            override fun onChange(selfChange: Boolean) {
                super.onChange(selfChange)
                detectRecentScreenshot()
            }
        }
    }

    private fun detectRecentScreenshot() {
        val field = clipboardViewField() ?: return
        val operation = clipboardOperation()
        if (!clipboardAllowed(operation)) return
        val allowedFromMs = maxOf(screenshotsAllowedFromMs, operation.permission.enabledAtMs)
        clipboardTask {
            fun canWrite() = clipboardField === field && clipboardAllowed(operation) && clipboardAccess.isOsAccessAllowed()
            if (!canWrite()) return@clipboardTask
            val image = screenshots.newestRecent(maxOf(allowedFromMs, lastScreenshotAt + 1), lastScreenshotId)
                ?: return@clipboardTask
            if (!canWrite() || !screenshots.enabled()) return@clipboardTask
            // 撮った画面もコピーした画像と同じ経路で保存する。貼り付け先をコピー元にしない。
            val data = ClipData.newUri(contentResolver, "Screenshot", image.uri)
            val saved = clipboardMedia.transfer(data, ::canWrite, fromScreenshot = true) { items ->
                clipboardCore.capture(operation.permission, items, image.capturedAtMs, null, clipboardField,
                    packageName, null, canWrite())
            }
            if (saved == true) {
                lastScreenshotId = image.id
                lastScreenshotAt = image.capturedAtMs
                clipboardChanged(field, operation)
            }
        }
    }

    private fun startScreenshotObserver() {
        if (clipboardViewField() == null || !screenshots.enabled() || screenshotObserverRegistered) return
        try {
            contentResolver.registerContentObserver(MediaStore.Images.Media.EXTERNAL_CONTENT_URI, true, screenshotObserver)
            screenshotObserverRegistered = true
            detectRecentScreenshot()
        } catch (error: SecurityException) {
            Log.w(TAG, "Screenshot observer permission unavailable", error)
        }
    }

    private fun stopScreenshotObserver() {
        if (!screenshotObserverRegistered) return
        contentResolver.unregisterContentObserver(screenshotObserver)
        screenshotObserverRegistered = false
    }

    override fun onWindowShown() {
        super.onWindowShown()
        val info = currentInputEditorInfo
        val transition = clipboardFieldSession.onWindowShown(
            isInputViewShown, info?.inputType, info?.imeOptions, info?.packageName, info?.fieldId,
        )
        applyClipboardFieldTransition(transition)
        refreshClipboardOsPermission()
        if (clipboardViewField() != null) {
            clipboardPillGate.windowShown(transition.activatedView, ::editorIsCompletelyEmpty)
            startScreenshotObserver()
            if (transition.activatedView || transition.fieldChanged) updateLatestClipboard()
        }
    }

    override fun onWindowHidden() {
        clipboardPillGate.closed()
        applyClipboardFieldTransition(clipboardFieldSession.onFinishInputView())
        super.onWindowHidden()
    }

    private var clipboardManager: ClipboardManager? = null
    private var lastInternalMediaCopy: Pair<String, Uri>? = null

    // クリップを読むのは通知を受けたときだけ。許可ボタンや入力欄の移動で既存クリップを取り込まない。
    private val clipboardListener = ClipboardManager.OnPrimaryClipChangedListener {
        val field = clipboardField
        if (clipboardAccess.current.enabled == false || field?.isBlocked == true || !refreshClipboardOsPermission()) {
            return@OnPrimaryClipChangedListener
        }
        val clip = try {
            clipboardManager?.primaryClip
        } catch (_: SecurityException) {
            if (!clipboardSecurityDenied) {
                clipboardOsGeneration++
                clipboardSecurityDenied = true
                clipboardAccessChanged()
            }
            return@OnPrimaryClipChangedListener
        } ?: return@OnPrimaryClipChangedListener
        if (clipboardSecurityDenied) {
            clipboardSecurityDenied = false
            clipboardAccessChanged()
        }
        val observed = clipboardOperation()
        val extras = clip.description.extras
        val sensitive = extras?.getBoolean("android.content.extra.IS_SENSITIVE") == true
        val token = extras?.getString(INTERNAL_COPY_TOKEN)
        val ownCopy = lastInternalMediaCopy?.takeIf { it.first == token }?.second
        val copiedAt = clip.description.timestamp
        clipboardTask {
            fun canRead() = clipboardAccess.current.enabled != false && clipboardOsAllowed(observed) &&
                clipboardField?.isBlocked != true
            if (!canRead() || !clipboardAccess.isOsAccessAllowed()) return@clipboardTask
            val saved = if (sensitive) {
                clipboardCore.capture(observed.permission, org.json.JSONArray(), copiedAt, field, clipboardField,
                    packageName, token, osAllowed = true, sensitive = true)
            } else {
                clipboardMedia.transfer(clip, ::canRead, ownCopy = ownCopy) { items ->
                    clipboardCore.capture(observed.permission, items, copiedAt, field, clipboardField,
                        packageName, token, canRead() && clipboardAccess.isOsAccessAllowed())
                }
            }
            if (saved == true) {
                val operation = observed.copy(permission = clipboardAccess.current)
                val currentField = clipboardField
                clipboardChanged(currentField, operation, copiedAt.takeIf { field === currentField })
            }
        }
    }

    /** 欄を離れた場合は一覧だけキャッシュし、開始した欄にまだいる場合だけ候補バーとパネルを更新する。 */
    private fun clipboardChanged(field: ClipboardFieldState?, operation: ClipboardOperation, copiedAt: Long? = null) {
        if (!clipboardAllowed(operation)) return
        val items = clipboardCore.list()
        val newest = items.firstOrNull()
        val preview = if (field != null && clipboardViewField() === field) loadPillThumbnail(newest) else null
        mainHandler.post {
            if (!clipboardAllowed(operation)) return@post
            clipboardCache.replace(items)
            if (clipboardViewField() !== field || field == null) return@post
            clipboardCache.latest = newest?.let { it to preview }
            // 履歴の読み直しや同じ入力欄の再起動では復帰させず、実際のコピー通知だけで空欄を確認する。
            if (copiedAt != null) checkClipboardPillAfterEdit(copiedAt)
            refreshClipboardPill()
            if (clipboardOpening == operation.opening) showClipboardHistory()
        }
    }

    /** 履歴は、入力欄の上に重ねず、候補バーとキーの代わりに出す。 */
    private fun openClipboardPanel() {
        if (clipboardViewField() == null) return
        val panel = clipboardPanel ?: return
        commitComposing()
        keyboardView?.cancelTouch()
        closeEmojiPanel()
        refreshClipboardOsPermission()
        clipboardOpening++
        normalKeyboard?.visibility = View.INVISIBLE
        panel.visibility = View.VISIBLE
        // メインスレッドで表示前に期限内のキャッシュを反映し、裏で最新の一覧を読み直す。
        showClipboardHistory()
        updateLatestClipboard()
    }

    private fun requestClipboardPermission() {
        if (clipboardViewField() == null) return
        when (clipboardAccess.state(clipboardSecurityDenied)) {
            ClipboardAccessState.APP_DISABLED -> {
                clipboardSecurityDenied = false
                val field = clipboardViewField()
                clipboardAccess.setEnabled(true) {
                    if (clipboardViewField() !== field) return@setEnabled
                    if (clipboardAccess.state(clipboardSecurityDenied) == ClipboardAccessState.OS_DENIED) {
                        openClipboardAppSettings()
                    } else if (shouldLaunchPhotoPermissionDialog(screenshots.hasFullImageAccess())) {
                        // 写真権限の OS ダイアログは透過 Activity に任せる。
                        startActivity(Intent(this, ClipboardPermissionActivity::class.java)
                            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
                    } else {
                        screenshots.setEnabled(true)
                        startScreenshotObserver()
                    }
                }
            }
            ClipboardAccessState.OS_DENIED -> openClipboardAppSettings()
            ClipboardAccessState.ALLOWED, ClipboardAccessState.INITIALIZING -> Unit
        }
    }

    private fun openClipboardAppSettings() {
        runCatching {
            startActivity(
                Intent(SystemSettings.ACTION_APPLICATION_DETAILS_SETTINGS)
                    .setData(Uri.fromParts("package", packageName, null))
                    .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
            )
        }
        closeClipboardPanel()
    }

    private fun closeClipboardPanel() {
        clipboardPanel?.takeIf { it.visibility == View.VISIBLE }?.apply {
            visibility = View.GONE
            close()
        }
        normalKeyboard?.visibility = View.VISIBLE
    }

    /** 貼り付けたコピーは、入力欄を空にしても開き直しても、もう候補バーに出さない。覚えるのは番号とコピーした時刻だけ。 */
    private fun rememberSuccessfulClipboardPaste(clip: HistoryClip) {
        val token = clipboardPillGate.pasted(clip.id, clip.createdAt)
        clipboardAccess.consumePill(clip, token)
        refreshClipboardPill()
    }

    private fun notice(text: String) {
        Toast.makeText(this, text, Toast.LENGTH_SHORT).show()
    }

    private fun pasteClipboardItem(clip: HistoryClip) {
        if (!canUseClipboardItem(clip) || !clipboardAccess.isOsAccessAllowed()) return
        commitComposing()
        if (!clip.isMedia) {
            if (currentInputConnection?.commitText(clip.text, 1) == true) {
                rememberSuccessfulClipboardPaste(clip)
                closeClipboardPanel()
            } else notice("貼り付けできませんでした")
            return
        }
        val supported = currentInputEditorInfo?.contentMimeTypes.orEmpty()
            .any { ClipDescription.compareMimeTypes(clip.mime, it) }
        if (!supported) {
            notice("この入力欄は画像を貼り付けられません")
            return
        }
        val content = InputContentInfo(
            ClipboardContentProvider.uri(this, clip.id),
            ClipDescription(clip.fileName ?: "Clipboard", arrayOf(clip.mime)),
        )
        val done = currentInputConnection?.commitContent(
            content, InputConnection.INPUT_CONTENT_GRANT_READ_URI_PERMISSION, null
        ) == true
        if (done) {
            rememberSuccessfulClipboardPaste(clip)
            closeClipboardPanel()
        } else notice("貼り付けできませんでした")
    }

    private fun clipboardAction(clip: HistoryClip, action: String) {
        val field = clipboardViewField() ?: return
        val operation = clipboardOperation()
        if (clipboardPanel?.visibility != View.VISIBLE || !canUseClipboardItem(clip, operation) ||
            !clipboardAccess.isOsAccessAllowed()) return
        fun canWrite() = clipboardField === field && clipboardAllowed(operation) &&
            clipboardAccess.isOsAccessAllowed() &&
            clip.isRetained(System.currentTimeMillis(), clipboardAccess.current.retentionMs)
        when (action) {
            "copy" -> {
                val data = if (clip.isMedia) {
                    ClipData(ClipDescription(clip.fileName ?: "Clipboard", arrayOf(clip.mime)),
                        ClipData.Item(ClipboardContentProvider.uri(this, clip.id)))
                } else if (clip.html != null) {
                    ClipData.newHtmlText("Meltype", clip.text, clip.html)
                } else {
                    ClipData.newPlainText("Meltype", clip.text)
                }
                publishClipboardCopy(data, clip.sourcePackage, field, operation)
                closeClipboardPanel()
            }
            "clean" -> {
                if (!clip.canCleanUrl) return
                clipboardTask {
                    if (!canWrite()) return@clipboardTask
                    val cleaned = clipboardCore.cleanLink(clip.id, operation.permission.generation) ?: return@clipboardTask
                    clipboardChanged(field, operation)
                    mainHandler.post {
                        if (!canWrite()) return@post
                        publishClipboardCopy(ClipData.newPlainText("Meltype", cleaned.text), cleaned.sourcePackage, field, operation) {
                            notice("パラメータを除去してコピーしました")
                        }
                    }
                }
            }
            "delete" -> clipboardTask {
                if (!canWrite()) return@clipboardTask
                if (clipboardCore.delete(clip.id, operation.permission.generation)) clipboardChanged(field, operation)
            }
            "edit" -> {
                startActivity(Intent(this, ClipboardEditorActivity::class.java)
                    .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
                    .putExtra(ClipboardEditorActivity.EXTRA_ID, clip.id))
                closeClipboardPanel()
            }
        }
    }

    private fun publishClipboardCopy(
        data: ClipData, source: String?, field: ClipboardFieldState,
        operation: ClipboardOperation, onCopied: () -> Unit = {},
    ) {
        val token = UUID.randomUUID().toString()
        data.description.extras = PersistableBundle(data.description.extras ?: PersistableBundle()).apply {
            putString(INTERNAL_COPY_TOKEN, token)
        }
        clipboardTask {
            // Core がトークンを認識してから OS に書く。通知も同じキューで処理する。
            clipboardCore.registerInternalCopy(token, source)
            mainHandler.post {
                if (clipboardField !== field || !clipboardAllowed(operation) || !clipboardAccess.isOsAccessAllowed()) return@post
                try {
                    lastInternalMediaCopy = data.getItemAt(0).uri?.let { token to it }
                    clipboardManager?.setPrimaryClip(data)
                    onCopied()
                } catch (_: SecurityException) {
                    lastInternalMediaCopy = null
                    notice("クリップボードにコピーできませんでした")
                }
            }
        }
    }

    /** 言語のメニューを出す。未確定文字があるあいだは出さない (空白キーの長押しで文節・カーソルを動かす)。 */
    override fun onSpaceLanguageMenu(x: Float, y: Float): Boolean {
        if (coreInput.composing) return false
        val anchor = keyboardView ?: return false
        if (nav.current != LayoutId.ROMAJI && nav.current != LayoutId.QWERTY) return false
        return languagePopup.show(
            anchor = anchor,
            touchX = x,
            touchY = y,
            selected = nav.current,
            allowEmoji = Settings(this).emojiEnabled,
            onSelectLanguage = { target ->
                coreMode(if (target == LayoutId.ROMAJI) ImeJson::japaneseModeSelected else ImeJson::alphanumericModeSelected)
            },
            onEmoji = { screens.openEmoji(SystemClock.uptimeMillis()) },
        )
    }

    override fun onSpaceLanguageMenuMove(x: Float, y: Float) {
        keyboardView?.let { languagePopup.move(it, x, y) }
    }

    override fun onSpaceLanguageMenuRelease(x: Float, y: Float) {
        keyboardView?.let { languagePopup.release(it, x, y) }
    }

    override fun onSpaceLanguageMenuCancel() {
        languagePopup.dismiss()
    }

    /**
     * 変換中は、空白キーの長押しで動かすと、選んでいる文節の区切りを伸び縮みさせる（Core に Shift + ← → を送る）。
     * 変換していなければ、動かし始めたところで変換を始め、先頭の文節を選ぶ。文節を先頭から決めて、候補のタップでその文節までを確定していく。
     */
    override fun onCursorModeStart(): Boolean {
        cursorPosition = null
        return true
    }

    override fun onCursorMove(steps: Int) {
        if (coreInput.composing) {
            // 変換していなければ、まず → で変換を始めて先頭の文節を選ぶ (Core の EnterClauseSelection。スペースを押さなくてよい)。
            // 英字だけの入力などで変換に入らなければ、これまでどおり読みの中を動く。
            if (coreInput.view?.converting != true) coreVirtualKey(ImeJson.VK_RIGHT)
            val resize = coreInput.view?.converting == true
            repeat(abs(steps)) { coreVirtualKey(if (steps < 0) ImeJson.VK_LEFT else ImeJson.VK_RIGHT, shift = resize) }
            return
        }
        // 最初の1回は、入力欄が知らせてきた位置から。範囲を選んであれば、動かす向きの端から。
        val from = cursorPosition ?: if (selStart < 0 || selEnd < 0) null else if (steps < 0) minOf(selStart, selEnd) else maxOf(selStart, selEnd)
        cursorPosition = bridge.moveCursor(steps, from)
    }

    private fun commitComposing() {
        commitCore()
    }

    /** 未確定文字を作らずに、そのまま入力する。 */
    private fun insert(text: String) {
        currentInputConnection?.commitText(text, 1)
    }

    private fun setShift(value: ShiftState) {
        if (shift == value) return
        shift = value
        keyboardView?.shift = value
    }

    /** いまの配列を出す。絵文字の画面が開いていれば閉じる。 */
    private fun showLayout() {
        nav.closeEmoji()
        closeEmojiPanel()
        renderKeys()
    }

    /** キーボードの配列を、いまのページと Core の言語モードに合わせる（絵文字の画面はそのまま）。 */
    private fun renderKeys() {
        val view = keyboardView ?: return
        view.hapticEnabled = Settings(this).hapticEnabled
        val baseLayout = Layouts.of(nav.current)
        val layout = if (Settings(this).emojiEnabled) baseLayout else
            noEmojiLayouts.getOrPut(nav.current) { baseLayout.withoutEmoji() }
        if (view.layout !== layout) view.layout = layout
        if (view.shift != shift) view.shift = shift
        val kind = enterKind(imeOptions)
        if (view.enterKind != kind) view.enterKind = kind
        if (view.backTarget != nav.letters) view.backTarget = nav.letters
    }

    companion object {
        private const val INTERNAL_COPY_TOKEN = "app.meltype.clipboard.INTERNAL_COPY_TOKEN"
        @Volatile internal var activeForSmokeTest: WeakReference<KeyboardService>? = null
        private const val TAG = "KeyboardService"

        // The native Core keeps the first callbacks for the whole process (meltype_android_init), so they must not
        // hold a KeyboardService: Mozc is opened once per process, and results go to the service shown now.
        private var mozc: Lazy<MozcBackend?>? = null
        private var callbacks: CoreMozcCallbacks? = null

        /** The service whose keyboard shows the Core's conversion results. */
        @Volatile private var active: WeakReference<KeyboardService>? = null

        private fun mozc(context: Context): Lazy<MozcBackend?> =
            mozc ?: lazy { openMozc(context.applicationContext) }.also { mozc = it }

        private fun coreCallbacks(context: Context): CoreMozcCallbacks =
            callbacks ?: CoreMozcCallbacks(mozc(context)) {
                active?.get()?.let { service -> service.mainHandler.post(service::coreConversionFinished) }
            }.also { callbacks = it }

        /**
         * Mozc を開く。開けなければ null（変換できないまま、かなの入力だけで動き続ける）。
         * [worker] か Core の変換のスレッドで 1 回だけ呼ばれる。
         */
        private fun openMozc(context: Context): MozcBackend? = try {
            val start = System.nanoTime()
            MozcEngine.open(context)?.let { engine ->
                MozcConverter(engine).also { PerfLog.event("mozc-open", (System.nanoTime() - start) / 1000) }
            }
        } catch (t: Throwable) {
            // Avoid logging text from the user's input.
            Log.w(TAG, "mozc: ${t.javaClass.simpleName}")
            null
        }
    }
}
