// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard.clipboard

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.os.Handler
import android.os.Looper
import java.io.ByteArrayOutputStream
import java.net.HttpURLConnection
import java.net.URL
import java.util.LinkedHashMap
import java.util.concurrent.Executors

internal data class ClipboardLinkPreview(val title: String?, val image: Bitmap?, val host: String?)

/**
 * Bounded, best-effort OGP fetcher. Clipboard content is never sent to an
 * intermediary: requests go directly to the original HTTPS page and its
 * HTTPS thumbnail. Core checks each URL, including redirect destinations.
 * UI falls back to the URL when metadata is unavailable.
 */
internal object ClipboardLinkPreviewLoader {
    private val worker = Executors.newFixedThreadPool(2)
    private val handler = Handler(Looper.getMainLooper())
    private val cache = object : LinkedHashMap<String, ClipboardLinkPreview>(64, 0.75f, true) {
        override fun removeEldestEntry(eldest: MutableMap.MutableEntry<String, ClipboardLinkPreview>?) =
            size > 48
    }
    private val pending = HashMap<String, MutableList<(ClipboardLinkPreview) -> Unit>>()
    fun load(core: CoreClipboardClient, value: String, stillVisible: () -> Boolean, callback: (ClipboardLinkPreview) -> Unit) {
        val guarded: (ClipboardLinkPreview) -> Unit = { if (stillVisible()) callback(it) }
        synchronized(cache) {
            cache[value]?.let { guarded(it); return }
            pending[value]?.let { it.add(guarded); return }
            pending[value] = mutableListOf(guarded)
        }
        worker.execute {
            val preview = runCatching { fetch(core, value) }.getOrNull()
                ?: ClipboardLinkPreview(null, null, null)
            val callbacks = synchronized(cache) {
                cache[value] = preview
                pending.remove(value).orEmpty()
            }
            handler.post { callbacks.forEach { it(preview) } }
        }
    }

    private fun read(core: CoreClipboardClient, url: URL, maxBytes: Int, expectedMime: String): ByteArray? {
        var target = url
        for (attempt in 0..2) {
            if (!core.checkLink(target.toExternalForm()).getBoolean("safe")) return null
            val conn = (target.openConnection() as? HttpURLConnection) ?: return null
            try {
                conn.connectTimeout = 2500
                conn.readTimeout = 3000
                conn.instanceFollowRedirects = false
                conn.setRequestProperty("User-Agent", "Meltype/1.0 (Android clipboard preview)")
                conn.setRequestProperty("Accept", if (expectedMime == "text/html") "text/html" else "image/*")
                when (conn.responseCode) {
                    in 300..399 -> {
                        val location = conn.getHeaderField("Location") ?: return null
                        target = URL(target, location)
                        continue
                    }
                    in 200..299 -> {
                        val type = conn.contentType.orEmpty().substringBefore(';').trim().lowercase()
                        if (expectedMime == "text/html" && type != expectedMime ||
                            expectedMime == "image/" && !type.startsWith(expectedMime)) return null
                        if (conn.contentLengthLong > maxBytes) return null
                        val output = ByteArrayOutputStream()
                        conn.inputStream.use { input ->
                            val buffer = ByteArray(8192)
                            while (output.size() <= maxBytes) {
                                val count = input.read(buffer)
                                if (count < 0) break
                                output.write(buffer, 0, count)
                            }
                        }
                        return output.toByteArray().takeIf { it.size <= maxBytes }
                    }
                    else -> return null
                }
            } catch (_: Exception) {
                return null
            } finally {
                conn.disconnect()
            }
        }
        return null
    }

    private fun fetch(core: CoreClipboardClient, value: String): ClipboardLinkPreview {
        val checked = core.checkLink(value)
        val host = checked.stringOrNull("host")?.removePrefix("www.")
        if (!checked.getBoolean("safe")) return ClipboardLinkPreview(null, null, host)
        val url = URL(value.trim())
        val html = read(core, url, 196_608, "text/html")?.toString(Charsets.UTF_8)
            ?: return ClipboardLinkPreview(null, null, host)
        val meta = core.parseLinkHtml(html)
        val image = runCatching {
            val address = meta.stringOrNull("imageUrl")?.let { URL(url, it) } ?: return@runCatching null
            val bytes = read(core, address, 1_572_864, "image/") ?: return@runCatching null
            val options = BitmapFactory.Options().apply { inJustDecodeBounds = true }
            BitmapFactory.decodeByteArray(bytes, 0, bytes.size, options)
            var sample = 1
            while (options.outWidth / sample > 192 || options.outHeight / sample > 192) {
                sample *= 2
            }
            BitmapFactory.decodeByteArray(bytes, 0, bytes.size,
                BitmapFactory.Options().apply { inSampleSize = sample })
        }.getOrNull()
        return ClipboardLinkPreview(meta.stringOrNull("title"), image, host)
    }
}
