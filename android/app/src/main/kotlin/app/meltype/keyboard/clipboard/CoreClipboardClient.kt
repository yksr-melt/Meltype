// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard.clipboard

import android.content.Context
import app.meltype.keyboard.core.NativeApi
import app.meltype.keyboard.core.coreDataDirectory
import org.json.JSONArray
import org.json.JSONObject
import java.io.IOException
import java.net.InetAddress
import java.util.concurrent.atomic.AtomicBoolean

/** Core の履歴を操作する。IME のメインスレッドからは呼ばない。 */
internal class CoreClipboardClient(context: Context, onNativeUnavailable: () -> Unit) {
    private val directory = coreDataDirectory(context).absolutePath.encodeToByteArray()
    private val native = ClipboardNativeCall(
        { request -> NativeApi.clipboard(directory, request) },
        onNativeUnavailable,
    )

    fun state() = call("getState").state()
    fun setEnabled(enabled: Boolean, now: Long) = call("setEnabled", "enabled" to enabled, "nowMs" to now).state()
    fun setRetention(days: Int) = call("setRetention", "days" to days).state()
    fun finishMigration(payload: JSONObject) = call(payload).state()
    fun list() = call("list").getJSONArray("clips").objects().map(HistoryClip::fromJson)
    fun get(id: Long) = call("get", "id" to id).optJSONObject("clip")?.let(HistoryClip::fromJson)
    fun prune() { call("prune") }
    fun delete(id: Long, generation: Long) = call("delete", "id" to id, "observedGeneration" to generation).getBoolean("ok")
    fun edit(id: Long, text: String, generation: Long) = call(
        "edit", "id" to id, "text" to text, "observedGeneration" to generation, allowRejection = true,
    ).getBoolean("ok")

    fun cleanLink(id: Long, generation: Long): CleanedLink? {
        val response = call("cleanLink", "id" to id, "observedGeneration" to generation)
        return if (response.getBoolean("ok")) CleanedLink(response.getString("normalizedText"), response.stringOrNull("sourcePackage"))
        else null
    }

    fun registerInternalCopy(token: String, source: String?) {
        call("registerInternalCopy", "token" to token, "sourcePackage" to source)
    }

    fun enterEditor(source: String?) { call("enterEditor", "sourcePackage" to source) }
    fun leaveEditor() { call("leaveEditor") }
    fun consumePill(clip: HistoryClip) { call("consumePill", "id" to clip.id, "createdAtMs" to clip.createdAt) }

    fun capture(
        observed: ClipboardState, items: JSONArray, copiedAt: Long, atCopy: ClipboardFieldState?,
        current: ClipboardFieldState?, selfPackage: String, internalToken: String?, osAllowed: Boolean, sensitive: Boolean = false,
    ): Boolean = call(
        "capture", "observedGeneration" to observed.generation, "observedEnabled" to observed.enabled,
        "copiedAtMs" to copiedAt, "fieldAtCopy" to atCopy?.toJson(), "fieldNow" to current?.toJson(),
        "selfPackage" to selfPackage, "internalToken" to internalToken, "osAllowed" to osAllowed,
        "isSensitive" to sensitive, "items" to items,
    ).getBoolean("saved")

    fun checkLink(url: String) = call("checkLinkUrl", "url" to url)
    fun checkLinkAddresses(addresses: List<InetAddress>) = call(
        "checkLinkAddresses", "addresses" to JSONArray(addresses.map { it.hostAddress }),
    ).getBoolean("safe")
    fun parseLinkHtml(html: String) = call("parseLinkHtml", "html" to html)
    fun checkScreenshot(name: String, folder: String, id: Long, capturedAt: Long, now: Long, allowedFrom: Long, lastId: Long) = call(
        "checkScreenshot", "name" to name, "folder" to folder, "id" to id,
        "capturedAtMs" to capturedAt, "nowMs" to now, "allowedFromMs" to allowedFrom, "lastId" to lastId,
    ).getBoolean("eligible")

    private fun call(op: String, vararg args: Pair<String, Any?>, allowRejection: Boolean = false) =
        call(clipboardJson("op" to op, *args), allowRejection)

    private fun call(request: JSONObject, allowRejection: Boolean = false): JSONObject {
        val result = native.invoke(request.toString().encodeToByteArray())
            ?: throw IOException("クリップボードの処理に失敗しました。")
        return JSONObject(result.decodeToString()).also {
            if (!allowRejection && !it.isNull("error")) throw IOException("クリップボードの処理に失敗しました。")
        }
    }

    private fun JSONObject.state(): ClipboardState {
        val state = getJSONObject("state")
        val options = state.getJSONArray("retentionOptions")
        return ClipboardState(
            enabled = if (state.isNull("enabled")) null else state.getBoolean("enabled"),
            generation = state.getLong("generation"), enabledAtMs = state.getLong("enabledAtMs"),
            legacyMigrated = state.getBoolean("legacyMigrated"), retentionDays = state.getInt("retentionDays"),
            retentionMs = state.getLong("retentionMs"), retentionOptions = List(options.length(), options::getInt),
            consumedCopyToken = state.stringOrNull("consumedCopyToken"), pillMaxOfferAgeMs = state.getLong("pillMaxOfferAgeMs"),
        )
    }
}

/** NativeApi の初期化とシンボル解決は呼び出し時に失敗することがある。 */
internal class ClipboardNativeCall(
    private val call: (ByteArray) -> ByteArray?,
    private val stopped: () -> Unit,
) {
    private val unavailable = AtomicBoolean()

    fun invoke(request: ByteArray): ByteArray? {
        if (unavailable.get()) return null
        return try {
            call(request)
        } catch (_: LinkageError) {
            if (unavailable.compareAndSet(false, true)) stopped()
            null
        }
    }
}

internal data class ClipboardState(
    val enabled: Boolean? = null,
    val generation: Long = 0,
    val enabledAtMs: Long = 0,
    val legacyMigrated: Boolean = false,
    val retentionDays: Int = 0,
    val retentionMs: Long = 0,
    val retentionOptions: List<Int> = emptyList(),
    val consumedCopyToken: String? = null,
    val pillMaxOfferAgeMs: Long = 0,
)

internal data class CleanedLink(val text: String, val sourcePackage: String?)

data class HistoryClip(
    val id: Long,
    val kind: String,
    val text: String,
    val html: String?,
    val mime: String,
    val fileName: String?,
    val storedName: String?,
    val createdAt: Long,
    val sourcePackage: String? = null,
    val canCleanUrl: Boolean = false,
    val isMedia: Boolean = false,
) {
    // キャッシュの描画と貼り付け時にも、Core が返した保存期間で期限を照合する。
    fun isRetained(nowMs: Long, retentionMs: Long) = createdAt >= nowMs - retentionMs

    companion object {
        fun fromJson(clip: JSONObject) = HistoryClip(
            clip.getLong("id"), clip.getString("kind"), clip.getString("text"), clip.stringOrNull("html"),
            clip.getString("mime"), clip.stringOrNull("fileName"), clip.stringOrNull("storedName"),
            clip.getLong("createdAtMs"), clip.stringOrNull("sourcePackage"), clip.getBoolean("canCleanUrl"),
            clip.getBoolean("isMedia"),
        )
    }
}

internal fun JSONObject.stringOrNull(key: String): String? = if (isNull(key)) null else getString(key)
internal fun JSONArray.objects() = List(length(), ::getJSONObject)
internal fun clipboardJson(vararg values: Pair<String, Any?>) =
    JSONObject().apply { values.forEach { (name, value) -> put(name, value ?: JSONObject.NULL) } }
