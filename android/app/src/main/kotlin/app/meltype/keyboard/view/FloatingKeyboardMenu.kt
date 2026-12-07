// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard.view

import android.content.Context
import android.content.res.Configuration
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Path
import android.graphics.RectF
import android.graphics.Typeface
import android.graphics.drawable.ColorDrawable
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.StateListDrawable
import android.os.SystemClock
import android.util.TypedValue
import android.view.Gravity
import android.view.MotionEvent
import android.view.View
import android.widget.LinearLayout
import android.widget.PopupWindow
import android.widget.ScrollView
import android.widget.TextView

/** フローティングメニューから呼び出す操作。 */
internal enum class FloatingMenuAction {
    TOGGLE_MODE,
    SHOW_SOFT_KEYBOARD,
    SHOW_SYMBOLS,
    SHOW_EMOJI,
    OPEN_SETTINGS,
}

/** フローティングメニューの 1 行分の定義（テスト可能な純粋データ）。 */
internal data class FloatingMenuItem(
    val action: FloatingMenuAction,
    val label: String,
    val badge: String? = null,
)

/** 現在の言語モードと絵文字設定に応じたフローティングメニュー項目を返す。 */
internal fun floatingMenuItems(japanese: Boolean, emojiEnabled: Boolean): List<FloatingMenuItem> = buildList {
    add(
        FloatingMenuItem(
            action = FloatingMenuAction.TOGGLE_MODE,
            label = if (japanese) "英数に切り替え" else "日本語に切り替え",
            badge = if (japanese) "日本語" else "英数",
        ),
    )
    add(FloatingMenuItem(action = FloatingMenuAction.SHOW_SOFT_KEYBOARD, label = "画面キーボードを表示"))
    add(FloatingMenuItem(action = FloatingMenuAction.SHOW_SYMBOLS, label = "記号キーボードを表示"))
    if (emojiEnabled) {
        add(FloatingMenuItem(action = FloatingMenuAction.SHOW_EMOJI, label = "絵文字キーボードを表示"))
    }
    add(FloatingMenuItem(action = FloatingMenuAction.OPEN_SETTINGS, label = "設定"))
}

/** フローティングメニューの表示座標・高さ上限・吹き出しの先端 X 座標（メニューローカル座標）。 */
internal data class FloatingMenuPlacement(
    val left: Int,
    val top: Int,
    val height: Int,
    val tipX: Float,
)

/**
 * アンカー（フローティングボタン）の直上にメニューを配置する位置と高さを計算する。
 * 画面幅・高さからはみ出さないようにクランプし、吹き出し先端はボタン中央に合わせる。
 */
internal fun floatingMenuPlacement(
    anchorLeft: Int,
    anchorTop: Int,
    anchorWidth: Int,
    menuWidth: Int,
    menuHeight: Int,
    screenWidth: Int,
    screenHeight: Int,
    marginPx: Int,
    gapPx: Int,
    tipEdgeInsetPx: Float,
): FloatingMenuPlacement {
    val anchorCenterX = anchorLeft + anchorWidth / 2f
    val maxLeft = (screenWidth - menuWidth - marginPx).coerceAtLeast(marginPx)
    val left = anchorLeft.coerceIn(marginPx, maxLeft)
    val maxHeight = (screenHeight - marginPx * 2).coerceAtLeast(1)
    val clampedHeight = menuHeight.coerceAtMost(maxHeight)
    val maxTop = (screenHeight - clampedHeight - marginPx).coerceAtLeast(marginPx)
    val top = (anchorTop - clampedHeight - gapPx).coerceIn(marginPx, maxTop)
    val maxTip = (menuWidth - tipEdgeInsetPx).coerceAtLeast(tipEdgeInsetPx)
    val tipX = (anchorCenterX - left).coerceIn(tipEdgeInsetPx, maxTip)
    return FloatingMenuPlacement(left = left, top = top, height = clampedHeight, tipX = tipX)
}

