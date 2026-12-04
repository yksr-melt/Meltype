// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard.clipboard

import android.content.Context
import android.graphics.Bitmap
import android.graphics.Outline
import android.graphics.drawable.BitmapDrawable
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.StateListDrawable
import android.net.ConnectivityManager
import android.text.TextUtils
import android.util.TypedValue
import android.view.Gravity
import android.view.View
import android.view.ViewOutlineProvider
import android.widget.FrameLayout
import android.widget.HorizontalScrollView
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import app.meltype.keyboard.view.KeyboardView
import app.meltype.keyboard.view.Palette

private const val FILTER_GAP_DP = 7
private const val SOURCE_ICON_DP = 18
private const val SOURCE_ICON_CORNER_DP = 4f
internal const val CLIPBOARD_LIST_TOP_MARGIN_DP = 5
internal const val PLACEHOLDER_CARD_COUNT = 3
private const val CARD_TOP_PADDING_DP = 8
private const val CARD_BOTTOM_PADDING_DP = 6
private const val CARD_METADATA_HEIGHT_DP = 24
private const val CARD_ACTIONS_HEIGHT_DP = 35
private const val CARD_ACTIONS_GAP_DP = 2
internal const val PERMISSION_BUTTON_MIN_HEIGHT_DP = 48

/** フィルターチップ直下と先頭カードの間の余白を px で返す（縦横どちらも詰まりすぎない 5dp）。 */
internal fun clipboardListTopMarginPx(density: Float): Int =
    (CLIPBOARD_LIST_TOP_MARGIN_DP * density + 0.5f).toInt()

private fun clipboardCardBodyGapDp(kind: String): Int = if (kind == "file") 5 else 4

private fun clipboardCardBodyHeightDp(kind: String): Int? = when (kind) {
    "image" -> 112
    "link" -> 66
    else -> null
}

/** 画像・リンクには固定の本文枠がある。その他の仮枠は 1 行の本文を目安とする。 */
internal fun clipboardCardHeightPx(kind: String, density: Float, textHeightPx: Int): Int {
    fun px(dp: Int) = (dp * density + 0.5f).toInt()
    return px(CARD_TOP_PADDING_DP) + px(CARD_BOTTOM_PADDING_DP) + px(CARD_METADATA_HEIGHT_DP) +
        px(clipboardCardBodyGapDp(kind)) + (clipboardCardBodyHeightDp(kind)?.let(::px) ?: textHeightPx) +
        px(CARD_ACTIONS_GAP_DP) + px(CARD_ACTIONS_HEIGHT_DP)
}

/**
 * The clipboard is another keyboard mode: no pop-up menus, no extra screen
 * height, tap the card to paste, tap an icon to perform a secondary operation.
 */
