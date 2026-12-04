// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard

import app.meltype.keyboard.clipboard.legacyClipboardPayload
import app.meltype.keyboard.clipboard.legacyClipboardQuery
import app.meltype.keyboard.clipboard.legacyClipboardRow
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

class LegacyClipboardDbMigratorTest {
    @Test fun v1UsesAnAbsentCopySourceAndV2ReadsTheColumn() {
        assertTrue(legacyClipboardQuery(setOf("id", "kind")).contains("NULL AS source_package"))
        assertTrue(legacyClipboardQuery(setOf("id", "kind", "source_package")).endsWith("source_package FROM clips ORDER BY id"))
        val v1 = legacyClipboardRow(2, "text", "旧データ", null, "text/plain", null, null, 100, null)
        val v2 = legacyClipboardRow(3, "image", "画像", null, "image/png", "画像", "media-id", 200, "test.editor")
        val rows = listOf(v1, v2)
        val payload = legacyClipboardPayload(rows, false, 14, "3:200", hasLegacyDatabase = true)
        assertEquals(true, payload["hasLegacyDatabase"])
        assertEquals(null, v1["sourcePackage"])
        assertEquals("test.editor", v2["sourcePackage"])
        assertEquals("media-id", v2["storedName"])
        assertEquals(200L, v2["createdAtMs"])
        assertEquals(rows, payload["legacyClips"])
        assertEquals(true, payload["hasExistingClips"])
        assertEquals(false, payload["legacyEnabled"])
        assertEquals(14, payload["legacyRetentionDays"])
        assertEquals("3:200", payload["legacyConsumedCopyToken"])
    }

    @Test fun emptyInstallDoesNotInventLegacySettingsOrClips() {
        val payload = legacyClipboardPayload(emptyList(), null, null, null, hasLegacyDatabase = false)
        assertEquals(false, payload["hasLegacyDatabase"])
        assertEquals(false, payload["hasExistingClips"])
        assertEquals(null, payload["legacyEnabled"])
    }
}
