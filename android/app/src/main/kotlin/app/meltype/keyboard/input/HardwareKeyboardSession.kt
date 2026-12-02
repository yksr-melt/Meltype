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
 * - フローティングメニューから画面キーボード・記号・絵文字を選んだら [ImePresentation.SOFT_KEYBOARD] へ戻る。
 * - 同じ入力欄での再開始 (`restarting = true`) では、入力中のフローティング状態を維持する。
 */
internal class HardwareKeyboardSession(
    connected: Boolean = false,
) {
    var hardwareKeyboardConnected: Boolean = connected
        private set

    /** 端末設定が物理キーボードを報告しない Bluetooth 機器等でも、実際に物理キー入力が来たら有効とみなす。 */
    private var sawHardwareKeyInField: Boolean = false

    /** 画面キーボードを表示したい状態か（入力欄に入った直後、またはメニューから明示表示したとき true）。 */
    private var softKeyboardRequested: Boolean = true

    /** 候補または補助行（ローマ字・訂正提案・ヒント）など、変換ポップアップに出す内容があるか。 */
    var hasCompositionContent: Boolean = false
        private set

    private val hardwareActive: Boolean
        get() = hardwareKeyboardConnected || sawHardwareKeyInField

    val presentation: ImePresentation
        get() = if (hardwareActive && !softKeyboardRequested) {
            ImePresentation.FLOATING_COMPACT
        } else {
            ImePresentation.SOFT_KEYBOARD
        }

    /** フローティングモード中にキャレット追従の候補・ローマ字ポップアップを表示するか。 */
    val showCompositionPopup: Boolean
        get() = presentation == ImePresentation.FLOATING_COMPACT && hasCompositionContent

    /** 入力欄に入った。新しい入力欄なら物理キー入力があるまで画面キーボードを表示する。 */
    fun onFieldStarted(restarting: Boolean, connected: Boolean = hardwareKeyboardConnected) {
        hardwareKeyboardConnected = connected
        if (!restarting) {
            sawHardwareKeyInField = false
            softKeyboardRequested = true
            hasCompositionContent = false
        }
    }

    /** 端末構成の変化（物理キーボードの接続・切断）。 */
    fun onHardwareConnectionChanged(connected: Boolean) {
        hardwareKeyboardConnected = connected
        if (!connected) {
            sawHardwareKeyInField = false
            softKeyboardRequested = true
        }
    }

    /** 物理キーボードから入力があった。画面キーボードを隠してフローティング表示へ切り替える。 */
    fun onHardwareKeyInput() {
        sawHardwareKeyInField = true
        softKeyboardRequested = false
    }

    /** フローティングメニューから画面キーボード / 記号 / 絵文字の表示を要求した。 */
    fun onSoftKeyboardRequested() {
        softKeyboardRequested = true
    }

    /** 候補やローマ字補助行など、ポップアップに表示する内容の有無が変わった。 */
    fun onCompositionContentChanged(hasContent: Boolean) {
        hasCompositionContent = hasContent
    }
}
