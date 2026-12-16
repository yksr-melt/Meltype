// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Notation;

/// <summary>
/// 入力を始めたときに、キャレットの前の行で閉じていない引用符 (Double は "、Single は ')。入力の中の最初の引用符を閉じの形にする。
/// 開きと閉じの形が違う引用符 (設定「記号の形」の “” ‘’ 〝〟) だけを数える (同じ形なら、どちらにしても同じ文字)。
/// </summary>
internal readonly record struct OpenQuotes(bool Double, bool Single)
{
    public static OpenQuotes None => default;

    /// <summary>打った引用符 typed が、入力の前で開いたままか。</summary>
    public bool Has(char typed) => typed switch
    {
        '"' => Double,
        '\'' => Single,
        _ => false,
    };

    /// <summary>キャレットの前の文字 precedingText (読めなければ null) の最後の行で、style の開きの形が閉じの形より後ろにある引用符。</summary>
    public static OpenQuotes Before(string? precedingText, SymbolStyle style)
    {
        if (string.IsNullOrEmpty(precedingText)) return None;
        var line = precedingText[(precedingText.LastIndexOfAny(['\r', '\n']) + 1)..];
        bool Open(char typed) => style.Fixed(typed, closing: false) is { } open && style.Fixed(typed, closing: true) is { } close && open != close &&
            line.LastIndexOf(open) > line.LastIndexOf(close);
        return new(Open('"'), Open('\''));
    }
}
