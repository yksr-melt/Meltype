// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard.core

import org.json.JSONArray
import org.json.JSONObject

// Core (src/Meltype.Core/Ime) とのやり取りの JSON。出来事 (ImeEvent) を作り、応答 (ImeOutput) を読むのはこのファイルだけ。
// FrontProtocolTests (src/Meltype.Core.Tests) がこのファイルから読む項目の名前を取り出して、Core が出す項目と突き合わせる。
// Core は知らない項目のある出来事を受け持たないので、ImeProtocol.cs に無い項目を入れない。

/**
 * 入力欄の事実 (ImeField)。[before] は確定した文字のうち、キャレット (変換中なら変換中の文字) より前。
 * [selection] は選択している文字 (無ければ null)。[app] は入力欄のアプリのパッケージ名 (EditorInfo.packageName。アプリ別設定の名前)。
 */
internal data class ImeFieldFacts(
    val before: String?,
    val after: String?,
    val composing: Boolean,
    val traits: List<String> = emptyList(),
    val canRemove: Boolean = true,
    val selection: String? = null,
    val app: String? = null,
    val showTypingCandidates: Boolean = true,
)

/** 確定する文字。[removeBefore] があれば、キャレットの前のその長さ (UTF-16) を消してから [text] を入れる (照合は Core が済ませている)。 */
internal data class ImeCommit(val text: String, val removeBefore: String?, val moveCaretBack: Int)

/** 一覧は 1 つだけ (変換の候補か予測変換の候補か)。CandidateClicked の番号はこの [items] の番号。 */
internal data class ImeCandidates(
    val items: List<String>,
    val selected: Int,
    val notes: List<String?> = emptyList(),
    val colors: List<String?> = emptyList(),
    val numbered: Boolean = false,
    val selectedMeaning: String? = null,
    val meaningDelayMs: Int = 1500,
)

/**
 * 変換中の表示。[clauses] は変換中の文節 (変換していなければ空)、[selectedClause] は候補の一覧を出している文節の番号。
 * [typedKeys]・[spellingSuggestion]・[hint] は物理キーボード時の候補ポップアップ補助行に使う (macOS / Windows TSF と同じ)。
 */
internal data class ImeView(
    val text: String,
    val converting: Boolean,
    val candidates: ImeCandidates?,
    val clauses: List<String> = emptyList(),
    val selectedClause: Int = 0,
    val typedKeys: String? = null,
    val spellingSuggestion: String? = null,
    val hint: String = "",
) {
    /** 補助行 (打ったローマ字・訂正提案・文脈ヒント) を macOS 版と同じ全角スペース区切りで連結する。 */
    fun guideText(): String =
        listOfNotNull(typedKeys, spellingSuggestion, hint)
            .filter { it.isNotEmpty() }
            .joinToString("　")

    /** 物理キーボード用の候補・ローマ字ポップアップに出す内容があるか (macOS InputController と同条件)。 */
    fun hasPopupContent(): Boolean =
        text.isNotEmpty() && (guideText().isNotEmpty() || candidates?.items?.isNotEmpty() == true)
}

/**
 * [japanese] は、打ったら効く言語モードが日本語か (state.languageMode。受け持たない入力欄では英数)。
 * [altKeys] は、左右の Alt 単独押しの通知を Core が求めているか (state.capture.altKeys)。
 */
internal data class ImeResult(
    val consumed: Boolean,
    val commits: List<ImeCommit>,
    val view: ImeView?,
    val japanese: Boolean,
    val altKeys: Boolean = false,
)

internal object ImeJson {
    /** ImeHost.Version と同じ。 */
    private const val VERSION = 1

    /** Android の入力欄はすべて 1 つの ImeHost の、この 1 つのインスタンスで受け持つ。 */
    private const val INSTANCE = "android"

    /** 文字を入れるキー。vk は付けない (Core が文字から決める)。 */
    fun characterKey(ch: Int, shift: Boolean, field: ImeFieldFacts): String =
        event("KeyPressed", field) { put("key", JSONObject().put("ch", ch).put("shift", shift)) }

