// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard.clipboard

import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.os.Handler
import android.os.Looper
import android.util.LruCache
import java.util.concurrent.Executors

/** パネルの画像プレビュー向けに、長辺が上限以内に収まる 2 のべき乗の縮小率を返す。 */
internal fun computeImageSampleSize(
    width: Int,
    height: Int,
    maxWidth: Int = 800,
    maxHeight: Int = 400,
): Int {
    if (width <= 0 || height <= 0 || maxWidth <= 0 || maxHeight <= 0) return 1
    var sample = 1
    while (width / sample > maxWidth || height / sample > maxHeight) {
        sample *= 2
    }
    return sample
}

/** スクロール範囲を離れた要求を取り消し、遅れて届いた画像で枠を埋め直さない。 */
internal class ClipboardThumbnailSlot<T>(private val show: (T?) -> Unit) {
    internal class Request {
        @Volatile var active = true
    }

    private var request: Request? = null

    fun update(nearby: Boolean, load: (Request, (T?) -> Unit) -> Unit) {
        if (!nearby) {
            release()
        } else if (request == null) {
            val started = Request()
            request = started
            load(started) { if (started.active) show(it) }
        }
    }

    fun release() {
        val started = request ?: return
        started.active = false
        request = null
        show(null)
    }
}

internal fun clipboardThumbnailInRange(
    cardTop: Int, cardBottom: Int, viewportTop: Int, viewportHeight: Int, margin: Int,
): Boolean = viewportHeight > 0 && cardBottom > cardTop &&
    cardBottom > viewportTop - margin && cardTop < viewportTop + viewportHeight + margin

/**
 * 履歴カードの画像プレビューを裏のスレッドでデコードし、LruCache で再利用する。
 * UI スレッドでのファイル I/O と BitmapFactory.decodeFile を避ける。
 */
internal object ClipboardImageLoader {
    private const val MAX_CACHE_KB = 8 * 1024
    private val worker = Executors.newFixedThreadPool(2)
    private val handler = Handler(Looper.getMainLooper())
    private val cache = object : LruCache<String, Bitmap>(MAX_CACHE_KB) {
        override fun sizeOf(key: String, value: Bitmap): Int = (value.byteCount / 1024).coerceAtLeast(1)
    }

    fun load(context: Context, clip: HistoryClip, request: ClipboardThumbnailSlot.Request, callback: (Bitmap?) -> Unit) {
        val key = clip.storedName ?: return
        cache.get(key)?.let { callback(it); return }
        worker.execute {
            if (!request.active) return@execute
            val bitmap = cache.get(key) ?: ClipboardMedia(context).mediaFile(clip)?.path?.let(::decode)
            if (!request.active) return@execute
            if (bitmap != null) cache.put(key, bitmap)
            handler.post { callback(bitmap) }
        }
    }

    private fun decode(path: String): Bitmap? {
        return runCatching {
            val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
            BitmapFactory.decodeFile(path, bounds)
            val sample = computeImageSampleSize(bounds.outWidth, bounds.outHeight)
            BitmapFactory.decodeFile(path, BitmapFactory.Options().apply {
                inSampleSize = sample
            })
        }.getOrNull()
    }
}
