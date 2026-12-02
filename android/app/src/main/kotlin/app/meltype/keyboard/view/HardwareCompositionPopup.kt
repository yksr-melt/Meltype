// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard.view

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Typeface
import android.graphics.drawable.ColorDrawable
import android.graphics.drawable.GradientDrawable
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.text.TextUtils
import android.util.TypedValue
import android.view.Gravity
import android.view.View
import android.view.WindowManager
import android.widget.LinearLayout
import android.widget.PopupWindow
import android.widget.ScrollView
import android.widget.TextView
import app.meltype.keyboard.core.ImeCandidates
import app.meltype.keyboard.core.ImeView
import app.meltype.keyboard.input.AnchorRect
import app.meltype.keyboard.input.CANDIDATES_PER_PAGE
import app.meltype.keyboard.input.ColorSwatchRgba
import app.meltype.keyboard.input.computeCandidatePage
import app.meltype.keyboard.input.computeCompositionPopupPlacement
import kotlin.math.abs

/**
 * 物理キーボード使用時に、入力中テキストの直下（または直上）へローマ字補助行と変換候補を表示するポップアップ。
 *
 * デスクトップ版 (Windows TSF CandidateWindow / macOS CompositionPanel) に揃え、
 * - 上段: 打ったローマ字・訂正提案・文脈ヒント ([ImeView.guideText])
 * - 中段: 9 件ページ単位の縦並び候補一覧（番号・色見本・注釈・選択ハイライト）
 * - 下段: ページ番号 (`3 / 27`) と遅延表示の候補意味 ([ImeCandidates.selectedMeaning])
 * を非フォーカス (`isFocusable = false`) の IME sub-window として描画する。
 */
