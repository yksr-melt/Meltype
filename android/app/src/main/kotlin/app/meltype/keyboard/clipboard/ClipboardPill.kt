// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard.clipboard

import android.content.Context
import android.graphics.Bitmap
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.StateListDrawable
import android.text.TextUtils
import android.util.TypedValue
import android.view.Gravity
import android.view.View
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.TextView
import app.meltype.keyboard.view.Palette

/** 通常キーボード候補バーに出す最新クリップボードのピル型チップ寸法。 */
internal data class ClipboardPillGeometry(
    val heightPx: Int,
    val cornerRadiusPx: Float,
    val maxWidthPx: Int,
)

/**
 * 履歴ボタンの手前までの利用可能幅に収まる、完全なピル型（角丸 = 高さの半分）のチップ寸法を返す。
 * 横向きなどで候補バーが低い場合は利用可能な高さに収める。
 */
internal fun computeClipboardPillGeometry(
    availableWidthPx: Int,
    availableHeightPx: Int,
    density: Float,
): ClipboardPillGeometry {
    val targetHeight = (CLIPBOARD_PILL_HEIGHT_DP * density + 0.5f).toInt()
    val height = if (availableHeightPx > 0) minOf(targetHeight, availableHeightPx) else targetHeight
    val maxWidthCap = (CLIPBOARD_PILL_MAX_WIDTH_DP * density + 0.5f).toInt()
    val maxWidth = if (availableWidthPx > 0) minOf(availableWidthPx, maxWidthCap) else maxWidthCap
    return ClipboardPillGeometry(
        heightPx = height,
        cornerRadiusPx = height / 2f,
        maxWidthPx = maxWidth.coerceAtLeast(height),
    )
}

internal const val CLIPBOARD_PILL_HEIGHT_DP = 36f
internal const val CLIPBOARD_PILL_MAX_WIDTH_DP = 280f
internal fun clipboardPillThumbnailPx(density: Float): Int = (18 * density + .5f).toInt().coerceAtLeast(1)

/**
 * 5 分以内にコピーしたもの (文字かスクリーンショット) を、候補バーの空いているときに出す 1 つのピル型ボタン。
 * 変換候補とは見た目を分け、Core の候補の番号には入れない。
 */
data class ClipboardPill(val text: String, val image: Boolean, val thumbnail: Bitmap?) {
    fun view(context: Context, palette: Palette, availableWidthPx: () -> Int = { 0 }): View {
        val density = context.resources.displayMetrics.density
        fun dp(n: Int) = (n * density + .5f).toInt()
        val strokeWidth = dp(1).coerceAtLeast(1)
        val strokeColor = (palette.subText and 0x00FFFFFF) or 0x26000000
        val normalBg = GradientDrawable().apply {
            setColor(palette.key)
            setStroke(strokeWidth, strokeColor)
            cornerRadius = (CLIPBOARD_PILL_HEIGHT_DP * density) / 2f
        }
        val pressedBg = GradientDrawable().apply {
            setColor(palette.keyPressed)
            setStroke(strokeWidth, strokeColor)
            cornerRadius = (CLIPBOARD_PILL_HEIGHT_DP * density) / 2f
        }
        val selector = StateListDrawable().apply {
            addState(intArrayOf(android.R.attr.state_pressed), pressedBg)
            addState(intArrayOf(), normalBg)
        }
        val icon = clipboardPillThumbnailPx(density)
        return object : LinearLayout(context) {
            override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
                val availHeight = if (MeasureSpec.getMode(heightMeasureSpec) == MeasureSpec.UNSPECIFIED) {
                    0
                } else {
                    MeasureSpec.getSize(heightMeasureSpec)
                }
                val geometry = computeClipboardPillGeometry(availableWidthPx(), availHeight, density)
                val boundedWidth = MeasureSpec.makeMeasureSpec(geometry.maxWidthPx, MeasureSpec.AT_MOST)
                val exactHeight = MeasureSpec.makeMeasureSpec(geometry.heightPx, MeasureSpec.EXACTLY)
                super.onMeasure(boundedWidth, exactHeight)
            }

            override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
                super.onSizeChanged(w, h, oldw, oldh)
                val radius = h / 2f
                normalBg.cornerRadius = radius
                pressedBg.cornerRadius = radius
            }
        }.apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            setPadding(if (thumbnail != null) dp(6) else dp(12), 0, dp(14), 0)
            background = selector
            elevation = density
            isClickable = true
            isFocusable = true
            contentDescription = if (image) "スクリーンショットを貼り付ける" else "クリップボードを貼り付ける: " + text.take(60)
            if (thumbnail != null) {
                addView(ImageView(context).apply {
                    setImageBitmap(thumbnail)
                    scaleType = ImageView.ScaleType.CENTER_CROP
                    background = GradientDrawable().apply {
                        setColor(palette.keyPressed)
                        cornerRadius = icon / 2f
                    }
                    clipToOutline = true
                }, LinearLayout.LayoutParams(icon, icon).apply { marginEnd = dp(6) })
            } else {
                addView(ClipboardIconView(context, if (image) "image" else "clipboard", palette.text),
                    LinearLayout.LayoutParams(icon, icon).apply { marginEnd = dp(6) })
            }
            addView(TextView(context).apply {
                this.text = if (image) "Screenshot" else this@ClipboardPill.text
                setTextSize(TypedValue.COMPLEX_UNIT_SP, 13f)
                setTextColor(palette.text)
                typeface = Typeface.create("sans-serif-medium", Typeface.NORMAL)
                isSingleLine = true
                ellipsize = TextUtils.TruncateAt.END
                gravity = Gravity.CENTER_VERTICAL
            }, LinearLayout.LayoutParams(LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.MATCH_PARENT))
        }
    }
}
