// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Immutable;
using Meltype.Notation;

namespace Meltype.Conversion;

/// <summary>変換ボックスの表示形式。Auto 以外は F6〜F10 などでユーザーが明示的に選んだもの。</summary>
internal enum DisplayMode { Auto, Hiragana, Katakana, FullWidthAlphanumeric, HalfWidthAlphanumeric, HalfWidthKatakana }

/// <summary>英字 (F9 / F10) で見せるときの大文字・小文字。F9 / F10 を続けて押すと 打ったまま → すべて大文字 → 先頭だけ大文字 と切り替わる。</summary>
internal enum LetterCase { AsTyped, Upper, Capitalized }

/// <summary>打ったものの 1 要素。打った文字 (<see cref="Raw"/>) は 1 要素 1 文字。</summary>
internal abstract record TypedKey
{
    private TypedKey() { }

    public abstract char Raw { get; }

    public virtual string KeyLabel => Raw.ToString();

    /// <summary>この要素を、前の要素までの読み reading に足す。</summary>
    internal abstract void ReadInto(TextReading reading, TextEnv env);

    /// <summary>ローマ字入力で打った文字 (英字・数字・記号・空白)。</summary>
    public sealed record Letter(char Char) : TypedKey
    {
        public override char Raw => Char;
        internal override void ReadInto(TextReading reading, TextEnv env) => KeyReader.ReadLetter(reading, env, Char);
    }

    /// <summary>かな入力 (JIS) のキー。Key は打ったキーの英字・記号。</summary>
    public sealed record Kana(char Key, char Value) : TypedKey
    {
        public override char Raw => Key;
        internal override void ReadInto(TextReading reading, TextEnv env) => KeyReader.ReadKana(reading, Key, Value);
    }

    /// <summary>
    /// 見えていた読みのまま残した音 (カーソルより後ろの単位・確定や変換に進んだ範囲の中を消すときの範囲の単位)。後ろのキーを見て決めた音 (笑いの w) は、続きを除いて読み直すと変わるので、見えていた音のまま持つ。
    /// </summary>
    public sealed record Kept(char Key, string Value) : TypedKey
    {
        public override char Raw => Key;
        internal override void ReadInto(TextReading reading, TextEnv env) => KeyReader.ReadKept(reading, env, Key, Value);
    }

    /// <summary>残した音 (<see cref="Kept"/>) の 2 文字目からの打った文字 (kyo の y・o)。残した音の単位に打った文字を足す。</summary>
    public sealed record KeptRaw(char Key) : TypedKey
    {
        public override char Raw => Key;
        internal override void ReadInto(TextReading reading, TextEnv env) => reading.Units[^1] = reading.Units[^1] with { Raw = reading.Units[^1].Raw + Key };
    }

    /// <summary>キー以外から入った読み (選んだ候補の読み・再変換・NICOLA・打ち直した文節・もしかしての修正)。</summary>
    public sealed record Reading(char Value, string? PhysicalKeys = null) : TypedKey
    {
        public override char Raw => Value;
        public override string KeyLabel => PhysicalKeys ?? base.KeyLabel;
        internal override void ReadInto(TextReading reading, TextEnv env) => KeyReader.ReadKana(reading, Value, Value);
    }
}

/// <summary>
/// 1 回の入力で打ったもの (書き換えない値)。単位・入力途中の子音は、打ったものと今の env から <see cref="TypedText.Of"/> で作る。
/// 足す・消す操作は <see cref="TextEdits"/>。
/// </summary>
internal sealed record CompositionTextState
{
    public ImmutableList<TypedKey> Keys { get; init; } = [];

    /// <summary>
    /// 読みの途中を直している間の、カーソルの位置 (前にある打った要素の数。Esc でひらがなに戻してから ← で動かした)。直していなければ null。
    /// カーソルより後ろは、見えていた読みの単位どおりの要素 (<see cref="TypedKey.Kept"/>・<see cref="TypedKey.KeptRaw"/>)。
    /// 打つ・消すのはカーソルの位置で、読むのはカーソルより前だけ。ほかのキー・確定の前にカーソルを外す (<see cref="TextEdits.MergeTail"/>)。
    /// </summary>
    public int? Caret { get; init; }