internal class HardwareCompositionPopup(
    private val context: Context,
    private val onPick: (nativeIndex: Int) -> Unit,
) {
    private val mainHandler = Handler(Looper.getMainLooper())
    private var popup: PopupWindow? = null
    private var cardRoot: LinearLayout? = null
    private var guideLabel: TextView? = null
    private var headerDivider: View? = null
    private var candidateScroll: ScrollView? = null
    private var candidateColumn: LinearLayout? = null
    private var footerDivider: View? = null
    private var footerLabel: TextView? = null
    private var meaningLabel: TextView? = null

    private var lastAnchorView: View? = null
    private var lastView: ImeView? = null
    private var lastAnchorRect: AnchorRect? = null
    private var lastSafeRect: AnchorRect? = null

    private var lockedAbove: Boolean? = null
    private var lockedAnchorTop: Float? = null

    private data class MeaningRequest(
        val clause: Int,
        val index: Int,
        val candidate: String,
        val meaning: String,
        val delayMs: Int,
    )

    private var meaningRequest: MeaningRequest? = null
    private var visibleMeaning: String? = null
    private var meaningRunnable: Runnable? = null

    private val density get() = context.resources.displayMetrics.density

    val isShowing: Boolean
        get() = popup?.isShowing == true

    /** 別の入力欄や構成変化時に、上下側の固定ヒステリシスをリセットする。 */
    fun resetPlacementMemory() {
        lockedAbove = null
        lockedAnchorTop = null
    }

    fun dismiss() {
        cancelMeaningTimer()
        meaningRequest = null
        visibleMeaning = null
        lastView = null
        resetPlacementMemory()
        val p = popup
        popup = null
        if (p != null && p.isShowing) {
            try {
                p.dismiss()
            } catch (_: IllegalArgumentException) {
                // IME ウィンドウ破棄直後はすでに WindowManager から外れていることがある。
            }
        }
    }

    /**
     * [view] の内容でポップアップを表示または更新する。
     * [anchorView] が未アタッチの場合は BadTokenException を避けて何もしない。
     */
    fun showOrUpdate(
        anchorView: View,
        view: ImeView,
        anchorRect: AnchorRect,
        safeRect: AnchorRect,
    ) {
        if (!view.hasPopupContent()) {
            dismiss()
            return
        }
        if (!anchorView.isAttachedToWindow) return

        val contentChanged = view != lastView
        lastAnchorView = anchorView
        lastView = view
        lastAnchorRect = anchorRect
        lastSafeRect = safeRect
        if (contentChanged) {
            updateMeaningTimer(view)
            renderAndPlace(anchorView, view, anchorRect, safeRect)
        } else {
            placeWindow(anchorView, view, anchorRect, safeRect)
        }
    }

    private fun updateMeaningTimer(view: ImeView) {
        val list = view.candidates
        val next = if (list != null && list.selected in list.items.indices && !list.selectedMeaning.isNullOrEmpty()) {
            MeaningRequest(
                clause = view.selectedClause,
                index = list.selected,
                candidate = list.items[list.selected],
                meaning = list.selectedMeaning,
                delayMs = list.meaningDelayMs,
            )
        } else {
            null
        }
        if (next == meaningRequest) return
        cancelMeaningTimer()
        meaningRequest = next
        visibleMeaning = null
        if (next == null) return
        if (next.delayMs <= 0) {
            visibleMeaning = next.meaning
            return
        }
        val runnable = Runnable {
            meaningRunnable = null
            if (meaningRequest != next) return@Runnable
            visibleMeaning = next.meaning
            val av = lastAnchorView
            val v = lastView
            val ar = lastAnchorRect
            val sr = lastSafeRect
            if (av != null && v != null && ar != null && sr != null && av.isAttachedToWindow) {
                renderAndPlace(av, v, ar, sr)
            }
        }
        meaningRunnable = runnable
        mainHandler.postDelayed(runnable, next.delayMs.toLong())
    }

    private fun cancelMeaningTimer() {
        meaningRunnable?.let(mainHandler::removeCallbacks)
        meaningRunnable = null
    }

    private fun ensureViews() {
        if (cardRoot != null) return
        val palette = Palette.of(context)
        val stroke = (1f * density).toInt().coerceAtLeast(1)
        val outline = (palette.subText and 0x00FFFFFF) or 0x33000000
        val dividerColor = (palette.subText and 0x00FFFFFF) or 0x24000000

        val guide = TextView(context).apply {
            setTextSize(TypedValue.COMPLEX_UNIT_SP, 12.5f)
            setTextColor(palette.subText)
            isSingleLine = true
            ellipsize = TextUtils.TruncateAt.END
            setPadding((12f * density).toInt(), (6f * density).toInt(), (12f * density).toInt(), (6f * density).toInt())
            isFocusable = false
            isFocusableInTouchMode = false
        }

        val hDiv = View(context).apply {
            setBackgroundColor(dividerColor)
            isFocusable = false
        }

        val column = LinearLayout(context).apply {
            orientation = LinearLayout.VERTICAL
            val pad = (4f * density).toInt()
            setPadding(pad, pad, pad, pad)
            isFocusable = false
            isFocusableInTouchMode = false
        }

        val scroll = ScrollView(context).apply {
            isVerticalScrollBarEnabled = true
            overScrollMode = View.OVER_SCROLL_NEVER
            isFocusable = false
            isFocusableInTouchMode = false
            addView(column, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT))
        }

        val fDiv = View(context).apply {
            setBackgroundColor(dividerColor)
            isFocusable = false
        }

        val footer = TextView(context).apply {
            setTextSize(TypedValue.COMPLEX_UNIT_SP, 11.5f)
            setTextColor(palette.subText)
            gravity = Gravity.END or Gravity.CENTER_VERTICAL
            setPadding((12f * density).toInt(), (4f * density).toInt(), (12f * density).toInt(), (5f * density).toInt())
            isSingleLine = true
            isFocusable = false
            isFocusableInTouchMode = false
        }

        val meaning = TextView(context).apply {
            setTextSize(TypedValue.COMPLEX_UNIT_SP, 12.5f)
            setTextColor(palette.subText)
            setPadding((12f * density).toInt(), (4f * density).toInt(), (12f * density).toInt(), (8f * density).toInt())
            maxLines = 3
            ellipsize = TextUtils.TruncateAt.END
            isFocusable = false
            isFocusableInTouchMode = false
        }

        val root = LinearLayout(context).apply {
            orientation = LinearLayout.VERTICAL
            background = GradientDrawable().apply {
                setColor(palette.key)
                cornerRadius = 12f * density
                setStroke(stroke, outline)
            }
            clipToOutline = true
            isFocusable = false
            isFocusableInTouchMode = false
            addView(guide, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT))
            addView(hDiv, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, stroke))
            addView(scroll, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, 0, 1f))
            addView(fDiv, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, stroke))
            addView(footer, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT))
            addView(meaning, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT))
        }

        guideLabel = guide
        headerDivider = hDiv
        candidateColumn = column
        candidateScroll = scroll
        footerDivider = fDiv
        footerLabel = footer
        meaningLabel = meaning
        cardRoot = root
    }

    private fun renderAndPlace(
        anchorView: View,
        view: ImeView,
        anchorRect: AnchorRect,
        safeRect: AnchorRect,
    ) {
        ensureViews()
        val palette = Palette.of(context)
        val stroke = (1f * density).toInt().coerceAtLeast(1)
        val outline = (palette.subText and 0x00FFFFFF) or 0x33000000
        val dividerColor = (palette.subText and 0x00FFFFFF) or 0x24000000
        cardRoot?.background = GradientDrawable().apply {
            setColor(palette.key)
            cornerRadius = 12f * density
            setStroke(stroke, outline)
        }
        headerDivider?.setBackgroundColor(dividerColor)
        footerDivider?.setBackgroundColor(dividerColor)

        val guide = view.guideText()
        val list = view.candidates
        val hasCandidates = list != null && list.items.isNotEmpty()

        guideLabel?.apply {
            text = guide
            setTextColor(palette.subText)
            visibility = if (guide.isNotEmpty()) View.VISIBLE else View.GONE
        }
        headerDivider?.visibility = if (guide.isNotEmpty() && hasCandidates) View.VISIBLE else View.GONE

        val column = candidateColumn ?: return
        column.removeAllViews()
        var selectedRowView: View? = null

        if (list != null && list.items.isNotEmpty()) {
            val page = computeCandidatePage(list.items.size, list.selected, view.converting)
            for (offset in 0 until page.size) {
                val nativeIndex = page.startIndex + offset
                val selected = nativeIndex == list.selected
                val number = if (list.numbered) offset + 1 else null
                val note = list.notes.getOrNull(nativeIndex)?.takeIf { it.isNotBlank() }
                val swatch = ColorSwatchRgba.decode(list.colors.getOrNull(nativeIndex))
                val row = buildCandidateRow(
                    nativeIndex = nativeIndex,
                    label = list.items[nativeIndex],
                    number = number,
                    note = note,
                    swatch = swatch,
                    selected = selected,
                    palette = palette,
                )
                if (selected) selectedRowView = row
                column.addView(
                    row,
                    LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT),
                )
            }
            candidateScroll?.visibility = View.VISIBLE
        } else {
            candidateScroll?.visibility = View.GONE
        }

        val showFooter = list != null && view.converting &&
            list.items.size > CANDIDATES_PER_PAGE && list.selected in list.items.indices
        footerLabel?.apply {
            if (showFooter) {
                text = "${list!!.selected + 1} / ${list.items.size}"
                setTextColor(palette.subText)
                visibility = View.VISIBLE
            } else {
                visibility = View.GONE
            }
        }

        val meaning = visibleMeaning?.takeIf { it.isNotEmpty() }
        meaningLabel?.apply {
            if (meaning != null) {
                text = meaning
                setTextColor(palette.subText)
                visibility = View.VISIBLE
            } else {
                visibility = View.GONE
            }
        }
        footerDivider?.visibility = if (hasCandidates && (showFooter || meaning != null)) View.VISIBLE else View.GONE

        placeWindow(anchorView, view, anchorRect, safeRect)

        val scroll = candidateScroll
        if (scroll != null && selectedRowView != null) {
            val target = selectedRowView
            scroll.post {
                val top = target.top
                val bottom = target.bottom
                if (top < scroll.scrollY) {
                    scroll.scrollTo(0, top)
                } else if (bottom > scroll.scrollY + scroll.height) {
                    scroll.scrollTo(0, (bottom - scroll.height).coerceAtLeast(0))
                }
            }
        }
    }

    private fun placeWindow(
        anchorView: View,
        view: ImeView,
        anchorRect: AnchorRect,
        safeRect: AnchorRect,
    ) {
        val root = cardRoot ?: return
        val hasCandidates = view.candidates?.items?.isNotEmpty() == true
        val marginPx = (8f * density).toInt()
        val gapPx = (8f * density).toInt()
        val maxScreenWidth = (safeRect.width.toInt() - marginPx * 2).coerceAtLeast((120f * density).toInt())
        val maxPopupWidth = minOf((320f * density).toInt(), maxScreenWidth)
        val minPopupWidth = if (hasCandidates) (168f * density).toInt().coerceAtMost(maxPopupWidth) else (56f * density).toInt()

        // 候補行の weight=1f や前回表示幅に引きずられず、デスクトップ版 (Windows/macOS) と同じく
        // テキストと注釈の自然な幅からポップアップ幅を算出する。
        val naturalWidth = computeNaturalWidth(view)
        val desiredWidth = naturalWidth.coerceIn(minPopupWidth, maxPopupWidth)

        // コンテンツの自然な縦サイズを測る（スクロール領域は一時的に WRAP_CONTENT で測る）。
        val scroll = candidateScroll
        val origLp = scroll?.layoutParams as? LinearLayout.LayoutParams
        if (origLp != null) {
            origLp.height = LinearLayout.LayoutParams.WRAP_CONTENT
            origLp.weight = 0f
            scroll.layoutParams = origLp
        }

        root.measure(
            View.MeasureSpec.makeMeasureSpec(desiredWidth, View.MeasureSpec.EXACTLY),
            View.MeasureSpec.makeMeasureSpec(0, View.MeasureSpec.UNSPECIFIED),
        )
        val desiredHeight = root.measuredHeight.coerceAtLeast((28f * density).toInt())

        // 別の行へ大きく移動したら上下固定を解除する。
        val prevTop = lockedAnchorTop
        if (prevTop == null || abs(anchorRect.top - prevTop) > 24f * density) {
            lockedAbove = null
        }
        lockedAnchorTop = anchorRect.top

        val placement = computeCompositionPopupPlacement(
            anchor = anchorRect,
            popupWidth = desiredWidth,
            popupHeight = desiredHeight,
            safeRect = safeRect,
            gapPx = gapPx,
            marginPx = marginPx,
            referenceBelowHeightPx = (220f * density).toInt(),
            minimumSideHeightPx = (96f * density).toInt(),
            lockedAbove = lockedAbove,
        )
        lockedAbove = placement.above

        // 高さが画面余白でクランプされたとき、候補一覧部分だけを縦スクロールさせる。
        if (origLp != null) {
            if (placement.height < desiredHeight && scroll.visibility == View.VISIBLE) {
                origLp.height = 0
                origLp.weight = 1f
            } else {
                origLp.height = LinearLayout.LayoutParams.WRAP_CONTENT
                origLp.weight = 0f
            }
            scroll.layoutParams = origLp
        }

        val (popupX, popupY) = toPopupCoordinates(anchorView, placement.left, placement.top)
        val existing = popup
        if (existing != null && existing.isShowing) {
            existing.update(popupX, popupY, placement.width, placement.height)
            return
        }

        val created = PopupWindow(root, placement.width, placement.height, false).apply {
            setBackgroundDrawable(ColorDrawable(Color.TRANSPARENT))
            elevation = 10f * density
            isTouchable = true
            isOutsideTouchable = false
            isClippingEnabled = false
            inputMethodMode = PopupWindow.INPUT_METHOD_NOT_NEEDED
            windowLayoutType = WindowManager.LayoutParams.TYPE_APPLICATION_PANEL
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                setIsLaidOutInScreen(true)
            }
        }
        popup = created
        try {
            created.showAtLocation(anchorView, Gravity.TOP or Gravity.LEFT, popupX, popupY)
        } catch (_: WindowManager.BadTokenException) {
            popup = null
        }
    }

    /**
     * API 29 以降は setIsLaidOutInScreen(true) によりスクリーン座標をそのまま渡せる。
     * API 26〜28 では showAtLocation / update が親 IME ウィンドウ基準になるため、親ウィンドウの原点分を引く。
     */
    private fun toPopupCoordinates(anchorView: View, screenLeft: Int, screenTop: Int): Pair<Int, Int> {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            return screenLeft to screenTop
        }
        val windowLoc = IntArray(2)
        anchorView.rootView.getLocationOnScreen(windowLoc)
        return (screenLeft - windowLoc[0]) to (screenTop - windowLoc[1])
    }

    /** 現在の表示内容（補助行・ページ内候補・注釈・フッター・意味）が無理なく収まる自然な横幅 (px) を計算する。 */
    private fun computeNaturalWidth(view: ImeView): Int {
        var maxW = 0
        val guide = view.guideText()
        val gPaint = guideLabel?.paint
        if (guide.isNotEmpty() && gPaint != null) {
            val w = kotlin.math.ceil(gPaint.measureText(guide)).toInt() + (26f * density).toInt()
            maxW = maxOf(maxW, w)
        }
        val list = view.candidates
        if (list != null && list.items.isNotEmpty()) {
            val candPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
                textSize = TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_SP, 15f, resources.displayMetrics)
                typeface = Typeface.DEFAULT_BOLD
            }
            val notePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
                textSize = TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_SP, 12f, resources.displayMetrics)
            }
            val page = computeCandidatePage(list.items.size, list.selected, view.converting)
            // カード内側余白 (4dp*2) + 行左右余白 (8dp+10dp) + アクセント縦線 (3dp+7dp) + 余裕 (8dp)
            val baseOverhead = (44f * density).toInt()
            val numberOverhead = if (list.numbered) (24f * density).toInt() else 0
            for (offset in 0 until page.size) {
                val idx = page.startIndex + offset
                val labelW = kotlin.math.ceil(candPaint.measureText(list.items[idx])).toInt()
                val swatchW = if (ColorSwatchRgba.decode(list.colors.getOrNull(idx)) != null) (22f * density).toInt() else 0
                val note = list.notes.getOrNull(idx)?.takeIf { it.isNotBlank() }
                val noteW = if (note != null) (12f * density).toInt() + kotlin.math.ceil(notePaint.measureText(note)).toInt() else 0
                maxW = maxOf(maxW, baseOverhead + numberOverhead + swatchW + labelW + noteW)
            }
        }
        // 意味が遅れて表示される前に横幅を確保する。右端で幅が変わると候補窓が左へ動く。
        val meaning = meaningRequest?.meaning
        val mPaint = meaningLabel?.paint
        if (meaning != null && mPaint != null) {
            val w = kotlin.math.ceil(mPaint.measureText(meaning)).toInt() + (26f * density).toInt()
            maxW = maxOf(maxW, w)
        }
        return maxW
    }

    private val resources get() = context.resources

    private fun buildCandidateRow(
        nativeIndex: Int,
        label: String,
        number: Int?,
        note: String?,
        swatch: ColorSwatchRgba?,
        selected: Boolean,
        palette: Palette,
    ): View {
        val hPad = (8f * density).toInt()
        val vPad = (6f * density).toInt()
        val row = LinearLayout(context).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            minimumHeight = (36f * density).toInt()
            setPadding(hPad, vPad, (10f * density).toInt(), vPad)
            background = if (selected) {
                GradientDrawable().apply {
                    setColor((palette.pill and 0x00FFFFFF) or 0x1A000000)
                    cornerRadius = 8f * density
                }
            } else {
                null
            }
            isClickable = true
            isFocusable = false
            isFocusableInTouchMode = false
            contentDescription = if (number != null) "$number: $label" else label
            // 裏の変換で一覧が入れ替わると、操作中だった行がすでに外れていることがある。
            setOnClickListener { if (it.parent === candidateColumn) onPick(nativeIndex) }
        }

        // Windows 11 / Meltype 候補窓と同じ左端のアクセント縦線（選択行のみ表示）。
        val accentBar = View(context).apply {
            background = GradientDrawable().apply {
                setColor(if (selected) palette.accent else Color.TRANSPARENT)
                cornerRadius = 2f * density
            }
            isFocusable = false
        }
        row.addView(
            accentBar,
            LinearLayout.LayoutParams((3f * density).toInt().coerceAtLeast(2), (18f * density).toInt()).apply {
                marginEnd = (7f * density).toInt()
            },
        )

        if (number != null) {
            row.addView(
                TextView(context).apply {
                    text = number.toString()
                    setTextSize(TypedValue.COMPLEX_UNIT_SP, 12f)
                    setTextColor(if (selected) palette.accent else palette.subText)
                    gravity = Gravity.CENTER
                    isSingleLine = true
                    isFocusable = false
                    isFocusableInTouchMode = false
                },
                LinearLayout.LayoutParams((18f * density).toInt(), LinearLayout.LayoutParams.WRAP_CONTENT).apply {
                    marginEnd = (6f * density).toInt()
                },
            )
        }

        if (swatch != null) {
            val size = (14f * density).toInt()
            row.addView(
                ColorSwatchView(context, swatch, palette.subText),
                LinearLayout.LayoutParams(size, size).apply {
                    marginEnd = (8f * density).toInt()
                },
            )
        }

        row.addView(
            TextView(context).apply {
                text = label
                setTextSize(TypedValue.COMPLEX_UNIT_SP, 15f)
                setTextColor(palette.text)
                typeface = if (selected) Typeface.DEFAULT_BOLD else Typeface.DEFAULT
                isSingleLine = true
                ellipsize = TextUtils.TruncateAt.END
                isFocusable = false
                isFocusableInTouchMode = false
            },
            LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f),
        )

        if (note != null) {
            row.addView(
                TextView(context).apply {
                    text = note
                    setTextSize(TypedValue.COMPLEX_UNIT_SP, 12f)
                    setTextColor(palette.subText)
                    isSingleLine = true
                    isFocusable = false
                    isFocusableInTouchMode = false
                },
                LinearLayout.LayoutParams(LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT).apply {
                    marginStart = (10f * density).toInt()
                },
            )
        }

        return row
    }

    /** Core の `#rrggbbaa` 色見本（半透明は市松模様の上に描く。macOS ColorSwatchView と同一仕様）。 */
    private class ColorSwatchView(
        context: Context,
        private val rgba: ColorSwatchRgba,
        borderColor: Int,
    ) : View(context) {
        private val density = resources.displayMetrics.density
        private val fillPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            style = Paint.Style.FILL
            color = rgba.toArgb()
        }
        private val whitePaint = Paint().apply { color = Color.WHITE }
        private val grayPaint = Paint().apply { color = 0xFFCCCCCC.toInt() }
        private val borderPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            style = Paint.Style.STROKE
            strokeWidth = (1f * density).coerceAtLeast(1f)
            color = (borderColor and 0x00FFFFFF) or 0x99000000.toInt()
        }

        init {
            isFocusable = false
            isFocusableInTouchMode = false
        }

        override fun onDraw(canvas: Canvas) {
            val w = width.toFloat()
            val h = height.toFloat()
            if (w <= 0f || h <= 0f) return
            if (rgba.a < 255) {
                val mx = w / 2f
                val my = h / 2f
                canvas.drawRect(0f, 0f, mx, my, whitePaint)
                canvas.drawRect(mx, my, w, h, whitePaint)
                canvas.drawRect(mx, 0f, w, my, grayPaint)
                canvas.drawRect(0f, my, mx, h, grayPaint)
            }
            canvas.drawRect(0f, 0f, w, h, fillPaint)
            val inset = borderPaint.strokeWidth / 2f
            canvas.drawRect(inset, inset, w - inset, h - inset, borderPaint)
        }
    }
}