class ClipboardPanelView(
    context: Context,
    closeLayout: LayoutParams,
) : LinearLayout(context) {
    var onPick: ((HistoryClip) -> Unit)? = null
    var onAction: ((HistoryClip, String) -> Unit)? = null
    var onClose: (() -> Unit)? = null
    var onRequestPermission: (() -> Unit)? = null
    internal var previewScope: (() -> ClipboardPreviewScope?)? = null

    private val density = resources.displayMetrics.density
    private val colors = Palette.of(context)
    private val singleLineHeight by lazy {
        val metrics = label("", 13.5f, colors.text).paint.fontMetricsInt
        metrics.bottom - metrics.top
    }
    private val list = LinearLayout(context).apply { orientation = VERTICAL }
    private val filters = LinearLayout(context).apply { orientation = HORIZONTAL }
    private val filterScroll = HorizontalScrollView(context).apply {
        isHorizontalScrollBarEnabled = false
        overScrollMode = View.OVER_SCROLL_NEVER
        addView(filters, LayoutParams(LayoutParams.WRAP_CONTENT, LayoutParams.WRAP_CONTENT))
    }
    private val tools = LinearLayout(context).apply {
        orientation = HORIZONTAL
        gravity = Gravity.CENTER_VERTICAL
        addView(filterScroll, LayoutParams(0, dp(29), 1f))
    }
    private val toolbar = LinearLayout(context).apply {
        orientation = HORIZONTAL
        addView(tools, LayoutParams(0, LayoutParams.MATCH_PARENT, 1f).apply {
            marginEnd = dp(FILTER_GAP_DP)
        })
        addView(ClipboardIconView(context, "close", colors.subText).apply {
            contentDescription = "履歴を閉じる"
            isClickable = true
            isFocusable = true
            setOnClickListener { onClose?.invoke() }
        }, closeLayout)
    }
    private val scroll = ScrollView(context).apply {
        isFillViewport = true
        isVerticalScrollBarEnabled = false
        addView(list, LayoutParams(LayoutParams.MATCH_PARENT, LayoutParams.WRAP_CONTENT))
        setOnScrollChangeListener { _, _, _, _, _ -> requestVisiblePreviews() }
    }
    private val permissionButton = label("クリップボードへのアクセスを許可する", 14f, colors.onAccent).apply {
        typeface = android.graphics.Typeface.create("sans-serif-medium", android.graphics.Typeface.NORMAL)
        gravity = Gravity.CENTER
        minimumHeight = dp(PERMISSION_BUTTON_MIN_HEIGHT_DP)
        setPadding(dp(22), dp(12), dp(22), dp(12))
        background = permissionButtonBackground()
        elevation = dpF(2f)
        contentDescription = "クリップボードへのアクセスを許可する"
        isClickable = true
        isFocusable = true
        setOnClickListener { onRequestPermission?.invoke() }
    }
    private val permissionOverlay = FrameLayout(context).apply {
        visibility = View.GONE
        addView(permissionButton, FrameLayout.LayoutParams(
            FrameLayout.LayoutParams.WRAP_CONTENT,
            FrameLayout.LayoutParams.WRAP_CONTENT,
            Gravity.CENTER,
        ).apply {
            leftMargin = dp(20)
            rightMargin = dp(20)
        })
    }
    private val contentFrame = FrameLayout(context).apply {
        addView(scroll, FrameLayout.LayoutParams(
            FrameLayout.LayoutParams.MATCH_PARENT,
            FrameLayout.LayoutParams.MATCH_PARENT,
        ))
        addView(permissionOverlay, FrameLayout.LayoutParams(
            FrameLayout.LayoutParams.MATCH_PARENT,
            FrameLayout.LayoutParams.MATCH_PARENT,
        ))
    }
    private data class PreviewTarget(
        val card: View,
        val slot: ClipboardThumbnailSlot<Bitmap>,
        val marginPx: Int,
        val load: (ClipboardThumbnailSlot.Request, (Bitmap?) -> Unit) -> Unit,
    )
    private data class TimeLabel(val view: TextView, val createdAt: Long)
    private val previews = ArrayList<PreviewTarget>()
    private val timeLabels = ArrayList<TimeLabel>()
    private val displayState = ClipboardPanelDisplayState()
    private var filter = "all"

    init {
        orientation = VERTICAL
        addView(toolbar, LayoutParams(LayoutParams.MATCH_PARENT, LayoutParams.WRAP_CONTENT))
        addView(contentFrame, LayoutParams(LayoutParams.MATCH_PARENT, 0, 1f))
        renderTabs()
    }

    /** 計測済みの候補バーにフィルターと閉じるボタンを収め、一覧の左右をキー面に揃える。 */
    internal fun alignToKeyboard(toolbarHeight: Int, sideInset: Int) {
        val toolbarLayout = toolbar.layoutParams as LayoutParams
        if (toolbarLayout.height != toolbarHeight) {
            toolbarLayout.height = toolbarHeight
            toolbar.layoutParams = toolbarLayout
        }
        if (tools.paddingLeft != sideInset) tools.setPadding(sideInset, 0, 0, 0)
        val topMargin = clipboardListTopMarginPx(density)
        val listLayout = scroll.layoutParams as FrameLayout.LayoutParams
        if (listLayout.leftMargin != sideInset || listLayout.topMargin != topMargin) {
            listLayout.setMargins(sideInset, topMargin, sideInset, 0)
            scroll.layoutParams = listLayout
        }
    }

    fun display(items: List<HistoryClip>?, permissionRequired: Boolean = false) {
        when (displayState.transition(items, permissionRequired)) {
            ClipboardPanelUpdate.NO_CHANGE -> return
            ClipboardPanelUpdate.REFRESH_TIME_ONLY -> {
                refreshRelativeTimes()
                post { requestVisiblePreviews() }
            }
            ClipboardPanelUpdate.SHOW_PERMISSION_REQUIRED,
            ClipboardPanelUpdate.SHOW_LOADING,
            ClipboardPanelUpdate.REBUILD,
            -> renderList()
        }
    }

    /** 閉じたときは一覧の枠を保ち、画像への参照と処理中の要求を手放す。 */
    fun close() {
        releasePreviews()
        scroll.scrollTo(0, 0)
    }

    override fun onLayout(changed: Boolean, left: Int, top: Int, right: Int, bottom: Int) {
        super.onLayout(changed, left, top, right, bottom)
        requestVisiblePreviews()
    }

    override fun onDetachedFromWindow() {
        releasePreviews()
        super.onDetachedFromWindow()
    }

    private fun releasePreviews() {
        for (preview in previews) preview.slot.release()
    }

    private fun refreshRelativeTimes() {
        for (entry in timeLabels) {
            entry.view.text = relativeTime(entry.createdAt)
        }
    }

    private fun renderTabs() {
        filters.removeAllViews()
        for ((id, name) in listOf(
            "all" to "すべて", "text" to "テキスト", "link" to "リンク",
            "rich" to "書式付き", "image" to "画像", "file" to "ファイル",
        )) {
            val active = filter == id
            filters.addView(label(name, 12f,
                if (active) colors.onAccent else colors.text).apply {
                gravity = Gravity.CENTER
                setPadding(dp(13), 0, dp(13), 0)
                background = shape(if (active) colors.accent else colors.functionKey, 14f)
                isClickable = true
                setOnClickListener {
                    filter = id
                    renderTabs()
                    scroll.scrollTo(0, 0)
                    renderList()
                }
            }, LayoutParams(LayoutParams.WRAP_CONTENT, dp(29)).apply {
                if (filters.childCount > 0) marginStart = dp(FILTER_GAP_DP)
            })
        }
    }

    private fun renderPlaceholderCards() {
        val height = clipboardCardHeightPx(filter, density, singleLineHeight)
        repeat(PLACEHOLDER_CARD_COUNT) {
            val placeholder = View(context).apply {
                background = placeholderCardBackground()
                isClickable = false
                isFocusable = false
                importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO
            }
            list.addView(
                placeholder,
                LayoutParams(LayoutParams.MATCH_PARENT, height).apply {
                    bottomMargin = dp(7)
                },
            )
        }
    }

    private fun renderList() {
        releasePreviews()
        list.removeAllViews()
        previews.clear()
        timeLabels.clear()
        val mode = displayState.mode
        permissionOverlay.visibility =
            if (mode == ClipboardPanelMode.PERMISSION_REQUIRED) View.VISIBLE else View.GONE
        if (mode == null || mode == ClipboardPanelMode.LOADING || mode == ClipboardPanelMode.PERMISSION_REQUIRED) {
            // 読込み中や未許可時はまっさらにせず、実カードと同寸の枠だけを用意して表示の揺れを防ぐ。
            renderPlaceholderCards()
            return
        }
        val current = displayState.clips ?: return
        val shown = current.filter { filter == "all" || it.kind == filter }
        if (shown.isEmpty()) {
            list.addView(label("まだ履歴がありません", 13f, colors.subText).apply {
                gravity = Gravity.CENTER
            }, LayoutParams(LayoutParams.MATCH_PARENT, dp(110)))
            return
        }
        for (item in shown) {
            val tint = kindColor(item.kind)
            val card = LinearLayout(context).apply {
                orientation = VERTICAL
                setPadding(dp(11), dp(CARD_TOP_PADDING_DP), dp(11), dp(CARD_BOTTOM_PADDING_DP))
                minimumHeight = clipboardCardHeightPx(item.kind, density, singleLineHeight)
                background = shape(colors.key, KeyboardView.KEY_CORNER_RADIUS_DP)
                isClickable = true
                isLongClickable = true
                contentDescription = kindLabel(item.kind) + "。" + item.text.take(60) +
                    "。タップで貼り付け"
                setOnClickListener { onPick?.invoke(item) }
                setOnLongClickListener {
                    val action = when (item.kind) {
                        "image" -> "copy"
                        "file" -> "copy"
                        else -> "edit"
                    }
                    onAction?.invoke(item, action)
                    true
                }
            }
            val timeView = label(relativeTime(item.createdAt), 11f, colors.subText)
            timeLabels += TimeLabel(timeView, item.createdAt)
            val metadata = LinearLayout(context).apply {
                orientation = HORIZONTAL
                gravity = Gravity.CENTER_VERTICAL
                addView(ClipboardIconView(context, item.kind, tint),
                    LayoutParams(dp(24), dp(CARD_METADATA_HEIGHT_DP)))
                addView(timeView,
                    LayoutParams(LayoutParams.WRAP_CONTENT, dp(CARD_METADATA_HEIGHT_DP)).apply {
                        marginStart = dp(5)
                    })
            }
            card.addView(metadata, LayoutParams(LayoutParams.MATCH_PARENT, dp(CARD_METADATA_HEIGHT_DP)))

            when (item.kind) {
                "image" -> drawImage(card, item)
                "link" -> drawLink(card, item)
                "file" -> drawFile(card, item)
                else -> drawText(card, item)
            }

            val actions = LinearLayout(context).apply {
                orientation = HORIZONTAL
                gravity = Gravity.CENTER_VERTICAL
                val sourcePackage = item.sourcePackage
                if (sourcePackage != null) {
                    val iconSize = dp(SOURCE_ICON_DP)
                    val cornerPx = dpF(SOURCE_ICON_CORNER_DP)
                    val sourceIcon = ImageView(context).apply {
                        scaleType = ImageView.ScaleType.FIT_CENTER
                        importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO
                        outlineProvider = object : ViewOutlineProvider() {
                            override fun getOutline(view: View, outline: Outline) {
                                outline.setRoundRect(0, 0, view.width, view.height, cornerPx)
                            }
                        }
                        clipToOutline = true
                        tag = sourcePackage
                    }
                    val cached = ClipboardAppIconLoader.get(sourcePackage)
                    if (cached != null) {
                        sourceIcon.setImageBitmap(cached)
                        sourceIcon.visibility = View.VISIBLE
                    } else {
                        // 非同期読み込み中も枠を確保してガタつきを防ぎ、取得不可時のみ畳む。
                        sourceIcon.visibility = View.INVISIBLE
                        ClipboardAppIconLoader.load(context.applicationContext, sourcePackage, iconSize) { bitmap ->
                            if (sourceIcon.tag == sourcePackage && card.parent != null) {
                                if (bitmap != null) {
                                    sourceIcon.setImageBitmap(bitmap)
                                    sourceIcon.visibility = View.VISIBLE
                                } else {
                                    sourceIcon.visibility = View.GONE
                                }
                            }
                        }
                    }
                    addView(sourceIcon, LayoutParams(iconSize, iconSize).apply {
                        marginEnd = dp(8)
                    })
                }
                addView(View(context), LayoutParams(0, 0, 1f))
                val buttons = ArrayList<Pair<String, String>>()
                buttons += "copy" to "コピー"
                if (!item.isMedia) buttons += "edit" to "編集"
                if (item.canCleanUrl) {
                    buttons += "clean" to "URLのパラメータを除去"
                }
                buttons += "delete" to "削除"
                for ((action, title) in buttons) {
                    addView(ClipboardIconView(context, action,
                        if (action == "delete") colors.subText else colors.accent).apply {
                        contentDescription = title
                        isClickable = true
                        isFocusable = true
                        setOnClickListener { onAction?.invoke(item, action) }
                    }, LayoutParams(dp(40), dp(32)))
                }
            }
            card.addView(actions, LayoutParams(LayoutParams.MATCH_PARENT, dp(CARD_ACTIONS_HEIGHT_DP)).apply {
                topMargin = dp(CARD_ACTIONS_GAP_DP)
            })
            val cardHeight = if (clipboardCardBodyHeightDp(item.kind) == null) LayoutParams.WRAP_CONTENT
                else clipboardCardHeightPx(item.kind, density, textHeightPx = 0)
            list.addView(card, LayoutParams(LayoutParams.MATCH_PARENT, cardHeight).apply {
                bottomMargin = dp(7)
            })
        }
        post { requestVisiblePreviews() }
    }

    private fun requestVisiblePreviews() {
        val shown = isShown && isAttachedToWindow
        for (preview in previews) {
            val nearby = shown && clipboardThumbnailInRange(
                preview.card.top, preview.card.bottom, scroll.scrollY, scroll.height, preview.marginPx,
            )
            preview.slot.update(nearby, preview.load)
        }
    }

    private fun drawText(card: LinearLayout, clip: HistoryClip) {
        card.addView(label(clip.text, 13.5f, colors.text).apply {
            maxLines = 2
            ellipsize = TextUtils.TruncateAt.END
        }, LayoutParams(LayoutParams.MATCH_PARENT, LayoutParams.WRAP_CONTENT).apply {
            topMargin = dp(clipboardCardBodyGapDp(clip.kind))
        })
    }

    private fun drawFile(card: LinearLayout, clip: HistoryClip) {
        card.addView(label(clip.fileName ?: "ファイル", 13.5f, colors.text).apply {
            maxLines = 2
            ellipsize = TextUtils.TruncateAt.END
        }, LayoutParams(LayoutParams.MATCH_PARENT, LayoutParams.WRAP_CONTENT).apply {
            topMargin = dp(clipboardCardBodyGapDp(clip.kind))
        })
    }

    private fun drawImage(card: LinearLayout, clip: HistoryClip) {
        val preview = ImageView(context).apply {
            scaleType = ImageView.ScaleType.FIT_CENTER
            background = shape(0xFFF3F5F7.toInt(), 10f)
            contentDescription = "クリップボードの画像"
        }
        card.addView(preview, fixedBodyLayout(clip.kind))
        // 次の画像カード 1 枚分まで先読みし、高速スクロールで離れた画像は解放する。
        val margin = clipboardCardHeightPx(clip.kind, density, textHeightPx = 0)
        previews += PreviewTarget(card, thumbnailSlot(preview), margin) { request, ready ->
            ClipboardImageLoader.load(context.applicationContext, clip, request, ready)
        }
    }

    private fun fixedBodyLayout(kind: String) = LayoutParams(
        LayoutParams.MATCH_PARENT, dp(requireNotNull(clipboardCardBodyHeightDp(kind))),
    ).apply {
        topMargin = dp(clipboardCardBodyGapDp(kind))
    }

    private fun thumbnailSlot(view: ImageView) = ClipboardThumbnailSlot<Bitmap> { bitmap ->
        view.setImageDrawable(bitmap?.let { BitmapDrawable(resources, it) })
    }

    private fun drawLink(card: LinearLayout, clip: HistoryClip) {
        val link = LinearLayout(context).apply {
            orientation = HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
        }
        val thumbnail = ImageView(context).apply {
            scaleType = ImageView.ScaleType.FIT_CENTER
            background = shape(0xFFF3F5F7.toInt(), 9f)
            contentDescription = "Webページのプレビュー画像"
        }
        link.addView(thumbnail, LayoutParams(dp(66), dp(60)).apply {
            marginEnd = dp(10)
        })
        val copy = LinearLayout(context).apply { orientation = VERTICAL }
        val title = label("Webリンク", 13f, colors.text).apply {
            maxLines = 2
            ellipsize = TextUtils.TruncateAt.END
            typeface = android.graphics.Typeface.create("sans-serif-medium",
                android.graphics.Typeface.NORMAL)
        }
        copy.addView(title)
        copy.addView(label(clip.text, 11f, colors.subText).apply {
            maxLines = 1
            ellipsize = TextUtils.TruncateAt.MIDDLE
        }, LayoutParams(LayoutParams.MATCH_PARENT, LayoutParams.WRAP_CONTENT).apply {
            topMargin = dp(4)
        })
        link.addView(copy, LayoutParams(0, LayoutParams.WRAP_CONTENT, 1f))
        card.addView(link, fixedBodyLayout(clip.kind))
        // リンク先への通信は、画面に見えるカードだけに限る。
        previews += PreviewTarget(card, thumbnailSlot(thumbnail), 0) { request, ready ->
            val scope = previewScope?.invoke() ?: return@PreviewTarget
            ClipboardLinkPreviewLoader.load(
                ClipboardAccess.get(context).core, context.getSystemService(ConnectivityManager::class.java),
                clip.text, scope, { request.active },
            ) { result ->
                (result.title ?: result.host)?.let { title.text = it }
                ready(result.image)
            }
        }
    }

    private fun relativeTime(timestamp: Long): String {
        val seconds = ((System.currentTimeMillis() - timestamp).coerceAtLeast(0)) / 1000L
        return when {
            seconds < 60 -> "今"
            seconds < 3600 -> (seconds / 60).toString() + "分前"
            seconds < 86400 -> (seconds / 3600).toString() + "時間前"
            seconds < 172800 -> "昨日"
            else -> (seconds / 86400).toString() + "日前"
        }
    }

    private fun label(value: String, size: Float, color: Int) = TextView(context).apply {
        text = value
        setTextSize(TypedValue.COMPLEX_UNIT_SP, size)
        setTextColor(color)
        gravity = Gravity.CENTER_VERTICAL
        includeFontPadding = true
    }

    private fun shape(color: Int, radius: Float) = GradientDrawable().apply {
        setColor(color)
        cornerRadius = dpF(radius)
    }

    private fun placeholderCardBackground(): GradientDrawable {
        val fill = (colors.key and 0x00FFFFFF) or 0xD9000000.toInt()
        val stroke = (colors.subText and 0x00FFFFFF) or 0x29000000
        return GradientDrawable().apply {
            setColor(fill)
            setStroke(dp(1).coerceAtLeast(1), stroke)
            cornerRadius = dpF(KeyboardView.KEY_CORNER_RADIUS_DP)
        }
    }

    private fun permissionButtonBackground() = StateListDrawable().apply {
        addState(intArrayOf(android.R.attr.state_pressed), shape(colors.pillPressed, 24f))
        addState(intArrayOf(), shape(colors.accent, 24f))
    }

    private fun kindColor(kind: String): Int = when (kind) {
        "link" -> 0xFF1766CB.toInt()
        "image" -> 0xFF9254BB.toInt()
        "file" -> 0xFFB77A16.toInt()
        "rich" -> 0xFF16836D.toInt()
        else -> 0xFF586474.toInt()
    }

    private fun kindLabel(kind: String): String = when (kind) {
        "link" -> "リンク"
        "image" -> "画像"
        "file" -> "ファイル"
        "rich" -> "書式付き"
        else -> "テキスト"
    }

    private fun dpF(value: Float) = value * density
    private fun dp(value: Int) = (value * density + 0.5f).toInt()
}
