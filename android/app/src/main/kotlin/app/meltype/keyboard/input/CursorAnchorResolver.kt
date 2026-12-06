// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard.input

import android.graphics.RectF
import android.os.Build
import android.view.inputmethod.CursorAnchorInfo
import app.meltype.keyboard.core.ImeView
import app.meltype.keyboard.core.selectedClauseRange
import kotlin.math.ceil
import kotlin.math.floor
import kotlin.math.roundToInt

/** スクリーン座標系の矩形 (px)。JVM 単体テストで Android の RectF に依存しない純粋データとして扱う。 */
internal data class AnchorRect(
    val left: Float,
    val top: Float,
    val right: Float,
    val bottom: Float,
) {
    val width: Float get() = right - left
    val height: Float get() = bottom - top

    fun isFiniteAndNonEmptyVertical(): Boolean =
        left.isFinite() && top.isFinite() && right.isFinite() && bottom.isFinite() && bottom > top

    fun intersects(other: AnchorRect): Boolean =
        right >= other.left && left <= other.right && bottom >= other.top && top <= other.bottom
}

/** Core の色見本文字列 (`#rrggbbaa`) を RGBA に展開した値 (macOS ColorSwatchRgba と同一仕様)。 */
internal data class ColorSwatchRgba(
    val r: Int,
    val g: Int,
    val b: Int,
    val a: Int,
) {
    fun toArgb(): Int = (a shl 24) or (r shl 16) or (g shl 8) or b

    companion object {
        fun decode(hex: String?): ColorSwatchRgba? {
            if (hex == null || hex.length != 9 || hex[0] != '#') return null
            val bytes = IntArray(4)
            for (i in 0 until 4) {
                val hi = hexDigit(hex[1 + i * 2])
                val lo = hexDigit(hex[2 + i * 2])
                if (hi < 0 || lo < 0) return null
                bytes[i] = (hi shl 4) or lo
            }
            return ColorSwatchRgba(bytes[0], bytes[1], bytes[2], bytes[3])
        }

        private fun hexDigit(c: Char): Int = when (c) {
            in '0'..'9' -> c - '0'
            in 'A'..'F' -> c - 'A' + 10
            in 'a'..'f' -> c - 'a' + 10
            else -> -1
        }
    }
}

/** 変換候補の 9 件ページ計算 (Core の 1〜9 数字キー選択と揃える)。 */
internal data class CandidatePage(
    val startIndex: Int,
    val endExclusive: Int,
) {
    val size: Int get() = endExclusive - startIndex
}

internal const val CANDIDATES_PER_PAGE = 9

internal fun computeCandidatePage(totalCount: Int, selectedIndex: Int, converting: Boolean): CandidatePage {
    if (totalCount <= 0) return CandidatePage(0, 0)
    val pageStart = if (converting && selectedIndex in 0 until totalCount) {
        (selectedIndex / CANDIDATES_PER_PAGE) * CANDIDATES_PER_PAGE
    } else {
        0
    }
    val pageEnd = (pageStart + CANDIDATES_PER_PAGE).coerceAtMost(totalCount)
    return CandidatePage(pageStart, pageEnd)
}

/**
 * 候補ポップアップを追従させる対象の文書内 UTF-16 オフセット範囲を返す。
 * 変換中なら選択中の文節 ([selectedClauseRange])、未変換なら未確定文字列全体を対象にする。
 */
internal fun resolveTargetDocumentRange(view: ImeView, composingTextStart: Int): IntRange? {
    if (composingTextStart < 0 || view.text.isEmpty()) return null
    val localRange = selectedClauseRange(view) ?: (0 until view.text.length)
    return (composingTextStart + localRange.first)..(composingTextStart + localRange.last)
}

/**
 * 複数の座標候補（1: 文字矩形群、2: 挿入カーソル線、3: 入力欄矩形）から、
 * スクリーン安全領域内に収まる有効な回避帯 [AnchorRect] を選ぶ。
 */
internal fun resolveAnchorRect(
    characterBounds: List<AnchorRect>,
    insertionMarker: AnchorRect?,
    editorBounds: AnchorRect?,
    safeRect: AnchorRect,
): AnchorRect? {
    val visibleChars = characterBounds.filter { it.isFiniteAndNonEmptyVertical() && it.intersects(safeRect) }
    if (visibleChars.isNotEmpty()) {
        val anchorLeft = visibleChars.first().left
        val minTop = visibleChars.minOf { it.top }
        val maxRight = visibleChars.maxOf { it.right }
        val maxBottom = visibleChars.maxOf { it.bottom }
        return AnchorRect(anchorLeft, minTop, maxOf(anchorLeft, maxRight), maxBottom)
    }
    if (insertionMarker != null && insertionMarker.isFiniteAndNonEmptyVertical() && insertionMarker.intersects(safeRect)) {
        return insertionMarker
    }
    if (editorBounds != null && editorBounds.isFiniteAndNonEmptyVertical() && editorBounds.intersects(safeRect)) {
        return editorBounds
    }
    return null
}

/** Core とエディターの更新は別々に届く。同じ行で古い文字が届いている間は位置を保つ。行の移動は反映する。 */
internal fun stableCompositionAnchor(
    previous: AnchorRect?,
    updated: AnchorRect?,
    reportedText: String?,
    composingText: String,
): AnchorRect? {
    if (previous == null || reportedText == null || reportedText == composingText) return updated
    if (updated == null) return previous
    return if (updated.top < previous.bottom && updated.bottom > previous.top) previous else updated
}

