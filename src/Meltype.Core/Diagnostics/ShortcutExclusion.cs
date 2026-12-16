// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Input;

namespace Meltype.Diagnostics;

/// <summary>正規化で除外したキー登録と、その理由・読み込み元のプロファイル。</summary>
public sealed record ShortcutExclusion(ToggleShortcut? Shortcut, ShortcutValidationError Reason, string Profile)
{
    /// <summary>警告ログに書く、除外したキー・理由・プロファイル。</summary>
    internal string LogMessage
    {
        get
        {
            var detail = Shortcut is null ? "null" : $"Key={Shortcut.Key} (0x{Shortcut.Key:X}), Modifiers={Shortcut.Modifiers} ({(int)Shortcut.Modifiers})";
            var explanation = Reason switch
            {
                ShortcutValidationError.Duplicate => "同じショートカットが登録済み",
                ShortcutValidationError.Conversion or ShortcutValidationError.FunctionKey => "既存の変換操作と競合",
                ShortcutValidationError.ControlKeyBinding => "「Control キーの割り当て」と競合",
                ShortcutValidationError.UnmodifiedKey => "通常の文字入力に使うキー",
                _ => "不正なキー登録",
            };
            return $"入力モード切り替えキーを除外しました: {detail}; 理由: {explanation} ({Reason}); プロファイル: {Profile}";
        }
    }
}
