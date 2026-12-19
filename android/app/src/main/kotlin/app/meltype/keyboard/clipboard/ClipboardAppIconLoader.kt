// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard.clipboard

import android.content.Context
import android.content.pm.PackageManager
import android.graphics.Bitmap
import android.graphics.Canvas
import android.os.Handler
import android.os.Looper
import android.util.LruCache
import java.util.concurrent.Executors

/**
 * コピー元アプリのアイコンを裏のスレッドで読み込み、LruCache<String, Bitmap> で再利用する。
 * PackageManager.getApplicationIcon の I/O・Drawable 描画で UI スレッドを止めない。
 */
internal object ClipboardAppIconLoader {
    private const val MAX_ICONS = 64
    private val worker = Executors.newFixedThreadPool(2)
    private val handler = Handler(Looper.getMainLooper())
    private val cache = LruCache<String, Bitmap>(MAX_ICONS)
    private val pending = HashMap<String, MutableList<(Bitmap?) -> Unit>>()

    fun get(packageName: String): Bitmap? = synchronized(cache) { cache.get(packageName) }

    fun load(context: Context, packageName: String, sizePx: Int, callback: (Bitmap?) -> Unit) {
        synchronized(cache) {
            cache.get(packageName)?.let { callback(it); return }
            pending[packageName]?.let { it.add(callback); return }
            pending[packageName] = mutableListOf(callback)
        }
        val app = context.applicationContext
        val renderSize = sizePx.coerceAtLeast(36)
        worker.execute {
            val bitmap = decodeIcon(app, packageName, renderSize)
            val callbacks = synchronized(cache) {
                if (bitmap != null) cache.put(packageName, bitmap)
                pending.remove(packageName).orEmpty()
            }
            handler.post { callbacks.forEach { it(bitmap) } }
        }
    }

    private fun decodeIcon(context: Context, packageName: String, sizePx: Int): Bitmap? =
        try {
            val drawable = context.packageManager.getApplicationIcon(packageName)
            val bitmap = Bitmap.createBitmap(sizePx, sizePx, Bitmap.Config.ARGB_8888)
            val canvas = Canvas(bitmap)
            drawable.setBounds(0, 0, sizePx, sizePx)
            drawable.draw(canvas)
            bitmap
        } catch (_: PackageManager.NameNotFoundException) {
            null
        } catch (_: RuntimeException) {
            null
        }
}
