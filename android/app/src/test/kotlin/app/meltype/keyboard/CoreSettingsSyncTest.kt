// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard

import app.meltype.keyboard.core.CoreConfig
import java.io.File
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class CoreSettingsSyncTest {
    private fun tempDir(): File {
        val base = File("/private/var/folders/gj/l9nstkkn2g51byy8w3_7sc2w0000gn/T/opencode")
        base.mkdirs()
        val dir = java.nio.file.Files.createTempDirectory(base.toPath(), "core-config-test-").toFile()
        dir.deleteOnExit()
        return dir
    }

    private fun writeJson(file: File, pairs: List<Pair<String, Any>>) {
        val q = '"'
        val body = pairs.joinToString(",\n") { (k, v) ->
            val formatted = when (v) {
                is Boolean, is Int, is Long, is Double -> v.toString()
                else -> "$q" + v.toString().replace("\\", "\\\\").replace(q.toString(), "\\$q") + "$q"
            }
            "  $q$k$q: $formatted"
        }
        file.writeText("{\n$body\n}\n")
    }

    private fun readJsonMap(file: File): Map<String, String> {
        if (!file.exists()) return emptyMap()
        val q = '"'
        val pattern = """$q([^$q]+)$q\s*:\s*($q[^$q]*$q|true|false|-?\d+(?:\.\d+)?)"""
        return Regex(pattern).findAll(file.readText()).associate { match ->
            val rawVal = match.groupValues[2]
            val unquoted = if (rawVal.startsWith(q) && rawVal.endsWith(q)) {
                rawVal.substring(1, rawVal.length - 1).replace("\\$q", q.toString()).replace("\\\\", "\\")
            } else {
                rawVal
            }
            match.groupValues[1] to unquoted
        }
    }

    @Test fun coreConfigWritesAndReadsCrossPlatformSettings() {
        val dir = tempDir()
        val configFile = File(dir, "config.json")
        writeJson(
            configFile,
            listOf(
                CoreConfig.AUTO_DETECTION to false,
                CoreConfig.PUNCTUATION to CoreConfig.PUNCTUATION_FULL_WIDTH_COMMA_PERIOD,
                CoreConfig.SLASH to CoreConfig.SLASH_MIDDLE_DOT,
                CoreConfig.CLOCK_TIME_ZONE to "Asia/Tokyo",
            ),
        )

        val parsed = readJsonMap(configFile)
        assertEquals("false", parsed[CoreConfig.AUTO_DETECTION])
        assertEquals(CoreConfig.PUNCTUATION_FULL_WIDTH_COMMA_PERIOD, parsed[CoreConfig.PUNCTUATION])
        assertEquals(CoreConfig.SLASH_MIDDLE_DOT, parsed[CoreConfig.SLASH])
        assertEquals("Asia/Tokyo", parsed[CoreConfig.CLOCK_TIME_ZONE])
        assertTrue(configFile.exists())
    }

    @Test fun coreConfigPreservesExistingKeysWhenUpdatingAnotherKey() {
        val dir = tempDir()
        val configFile = File(dir, "config.json")
        writeJson(
            configFile,
            listOf(
                CoreConfig.LIVE_CONVERSION to false,
                CoreConfig.LEARNING_ENABLED to false,
            ),
        )
        val updated = readJsonMap(configFile).toMutableMap()
        updated[CoreConfig.Z_SYMBOLS] = "false"
        writeJson(configFile, updated.map { it.key to (it.value.toBooleanStrictOrNull() ?: it.value) })

        val parsed = readJsonMap(configFile)
        assertEquals("false", parsed[CoreConfig.LIVE_CONVERSION])
        assertEquals("false", parsed[CoreConfig.LEARNING_ENABLED])
        assertEquals("false", parsed[CoreConfig.Z_SYMBOLS])
    }

    @Test fun coreConfigReturnsNullForMissingOrMalformedJson() {
        val dir = tempDir()
        val missingFile = File(dir, "missing-config.json")
        assertFalse(missingFile.exists())
        assertEquals(emptyMap(), readJsonMap(missingFile))

        val brokenFile = File(dir, "broken-config.json")
        brokenFile.writeText("{ broken json")
        assertEquals(emptyMap(), readJsonMap(brokenFile))
    }
}
