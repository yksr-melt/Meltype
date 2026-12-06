// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Config;

namespace Meltype.Input;

public enum ShortcutValidationError { None, Invalid, Duplicate, Conversion, FunctionKey, UnmodifiedKey, ControlKeyBinding, ShiftSpaceHalfWidth }

/// <summary>設定画面と設定の読み込みで共通に使う割り当て判定。</summary>
public static class ToggleShortcutValidator
{
    public static ShortcutValidationError Validate(ToggleShortcut b, Settings settings, IEnumerable<ToggleShortcut> others)
    {
        // 基本検証 (キーコード範囲、修飾キー単独の禁止、Ctrl+半角/全角の除外など)
        if (!b.IsValid) return ShortcutValidationError.Invalid;

        // 他の登録ショートカットとの重複
        if (others.Any(other => other.Overlaps(b))) return ShortcutValidationError.Duplicate;

        // Ctrl・Alt・Win の組み合わせ。Shift だけの英字・記号も文字入力に使うので、Shift 付きは単独押しと同じ規則で判定する。
        var command = b.Modifiers & ~ShortcutModifiers.Shift;

        // 入力中に Control + 英字へ割り当てた操作は、Shift の有無によらず優先する。
        if (command == ShortcutModifiers.Control && ControlKeyBindingParser.Parse(settings.ControlKeyBindings).ContainsKey(b.Key))
            return ShortcutValidationError.ControlKeyBinding;

        // Ctrl + H / U / I / O / P (ひらがな・カタカナ・英字変換や BackSpace 操作に使うキー)
        // 0x48: H, 0x55: U, 0x49: I, 0x4F: O, 0x50: P
        if (command == ShortcutModifiers.Control && b.Key is 0x48 or 0x55 or 0x49 or 0x4F or 0x50)
            return ShortcutValidationError.Conversion;

        // F6〜F10 単独 または Shift + F6〜F10: かな・英字変換用ファンクションキー
        if (command == ShortcutModifiers.None && b.Key is >= VirtualKeys.F6 and <= VirtualKeys.F10)
            return ShortcutValidationError.FunctionKey;

        // Shift+Space は例外にする (#1033)。日本語入力中の Shift+Space は、全角スペースではなく
        // 日本語 / 英数の切り替えに使いたいという要望があり、Space は文字入力に使わないため。
        var shiftSpace = b.Modifiers == ShortcutModifiers.Shift && b.Key == VirtualKeys.Space;
        if (command == ShortcutModifiers.None && !shiftSpace && !IsNonTextKey(b.Key))
            return ShortcutValidationError.UnmodifiedKey;

        // 設定「スペースの幅」が「半角」のときは、Shift+Space を切り替えに使うと競合する。
        // 先に設定を変えてもらう。
        if (shiftSpace && settings.SpaceWidth == SpaceWidth.HalfWidth)
            return ShortcutValidationError.ShiftSpaceHalfWidth;

        return ShortcutValidationError.None;
    }

    /// <summary>
    /// 文字入力に使わないので、Ctrl・Alt・Win なしで登録できるキー: IME 用キー (英数を含む)・CapsLock・F13〜F24。
    /// US キーボードには IME 用キーが無いので、CapsLock と、PowerToys などで CapsLock から割り当て直す
    /// カタカナ/ひらがな を 1 キーの切り替えに使えるようにする。F13〜F24 は Scancode Map などで割り当てて使う。
    /// </summary>
    static bool IsNonTextKey(int key) => ToggleShortcut.NormalizeKey(key) is
        ToggleShortcut.Hankaku or ToggleShortcut.CapsLock or VirtualKeys.OemAttn or VirtualKeys.Kana
        or VirtualKeys.Convert or VirtualKeys.NonConvert or (>= VirtualKeys.F13 and <= VirtualKeys.F24);

}
