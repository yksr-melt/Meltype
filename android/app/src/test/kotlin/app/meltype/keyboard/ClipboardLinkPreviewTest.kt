// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard

import app.meltype.keyboard.clipboard.ClipboardPreviewGeneration
import app.meltype.keyboard.clipboard.ClipboardPreviewHop
import app.meltype.keyboard.clipboard.ClipboardPreviewQueue
import app.meltype.keyboard.clipboard.ClipboardPreviewScope
import app.meltype.keyboard.clipboard.publicPreviewDns
import app.meltype.keyboard.clipboard.readClipboardPreview
import java.net.InetAddress
import java.net.URL
import java.net.UnknownHostException
import java.util.concurrent.Executor
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertNotNull
import kotlin.test.assertNull

class ClipboardLinkPreviewTest {
    @Test fun connectionUsesTheExactAnswersThatWereVetted() {
        val public = InetAddress.getByAddress(byteArrayOf(1, 1, 1, 1))
        val private = InetAddress.getByAddress(byteArrayOf(10, 0, 0, 1))
        var lookups = 0
        val dns = publicPreviewDns({ _ ->
            lookups++
            if (lookups == 1) listOf(public) else listOf(public, private)
        }, { addresses -> addresses.all { it == public } })

        assertEquals(listOf(public), dns.lookup("public.example"))
        assertEquals(1, lookups)
        assertFailsWith<UnknownHostException> { dns.lookup("public.example") }
        assertEquals(2, lookups)
    }

    @Test fun redirectsAndRelativeImagesUseTheFinalUrlAndRepeatTheSafetyCheck() {
        val allowed = listOf(
            "https://first.example/page",
            "https://second.example/articles/index.html",
            "https://second.example/articles/cover.png",
        )
        val checks = mutableListOf<String>()
        val fetched = mutableListOf<String>()
        val safe: (String) -> Boolean = { checks.add(it); it in allowed }
        val fetch: (URL) -> ClipboardPreviewHop = {
            fetched.add(it.toExternalForm())
            if (it.host == "first.example") ClipboardPreviewHop.Redirect(it, allowed[1])
            else ClipboardPreviewHop.Body(it, byteArrayOf(1))
        }
        val html = assertNotNull(readClipboardPreview(URL(allowed.first()), { true }, safe, { true }, fetch))
        assertEquals(allowed[2], html.resolve("cover.png").toExternalForm())
        assertNotNull(readClipboardPreview(html.resolve("cover.png"), { true }, safe, { true }, fetch))
        val rejected = html.resolve("//other.example/cover.png")
        assertNull(readClipboardPreview(rejected, { true }, safe, { true }, fetch))
        assertEquals(allowed, fetched)
        assertEquals(allowed + rejected.toExternalForm(), checks)
    }

    @Test fun leavingBeforeARedirectOrImageStopsTheNextRequest() {
        var visible = true
        var requests = 0
        val url = URL("https://first.example/index.html")
        val result = readClipboardPreview(url, { visible }, { true }, { true }) {
            requests++
            visible = false
            ClipboardPreviewHop.Redirect(it, "https://second.example/index.html")
        }
        assertNull(result)
        assertNull(readClipboardPreview(URL(url, "image.png"), { visible }, { true }, { true }) {
            error("閉じたカードの画像を取得しない")
        })
        assertEquals(1, requests)
    }

    @Test fun configuredProxyStopsPagesRedirectsAndImagesBeforeConnecting() {
        val page = URL("https://first.example/index.html")
        var proxyConfigured = true
        fun read(url: URL, fetch: (URL) -> ClipboardPreviewHop) =
            readClipboardPreview(url, { true }, { true }, { !proxyConfigured }, fetch)

        assertNull(read(page) { error("プロキシ設定中はページへ直接接続しない") })
        proxyConfigured = false
        var requests = 0
        assertNull(read(page) {
            requests++
            proxyConfigured = true
            ClipboardPreviewHop.Redirect(it, "https://second.example/index.html")
        })
        assertEquals(1, requests)
        assertNull(read(URL(page, "image.png")) { error("プロキシ設定中は画像へ直接接続しない") })
    }

    @Test fun closedAndRevokedQueuedCardsNeverFetchAndOldResultsAreNotReused() {
        val waiting = ArrayDeque<Runnable>()
        val queue = ClipboardPreviewQueue<String>(Executor { waiting.add(it) }, Executor { it.run() })
        val url = "https://example.com/page"
        var generation = 1L
        fun scope(value: Long) = ClipboardPreviewScope(ClipboardPreviewGeneration(value, 0, 0)) {
            generation == value
        }

        var visible = true
        queue.load(url, scope(1), { visible }, { error("閉じたページの通信を開始しない") }, {})
        visible = false
        waiting.removeFirst().run()

        queue.load(url, scope(1), { true }, { error("旧世代の通信を開始しない") }, {})
        generation = 2
        waiting.removeFirst().run()

        val delivered = mutableListOf<String>()
        queue.load(url, scope(2), { true }, { generation = 3; "revoked" }, delivered::add)
        waiting.removeFirst().run()
        assertEquals(emptyList(), delivered)
        queue.load(url, scope(3), { true }, { "current" }, delivered::add)
        waiting.removeFirst().run()
        assertEquals(listOf("current"), delivered)
    }
}
