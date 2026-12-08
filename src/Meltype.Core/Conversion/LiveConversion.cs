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
    /// ライブ変換: Space を押したときと同じく、文脈・手がかり辞書・学習を使って、変換していない入力の区間の並び spans (英語の区間は打った英字、日本語の区間はかな) の
    /// 日本語の区間を文節にする (区間と同じ数・順。日本語でない区間は空)。変換エンジンには入力全体を 1 回で頼む (<see cref="EngineClauses.ConvertSegments"/>)。
    /// wait なら変換エンジンの答えを env.Deadline まで待つ (答えを後から受け取れるフロントの確定)。待たないときは、打つたびに呼ばれるので、見せる答え (<see cref="Shown"/>) にする。
    /// shownOnly なら変換エンジンに頼まず、見せた答えだけを使う。見せていなければかなのまま。
    /// 見せる答えは表示と予測と確定の記録でしか問い合わせない前提 (表示しない用途で問い合わせると、見せていない答えから覚えるようになる)。
    /// </summary>
    internal static IReadOnlyList<IReadOnlyList<TypingClause.Japanese>> LiveAnswer(CompositionTextState text, ConversionEnv env, IReadOnlyList<TextSpan> spans, bool wait, bool shownOnly = false)
    {
        // 拍の足りない日本語の区間はかなのまま。記号 (～ ! ? …) は数えない。かなが短いうちに記号を足しただけで、的外れな漢字にしない (な～～～ が 名～～～ になっていた: issue #505)
        if (!spans.Any(IsLive)) return Kana(spans);
        var clauses = wait ? ConvertLive(text, env, spans) : Shown(text, env, spans, shownOnly);
        return [.. clauses.Select((c, i) => spans[i].Kind == SpanKind.Japanese && !IsLive(spans[i]) ? [new TypingClause.Kana(spans[i].Text)] : c)];

        static bool IsLive(TextSpan span) => span.Kind == SpanKind.Japanese && CountsAsLive(span.Text);
    }

    private static List<IReadOnlyList<TypingClause.Japanese>> ConvertLive(CompositionTextState text, ConversionEnv env, IReadOnlyList<TextSpan> spans) =>
        [.. EngineClauses.ConvertSegments(text, env, spans, ConversionUse.Sentence).Select(clauses => (IReadOnlyList<TypingClause.Japanese>)[.. clauses.Select(clause => LiveClause(clause, env))])];

    /// <summary>区間ごとの、かなのままの文節。</summary>
    private static List<IReadOnlyList<TypingClause.Japanese>> Kana(IReadOnlyList<TextSpan> spans) =>
        [.. spans.Select(s => s.Kind == SpanKind.Japanese && s.Text.Length > 0 ? [new TypingClause.Kana(s.Text)] : (IReadOnlyList<TypingClause.Japanese>)[])];

    /// <summary>
    /// 答えを待たずに見せる文節。変換エンジンが答えていれば (変換エンジンの控えにあれば) その答え。
    /// 見せる答えは変換サービスが控え、後から届いた答えを受け取るまで (<see cref="ConversionService.Accept"/>)、同じ読みには同じ答えを返す。
    /// 答えを後から受け取れるフロント (env.LateResults) では、見せる文字が答えの届く順で揺れないように次のようにする。
    /// <list type="bullet">
    /// <item>Zenzai が答えられるなら、Mozc と Zenzai の答えが揃うまで入力全体の答えを使わない (<see cref="ConversionService.Shown"/>)。</item>
    /// <item>入力全体の答えがまだ届いていなければ、変換エンジンの控えに答えがある最長の前の部分の答えに、残りの日本語をかなのまま続ける。全体をかなに戻すと、
    /// 1 文字打つたびに前の打鍵で漢字にして見せた所がかなに戻り、答えが届くと漢字に戻る (#2797)。前の部分の答えは、前の打鍵が頼んだもの。</item>
    /// </list>
    /// 答えを待つフロントでは、答えが無いのは届いていないのでなく変換できない読みなので、前の部分の答えに替えない (読み全体から作る敬語の書き換えなどを失う)。
    /// shownOnly なら変換エンジンに頼まず、見せた答えだけを使う。見せていなければかなのまま。
    /// </summary>
    private static List<IReadOnlyList<TypingClause.Japanese>> Shown(CompositionTextState text, ConversionEnv env, IReadOnlyList<TextSpan> spans, bool shownOnly)
    {
        var shown = env.Conversion.Shown(EngineClauses.EngineReading(env, spans), cachedOnly: false, env.LateResults ? null : env.Deadline, peek: shownOnly);
        var clauses = ConvertLive(text, env with { ShownConversion = shown }, spans);
        if (shown.Unseen) return Kana(spans);
        if (!env.LateResults || shown.Outcome != ShownOutcome.Missed) return clauses;
        return AnsweredHead(text, env, spans, shownOnly) switch
        {
            null => clauses,
            { Unseen: true } => Kana(spans),
            var (head, _) => head,
        };
    }

    /// <summary>
    /// 区間の並びの前の部分のうち、控えにある答えで変換できる最長のものの文節に、残りの日本語をかなで続けたもの。変換エンジンには頼まない (頼むと、入力全体の依頼を上書きする)。
    /// 前の部分は英語の区間の途中で終わってもよい (英語の区間は答えを使わない)。日本語の残りは拍の頭から始める (きょ の ょ だけをかなで残さない)。
    /// Unseen は shownOnly で見せていない問い合わせがあった。
    /// </summary>
    private static (List<IReadOnlyList<TypingClause.Japanese>> Clauses, bool Unseen)? AnsweredHead(CompositionTextState text, ConversionEnv env, IReadOnlyList<TextSpan> spans, bool shownOnly)
    {
        var whole = string.Concat(spans.Select(s => s.Text));
        for (var end = whole.Length - 1; end > 0; end--)
        {
            var (span, offset) = (0, end);
            while (offset >= spans[span].Text.Length)
            {
                offset -= spans[span].Text.Length;
                span++;
            }
            if (spans[span].Kind == SpanKind.Japanese && (KanaChars.IsSmallKana(whole[end]) || whole[end] == 'ー')) continue;
            List<TextSpan> head = [.. spans.Take(span), .. offset > 0 ? [spans[span] with { Text = spans[span].Text[..offset] }] : (TextSpan[])[]];
            if (!head.Any(s => s.Kind == SpanKind.Japanese && CountsAsLive(s.Text))) break;
            // 答えが控えにあるかを読みだけで確かめてから、文節にする (答えを直す処理は重いので、前の部分ごとには回さない)
            var reading = EngineClauses.EngineReading(env, head);
            var shown = env.Conversion.Shown(reading, cachedOnly: true, waitUntil: null, peek: shownOnly);
            var answer = shown.Convert(reading, EngineClauses.EngineBefore(env), ConversionUse.Sentence);
            if (shown.Unseen) return ([], true);
            if (answer is null) continue;
            var converted = ConvertLive(text, env with { ShownConversion = shown }, head);
            // 前の部分の答えの後ろに、途中で切った区間の残りと、その後の区間をかなで続ける
            var rest = Kana([spans[span] with { Text = spans[span].Text[offset..] }, .. spans.Skip(span + 1)]);
            if (offset > 0) rest[0] = [.. converted[span], .. rest[0]];
            return ([.. converted.Take(span), .. rest], false);
        }
        return null;
    }

    private static TypingClause.Converted LiveClause(Clause clause, ConversionEnv env)
    {
        // ライブ変換は、かなで打った部分を英字にしない (#2604)。英字表記にするかは変換エンジンの辞書でなく打ち方で決まり、
        // 英字は Space の候補で選ぶ。英字になるのは、打った英字と辞書に登録した変換だけ。
        var text = clause.First;
        if (clause.Reading.Any(KanaChars.IsKana) && !clause.Reading.Any(IsLatinLetter) && text.Any(IsLatinLetter) &&
            env.Sources.UserDictionary?.Lookup(clause.Reading).Contains(text) != true)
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
        ComposedBeforeCaret(text, env, final) + ComposedText.Kana(CompositionText.TailText(text));

    // 読みの途中を直している間の、カーソルより前 (後ろはひらがなのまま足す)
    private static ComposedText ComposedBeforeCaret(CompositionTextState text, ConversionEnv env, bool final) =>
        CompositionText.Compose(CompositionText.Read(text, env), env, final, Answer(text, env, wait: false));

    /// <summary>自動の表示の文節の並び (<see cref="CompositionText.Clauses"/>)。ライブ変換の答えは待たない。shownOnly なら、見せた (控えにある) 答えだけを使う。</summary>
    internal static IReadOnlyList<TypingClause> AutoClauses(CompositionTextState text, ConversionEnv env, bool final, bool shownOnly = false) =>
        CompositionText.Clauses(CompositionText.Read(text, env), env, final, Answer(text, env, wait: false, shownOnly));

    private static Func<IReadOnlyList<TextSpan>, IReadOnlyList<IReadOnlyList<TypingClause.Japanese>>>? Answer(CompositionTextState text, ConversionEnv env, bool wait, bool shownOnly = false) => env.Settings.LiveConversion
        ? spans => LiveAnswer(text, env, spans, wait, shownOnly)
        : null;

    /// <summary><see cref="CurrentComposed"/> の文字。</summary>
    internal static string CurrentDisplay(CompositionTextState text, ConversionEnv env, bool final) => CurrentComposed(text, env, final).Text;

    /// <summary>
    /// 変換していないときに確定する文字。答えを後から受け取れるフロントでは、ライブ変換の答えが間に合っていなくても env.Deadline までは答えを待つ
    /// (受け取れないフロントは、表示のときから待っている)。
    /// </summary>
    internal static ComposedText CommittedDisplay(CompositionTextState text, ConversionEnv env) =>
        CompositionText.Compose(CompositionText.Read(text, env), env, final: true, Answer(text, env, wait: env.LateResults));
}