/** スクリーン座標 ([x], [y]) がアンカー矩形内にあるか。 */
internal fun isPointInsideAnchor(
    x: Float,
    y: Float,
    anchorLeft: Int,
    anchorTop: Int,
    anchorWidth: Int,
    anchorHeight: Int,
): Boolean =
    x >= anchorLeft && x <= anchorLeft + anchorWidth && y >= anchorTop && y <= anchorTop + anchorHeight

/**
 * 物理キーボード入力時に画面左下へ出す丸いフローティングボタン（あ / A）。
 * Material 3 の最小タッチ領域（48dp x 48dp）を満たし、タップで [FloatingMenuPopup] を開閉する。
 */
internal class FloatingModeButton(context: Context) : TextView(context) {
    private val density = resources.displayMetrics.density
    private var palette = Palette.of(context)

    var japanese: Boolean = true
        set(value) {
            if (field == value) return
            field = value
            updateLabel()
        }

    var menuOpen: Boolean = false
        set(value) {
            if (field == value) return
            field = value
            updateAppearance()
        }

    init {
        val size = (48f * density).toInt()
        minimumWidth = size
        minimumHeight = size
        gravity = Gravity.CENTER
        setTextSize(TypedValue.COMPLEX_UNIT_SP, 18f)
        typeface = Typeface.DEFAULT_BOLD
        includeFontPadding = false
        isClickable = true
        isFocusable = false
        elevation = 6f * density
        updateLabel()
        updateAppearance()
    }

    override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
        val size = (48f * density).toInt()
        setMeasuredDimension(size, size)
    }

    internal fun applyPalette(next: Palette) {
        if (palette != next) {
            palette = next
            updateAppearance()
        }
    }

    override fun onConfigurationChanged(newConfig: Configuration) {
        super.onConfigurationChanged(newConfig)
        applyPalette(Palette.of(newConfig))
    }

    override fun onAttachedToWindow() {
        super.onAttachedToWindow()
        applyPalette(Palette.of(context))
    }

    private fun updateLabel() {
        text = if (japanese) "あ" else "A"
        contentDescription = if (japanese) "Meltype メニュー（日本語）" else "Meltype メニュー（英数）"
    }

    private fun updateAppearance() {
        val stroke = (1f * density).toInt().coerceAtLeast(1)
        val outline = if (menuOpen) palette.pill else palette.outline
        val normalBg = GradientDrawable().apply {
            shape = GradientDrawable.OVAL
            setColor(if (menuOpen) palette.pill else palette.key)
            setStroke(stroke, outline)
        }
        val pressedBg = GradientDrawable().apply {
            shape = GradientDrawable.OVAL
            setColor(if (menuOpen) palette.pillPressed else palette.keyPressed)
            setStroke(stroke, outline)
        }
        background = StateListDrawable().apply {
            addState(intArrayOf(android.R.attr.state_pressed), pressedBg)
            addState(IntArray(0), normalBg)
        }
        setTextColor(if (menuOpen) palette.onPill else palette.text)
    }
}

/**
 * フローティングボタンをタップしたときにボタンの直上へ表示する操作メニュー。
 * フォーカスを奪わない (`isFocusable = false`) ため、編集中アプリの入力状態を維持したまま操作できる。
 */
internal class FloatingMenuPopup(private val context: Context) {
    private var showing: PopupWindow? = null
    private var suppressNextToggle = false
    private var suppressedAtMs = 0L
    private var onVisibilityChanged: ((Boolean) -> Unit)? = null

    private val density get() = context.resources.displayMetrics.density
    private val menuWidth get() = (252f * density).toInt()
    private val pad get() = (8f * density).toInt()
    private val rowHeight get() = (48f * density).toInt()
    private val tailHeight get() = (8f * density).toInt()

    val isShowing: Boolean
        get() = showing?.isShowing == true

