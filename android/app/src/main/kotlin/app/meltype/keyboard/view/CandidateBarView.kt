// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard.view

import android.content.Context
import android.content.res.Configuration
import android.graphics.Color
import android.graphics.Typeface
import android.util.TypedValue
import android.view.Gravity
import android.widget.HorizontalScrollView
import android.widget.LinearLayout
import android.widget.TextView
import app.meltype.keyboard.clipboard.ClipboardPill
import app.meltype.keyboard.core.DisplayCandidate
import kotlin.math.roundToInt

/** 履歴ボタンの手前で変換候補を横にスクロールする。候補が空でも高さを保つ。 */
class CandidateBarView(context: Context) : HorizontalScrollView(context) {
    var onPick: ((index: Int) -> Unit)? = null
    var onClipboardPick: (() -> Unit)? = null

    private var palette = Palette.of(context)
    private val density = resources.displayMetrics.density

    private val row = LinearLayout(context).apply {
        orientation = LinearLayout.HORIZONTAL
    }
    private var shown: List<DisplayCandidate> = emptyList()
    private var shownSelected: Int? = null
    private var clipboard: ClipboardPill? = null
    private var barContentWidthPx = 0
    // 候補どうしの間隔 (px)。キー面の隙間と同じ幅にする。
    private var candidateGapPx = 0

    init {
        isFillViewport = true
        isHorizontalScrollBarEnabled = false
        overScrollMode = OVER_SCROLL_NEVER
        setBackgroundColor(Color.TRANSPARENT)
        addView(row, LayoutParams(LayoutParams.WRAP_CONTENT, LayoutParams.MATCH_PARENT))
    }

