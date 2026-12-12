// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Detection;
using Meltype.Notation;

namespace Meltype.Conversion;

/// <summary>
/// 打ったもの (<see cref="State"/>) を env で読んだもの: かな 1 音ずつの単位と、まだ音にならない子音 (k, ky, n …)。
/// 区間分けは <see cref="TextSegments"/>、表示・文節・変換に渡す読みは <see cref="TextComposer"/> がこの値から作る。
/// </summary>
internal sealed class TypedText
{
    private string? raw;

    private TypedText(CompositionTextState state, TextEnv env, TextReading reading, Recent<string, SegmentsReading>? segmentsCache)
    {
        State = state;
        Env = env;
        Units = reading.Units;
        Pending = reading.Pending.ToString();
        SettledUnits = reading.SettledUnits;
        SegmentsCache = segmentsCache;
    }

    /// <summary>打ったものを、確定に使う読みにしたもの。表示・変換・確定はこれを読む。読みの途中を直している間は、カーソルより前だけを読む。</summary>
    public static TypedText Of(CompositionTextState state, TextEnv env)
    {
        var before = state.BeforeCaret();
        var (_, read, keys) = TextReadings.Read(before, env);
        return new(before, env, read, keys.Segments);
    }

    /// <summary>打ったものを 1 要素ずつ読んだだけのもの (数字の後ろの単位・笑いの w の前)。単位の打った文字の位置が、打ったものの要素の位置と一致する。</summary>
    public static TypedText TypedOf(CompositionTextState state, TextEnv env)
    {
        var before = state.BeforeCaret();
        var (typed, _, keys) = TextReadings.Read(before, env);
        return new(before, env, typed, keys.Segments);
    }

    /// <summary>打った英字の一部 raw を、断片の env (<see cref="TextEnv.ForFragment"/>) で読んだだけのもの。</summary>
    public static TypedText Fragment(string raw, TextEnv env)
    {
        var fragmentEnv = env.ForFragment();
        var state = TextEdits.OfLetters(raw);
        return new(state, fragmentEnv, KeyReader.Typed(state, fragmentEnv), null);
    }

    public CompositionTextState State { get; }

    public TextEnv Env { get; }

    public IReadOnlyList<CompositionUnit> Units { get; }

    /// <summary>まだ音にならない子音。</summary>
    public string Pending { get; }

    /// <summary>確定・変換に進んだ範囲 (<see cref="CompositionTextState.Settled"/>) を読んだ単位の数。</summary>
    public int SettledUnits { get; }

    /// <summary>区間分けのキャッシュ (打ったものの並びごと)。断片には無い。</summary>
    internal Recent<string, SegmentsReading>? SegmentsCache { get; }

    public DisplayMode Mode => State.Mode;
    public LetterCase Case => State.Case;
    public bool SuggestionAccepted => State.SuggestionAccepted;
    public bool KanaInput => State.Options.KanaInput;
    public bool EnglishMentions => State.Options.EnglishMentions;
    public bool SlashAtStart => State.Options.SlashAtStart;
    public SymbolStyle Symbols => State.Options.Symbols;
    public OpenQuotes OpenQuotes => State.Options.OpenQuotes;

    /// <summary>読みの英字。</summary>
    public string Raw => raw ??= string.Concat(Units.Select(u => u.Raw)) + Pending;

    public bool IsEmpty => Units.Count == 0 && Pending.Length == 0;

    /// <summary>自動判定を使わないか (設定で自動判定を OFF にしていて、この入力で提案を受け入れていない)。</summary>
    public bool EffectiveManual => !SuggestionAccepted && !Env.Settings.AutoDetection;

    /// <summary>打ち始めの / だけを ・ にして入れているか。</summary>
    public bool IsSlashAtStart => Pending.Length == 0 && Units is [{ Kana: "・", Raw: "/" }];

    /// <summary>数字だけ (と . , : - /) の入力か。数字は半角のまま、読点で終わらなければ Space で確定して空白を入れる (英語と同じ扱い)。</summary>
    public bool IsNumeric =>
        !KanaInput && Pending.Length == 0 && Units.Count > 0 && Units.Any(u => u.Raw.Any(char.IsAsciiDigit)) &&
        Units.All(u => u.Raw.All(c => char.IsAsciiDigit(c) || c is '.' or ',' or ':' or '-' or '/'));

    /// <summary>水平線・front matter の区切り (3 個以上の -) だけの入力か。打った半角のまま表示・確定する。</summary>
    public bool IsHorizontalRule => !KanaInput && Raw.Length >= 3 && Raw.All(c => c == '-');

    /// <summary>表記の規則が見る打った文字。かな入力では、打ったキーの英字・記号は入力した文字でないので空。</summary>
    public string TypedForNotation => KanaInput ? "" : Raw;
}
