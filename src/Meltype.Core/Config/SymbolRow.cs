// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Immutable;

namespace Meltype.Config;

/// <summary>
/// 設定「記号の形」(<see cref="Settings.Symbols"/>) の 1 行。Typed は打った記号 (対になる記号は開きと閉じの 2 文字。引用符は "" のように同じ記号を 2 つ)、Forms は選べる形 (どれも Typed と同じ長さ)。
/// 設定の値は Typed をキー、Forms の 1 つを値にする。値の無い行は Meltype が決める。
/// - (長音)・, . (設定「句読点」) と、日本語の区間に入らない記号 (@ _ は語の文字として英語に判定する: taro@example.com・snake_case) は行にしない。
/// </summary>
public sealed record SymbolRow(string Typed, ImmutableArray<string> Forms)
{
    public static readonly ImmutableArray<SymbolRow> All =
    [
        new("!", ["!", "！"]),
        new("\"\"", ["\"\"", "“”", "””", "〝〟", "＂＂"]),
        new("#", ["#", "＃"]),
        new("$", ["$", "＄"]),
        new("%", ["%", "％"]),
        new("&", ["&", "＆"]),
        new("''", ["''", "‘’", "’’", "＇＇"]),
        new("()", ["()", "（）"]),
        new("*", ["*", "＊"]),
        new("+", ["+", "＋"]),
        new("/", ["/", "・", "／"]),
        new(":", [":", "："]),
        new(";", [";", "；"]),
        new("<", ["<", "＜"]),
        new("=", ["=", "＝"]),
        new(">", [">", "＞"]),
        new("?", ["?", "？"]),
        new("[]", ["[]", "「」", "［］"]),
        new("\\", ["\\", "￥"]),
        new("^", ["^", "＾"]),
        new("`", ["`", "｀"]),
        new("{}", ["{}", "｛｝"]),
        new("|", ["|", "｜"]),
        new("~", ["~", "～"]),
    ];

    /// <summary>設定の値 (打った記号 → 形) の組が、どれかの行の選べる形か。</summary>
    public static bool IsValid(string typed, string form) => All.Any(row => row.Typed == typed && row.Forms.Contains(form));
}
