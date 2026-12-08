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

    @Test fun mediaMimePrefersAnImageTypeFromTheProviderTheDescriptionOrTheDecodedFile() {
        val notDecoded = { error("型が分かれば実体をデコードしない") }
        assertEquals("image/jpeg", clipboardMediaMime("IMAGE/JPEG", listOf("text/uri-list"), notDecoded))
        assertEquals("image/png", clipboardMediaMime("application/octet-stream", listOf("image/png"), notDecoded))
        assertEquals("image/webp", clipboardMediaMime(null, listOf("text/uri-list", "image/webp"), notDecoded))
        // 型のない画像は、デコードで分かった型で記録する。
        assertEquals("image/png", clipboardMediaMime("application/octet-stream", listOf("*/*")) { "image/png" })
        assertEquals("image/gif", clipboardMediaMime(null, emptyList()) { "image/gif" })
        // 画像でなければ提供元の型のまま記録する。
        assertEquals("application/pdf", clipboardMediaMime(null, listOf("application/pdf")) { null })
        assertEquals("application/octet-stream", clipboardMediaMime("application/octet-stream", listOf("*/*")) { null })
        assertNull(clipboardMediaMime(null, emptyList()) { null })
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