/**
 * Android の [CursorAnchorInfo] から、現在入力中のテキスト（変換中は選択中文節）の
 * スクリーン座標系における回避帯 [AnchorRect] を抽出する。
 */
internal fun extractAnchorFromCursorInfo(
    info: CursorAnchorInfo,
    view: ImeView?,
    safeRect: AnchorRect,
): AnchorRect? {
    val matrix = info.matrix
    val charBounds = ArrayList<AnchorRect>()
    val composingStart = info.composingTextStart
    val composingText = info.composingText?.toString()
    if (view != null && composingStart >= 0 && composingText == view.text) {
        val range = resolveTargetDocumentRange(view, composingStart)
        if (range != null) {
            val mapped = RectF()
            for (index in range) {
                val flags = info.getCharacterBoundsFlags(index)
                val invisibleOnly = (flags and CursorAnchorInfo.FLAG_HAS_INVISIBLE_REGION) != 0 &&
                    (flags and CursorAnchorInfo.FLAG_HAS_VISIBLE_REGION) == 0
                if (invisibleOnly) continue
                val raw = info.getCharacterBounds(index) ?: continue
                if (!raw.left.isFinite() || !raw.top.isFinite() || !raw.right.isFinite() || !raw.bottom.isFinite()) continue
                if (raw.bottom <= raw.top) continue
                matrix.mapRect(mapped, raw)
                charBounds.add(AnchorRect(mapped.left, mapped.top, mapped.right, mapped.bottom))
            }
        }
    }

    val marker: AnchorRect? = run {
        val hx = info.insertionMarkerHorizontal
        val top = info.insertionMarkerTop
        val bottom = info.insertionMarkerBottom
        if (hx.isFinite() && top.isFinite() && bottom.isFinite() && bottom > top) {
            val pts = floatArrayOf(hx, top, hx, bottom)
            matrix.mapPoints(pts)
            val mTop = minOf(pts[1], pts[3])
            val mBottom = maxOf(pts[1], pts[3])
            val mLeft = minOf(pts[0], pts[2])
            val mRight = maxOf(pts[0], pts[2])
            AnchorRect(mLeft, mTop, mRight, mBottom)
        } else {
            null
        }
    }

    val editor: AnchorRect? = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
        info.editorBoundsInfo?.editorBounds?.let { raw ->
            if (raw.left.isFinite() && raw.top.isFinite() && raw.right.isFinite() && raw.bottom.isFinite() && raw.bottom > raw.top) {
                val mapped = RectF()
                matrix.mapRect(mapped, raw)
                AnchorRect(mapped.left, mapped.top, mapped.right, mapped.bottom)
            } else {
                null
            }
        }
    } else {
        null
    }

    return resolveAnchorRect(charBounds, marker, editor, safeRect)
}

/** 物理キーボード用候補・ローマ字ポップアップの配置結果 (スクリーン座標 px)。 */
internal data class CompositionPopupPlacement(
    val left: Int,
    val top: Int,
    val width: Int,
    val height: Int,
    val above: Boolean,
)

/**
 * 候補ポップアップの位置とサイズを計算する。
 *
 * テキストの下を優先し、下の余白が少なければ上を使う。同じ行では、ガイドと候補を表示できる
 * 余白 ([minimumSideHeightPx]) がある限り、候補数や意味の表示でパネルが伸びても上下を維持する。
 */
internal fun computeCompositionPopupPlacement(
    anchor: AnchorRect,
    popupWidth: Int,
    popupHeight: Int,
    safeRect: AnchorRect,
    gapPx: Int,
    marginPx: Int,
    referenceBelowHeightPx: Int,
    minimumSideHeightPx: Int,
    lockedAbove: Boolean?,
): CompositionPopupPlacement {
    val safeLeft = ceil(safeRect.left).toInt() + marginPx
    val safeRight = floor(safeRect.right).toInt() - marginPx
    val safeTop = ceil(safeRect.top).toInt() + marginPx
    val safeBottom = floor(safeRect.bottom).toInt() - marginPx
    val maxWidth = (safeRight - safeLeft).coerceAtLeast(1)
    val width = popupWidth.coerceAtMost(maxWidth)
    val maxLeft = (safeRight - width).coerceAtLeast(safeLeft)

    val belowSpace = (safeBottom - ceil(anchor.bottom).toInt() - gapPx).coerceAtLeast(0)
    val aboveSpace = (floor(anchor.top).toInt() - gapPx - safeTop).coerceAtLeast(0)
    val neededBelow = maxOf(popupHeight, referenceBelowHeightPx)
    val minimum = minOf(popupHeight, minimumSideHeightPx)

    val above = when (lockedAbove) {
        true -> aboveSpace >= minimum || aboveSpace >= belowSpace
        false -> belowSpace < minimum && aboveSpace > belowSpace
        null -> belowSpace < neededBelow && aboveSpace > belowSpace
    }

    val availableHeight = (if (above) aboveSpace else belowSpace).coerceAtLeast(1)
    val height = popupHeight.coerceAtMost(availableHeight)
    val rawTop = if (above) {
        floor(anchor.top).toInt() - gapPx - height
    } else {
        ceil(anchor.bottom).toInt() + gapPx
    }
    val maxTop = (safeBottom - height).coerceAtLeast(safeTop)
    val top = rawTop.coerceIn(safeTop, maxTop)
    val left = anchor.left.roundToInt().coerceIn(safeLeft, maxLeft)

    return CompositionPopupPlacement(
        left = left,
        top = top,
        width = width,
        height = height,
        above = above,
    )
}
