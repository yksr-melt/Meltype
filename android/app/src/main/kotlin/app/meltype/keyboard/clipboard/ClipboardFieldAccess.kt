// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard.clipboard

import android.text.InputType
import app.meltype.keyboard.input.fieldPolicy

/** OS から得た入力欄の事実。ID は EditorInfo の通知単位で、同一アプリ内の移動も区別する。 */
internal data class ClipboardFieldState(
    val isNoField: Boolean, val isPassword: Boolean, val isPrivate: Boolean,
    val packageName: String?, val editorId: Long, val viewId: Int? = null,
) {
    // 保護欄では OS のクリップボード自体を読まず、メインスレッドで表示も抑止する。
    val isBlocked get() = isPassword || isPrivate

    fun toJson() = clipboardJson(
        "isNoField" to isNoField, "isPassword" to isPassword, "isPrivate" to isPrivate,
        "packageName" to packageName, "editorId" to editorId,
    )
}

internal fun clipboardField(inputType: Int, imeOptions: Int, packageName: String?, editorId: Long, viewId: Int? = null): ClipboardFieldState {
    val policy = fieldPolicy(inputType, imeOptions)
    return ClipboardFieldState(inputType == InputType.TYPE_NULL, policy.isPassword, policy.isPrivate, packageName, editorId, viewId)
}


/** 入力欄の事実と、入力ビューの表示状態を一緒に更新する。バックグラウンドのコピーは同じスナップショットを読む。 */
internal class ClipboardFieldSession {
    data class Transition(
        val fieldChanged: Boolean = false,
        val leftBlockedField: Boolean = false,
        val clearTransientUi: Boolean = false,
        val activatedView: Boolean = false,
    )

    private data class State(val field: ClipboardFieldState? = null, val viewActive: Boolean = false)

    @Volatile private var state = State()
    private var nextEditorId = 0L

    val field get() = state.field
    val viewField get() = state.let { if (it.viewActive) it.field?.takeUnless(ClipboardFieldState::isBlocked) else null }
    val showsClipboardButton get() = viewField != null

    fun onStartInput(inputType: Int, imeOptions: Int, packageName: String?, restarting: Boolean, viewId: Int? = null): Transition =
        update(inputType, imeOptions, packageName, viewId, state.viewActive && restarting, sameEditor = restarting)

    fun onStartInputView(inputType: Int, imeOptions: Int, packageName: String?, restarting: Boolean, viewId: Int? = null): Transition =
        update(inputType, imeOptions, packageName, viewId, viewActive = true, sameEditor = true, clearUi = !restarting)

    fun onWindowShown(
        inputViewShown: Boolean, inputType: Int?, imeOptions: Int?, packageName: String?, viewId: Int? = null,
    ): Transition =
        if (inputViewShown && inputType != null && imeOptions != null)
            update(inputType, imeOptions, packageName, viewId, viewActive = true, sameEditor = true)
        else Transition()

    fun onFinishInputView(): Transition {
        // ビューを閉じても、OS が入力欄を切り替えるまでコピー通知には元の欄の事実を渡す。
        state = state.copy(viewActive = false)
        return Transition(clearTransientUi = true)
    }

    fun onFinishInput(): Transition {
        val previous = state.field
        state = State()
        return Transition(fieldChanged = previous != null, leftBlockedField = previous?.isBlocked == true, clearTransientUi = true)
    }

    private fun update(
        inputType: Int, imeOptions: Int, packageName: String?, viewId: Int?, viewActive: Boolean,
        sameEditor: Boolean, clearUi: Boolean = false,
    ): Transition {
        val previous = state
        val facts = clipboardField(inputType, imeOptions, packageName, previous.field?.editorId ?: 0, viewId)
        val changed = !sameEditor || facts != previous.field
        val field = if (changed) facts.copy(editorId = ++nextEditorId) else requireNotNull(previous.field)
        state = State(field, viewActive)
        return Transition(
            fieldChanged = changed,
            leftBlockedField = changed && previous.field?.isBlocked == true,
            clearTransientUi = clearUi || changed || field.isBlocked,
            activatedView = viewActive && !previous.viewActive && !field.isBlocked,
        )
    }
}