    /** Windows の仮想キーコード (Core の VirtualKeys と同じ値)。 */
    const val VK_RETURN = 0x0D
    const val VK_LEFT = 0x25
    const val VK_RIGHT = 0x27

    /** 文字の無いキー (Back 0x08・Enter 0x0D・→ 0x27 など)。vk は Windows の仮想キーコード。[shift] は Shift を押したまま。 */
    fun virtualKey(vk: Int, field: ImeFieldFacts, shift: Boolean = false): String =
        event("KeyPressed", field) { put("key", JSONObject().put("vk", vk).apply { if (shift) put("shift", true) }) }

    /** 物理キーボードのキー押下。Windows / Mac / Linux のフロントと同じ項目 (ImeKey) で Core へ渡す。 */
    fun hardwareKey(
        vk: Int,
        ch: Int,
        scanCode: Int,
        shift: Boolean,
        ctrl: Boolean,
        alt: Boolean,
        command: Boolean,
        capsLock: Boolean,
        repeat: Boolean,
        field: ImeFieldFacts,
    ): String = event("KeyPressed", field) {
        put(
            "key",
            JSONObject().apply {
                put("vk", vk)
                put("ch", ch)
                // Android の KeyEvent.scanCode は Linux の evdev キーコードと一致する (JIS かな配列等の物理位置判定に使う)。
                if (scanCode > 0) {
                    put("physical", JSONObject().put("type", "Evdev").put("code", scanCode))
                }
                if (shift) put("shift", true)
                if (ctrl) put("ctrl", true)
                if (alt) put("alt", true)
                if (command) put("command", true)
                if (capsLock) put("capsLock", true)
                if (repeat) put("repeat", true)
            },
        )
    }

    /** 左右の Alt 単独押しの解放通知 (ImeEvent.KeyReleased)。 */
    fun keyReleased(vk: Int, interrupted: Boolean, field: ImeFieldFacts?): String =
        event("KeyReleased", field) {
            put("key", JSONObject().put("vk", vk).put("interrupted", interrupted))
        }

    /** 未確定の内容を確定させる。確定する文字は応答で返る。 */
    fun commitRequested(field: ImeFieldFacts?, focusLeft: Boolean = false): String =
        event("CommitRequested", field) { put("caret", caret(focusLeft = focusLeft)) }

    /** 変換中の文字を、入力欄が表示のまま確定した (入力欄が替わった・閉じた)。応答では確定しない。 */
    fun committedByApp(field: ImeFieldFacts?, focusLeft: Boolean = false): String =
        event("CommittedByApp", field) { put("caret", caret(focusLeft = focusLeft)) }

    /** 入力欄に入った。 */
    fun focusEntered(field: ImeFieldFacts?): String =
        event("CaretMoved", field) { put("caret", caret(focusEntered = true)) }

    /** キーボードが書き換えていないのに、キャレットが動いた (タップ・矢印キー・アプリの編集)。 */
    fun caretMoved(field: ImeFieldFacts?): String =
        event("CaretMoved", field) { put("caret", caret()) }

    /** あa のキー: 日本語 ⇔ 英数を切り替える。 */
    fun modeToggleRequested(field: ImeFieldFacts?): String = event("ModeToggleRequested", field) {}

    /** 空白キーの長押しのメニューで日本語を選んだ。 */
    fun japaneseModeSelected(field: ImeFieldFacts?): String = event("JapaneseModeSelected", field) {}

    /** 空白キーの長押しのメニューで英語を選んだ。 */
    fun alphanumericModeSelected(field: ImeFieldFacts?): String = event("AlphanumericModeSelected", field) {}

    /** 裏で動いていた変換が終わった。Core は結果で変換中の表示を作り直す。 */
    fun conversionFinished(field: ImeFieldFacts?): String = event("ConversionFinished", field) {}

    /**
     * 前の応答の一覧の [index] 番目をタップした。
     * [commitThroughClause] が true のときはその文節まで確定 (ソフトキーボード)、false のときは選択のみ (物理キーボード / デスクトップ版と同じ)。
     */
    fun candidateClicked(index: Int, field: ImeFieldFacts?, commitThroughClause: Boolean = true): String =
        event("CandidateClicked", field) {
            put("index", index)
            if (commitThroughClause) put("commitThroughClause", true)
        }

