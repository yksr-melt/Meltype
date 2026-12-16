// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Conversion.Engines;
using Meltype.Libraries.Chars;
using Meltype.Notation;

namespace Meltype.Conversion;

/// <summary>打っている間の文節の並びと文字 (表示・確定する文字)。ライブ変換の答え (区間ごとの文節)。</summary>
internal static class LiveConversion
{
    /// <summary>
    /// ライブ変換は 2 拍以上のかなだけ。2〜3 拍の語 (きた → 来た, りかい → 理解) もライブ変換する。
    /// 1 拍は漢字を推測できず、ひらがな 1 字のまま打つことも多いので、かなのまま見せる。拍の数え方は CountsAsLive。
    /// </summary>
    private const int LiveConversionMinLength = 2;

    /// <summary>
    /// ライブ変換: Space を押したときと同じく、文脈・手がかり辞書・学習を使って、変換していない入力の日本語の区間を文節ごとに変換する。
    /// wait なら変換エンジンの答えを env.Deadline まで待つ (答えを後から受け取れるフロントの確定)。待たないときは、打つたびに呼ばれるので、見せる答え (<see cref="Shown"/>) にする。
    /// </summary>
    internal static IReadOnlyList<TypingClause.Japanese> LiveAnswer(CompositionTextState text, ConversionEnv env, string kana, string before, bool wait)
    {
        // 記号 (～ ! ? …) は数えない。かなが短いうちに記号を足しただけで、的外れな漢字にしない (な～～～ が 名～～～ になっていた: issue #505)
        if (!CountsAsLive(kana)) return [new TypingClause.Kana(kana)];
        // 答えを後から受け取れないフロントは、見せるときも答えを待つ
        return wait || !env.LateResults ? ConvertLive(text, env, kana, before) : Shown(text, env, kana, before);
    }

    private static List<TypingClause.Converted> ConvertLive(CompositionTextState text, ConversionEnv env, string kana, string before)
    {
        var clauses = EngineClauses.PostProcessJapaneseClauses(EngineClauses.ConvertJapaneseSegment(text, env, kana, before, ConversionUse.Sentence), env, before);
        return [.. clauses.Select(clause => LiveClause(clause, env))];
    }

    /// <summary>
    /// 答えを後から受け取れるフロント (env.LateResults) で、答えを待たずに見せる文節。変換エンジンが答えていれば (変換エンジンのキャッシュにあれば) その答え。
    /// 見せる文字が答えの届く順で揺れないように次のようにする。
    /// <list type="bullet">
    /// <item>Zenzai が答えられるなら、Mozc と Zenzai の答えが揃うまで読み全体の答えを使わない (<see cref="ConversionService.Live"/>)。</item>
    /// <item>読み全体の答えがまだ届いていなければ、変換エンジンのキャッシュに答えがある最長の前の部分の答えに、残りの読みをかなのまま続ける。読み全体をかなに戻すと、
    /// 1 文字打つたびに前の打鍵で漢字にして見せた所がかなに戻り、答えが届くと漢字に戻る (#2797)。前の部分の答えは、前の打鍵が頼んだもの。</item>
    /// </list>
    /// 答えを待つフロントでは、答えが無いのは届いていないのでなく変換できない読みなので、前の部分の答えに替えない (読み全体から作る敬語の書き換えなどを失う)。
    /// </summary>
    private static List<TypingClause.Japanese> Shown(CompositionTextState text, ConversionEnv env, string kana, string before)
    {
        var live = env.Conversion.Live(EngineClauses.EngineRequest(kana, before).Reading, cachedOnly: false);
        var clauses = ConvertLive(text, env with { LiveQuery = live }, kana, before);
        if (live.Outcome != LiveOutcome.Missed) return [.. clauses];
        return AnsweredHead(text, env, kana, before) is var (head, end) ? [.. head, new TypingClause.Kana(kana[end..])] : [.. clauses];
    }

    /// <summary>
    /// kana の前の部分のうち、キャッシュにある答えで変換できる最長のものの文節と、その長さ。変換エンジンには頼まない (頼むと、読み全体の依頼を上書きする)。
    /// 残りのかなは拍の頭から始める (きょ の ょ だけをかなで残さない)。
    /// </summary>
    private static (List<TypingClause.Converted> Head, int End)? AnsweredHead(CompositionTextState text, ConversionEnv env, string kana, string before)
    {
        for (var end = kana.Length - 1; end > 0 && CountsAsLive(kana[..end]); end--)
        {
            if (KanaChars.IsSmallKana(kana[end]) || kana[end] == 'ー') continue;
            var live = env.Conversion.Live(EngineClauses.EngineRequest(kana[..end], before).Reading, cachedOnly: true);
            var head = ConvertLive(text, env with { LiveQuery = live }, kana[..end], before);
            if (live.Outcome == LiveOutcome.Answered) return (head, end);
        }
        return null;
    }

