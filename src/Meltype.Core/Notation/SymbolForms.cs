// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Notation;

/// <summary>
/// 日本語の区間に打った記号 (<see cref="SpanKind.Symbol"/> の区間) の形。読みには打った半角のまま入れ、表示・確定するときに <see cref="NotationRules.Show"/> がここで形を決める。
/// 設定「記号の形」で形を決めた記号はその形、ほかは下の表 (テスターの報告で決めた)。
/// </summary>
internal static class SymbolForms
{
    /// <summary>
    /// c が、形を表示するときに決める打った記号か。
    /// - は長音か半角かを読みで決め (KeyReader.JoinHyphens)、, . は句読点として読む (TypedMarks) ので含めない。
    /// </summary>
    public static bool Is(char c) => c is >= '!' and <= '~' && !char.IsAsciiLetterOrDigit(c) && c is not ('-' or ',' or '.');

    /// <summary>日本語の中で打った記号 c の文字。closing は引用符を閉じる位置か (設定「記号の形」で “” などを選んだときだけ形が変わる)。</summary>
    public static char Japanese(char c, SymbolStyle style, bool closing) => style.Fixed(c, closing) ?? c switch
    {
        // [ ] は「」(Microsoft IME と同じ)
        '[' => '「',
        ']' => '」',
        // ASCII の括弧・引用符・: ; | はチャット本文でもそのまま使われるため、入力した幅を保つ。
        '(' or ')' or '"' or '\'' or ':' or ';' or '|' => c,
        '~' => '～',
        // ` は Markdown 記法に使うので、日本語の中でも半角のまま (Space で ‘ ｀)。
        '`' => '`',
        // @ はメールアドレス・メンション、/ は URL・日付・パスで使うので、日本語の中でも半角のまま (Space で ＠ ／ ・)。
        '@' or '/' => c,
        // # はハッシュタグ・チャンネル名 (Discord の #雑談) で使うので半角のまま (Space で # と半角空白に確定)。
        '#' => '#',
        // JIS キーボードの ￥ キー
        '\\' => '￥',
        // ! ? などは全角 (テスターのチャットでも、日本語の後ろの ？ ！ は 96% が全角だった)。
        _ when Is(c) => (char)(c + 0xFEE0),
        _ => throw new ArgumentOutOfRangeException(nameof(c), c, "打った記号でない"),
    };
}
