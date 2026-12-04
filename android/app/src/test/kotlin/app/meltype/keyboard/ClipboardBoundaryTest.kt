// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard

import app.meltype.keyboard.clipboard.ClipboardNativeCall
import app.meltype.keyboard.clipboard.canReadClipboardContent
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
