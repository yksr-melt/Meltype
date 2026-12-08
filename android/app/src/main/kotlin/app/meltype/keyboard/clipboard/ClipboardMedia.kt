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
                        (0 until clip.description.mimeTypeCount).map(clip.description::getMimeType), clip.itemCount) {
                        // 大きさだけを読むので、画素はデコードしない。
                        val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
                        runCatching { BitmapFactory.decodeFile(file.path, bounds) }
                        bounds.outMimeType.takeIf { bounds.outWidth > 0 && bounds.outHeight > 0 }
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
 * 取り込んだ実体の mime。項目の getType、ClipDescription (described)、実体のデコード (decoded) の順に具体的な型を探す。
 * ClipDescription は ClipData 全体の型なので、項目の型として使えるのは項目が 1 つのときだけ。
 * 入力欄は具体的な型 (image/png など) だけを宣言することがあり、ワイルドカードの型では貼り付けられない。
 * 提供元によっては、画像でも getType が application/octet-stream・image/星印・null を返し、ClipDescription も
 * text/uri-list だけになる。具体的な型が分からなければ application/octet-stream にする。
 */
internal fun clipboardMediaMime(
    resolved: String?, described: List<String>, itemCount: Int, decoded: () -> String?,
): String {
    fun isImage(type: String) = type.startsWith("image/")
    val listed = if (itemCount == 1) described.mapNotNull(::specificMime) else emptyList()
    val declared = specificMime(resolved) ?: listed.firstOrNull(::isImage) ?: listed.firstOrNull()
    if (declared != null && isImage(declared)) return declared
    return specificMime(decoded())?.takeIf(::isImage) ?: declared ?: GENERIC_MIME
}

private const val GENERIC_MIME = "application/octet-stream"

/** 実体の種類を表す具体的な型。ワイルドカード・URI の一覧・中身の分からない型は null。 */
private fun specificMime(type: String?): String? = type?.trim()?.lowercase(Locale.ROOT)?.takeIf {
    it.isNotEmpty() && '*' !in it && it != "text/uri-list" && it != GENERIC_MIME
}

internal fun canReadClipboardContent(scheme: String?, hasReadPermission: () -> Boolean): Boolean =
    scheme == "content" && hasReadPermission()
