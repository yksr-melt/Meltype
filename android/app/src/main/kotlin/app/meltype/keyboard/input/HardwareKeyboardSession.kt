// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
package app.meltype.keyboard.input

/** 物理キーボード接続状態とキー入力に応じた IME 画面の表示形態。 */
internal enum class ImePresentation {
    /** 通常の画面キーボード（または絵文字パネル）を表示する。 */
    SOFT_KEYBOARD,

    /** 画面キーボードを隠し、フローティングボタン（＋入力・変換中はキャレット付近の候補/ローマ字ポップアップ）を表示する。 */
    FLOATING_COMPACT,
}

/**
 * 物理キーボード接続時の画面キーボード / フローティング UI の切り替え状態を管理する。
 *
 * - 物理キーボード未接続時は常に [ImePresentation.SOFT_KEYBOARD]。
 * - 物理キーボード接続中でも、新しい入力欄に入った直後は物理キー入力があるまで [ImePresentation.SOFT_KEYBOARD]。
 * - 物理キー入力を受けたら [ImePresentation.FLOATING_COMPACT] へ移行する。
 * - フローティングメニューから画面キーボードを開くか物理キーボードを切断すると [ImePresentation.SOFT_KEYBOARD] へ戻る。
 * - 同じ入力欄での再開始 (`restarting = true`) では、入力中のフローティング状態を維持する。
 */
internal class HardwareKeyboardSession {
    var presentation: ImePresentation = ImePresentation.SOFT_KEYBOARD
        private set

    /** 入力欄に入った。新しい入力欄なら物理キー入力があるまで画面キーボードを表示する。 */
    fun onFieldStarted(restarting: Boolean) {
        if (!restarting) presentation = ImePresentation.SOFT_KEYBOARD
    }

    /** 端末構成の変化（物理キーボードの接続・切断）。 */
    fun onHardwareConnectionChanged(connected: Boolean) {
        if (!connected) presentation = ImePresentation.SOFT_KEYBOARD
    }

    /** 物理キーボードから入力があった。画面キーボードを隠してフローティング表示へ切り替える。 */
    fun onHardwareKeyInput() {
        presentation = ImePresentation.FLOATING_COMPACT
    }

    /** フローティングメニューから画面キーボード / 記号 / 絵文字の表示を要求した。 */
    fun onSoftKeyboardRequested() {
        presentation = ImePresentation.SOFT_KEYBOARD
    }
}
