// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard

import app.meltype.keyboard.clipboard.ClipboardNativeCall
import app.meltype.keyboard.clipboard.canReadClipboardContent
import app.meltype.keyboard.clipboard.clipboardMediaMime
import app.meltype.keyboard.clipboard.clipboardPillThumbnailPx
import app.meltype.keyboard.clipboard.computeImageSampleSize
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class ClipboardBoundaryTest {
    @Test fun onlyGrantedContentUrisCanBeOpenedForExternalClipboardMedia() {
        assertFalse(canReadClipboardContent("file") { error("ローカルファイルを照会しない") })
        assertFalse(canReadClipboardContent("https") { error("ネットワーク URL をファイルとして開かない") })
        assertFalse(canReadClipboardContent("content") { false })
        assertTrue(canReadClipboardContent("content") { true })
    }

    @Test fun mediaMimeUsesOnlySpecificTypesSoFieldsDeclaringThemAcceptThePaste() {
        val notDecoded = { error("具体的な画像の型が分かれば実体をデコードしない") }
        fun mime(resolved: String?, vararg described: String, itemCount: Int = 1, decoded: () -> String? = { null }) =
            clipboardMediaMime(resolved, described.toList(), itemCount, decoded)
        assertEquals("image/jpeg", mime(" IMAGE/JPEG ", "text/uri-list", decoded = notDecoded))
        assertEquals("image/png", mime("application/octet-stream", "image/png", decoded = notDecoded))
        assertEquals("image/webp", mime(null, "text/uri-list", "image/webp", decoded = notDecoded))
        // ワイルドカード・URI の一覧・空白の型は採用せず、デコードで分かった具体的な型にする。
        assertEquals("image/png", mime("image/*", "image/*") { "image/png" })
        assertEquals("image/png", mime("application/octet-stream", "*/*") { "image/png" })
        assertEquals("image/gif", mime(" ", "text/uri-list") { "image/gif" })
        assertEquals("image/jpeg", mime(null, "*/*") { "IMAGE/JPEG" })
        // 画像でなければ、具体的な型か application/octet-stream。
        assertEquals("application/pdf", mime(null, "text/uri-list", "application/pdf"))
        assertEquals("application/octet-stream", mime(null, "text/uri-list"))
        assertEquals("application/octet-stream", mime(null, "*/*"))
        assertEquals("application/octet-stream", mime("image/*", "image/*") { "image/*" })
        assertEquals("application/octet-stream", mime("", " "))
        // 項目の getType は ClipDescription より優先し、複数の項目なら ClipDescription を使わない。
        assertEquals("application/pdf", mime("application/pdf", "image/png"))
        assertEquals("application/octet-stream", mime(null, "image/png", "application/pdf", itemCount = 2))
        assertEquals("image/png", mime(null, "application/pdf", itemCount = 2) { "image/png" })
    }

    @Test fun aMissingLibraryOrSymbolDisablesOnlyTheClipboardNativeCall() {
        for (exception in listOf(UnsatisfiedLinkError(), NoClassDefFoundError())) {
            var calls = 0
            var stopped = 0
            val native = ClipboardNativeCall({ calls++; throw exception }, { stopped++ })
            assertNull(native.invoke(byteArrayOf()))
            assertNull(native.invoke(byteArrayOf()))
            assertEquals(1, calls)
            assertEquals(1, stopped)
        }
    }

    @Test fun pillSamplingUsesTheActualDisplayBoundsForLargeAndOddSizedImages() {
        val limit = clipboardPillThumbnailPx(3f)
        assertEquals(54, limit)
        assertEquals(1, computeImageSampleSize(54, 54, limit, limit))
        assertEquals(4, computeImageSampleSize(109, 80, limit, limit))
        val width = 32769
        val height = 9599
        val sample = computeImageSampleSize(width, height, limit, limit)
        assertTrue((width - 1) / sample + 1 <= limit)
        assertTrue((height - 1) / sample + 1 <= limit)
    }
}
