// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard.clipboard

/** 履歴パネルの表示モード。 */
internal enum class ClipboardPanelMode {
    /** 権限・許可がなくクリップボードを取得していない状態（ブランクカード枠＋中央の青い許可ボタン）。 */
    PERMISSION_REQUIRED,

    /** 初回データ読込み中（ブランクカード枠のみ表示）。 */
    LOADING,

    /** 履歴データを表示できる状態（0 件時は空メッセージ）。 */
    READY,
}

/** 履歴パネルが次に受け取った状態に対して行う更新の種類。 */
internal enum class ClipboardPanelUpdate {
    /** 権限・許可が未付与のため、ブランクカード枠と中央の青い許可ボタンを描く。 */
    SHOW_PERMISSION_REQUIRED,

    /** まだ 1 度も読み込めていないため、カードの枠だけのプレースホルダーを描く。 */
    SHOW_LOADING,

    /** すでに同じ待機・未許可画面を描いているため、再描画しない。 */
    NO_CHANGE,

    /** 一覧の内容が同じなのでカードを残し、相対時刻だけ更新する。 */
    REFRESH_TIME_ONLY,

    /** 一覧の内容が変わったのでカードを再構築する。 */
    REBUILD,
}

/**
 * サービスが生存している間、最後に取得した履歴一覧をメモリに保持する。
 * パネルを開いた瞬間の 0ms 表示と、裏での再検証 (Stale-While-Revalidate) に使う。
 */
internal class ClipboardHistoryCache<Thumbnail> {
    private var clips: List<HistoryClip>? = null
    var latest: Pair<HistoryClip, Thumbnail?>? = null

    fun snapshot(nowMs: Long, retentionMs: Long): List<HistoryClip>? =
        clips?.filter { it.isRetained(nowMs, retentionMs) }

    fun replace(items: List<HistoryClip>) { clips = items.toList() }

    fun clear() {
        clips = null
        latest = null
    }
}

/** パネルが描いているモード・一覧と次の入力を比べ、カード再構築が必要か判断する。 */
internal class ClipboardPanelDisplayState {
    var rendered: Boolean = false
        private set

    var mode: ClipboardPanelMode? = null
        private set

    var clips: List<HistoryClip>? = null
        private set

    fun transition(items: List<HistoryClip>?, permissionRequired: Boolean = false): ClipboardPanelUpdate {
        if (permissionRequired) {
            if (rendered && mode == ClipboardPanelMode.PERMISSION_REQUIRED) {
                return ClipboardPanelUpdate.NO_CHANGE
            }
            mode = ClipboardPanelMode.PERMISSION_REQUIRED
            clips = null
            rendered = true
            return ClipboardPanelUpdate.SHOW_PERMISSION_REQUIRED
        }
        if (items == null) {
            if (rendered && mode == ClipboardPanelMode.LOADING) {
                return ClipboardPanelUpdate.NO_CHANGE
            }
            mode = ClipboardPanelMode.LOADING
            clips = null
            rendered = true
            return ClipboardPanelUpdate.SHOW_LOADING
        }
        if (rendered && mode == ClipboardPanelMode.READY && clips == items) {
            return ClipboardPanelUpdate.REFRESH_TIME_ONLY
        }
        mode = ClipboardPanelMode.READY
        clips = items.toList()
        rendered = true
        return ClipboardPanelUpdate.REBUILD
    }
}