    public DisplayMode Mode { get; init; } = DisplayMode.Auto;

    /// <summary>英字 (F9 / F10) で見せるときの大文字・小文字。</summary>
    public LetterCase Case { get; init; } = LetterCase.AsTyped;

    /// <summary>この入力だけ自動判定を使う (自動判定を使わないときに Tab で提案を受け入れた)。</summary>
    public bool SuggestionAccepted { get; init; }

    /// <summary>
    /// 確定・変換に進んだ (Space・Enter など) ときに打ってあった範囲。その範囲は、表示の形 (F6〜F10) を変えても続けて打っても、進んだときの読み
    /// (笑いの w・数字の後ろの単位・入力途中の子音を確定した形) を使う。範囲の後ろに打った英字は、範囲の境で切って読む。
    /// </summary>
    public Settlement? Settled { get; init; }

    /// <summary>入力を始めたときに決めた、打ったものの読み方。</summary>
    public InputOptions Options { get; init; } = InputOptions.Default;

    public bool IsEmpty => Keys.IsEmpty;

    /// <summary>打った文字そのもの。</summary>
    public string TypedRaw => string.Concat(Keys.Take(Caret ?? Keys.Count).Select(k => k.Raw));

    /// <summary>かな配列で押したキーを表示する。シフトの組み合わせは、読みの先頭の要素にまとめて持つ。</summary>
    public string KanaKeyLabels => string.Concat(Keys.Take(Caret ?? Keys.Count).Select(k => k.KeyLabel));

    /// <summary>カーソルより後ろに読みがある (読みの途中を直している)。</summary>
    public bool HasTail => Caret is { } caret && caret < Keys.Count;

    /// <summary>カーソルより後ろに見えている文字 (読みの途中を直している間だけ。ひらがなで見せる)。</summary>
    public string TailText => Caret is { } caret ? string.Concat(Keys.Skip(caret).OfType<TypedKey.Kept>().Select(k => k.Value)) : "";

    /// <summary>Markdown 記法の記号だけ (- > * + # ## …) の入力か。Space で、半角の記号と空白で確定する。</summary>
    public bool IsMarkdownMarker =>
        !Options.KanaInput && !IsEmpty &&
        (TypedRaw is "-" or ">" or "*" or "+" || (TypedRaw.Length <= 6 && TypedRaw.All(c => c == '#')));  // 見出しは 6 段まで
}

/// <summary>
/// 入力を始めたときに設定・入力欄から決める、打ったものの読み方。入力の間は変えない。
/// KanaInput はかな入力 (JIS) か。EnglishMentions はメンション (@kuraido) を英字のまま守るか (設定「@ の後ろを英語にする」。false なら @ の後ろのローマ字も日本語にする)。
/// SlashAtStart は打ち始めの / を中黒 (・) にするか (文章の入力欄で打ち始めた。入力の間は変えないので、BackSpace で原文を打ち直しても同じ結果になる)。
/// Symbols は設定「記号の形」。OpenQuotes は入力を始めたときにキャレットの前で開いたままの引用符。
/// AfterKana はキャレットの前の文字がかなか (サーバ の後ろで打ち始めた - を長音にする)。
/// </summary>
internal sealed record InputOptions(bool KanaInput, bool EnglishMentions, bool SlashAtStart, SymbolStyle Symbols, OpenQuotes OpenQuotes, bool AfterKana)
{
    public static readonly InputOptions Default = new(false, true, false, SymbolStyle.Auto, OpenQuotes.None, false);
}

/// <summary>
/// 確定・変換に進んだときの範囲: 打ったものの先頭 Count 要素を、そのときの表示の形 Mode で読んだ形に決める。
/// Previous は、その前に進んだときの範囲 (続けて打って、また Space を押した)。範囲を読むときに使う。
/// </summary>
internal sealed record Settlement(int Count, DisplayMode Mode, Settlement? Previous);