    override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
        // HorizontalScrollView は子へ UNSPECIFIED 幅を渡すため、最新クリップボードチップが
        // 履歴ボタン手前の領域へ収まるようバー側の有効幅を記録してから計測する。
        barContentWidthPx = (MeasureSpec.getSize(widthMeasureSpec) -
            paddingLeft - paddingRight - row.paddingLeft - row.paddingRight).coerceAtLeast(0)
        super.onMeasure(widthMeasureSpec, heightMeasureSpec)
    }

    /** 最近コピーしたものを、候補が無いあいだだけ出す。null なら出さない。 */
    fun showClipboard(pill: ClipboardPill?) {
        if (pill == clipboard) return
        clipboard = pill
        if (shown.isEmpty()) {
            row.removeAllViews()
            addClipboard()
            scrollTo(0, 0)
        }
    }

    private fun addClipboard() {
        val pill = clipboard ?: return
        row.gravity = Gravity.CENTER
        val button = pill.view(context, palette) { barContentWidthPx }
        // コピーや入力欄の切り替えで消えたボタンは、遅れてタップが届いても貼り付けない。
        button.setOnClickListener { if (button.parent == row) onClipboardPick?.invoke() }
        row.addView(button,
            LinearLayout.LayoutParams(LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT))
    }

    fun show(candidates: List<DisplayCandidate>, selected: Int?) {
        if (candidates == shown && selected == shownSelected) return
        if (candidates != shown) {
            row.removeAllViews()
            row.gravity = if (candidates.isEmpty()) Gravity.CENTER else Gravity.START or Gravity.CENTER_VERTICAL
            val pad = (17 * density).toInt()
            candidates.forEachIndexed { i, c ->
                val tv = TextView(context).apply {
                    text = c.text
                    contentDescription = "変換候補: " + c.text
                    setTextSize(TypedValue.COMPLEX_UNIT_SP, 20f)
                    gravity = Gravity.CENTER
                    setPadding(pad, 0, pad, 0)
                    minWidth = (64*density).toInt()
                    // TextView.minWidth constrains text, but View.minimumWidth
                    // establishes a touch target. Both are required.
                    minimumWidth = (64*density).toInt()
                    isSingleLine = true
                    includeFontPadding = true
                    typeface = Typeface.DEFAULT
                    // 背景の変換で一覧が入れ替わったら、前の一覧のタップを新しい一覧に使わない。
                    setOnClickListener { if (parent == row) onPick?.invoke(i) }
                }
                val lp = LinearLayout.LayoutParams(
                    LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.MATCH_PARENT)
                setGapMargins(lp)
                row.addView(tv, lp)
            }
            if (candidates.isEmpty()) addClipboard()
            // 並びが変わったら先頭から見せる（前の並びを横に送った位置のままだと、第一候補が隠れる）。
            scrollTo(0, 0)
        }
        shown = candidates
        shownSelected = selected
        applyCandidateStyles()
        // 太字になった候補の幅は、行のレイアウトが終わってから確定する。
        if (selected != null) requestLayout()
    }

    private fun applyCandidateStyles() {
        val selected = shownSelected
        for (i in shown.indices) {
            val tv = row.getChildAt(i) as TextView
            val on = i == selected
            // Suggestions are text directly on the translucent IME surface.
            // No white pills or selected-item background: touch targets remain
            // full-size TextViews, independent of their visual background.
            tv.background = null
            tv.typeface = if (on) Typeface.DEFAULT_BOLD else Typeface.DEFAULT
            tv.setTextColor(if (on) palette.pill else palette.text)
        }
    }

    /** 配色が変わったら、候補の文字色と、候補の無いあいだに出している最近のコピーを塗り直す。 */
    internal fun applyPalette(next: Palette) {
        if (palette != next) {
            palette = next
            restyleContent()
            invalidate()
        }
    }

    private fun restyleContent() {
        if (shown.isEmpty() && clipboard != null) {
            row.removeAllViews()
            addClipboard()
        } else {
            applyCandidateStyles()
        }
    }

    override fun onLayout(changed: Boolean, l: Int, t: Int, r: Int, b: Int) {
        super.onLayout(changed, l, t, r, b)
        val target = shownSelected?.let { row.getChildAt(it) } ?: return
        val left = row.left + target.left
        val right = left + target.width
        when {
            // 収まらない候補は先頭から読める位置に置く。
            left < scrollX || target.width > width -> scrollTo(left, 0)
            right > scrollX + width -> scrollTo(right - width, 0)
        }
    }

    /** 画面が回ったら、作り直されなくても、その向きの高さで測り直す。 */
    override fun onConfigurationChanged(newConfig: Configuration) {
        super.onConfigurationChanged(newConfig)
        palette = Palette.of(newConfig)
        restyleContent()
        requestLayout()
    }

    override fun onAttachedToWindow() {
        super.onAttachedToWindow()
        applyPalette(Palette.of(context))
    }

    /** 隣り合う候補の余白の合計を隙間と同じにする。px が奇数でも 1px 狭くならないよう、余りは後ろに付ける。 */
    private fun setGapMargins(lp: LinearLayout.LayoutParams) {
        lp.marginStart = candidateGapPx / 2
        lp.marginEnd = candidateGapPx - candidateGapPx / 2
    }

    internal fun sizeForKeyboardWidth(keyboardWidthPx: Int) {
        val widthDp = keyboardWidthPx / density
        val metrics = KeyboardHeights.forViewport(widthDp, KeyboardHeights.viewportHeightDp(resources))
        val side = (metrics.sideDp * density).toInt()
        row.setPadding(side, 0, side, 0)
        val gap = (metrics.gapDp * density).roundToInt()
        if (gap != candidateGapPx) {
            candidateGapPx = gap
            for (i in shown.indices) {
                val lp = row.getChildAt(i).layoutParams as LinearLayout.LayoutParams
                setGapMargins(lp)
                // 左右の余白は、相対の余白から解決し直したときに反映される。計測はこのあと行う。
                lp.resolveLayoutDirection(row.layoutDirection)
            }
        }
        layoutParams.height = (metrics.barDp * density).toInt()
    }
}
