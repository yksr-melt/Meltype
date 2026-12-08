// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Config;

namespace Meltype.Notation;

/// <summary>
/// 見せる表記の規則の列。Composition が呼ぶのはここだけで、規則を足しても Composition は変えない。
/// 規則は辞書・学習を関数で受け取り、入力欄の状態を知らない。
/// </summary>
internal static class NotationRules
{
    /// <summary>表示・確定する文字。typed は打った文字 (かな入力では空)。</summary>
    public static ComposedText Show(ComposedText text, string typed, SymbolStyle symbols) => MarkdownSymbols.Apply(TypedSymbols.Apply(text, typed, symbols), typed);

    /// <summary>c が、対になる記号 ([ ] ( ) { } ' ") か。</summary>
    public static bool IsPairedSymbol(char c) => TypedSymbols.Is(c);

    /// <summary>c が、形を表示・確定するときに決める打った記号か。</summary>
    public static bool IsTypedSymbol(char c) => SymbolForms.Is(c);

    /// <summary>日本語の中で打った記号 c の文字 (c が <see cref="SymbolForms.Is"/> でなければ c のまま)。</summary>
    public static char Symbol(char c, SymbolStyle symbols) => SymbolForms.Is(c) ? SymbolForms.Japanese(c, symbols) : c;

    /// <summary>確定する文字に、入力欄のキャレットの前後の文字とのつなぎを入れる。</summary>
    public static ComposedText Commit(ComposedText text, string? before, string? after, Settings settings) =>
        EnglishSpacing.Apply(text, before, after, settings.SpaceAroundEnglish, settings.SpaceAroundNumbers);

    /// <summary>text に、表記の規則が日本語とみなす文字 (英単語の前後の空白を入れる相手) があるか。</summary>
    public static bool HasJapanese(string text) => text.Any(EnglishSpacing.IsJapanese);

    /// <summary>入力欄・変換ボックスに書く文字列。</summary>
    public static string Write(ComposedText text, PunctuationStyle punctuation) => Punctuation.Write(text, punctuation);

    /// <summary>入力欄から読んだ文字を、読み・変換・学習で使う文字にする。</summary>
    public static string Read(string text, PunctuationStyle punctuation) => Punctuation.Read(text, punctuation);
}
