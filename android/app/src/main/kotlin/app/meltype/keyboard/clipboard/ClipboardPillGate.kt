// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard.clipboard

/**
 * Clipboard chips are an opening/clear action, not a composition idle action.
 * Never re-arm on Enter, conversion commits, caret changes, or a candidate refresh.
 */
internal class ClipboardPillGate {
    private var eligible = false
    private var consumedCopyToken: String? = null
    @Volatile private var pendingDeletion: Any? = null

    /** Store only an opaque database ID and copy time, never clipboard content. */
    fun restoreConsumedCopyToken(token: String?) {
        consumedCopyToken = token
    }

    fun canOffer(copyId: Long, copiedAtMs: Long, nowMs: Long, maxOfferAgeMs: Long): Boolean =
        eligible && hasCandidate(copyId, copiedAtMs, nowMs, maxOfferAgeMs)

    fun hasCandidate(copyId: Long, copiedAtMs: Long, nowMs: Long, maxOfferAgeMs: Long): Boolean =
        copiedAtMs > 0L && nowMs >= copiedAtMs &&
            nowMs - copiedAtMs < maxOfferAgeMs &&
            consumedCopyToken != copyToken(copyId, copiedAtMs)

    /** Called only after the input connection confirms a successful paste. */
    fun pasted(copyId: Long, copiedAtMs: Long): String {
        val token = copyToken(copyId, copiedAtMs)
        consumedCopyToken = token
        edited()
        return token
    }

    companion object {
        private fun copyToken(id: Long, timestamp: Long): String = "$id:$timestamp"
    }

    fun opened(restarting: Boolean) {
        cancelDeletion()
        if (!restarting) eligible = true
    }

    fun windowShown(activatedView: Boolean, editorEmpty: () -> Boolean) {
        // onStartInputView を経ずに表示へ戻る端末でも、空欄なら候補を復帰させる。
        // 表示中の重複通知では入力済みの状態を変えない。
        if (activatedView && editorEmpty()) eligible = true
    }

    fun edited() {
        eligible = false
        cancelDeletion()
    }

    /** Re-arm only after a real deletion emptied the whole editor. */
    fun beginDeletion(hasCandidate: Boolean) {
        pendingDeletion = if (hasCandidate) Any() else null
    }

    fun deletionToCheck(selectionMayBeEmpty: Boolean): Any? =
        if (selectionMayBeEmpty) pendingDeletion else null

    fun isPending(ticket: Any): Boolean = pendingDeletion === ticket

    fun cancelDeletion() { pendingDeletion = null }

    fun confirmDeletion(ticket: Any, editorEmpty: Boolean): Boolean {
        if (!isPending(ticket) || !editorEmpty) return false
        cancelDeletion()
        eligible = true
        return true
    }

    fun closed() {
        edited()
    }

    fun visible(): Boolean = eligible
}
