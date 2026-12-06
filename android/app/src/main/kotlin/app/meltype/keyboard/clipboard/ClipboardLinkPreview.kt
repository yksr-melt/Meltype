// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard.clipboard

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.net.ConnectivityManager
import android.os.Handler
import android.os.Looper
import okhttp3.Dns
import okhttp3.OkHttpClient
import okhttp3.Request
import java.io.ByteArrayOutputStream
import java.io.IOException
import java.net.InetAddress
import java.net.Proxy
import java.net.URL
import java.net.UnknownHostException
import java.util.concurrent.Executor
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit

internal data class ClipboardLinkPreview(val title: String?, val image: Bitmap?, val host: String?)

internal data class ClipboardPreviewGeneration(val core: Long, val os: Long, val revision: Int)

internal class ClipboardPreviewScope(val generation: ClipboardPreviewGeneration, val allowed: () -> Boolean)

internal class ClipboardPreviewQueue<T : Any>(
    private val worker: Executor,
    private val deliver: Executor,
) {
    private data class Key(val url: String, val generation: ClipboardPreviewGeneration)
    private class Target<T>(val active: () -> Boolean, val ready: (T) -> Unit)

    private val cache = object : LinkedHashMap<Key, T>(64, 0.75f, true) {
        override fun removeEldestEntry(eldest: MutableMap.MutableEntry<Key, T>?) = size > 48
    }
    private val pending = HashMap<Key, MutableList<Target<T>>>()

    fun load(
        url: String, scope: ClipboardPreviewScope, visible: () -> Boolean,
        fetch: (() -> Boolean) -> T?, ready: (T) -> Unit,
    ) {
        val target = Target({ visible() && scope.allowed() }, ready)
        if (!target.active()) return
        val key = Key(url, scope.generation)
        synchronized(cache) {
            cache[key]?.let { if (target.active()) ready(it); return }
            pending[key]?.let { it.add(target); return }
            pending[key] = mutableListOf(target)
        }
        worker.execute {
            fun active() = synchronized(cache) { pending[key]?.any { it.active() } == true }
            val result = if (active()) runCatching { fetch(::active) }.getOrNull() else null
            val targets = synchronized(cache) {
                pending.remove(key).orEmpty().also { waiting ->
                    if (result != null && waiting.any { it.active() }) cache[key] = result
                }
            }
            if (result != null) deliver.execute {
                targets.forEach { if (it.active()) it.ready(result) }
            }
        }
    }
}

internal fun publicPreviewDns(
    resolve: (String) -> List<InetAddress>,
    isPublic: (List<InetAddress>) -> Boolean,
): Dns = object : Dns {
    override fun lookup(hostname: String): List<InetAddress> {
        val addresses = resolve(hostname)
        if (addresses.isEmpty() || !isPublic(addresses)) throw UnknownHostException()
        return addresses
    }
}

internal sealed interface ClipboardPreviewHop {
    data class Redirect(val url: URL, val location: String) : ClipboardPreviewHop
    data class Body(val url: URL, val bytes: ByteArray) : ClipboardPreviewHop
}

internal data class ClipboardPreviewBody(val url: URL, val bytes: ByteArray) {
    fun resolve(location: String): URL = URL(url, location)
}

internal fun readClipboardPreview(
    url: URL, active: () -> Boolean, safe: (String) -> Boolean, directAllowed: () -> Boolean,
    fetch: (URL) -> ClipboardPreviewHop?,
): ClipboardPreviewBody? {
    var target = url
    // ページと画像それぞれで、追跡するリダイレクトを 2 回までに抑える。
    repeat(3) {
        if (!active() || !safe(target.toExternalForm()) || !directAllowed() || !active()) return null
        when (val response = fetch(target)) {
            is ClipboardPreviewHop.Redirect -> target = URL(response.url, response.location)
            is ClipboardPreviewHop.Body -> return if (active()) ClipboardPreviewBody(response.url, response.bytes) else null
            null -> return null
        }
    }
    return null
}

/** リンク先と画像に直接 HTTPS で接続し、失敗したら URL の表示に戻す。 */
internal object ClipboardLinkPreviewLoader {
    private val handler = Handler(Looper.getMainLooper())
    private val queue = ClipboardPreviewQueue<ClipboardLinkPreview>(
        Executors.newFixedThreadPool(2), Executor { handler.post(it) },
    )
    private val transport = OkHttpClient.Builder()
        // OS にプロキシがある間は readClipboardPreview が接続を省略する。
        // 接続する場合は検査済みの IP を使い、TLS の名前検証と SNI には URL のホスト名を使う。
        .proxy(Proxy.NO_PROXY)
        .followRedirects(false)
        .followSslRedirects(false)
        .retryOnConnectionFailure(false)
        .connectTimeout(2500, TimeUnit.MILLISECONDS)
        .readTimeout(3000, TimeUnit.MILLISECONDS)
        .callTimeout(5000, TimeUnit.MILLISECONDS)
        .addNetworkInterceptor { chain ->
            if (chain.request().tag(ClipboardPreviewRequest::class.java)?.active?.invoke() != true) {
                throw IOException("リンクプレビューが取り消されました。")
            }
            chain.proceed(chain.request())
        }
        .build()