    private fun caret(focusEntered: Boolean = false, focusLeft: Boolean = false): JSONObject =
        JSONObject().put("moved", true).put("passedKey", 0).apply {
            if (focusEntered) put("focusEntered", true)
            if (focusLeft) put("focusLeft", true)
        }

    private fun event(type: String, field: ImeFieldFacts?, body: JSONObject.() -> Unit): String =
        JSONObject().apply {
            put("version", VERSION)
            put("type", type)
            put("instance", INSTANCE)
            if (field != null) put("field", fieldJson(field))
            body()
        }.toString()

    private fun fieldJson(field: ImeFieldFacts): JSONObject = JSONObject().apply {
        // null は「読めない」。JSONObject は null の項目を書かないので、Core は省いたものとして null を読む。
        field.before?.let { put("before", it) }
        field.after?.let { put("after", it) }
        field.selection?.let { put("selection", it) }
        put("composing", field.composing)
        field.app?.let { put("app", it) }
        put("traits", JSONArray(field.traits))
        put("canRemove", field.canRemove)
        put("showTypingCandidates", field.showTypingCandidates)
    }

    /** 応答 ({"version","state","result"}) の state の言語モード・capture.altKeys と result を読む。形が違えば例外を投げる (入力欄を書き換える前に)。 */
    fun parse(json: String): ImeResult {
        val output = JSONObject(json)
        val state = output.getJSONObject("state")
        val result = output.getJSONObject("result")
        val commits = result.getJSONArray("commits")
        return ImeResult(
            consumed = result.getBoolean("consumed"),
            commits = (0 until commits.length()).map { i ->
                val edit = commits.getJSONObject(i)
                ImeCommit(
                    text = edit.getString("text"),
                    removeBefore = if (edit.isNull("removeBefore")) null else edit.getString("removeBefore"),
                    moveCaretBack = edit.getInt("moveCaretBack"),
                )
            },
            view = if (result.isNull("view")) null else view(result.getJSONObject("view")),
            japanese = state.getString("languageMode") == "Japanese",
            altKeys = state.optJSONObject("capture")?.optBoolean("altKeys", false) ?: false,
        )
    }

    private fun view(view: JSONObject): ImeView = ImeView(
        text = view.getString("text"),
        converting = view.getBoolean("converting"),
        candidates = if (view.isNull("candidates")) null else view.getJSONObject("candidates").let { list ->
            val items = list.getJSONArray("items")
            val notes = if (list.isNull("notes")) null else list.optJSONArray("notes")
            val colors = if (list.isNull("colors")) null else list.optJSONArray("colors")
            ImeCandidates(
                items = (0 until items.length()).map { items.getString(it) },
                selected = list.getInt("selected"),
                notes = if (notes == null) emptyList() else (0 until notes.length()).map { i -> if (notes.isNull(i)) null else notes.getString(i) },
                colors = if (colors == null) emptyList() else (0 until colors.length()).map { i -> if (colors.isNull(i)) null else colors.getString(i) },
                numbered = list.optBoolean("numbered", false),
                selectedMeaning = if (list.isNull("selectedMeaning")) null else list.optString("selectedMeaning").takeIf { it.isNotEmpty() },
                meaningDelayMs = list.optInt("meaningDelayMs", 1500),
            )
        },
        clauses = view.getJSONArray("clauses").let { clauses -> (0 until clauses.length()).map { clauses.getString(it) } },
        selectedClause = view.getInt("selectedClause"),
        typedKeys = if (view.isNull("typedKeys")) null else view.optString("typedKeys").takeIf { it.isNotEmpty() },
        spellingSuggestion = if (view.isNull("spellingSuggestion")) null else view.optString("spellingSuggestion").takeIf { it.isNotEmpty() },
        hint = if (view.isNull("hint")) "" else view.optString("hint", ""),
    )
}
