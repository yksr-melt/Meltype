// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard.clipboard

import android.Manifest
import android.content.Context
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.provider.MediaStore

/** Opt-in, locally queried screenshots. No photo scan before explicit user consent. */
class RecentScreenshotSource(private val context: Context) {
    data class Screenshot(val id: Long, val uri: Uri, val capturedAtMs: Long)
    private val prefs = context.getSharedPreferences("screenshot_suggestions", Context.MODE_PRIVATE)

    fun enabled(): Boolean = prefs.getBoolean("enabled", false) && hasFullImageAccess()

    fun setEnabled(value: Boolean) {
        prefs.edit().putBoolean("enabled", value).apply()
    }

    fun hasFullImageAccess(): Boolean {
        val permission = if (Build.VERSION.SDK_INT >= 33)
            Manifest.permission.READ_MEDIA_IMAGES else Manifest.permission.READ_EXTERNAL_STORAGE
        return context.checkSelfPermission(permission) == PackageManager.PERMISSION_GRANTED
    }

    /** The Android 14 screenshot callback is per Activity and does not return an image.
     * MediaStore is the only supported way to access recent screenshot pixels, with consent.
     */
    fun newestRecent(allowedFromMs: Long, lastId: Long): Screenshot? {
        if (!enabled()) return null
        val pathColumn = screenshotPathColumn(Build.VERSION.SDK_INT)
        val columns = arrayOf(
            MediaStore.Images.Media._ID,
            MediaStore.Images.Media.DISPLAY_NAME,
            pathColumn,
            MediaStore.Images.Media.DATE_ADDED,
            MediaStore.Images.Media.DATE_TAKEN,
        )
        val now = System.currentTimeMillis()
        val core = ClipboardAccess.get(context).core
        val after = allowedFromMs / 1000L
        return try {
            context.contentResolver.query(
                MediaStore.Images.Media.EXTERNAL_CONTENT_URI,
                columns,
                MediaStore.Images.Media.DATE_ADDED + " >= ?",
                arrayOf(after.toString()),
                MediaStore.Images.Media.DATE_ADDED + " DESC",
            )?.use { cursor ->
                val idIndex = cursor.getColumnIndexOrThrow(MediaStore.Images.Media._ID)
                val nameIndex = cursor.getColumnIndexOrThrow(MediaStore.Images.Media.DISPLAY_NAME)
                val pathIndex = cursor.getColumnIndexOrThrow(pathColumn)
                val dateIndex = cursor.getColumnIndexOrThrow(MediaStore.Images.Media.DATE_ADDED)
                val takenIndex = cursor.getColumnIndexOrThrow(MediaStore.Images.Media.DATE_TAKEN)
                var examined = 0
                while (cursor.moveToNext() && examined++ < 60) {
                    val name = cursor.getString(nameIndex).orEmpty()
                    val path = cursor.getString(pathIndex).orEmpty()
                    val folder = if (Build.VERSION.SDK_INT >= 29) path else path.substringBeforeLast('/', "")
                    val added = cursor.getLong(dateIndex) * 1000L
                    // 登録が遅れた画像も、撮影時刻が分かれば撮影した入力欄の保護を適用できる。
                    val captured = cursor.getLong(takenIndex).takeIf { it > 0L } ?: added
                    val id = cursor.getLong(idIndex)
                    if (core.checkScreenshot(name, folder, id, captured, now, allowedFromMs, lastId)) {
                        return@use Screenshot(id, android.content.ContentUris.withAppendedId(
                            MediaStore.Images.Media.EXTERNAL_CONTENT_URI, id), captured)
                    }
                }
                null
            }
        } catch (_: SecurityException) { null }
          catch (_: RuntimeException) { null }
    }

    companion object {
        // API 28 まではフォルダーを絶対パスから読む。RELATIVE_PATH は API 29 で追加された。
        @Suppress("DEPRECATION")
        internal fun screenshotPathColumn(sdkInt: Int): String =
            if (sdkInt >= 29) MediaStore.Images.Media.RELATIVE_PATH else MediaStore.Images.Media.DATA

        fun requiredPermissions(sdkInt: Int = Build.VERSION.SDK_INT): Array<String> = when {
            sdkInt >= 34 -> arrayOf(
                Manifest.permission.READ_MEDIA_IMAGES,
                Manifest.permission.READ_MEDIA_VISUAL_USER_SELECTED,
            )
            sdkInt >= 33 -> arrayOf(Manifest.permission.READ_MEDIA_IMAGES)
            else -> arrayOf(Manifest.permission.READ_EXTERNAL_STORAGE)
        }

    }
}