    private static TypingClause.Converted LiveClause(Clause clause, ConversionEnv env)
    {
        // ライブ変換は、かなで打った部分を英字にしない (#2604)。英字表記にするかは変換エンジンの辞書でなく打ち方で決まり、
        // 英字は Space の候補で選ぶ。英字になるのは、打った英字と、Mozc がユーザー辞書の語 (登録した語・同梱の mozc.txt の語) にした変換だけ。
        var text = clause.First;
        if (clause.Reading.Any(KanaChars.IsKana) && !clause.Reading.Any(IsLatinLetter) && text.Any(IsLatinLetter) &&
            clause is not Clause.Japanese { UserWord: true })
        {
            return new TypingClause.Converted(clause.Reading, null, WithoutLetters(clause, text));
        }
        return new TypingClause.Converted(clause.Reading, clause.Engine, text) { Clause = clause as Clause.Japanese };
    }

    /// <summary>
    /// 英字を含まない候補。無ければ読みをカタカナにする。Haloを のように文節の終わりが読みと同じかな (助詞) なら、そこはかなのまま残す。
    /// </summary>
    private static string WithoutLetters(Clause clause, string text)
    {
        if (clause.Built.FirstOrDefault(candidate => candidate != clause.Reading && !candidate.Any(IsLatinLetter)) is { } built) return built;
        var suffix = 0;
        while (suffix < text.Length && suffix < clause.Reading.Length && text[^(suffix + 1)] == clause.Reading[^(suffix + 1)]) suffix++;
        return KanaChars.ToKatakana(clause.Reading[..^suffix]) + clause.Reading[^suffix..];
    }

    private static bool IsLatinLetter(char c) => char.IsAsciiLetter(c) || c is >= 'Ａ' and <= 'Ｚ' or >= 'ａ' and <= 'ｚ';

    /// <summary>
    /// ライブ変換するだけの拍があるか。小書きの母音・拗音は直前のかなと合わせて 1 拍 (きょ・ふゅ・しぃ は 1 拍)、っ・ん・ー は 1 拍と数える。
    /// 1 拍の拗音・外来音を、打っている途中に変換しない (きょ が 虚、ふゅ が フュ になっていた)。
    /// </summary>
    internal static bool CountsAsLive(string kana) =>
        kana.Where((c, i) => KanaChars.IsKana(c) && !(i > 0 && KanaChars.IsSmallKana(c) && KanaChars.IsKana(kana[i - 1]))).Count() >= LiveConversionMinLength;

    /// <summary>今の表示 (確定するときと同じ読み。ライブ変換が有効なら日本語区間は漢字に変換済み)。</summary>
    internal static ComposedText CurrentComposed(CompositionTextState text, ConversionEnv env, bool final) =>
        ComposedBeforeCaret(text, env, final) + ComposedText.Kana(text.TailText);

    // 読みの途中を直している間の、カーソルより前 (後ろはひらがなのまま足す)
    private static ComposedText ComposedBeforeCaret(CompositionTextState text, ConversionEnv env, bool final) =>
        TypedText.Of(text, env).Compose(final, Answer(text, env, wait: false));

    /// <summary>自動の表示の文節の並び (<see cref="TextComposer.Clauses"/>)。ライブ変換の答えは待たない。</summary>
    internal static IReadOnlyList<TypingClause> AutoClauses(CompositionTextState text, ConversionEnv env, bool final) =>
        TypedText.Of(text, env).Clauses(final, Answer(text, env, wait: false));

    private static Func<string, string, IReadOnlyList<TypingClause.Japanese>>? Answer(CompositionTextState text, ConversionEnv env, bool wait) => env.Settings.LiveConversion
        ? (kana, shown) => LiveAnswer(text, env, kana, EngineClauses.SegmentBefore(env, shown), wait)
        : null;

    /// <summary><see cref="CurrentComposed"/> の文字。</summary>
    internal static string CurrentDisplay(CompositionTextState text, ConversionEnv env, bool final) => CurrentComposed(text, env, final).Text;

    /// <summary>
    /// 変換していないときに確定する文字。答えを後から受け取れるフロントでは、ライブ変換の答えが間に合っていなくても env.Deadline までは答えを待つ
    /// (受け取れないフロントは、表示のときから待っている)。
    /// </summary>
    internal static ComposedText CommittedDisplay(CompositionTextState text, ConversionEnv env) =>
        TypedText.Of(text, env).Compose(final: true, Answer(text, env, wait: env.LateResults));
}
