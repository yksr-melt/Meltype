// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard.clipboard

import android.content.Context
import android.database.sqlite.SQLiteDatabase
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.nio.file.Files
import java.nio.file.StandardCopyOption.ATOMIC_MOVE

/** 個人版の DB を読み取り専用で開く。Core が永続化を確認した後に旧ファイルを片付ける。 */
internal class LegacyClipboardDbMigrator(private val context: Context, private val core: CoreClipboardClient) {
    private val oldMedia = File(context.noBackupFilesDir, "clipboard-media")
    private val media = ClipboardMedia(context)

    fun migrate(state: ClipboardState): ClipboardState {
        val dbFile = context.getDatabasePath(DATABASE)
        val migrated = if (state.legacyMigrated) state else {
            val clips = if (dbFile.isFile) readClips(dbFile) else emptyList()
            val settings = context.getSharedPreferences("clipboard_settings", Context.MODE_PRIVATE)
            val enabled = if ("access_allowed" in settings.all) settings.getBoolean("access_allowed", false) else null
            val days = if ("retention_days" in settings.all) settings.getInt("retention_days", 0) else null
            val token = context.getSharedPreferences("clipboard_pill", Context.MODE_PRIVATE).getString("consumed_copy", null)
            core.finishMigration(JSONObject(legacyClipboardPayload(clips, enabled, days, token)))
        }
        if (migrated.legacyMigrated && (!dbFile.exists() || context.deleteDatabase(DATABASE))) {
            oldMedia.deleteRecursively()
        }
        return migrated
    }

    private fun readClips(dbFile: File): List<Map<String, Any?>> =
        SQLiteDatabase.openDatabase(dbFile.path, null, SQLiteDatabase.OPEN_READONLY or SQLiteDatabase.NO_LOCALIZED_COLLATORS).use { db ->
            val columns = db.rawQuery("PRAGMA table_info(clips)", null).use { cursor ->
                val name = cursor.getColumnIndexOrThrow("name")
                buildSet { while (cursor.moveToNext()) add(cursor.getString(name)) }
            }
            val rows = mutableListOf<Map<String, Any?>>()
            db.rawQuery(legacyClipboardQuery(columns), null).use { cursor ->
                while (cursor.moveToNext()) {
                    val stored = cursor.getString(6)
                    if (stored != null) stageMedia(stored)
                    rows.add(legacyClipboardRow(
                        cursor.getLong(0), cursor.getString(1), cursor.getString(2), cursor.getString(3),
                        cursor.getString(4), cursor.getString(5), stored, cursor.getLong(7), cursor.getString(8),
                    ))
                }
            }
            rows
        }

    private fun stageMedia(name: String) {
        val target = media.ownedFile(name) ?: throw IOException("旧メディアのファイル名が正しくありません。")
        if (target.isFile) return
        if (!media.directory.isDirectory && !media.directory.mkdirs()) throw IOException("メディアのフォルダーを作れませんでした。")
        // 旧 DB と実体を残したままコピーする。中断時は宛先に書きかけの UUID ファイルを残さない。
        val temporary = File.createTempFile("clipboard-migration-", ".tmp", media.directory)
        try {
            File(oldMedia, name).copyTo(temporary, overwrite = true)
            Files.move(temporary.toPath(), target.toPath(), ATOMIC_MOVE)
        } finally {
            temporary.delete()
        }
    }

    private companion object { const val DATABASE = "clipboard_history.db" }
}

internal fun legacyClipboardQuery(columns: Set<String>): String {
    val source = if ("source_package" in columns) "source_package" else "NULL AS source_package"
    return "SELECT id, kind, text, html, mime, file_name, stored_name, created_at, $source FROM clips ORDER BY id"
}

internal fun legacyClipboardRow(
    id: Long, kind: String, text: String, html: String?, mime: String, fileName: String?,
    storedName: String?, createdAt: Long, sourcePackage: String?,
): Map<String, Any?> = mapOf(
    "id" to id, "kind" to kind, "text" to text, "html" to html, "mime" to mime,
    "fileName" to fileName, "storedName" to storedName, "createdAtMs" to createdAt, "sourcePackage" to sourcePackage,
)

internal fun legacyClipboardPayload(rows: List<Map<String, Any?>>, enabled: Boolean?, days: Int?, token: String?) =
    mapOf(
        "op" to "finishMigration", "hasExistingClips" to rows.isNotEmpty(), "legacyClips" to rows,
        "legacyEnabled" to enabled, "legacyRetentionDays" to days, "legacyConsumedCopyToken" to token,
    )