    fun load(
        core: CoreClipboardClient, connectivity: ConnectivityManager?, value: String,
        scope: ClipboardPreviewScope, visible: () -> Boolean,
        ready: (ClipboardLinkPreview) -> Unit,
    ) = queue.load(value, scope, visible, { active ->
        // PAC の判定サービスが応答できず DIRECT を返す場合もあるので、設定の有無を OS に直接確認する。
        fetch(core, value, active) { connectivity != null && connectivity.defaultProxy == null }
    }, ready)

    private class ClipboardPreviewRequest(val active: () -> Boolean)

    private fun read(
        core: CoreClipboardClient, url: URL, maxBytes: Int, expectedMime: String, active: () -> Boolean,
        directAllowed: () -> Boolean,
    ): ClipboardPreviewBody? {
        val client = transport.newBuilder()
            // OkHttp がこの解決結果へ接続する。DNS で検査したあとホスト名を再解決しない。
            .dns(publicPreviewDns({ host ->
                if (!active()) throw UnknownHostException()
                Dns.SYSTEM.lookup(host)
            }, { addresses -> active() && core.checkLinkAddresses(addresses) }))
            .build()
        return readClipboardPreview(url, active, { core.checkLink(it).getBoolean("safe") }, directAllowed) { target ->
            val request = Request.Builder().url(target)
                .tag(ClipboardPreviewRequest::class.java, ClipboardPreviewRequest(active))
                .header("User-Agent", "Meltype/1.0 (Android clipboard preview)")
                .header("Accept", if (expectedMime == "text/html") "text/html" else "image/*")
                .build()
            if (!active() || !core.checkLink(request.url.toString()).getBoolean("safe")) return@readClipboardPreview null
            client.newCall(request).execute().use { response ->
                val actual = response.request.url.toUrl()
                when {
                    response.code in 300..399 -> response.header("Location")?.let { ClipboardPreviewHop.Redirect(actual, it) }
                    response.isSuccessful -> {
                        val body = response.body ?: return@readClipboardPreview null
                        val type = body.contentType()
                        val mime = type?.let { "${it.type}/${it.subtype}" }
                        if (mime == null || !(mime == expectedMime || expectedMime == "image/" && mime.startsWith("image/")) ||
                            body.contentLength() > maxBytes) return@readClipboardPreview null
                        val output = ByteArrayOutputStream()
                        body.byteStream().use { input ->
                            val buffer = ByteArray(8192)
                            while (active() && output.size() <= maxBytes) {
                                val count = input.read(buffer)
                                if (count < 0) break
                                output.write(buffer, 0, count)
                            }
                        }
                        output.toByteArray().takeIf { it.size <= maxBytes }?.let { ClipboardPreviewHop.Body(actual, it) }
                    }
                    else -> null
                }
            }
        }
    }

    private fun fetch(
        core: CoreClipboardClient, value: String, active: () -> Boolean, directAllowed: () -> Boolean,
    ): ClipboardLinkPreview {
        val checked = core.checkLink(value)
        val host = checked.stringOrNull("host")?.removePrefix("www.")
        val fallback = ClipboardLinkPreview(null, null, host)
        if (!active() || !checked.getBoolean("safe")) return fallback
        val html = runCatching { read(core, URL(value.trim()), 196_608, "text/html", active, directAllowed) }.getOrNull()
            ?: return fallback
        if (!active()) return fallback
        val meta = core.parseLinkHtml(html.bytes.toString(Charsets.UTF_8))
        val image = runCatching {
            if (!active()) return@runCatching null
            val address = meta.stringOrNull("imageUrl")?.let(html::resolve) ?: return@runCatching null
            val bytes = read(core, address, 1_572_864, "image/", active, directAllowed)?.bytes ?: return@runCatching null
            decodeClipboardThumbnail(192, 192) { options ->
                BitmapFactory.decodeByteArray(bytes, 0, bytes.size, options)
            }
        }.getOrNull()
        return ClipboardLinkPreview(meta.stringOrNull("title"), image, host)
    }
}
