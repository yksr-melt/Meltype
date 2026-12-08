// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard.clipboard

import android.content.ClipData
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.BitmapFactory
import android.net.Uri
import android.os.Process
import app.meltype.keyboard.core.coreDataDirectory
import org.json.JSONArray
import java.io.File
import java.io.IOException
import java.util.Locale
import java.util.UUID

internal class ClipboardMedia(private val context: Context) {
    val directory = File(coreDataDirectory(context), "clipboard-media")

    fun mediaFile(clip: HistoryClip): File? = clip.storedName?.let(::ownedFile)?.takeIf { it.isFile }

    fun ownedFile(name: String): File? =
        name.takeIf { runCatching { UUID.fromString(it).toString() == it }.getOrDefault(false) }
            ?.let { File(directory, it) }

    fun <T> transfer(
        clip: ClipData, canRead: () -> Boolean, ownCopy: Uri? = null,
        submit: (JSONArray) -> T,
    ): T? {
        // URI の権限があるうちにコピーする。Core に渡す前にも OS から読む量を制限する。
        val items = JSONArray()
        val staged = mutableListOf<File>()
        try {
            for (index in 0 until minOf(clip.itemCount, MAX_ITEMS)) {
                if (!canRead()) return null
                val item = clip.getItemAt(index)
                val uri = item.uri
                val readable = uri?.takeIf { candidate ->
                    canReadClipboardContent(candidate.scheme) {
                        // IME 自身が再コピーした URI は、外部クリップの権限付与とは別の経路。
                        candidate == ownCopy ||
                            context.checkUriPermission(candidate, Process.myPid(), Process.myUid(),
                                Intent.FLAG_GRANT_READ_URI_PERMISSION) == PackageManager.PERMISSION_GRANTED
                    }
                }
                val stored = readable?.let { stage(it, canRead) }
                if (stored != null) staged += stored
                val mime = stored?.let { file ->
                    clipboardMediaMime(runCatching { context.contentResolver.getType(readable) }.getOrNull(),
                        (0 until clip.description.mimeTypeCount).map(clip.description::getMimeType)) {
                        // 大きさだけを読むので、画素はデコードしない。
                        BitmapFactory.Options().apply { inJustDecodeBounds = true }
                            .also { runCatching { BitmapFactory.decodeFile(file.path, it) } }.outMimeType
                    }
                }
                val provider = readable?.authority?.let {
                    context.packageManager.resolveContentProvider(it, 0)?.packageName
                }
                val acceptedUri = readable ?: uri?.takeIf { it.scheme == "https" || it.scheme == "http" }
                items.put(clipboardJson(
                    "uri" to acceptedUri?.toString(), "text" to item.text?.toString()?.take(MAX_TEXT),
                    "html" to item.htmlText?.take(MAX_TEXT), "mime" to mime, "storedName" to stored?.name,
                    "fileName" to readable?.lastPathSegment, "providerPackage" to provider,
                ))
            }
            if (!canRead()) return null
            // 送信後は Core が履歴と照合して掃除する。応答を失っても保存済みの実体を消さない。
            staged.clear()
            return submit(items)
        } finally {
            // JNI が応答を返さなくても保存済みの可能性がある。送信前に中断した場合だけここで消す。
            staged.forEach { it.delete() }
        }
    }

    private fun stage(uri: Uri, canRead: () -> Boolean): File? {
        if (!directory.isDirectory && !directory.mkdirs()) return null
        val target = File(directory, UUID.randomUUID().toString())
        try {
            val source = context.contentResolver.openInputStream(uri) ?: return null
            source.use { input ->
                target.outputStream().use { output ->
                    val buffer = ByteArray(8192)
                    var size = 0
                    while (canRead()) {
                        val count = input.read(buffer)
                        if (count < 0 && size > 0) return target
                        if (count < 0 || size + count > MAX_MEDIA_BYTES) break
                        size += count
                        output.write(buffer, 0, count)
                    }
                }
            }
        } catch (_: IOException) {
        } catch (_: SecurityException) {
        }
        target.delete()
        return null
    }

    private companion object {
        const val MAX_MEDIA_BYTES = 16 * 1024 * 1024
        const val MAX_ITEMS = 8
        const val MAX_TEXT = 200_000
    }
}

/**
 * 取り込んだ実体の mime。入力欄は画像を画像の型で受け付けるので、提供元の getType、ClipDescription、
 * 実体のデコード (decoded) の順に画像の型を探す。提供元によっては、画像でも getType が application/octet-stream や
 * null を返し、ClipDescription も画像の型を持たない。画像でなければ提供元の型をそのまま使う。
 */
internal fun clipboardMediaMime(resolved: String?, described: List<String>, decoded: () -> String?): String? {
    val types = (listOfNotNull(resolved) + described).map { it.lowercase(Locale.ROOT) }
    return types.firstOrNull { it.startsWith("image/") }
        ?: decoded()?.lowercase(Locale.ROOT)?.takeIf { it.startsWith("image/") }
        ?: types.firstOrNull()
}

internal fun canReadClipboardContent(scheme: String?, hasReadPermission: () -> Boolean): Boolean =
    scheme == "content" && hasReadPermission()