    fun dismiss() {
        val popup = showing ?: return
        showing = null
        popup.dismiss()
    }

    /**
     * メニューを開閉する。
     * メニュー表示中にアンカーボタン自体をタップすると、ACTION_OUTSIDE で先に閉じた直後にボタンの onClick が届く。
     * setTouchInterceptor でアンカー上の ACTION_OUTSIDE を検知し、同一ジェスチャー内なら再オープンを抑止する。
     * (指をずらして click が起きなかった場合も、一定時間後に失効させて次のタップを無視しない。)
     */
    fun toggle(
        anchor: View,
        japanese: Boolean,
        emojiEnabled: Boolean,
        onAction: (FloatingMenuAction) -> Unit,
        onVisibilityChanged: (Boolean) -> Unit,
    ) {
        if (isShowing) {
            dismiss()
            return
        }
        val shouldSuppress = suppressNextToggle &&
            SystemClock.uptimeMillis() - suppressedAtMs <= SUPPRESS_WINDOW_MS
        suppressNextToggle = false
        if (shouldSuppress) return
        show(anchor, japanese, emojiEnabled, onAction, onVisibilityChanged)
    }

    fun show(
        anchor: View,
        japanese: Boolean,
        emojiEnabled: Boolean,
        onAction: (FloatingMenuAction) -> Unit,
        onVisibilityChanged: (Boolean) -> Unit,
    ): Boolean {
        if (!anchor.isAttachedToWindow) return false
        dismiss()
        suppressNextToggle = false
        this.onVisibilityChanged = onVisibilityChanged

        val items = floatingMenuItems(japanese, emojiEnabled)
        val palette = Palette.of(context)
        val stroke = (1f * density).toInt().coerceAtLeast(1)
        val outlineColor = palette.outline

        val rowsColumn = LinearLayout(context).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(pad, pad, pad, pad)
        }
        items.forEach { item ->
            rowsColumn.addView(buildRow(item, palette, onAction), LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                rowHeight,
            ))
        }

        val desiredBodyHeight = items.size * rowHeight + pad * 2
        val desiredTotalHeight = desiredBodyHeight + tailHeight
        val anchorPos = IntArray(2)
        anchor.getLocationOnScreen(anchorPos)
        val metrics = context.resources.displayMetrics
        val placement = floatingMenuPlacement(
            anchorLeft = anchorPos[0],
            anchorTop = anchorPos[1],
            anchorWidth = anchor.width,
            menuWidth = menuWidth,
            menuHeight = desiredTotalHeight,
            screenWidth = metrics.widthPixels,
            screenHeight = metrics.heightPixels,
            marginPx = (12f * density).toInt(),
            gapPx = (6f * density).toInt(),
            tipEdgeInsetPx = 18f * density,
        )

        val bodyHeight = (placement.height - tailHeight).coerceAtLeast(rowHeight)
        val cardContent: View = if (bodyHeight < desiredBodyHeight) {
            ScrollView(context).apply {
                isVerticalScrollBarEnabled = false
                addView(rowsColumn, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT))
            }
        } else {
            rowsColumn
        }
        val card = LinearLayout(context).apply {
            orientation = LinearLayout.VERTICAL
            background = GradientDrawable().apply {
                setColor(palette.key)
                cornerRadius = 18f * density
                setStroke(stroke, outlineColor)
            }
            clipToOutline = true
            addView(cardContent, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.MATCH_PARENT))
        }

        val tail = object : View(context) {
            private val fillPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = palette.key }
            private val triangle = Path().apply {
                moveTo(placement.tipX - 9f * density, 0f)
                lineTo(placement.tipX + 9f * density, 0f)
                lineTo(placement.tipX, tailHeight.toFloat())
                close()
            }

            override fun onDraw(canvas: Canvas) {
                super.onDraw(canvas)
                canvas.drawPath(triangle, fillPaint)
            }
        }

        val balloon = LinearLayout(context).apply {
            orientation = LinearLayout.VERTICAL
            addView(card, LinearLayout.LayoutParams(menuWidth, bodyHeight))
            addView(tail, LinearLayout.LayoutParams(menuWidth, tailHeight))
        }

        val popup = PopupWindow(balloon, menuWidth, bodyHeight + tailHeight, false).apply {
            setBackgroundDrawable(ColorDrawable(Color.TRANSPARENT))
            elevation = 12f * density
            isTouchable = true
            isOutsideTouchable = true
            setTouchInterceptor { _, event ->
                if (event.action == MotionEvent.ACTION_OUTSIDE) {
                    val pos = IntArray(2)
                    anchor.getLocationOnScreen(pos)
                    suppressNextToggle = isPointInsideAnchor(
                        x = event.rawX,
                        y = event.rawY,
                        anchorLeft = pos[0],
                        anchorTop = pos[1],
                        anchorWidth = anchor.width,
                        anchorHeight = anchor.height,
                    )
                    if (suppressNextToggle) suppressedAtMs = SystemClock.uptimeMillis()
                }
                false
            }
        }
        showing = popup
        popup.setOnDismissListener {
            if (showing === popup) showing = null
            this.onVisibilityChanged?.invoke(false)
            this.onVisibilityChanged = null
        }
        // IME ウィンドウの原点は画面の原点と異なるため、ボタンを基準に表示する。
        popup.showAsDropDown(
            anchor,
            placement.left - anchorPos[0],
            placement.top - anchorPos[1] - anchor.height,
            Gravity.LEFT,
        )
        onVisibilityChanged(true)
        return true
    }

    private fun buildRow(
        item: FloatingMenuItem,
        palette: Palette,
        onAction: (FloatingMenuAction) -> Unit,
    ): View {
        val normalBg = GradientDrawable().apply {
            setColor(Color.TRANSPARENT)
            cornerRadius = 12f * density
        }
        val pressedBg = GradientDrawable().apply {
            setColor(palette.keyPressed)
            cornerRadius = 12f * density
        }
        val rowBg = StateListDrawable().apply {
            addState(intArrayOf(android.R.attr.state_pressed), pressedBg)
            addState(IntArray(0), normalBg)
        }

        val hPad = (12f * density).toInt()
        val iconSize = (20f * density).toInt()
        val iconGap = (12f * density).toInt()

        return LinearLayout(context).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            setPadding(hPad, 0, hPad, 0)
            background = rowBg
            isClickable = true
            isFocusable = false
            contentDescription = if (item.badge != null) "${item.label}（現在: ${item.badge}）" else item.label

            addView(
                MenuIconView(context, item.action, palette.text),
                LinearLayout.LayoutParams(iconSize, iconSize).apply { marginEnd = iconGap },
            )
            addView(
                TextView(context).apply {
                    text = item.label
                    setTextSize(TypedValue.COMPLEX_UNIT_SP, 15f)
                    setTextColor(palette.text)
                    isSingleLine = true
                },
                LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f),
            )
            if (item.badge != null) {
                addView(
                    TextView(context).apply {
                        text = item.badge
                        setTextSize(TypedValue.COMPLEX_UNIT_SP, 12f)
                        typeface = Typeface.DEFAULT_BOLD
                        setTextColor(palette.pill)
                        setPadding((8f * density).toInt(), (3f * density).toInt(), (8f * density).toInt(), (3f * density).toInt())
                        background = GradientDrawable().apply {
                            setColor(palette.selectionTint)
                            cornerRadius = 8f * density
                        }
                    },
                    LinearLayout.LayoutParams(
                        LinearLayout.LayoutParams.WRAP_CONTENT,
                        LinearLayout.LayoutParams.WRAP_CONTENT,
                    ).apply { marginStart = (8f * density).toInt() },
                )
            }

            setOnClickListener {
                dismiss()
                onAction(item.action)
            }
        }
    }

    /** メニュー各行のシンプルなベクターアイコン（外部アイコン資産を増やさずに描く）。 */
    private class MenuIconView(
        context: Context,
        private val action: FloatingMenuAction,
        color: Int,
    ) : View(context) {
        private val density = resources.displayMetrics.density
        private val strokePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            this.color = color
            style = Paint.Style.STROKE
            strokeWidth = (1.6f * density).coerceAtLeast(1.5f)
            strokeCap = Paint.Cap.ROUND
            strokeJoin = Paint.Join.ROUND
        }
        private val fillPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            this.color = color
            style = Paint.Style.FILL
        }
        private val textPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            this.color = color
            textAlign = Paint.Align.CENTER
            typeface = Typeface.DEFAULT_BOLD
        }
        private val rect = RectF()
        private val path = Path()

        override fun onDraw(canvas: Canvas) {
            super.onDraw(canvas)
            val w = width.toFloat()
            val h = height.toFloat()
            if (w <= 0f || h <= 0f) return
            val cx = w / 2f
            val cy = h / 2f
            val s = minOf(w, h) * 0.42f

            when (action) {
                FloatingMenuAction.TOGGLE_MODE -> {
                    textPaint.textSize = minOf(w, h) * 0.62f
                    val baseline = cy - (textPaint.descent() + textPaint.ascent()) / 2f
                    canvas.drawText("あ", cx, baseline, textPaint)
                }
                FloatingMenuAction.SHOW_SOFT_KEYBOARD -> {
                    rect.set(cx - s, cy - s * 0.68f, cx + s, cy + s * 0.68f)
                    canvas.drawRoundRect(rect, s * 0.22f, s * 0.22f, strokePaint)
                    val dotR = s * 0.10f
                    val topY = cy - s * 0.24f
                    val midY = cy + s * 0.06f
                    for (col in -2..2) {
                        canvas.drawCircle(cx + col * s * 0.34f, topY, dotR, fillPaint)
                    }
                    for (col in -1..1) {
                        canvas.drawCircle(cx + col * s * 0.34f, midY, dotR, fillPaint)
                    }
                    canvas.drawLine(cx - s * 0.45f, cy + s * 0.38f, cx + s * 0.45f, cy + s * 0.38f, strokePaint)
                }
                FloatingMenuAction.SHOW_SYMBOLS -> {
                    textPaint.textSize = minOf(w, h) * 0.56f
                    val baseline = cy - (textPaint.descent() + textPaint.ascent()) / 2f
                    canvas.drawText("#%", cx, baseline, textPaint)
                }
                FloatingMenuAction.SHOW_EMOJI -> {
                    path.rewind()
                    val fillPath = Path()
                    KeyIcons.build(KeyIcon.EMOJI, cx, cy, s * 0.95f, path, fillPath)
                    canvas.drawPath(path, strokePaint)
                    canvas.drawPath(fillPath, fillPaint)
                }
                FloatingMenuAction.OPEN_SETTINGS -> {
                    // 歯車（外円 + 8 方向の歯 + 内円）
                    val outer = s * 0.64f
                    val inner = s * 0.30f
                    canvas.drawCircle(cx, cy, outer, strokePaint)
                    canvas.drawCircle(cx, cy, inner, strokePaint)
                    for (i in 0 until 8) {
                        val angle = i * (Math.PI / 4.0)
                        val cos = kotlin.math.cos(angle).toFloat()
                        val sin = kotlin.math.sin(angle).toFloat()
                        canvas.drawLine(
                            cx + cos * outer,
                            cy + sin * outer,
                            cx + cos * (s * 0.96f),
                            cy + sin * (s * 0.96f),
                            strokePaint,
                        )
                    }
                }
            }
        }
    }

    companion object {
        private const val SUPPRESS_WINDOW_MS = 600L
    }
}
