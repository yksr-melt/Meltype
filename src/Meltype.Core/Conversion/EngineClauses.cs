// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Detection;
using Meltype.Conversion.Engines;
using Meltype.Notation;
using Meltype.Rewriting;
using static Meltype.Libraries.Chars.TextChars;

namespace Meltype.Conversion;

/// <summary>読みの区間を変換エンジンで文節にし、変換エンジンの答えを直す (打った記号を残す・記号の幅)。変換エンジンへの要求はここから出す。</summary>
internal static class EngineClauses
{
    /// <summary>打った対になる記号 1 つだけの文節か。</summary>
    internal static bool IsPairedSymbol(Clause clause) => clause is Clause.Japanese && clause.Reading is [var c] && NotationRules.IsPairedSymbol(c);

    /// <summary>打った記号だけの文節か (変換エンジンに渡さず、記号だけの文節にする: <see cref="ConvertSegments"/>)。</summary>
    internal static bool IsSymbols(Clause clause) => clause is Clause.Japanese && clause.Reading.Length > 0 && clause.Reading.All(NotationRules.IsTypedSymbol);

    /// <summary>
    /// 区切りの 1 案の文節。英語区間はそのまま、日本語区間は入力全体を 1 回で変換エンジンに頼んで文節にする (<see cref="ConvertSegments"/>)。
    /// 英語区間も、ローマ字として読めれば日本語の候補 (go → 語 ご ゴ) を後ろに足す。preferJapanese (Shift+Space) なら前に出す。
    /// use は変換エンジンに頼む用途 (英日の区切りの案の 2 番目以降は <see cref="ConversionUse.Alternative"/>: <see cref="Sentences"/> の OtherAlternatives)。
    /// </summary>
    internal static List<Clause> BuildClauses(CompositionTextState text, ConversionEnv env, IReadOnlyList<CompositionSegment> segments, bool preferJapanese, ConversionUse use)
    {
        var clauses = new List<Clause>();
        var rewritten = CompositionText.Rewritten(segments, env);
        var japanese = ConvertSegments(text, env, [.. segments.Select((s, i) => new TextSpan(s.IsProtected ? SpanKind.Protected : s.IsEnglish ? SpanKind.English : SpanKind.Japanese, s.IsEnglish || s.IsProtected ? rewritten[i].Text : s.Kana))], use);
        for (var s = 0; s < segments.Count; s++)
        {
            var segment = segments[s];
            if (segment.IsEnglish)
            {
                if (segment.IsProtected && !preferJapanese)
                {
                    clauses.Add(new Clause.English(segment.Raw, [segment.Raw]));
                    continue;
                }
                var english = ClauseCandidates.Distinct([.. env.Sources.UserDictionary?.Lookup(segment.Raw.ToLowerInvariant()) ?? [], .. ClauseCandidates.EnglishCandidates(env, rewritten[s])]);
                // 子音の略入力 (ast → 明日): 英字のまま見える語にも、candidates.txt の英字の読みの候補を足す (issue #62)
                if (env.Settings.ConsonantAbbreviations && segment.Raw.Length >= 2 && segment.Raw.All(char.IsAsciiLetter) && env.Sources.Candidates is { } abbreviations)
                {
                    foreach (var word in abbreviations.Lookup(segment.Raw.ToLowerInvariant()))
                    {
                        if (!english.Contains(word)) english.Add(word);
                    }
                }
                // 記号だけの英語区間にも、同梱の記号候補 (... → …) を出す。
                if (segment.Raw.All(c => !char.IsLetterOrDigit(c)))
                    english = ClauseCandidates.Distinct([.. english, .. env.Sources.Candidates?.Lookup(segment.Raw) ?? []]);
                var reading = ClauseCandidates.RomajiReading(env, segment.Raw);
                List<string> romaji = reading is null ? [] : ClauseCandidates.JapaneseCandidates(env, reading, null, SegmentBefore(env, string.Concat(clauses.Select(c => c.First))), use);
                // カタカナ表記 (export → エクスポート) は候補の最後。英字・ローマ字として読んだ候補の順は変えず、選んだときだけカタカナにする
                var katakana = (env.Sources.Candidates?.KatakanaSpellings(segment.Raw.ToLowerInvariant()) ?? []).Where(k => !romaji.Contains(k)).ToList();
                // カタカナ表記を選んでも、英語の綴りは日本語の読みでないので、その語を日本語として覚えない (覚えると次から export が えxぽrt になる)
                clauses.Add(new Clause.English(segment.Raw, preferJapanese && romaji.Count > 0
                    ? ClauseCandidates.Distinct([.. romaji, .. english, .. katakana])
                    : ClauseCandidates.Distinct([.. english, .. romaji, .. katakana]))
                { RomajiKana = CompositionText.KanaForSegment(CompositionText.Read(text, env), env, segments, s), NotLearned = [.. katakana] });
                continue;
            }
            // 候補の最後に、打ったままの英字 (あぴ → api) と全角の英字も出す (Space を連打して英字に戻せる)。
            var offset = 0;
            foreach (var converted in japanese[s])
            {
                var clause = converted with { Raw = CompositionText.RawForReading(CompositionText.Read(text, env), env, segments, s, offset, converted.Reading.Length) };
                offset += clause.Reading.Length;
                // 書き換えた文節は 1 つのまとまりで、書き換えた形と元の文字のほかの候補を足さない
                clauses.Add(clause.IsUnit ? clause : ClauseCandidates.WithTypedCandidates(text, env, ClauseCandidates.AddCandidates(env, clause)));
            }
        }
        return WithSymbolWidths(text, env, clauses);
    }

    /// <summary>
    /// 変換エンジンが返した文節の並びに、書き換えの規則 (<see cref="RewriteRules.Converted"/>: 敬語) を当てる。
    /// 書き換えた文節は、書き換えた形と元の文字だけを候補にする 1 つのまとまり (<see cref="Clause.Rewritten"/>)。
    /// </summary>
    internal static List<Clause> PostProcessJapaneseClauses(IReadOnlyList<Clause> clauses, ConversionEnv env, string? before) =>
        RewriteConverted(clauses, new ConvertedContext(before ?? "", env.Settings.KeigoMode));

    /// <summary><see cref="PostProcessJapaneseClauses"/> の、文脈 context で書き換えた文節の並び。</summary>
    internal static List<Clause> RewriteConverted(IReadOnlyList<Clause> clauses, ConvertedContext context)
    {
        if (clauses.Count == 0) return [];
        var rewritten = RewriteRules.Converted([.. clauses.Select(c => new RewriteClause(c.IsEnglish ? RewriteClauseKind.English : RewriteClauseKind.Japanese, c.First, c.Reading))], context);
        var result = new List<Clause>(rewritten.Count);
        var index = 0;
        foreach (var r in rewritten)
        {
            var original = clauses.Skip(index).Take(r.Original.Count).ToList();
            index += r.Original.Count;
            if (original is [var source] && r.Text == source.First) result.Add(source);
            else
                result.Add(new Clause.Rewritten(string.Concat(original.Select(o => o.Reading)), r.Candidates, original, r.Kind == RewriteClauseKind.English)
                {
                    Leading = 1,
                    NotLearned = [.. r.Texts],
                });
        }
        return result;
    }

    /// <summary>
    /// 区間の並び (英語の区間は英字、日本語の区間はかな) の、日本語の区間ごとの文節 (区間と同じ数・順。日本語でない区間は空)。
    /// 変換エンジンには入力全体を 1 回で頼み、答えを区間で切り分ける (<see cref="EngineAnswers"/>)。Space の変換もライブ変換も、これを通す。
    /// 日本語の区間の中の、ローマ字として読めずに残った英字 (こほぃc の c) と半角の記号 (... @) は、そのままの文節にする (<see cref="Runs"/>)。
    /// </summary>
    internal static List<List<Clause>> ConvertSegments(CompositionTextState text, ConversionEnv env, IReadOnlyList<TextSpan> spans, ConversionUse use)
    {
        var runs = spans.Select(EngineRuns).ToList();
        var answers = EngineAnswers(env, runs, use);
        var result = new List<List<Clause>>(spans.Count);
        var before = new System.Text.StringBuilder(env.Context().PrecedingText ?? "");
        for (var s = 0; s < spans.Count; s++)
        {
            if (spans[s].Kind != SpanKind.Japanese)
            {
                result.Add([]);
                before.Append(spans[s].Text);
                continue;
            }
            var segmentBefore = before.ToString();
            var clauses = new List<Clause>();
            for (var r = 0; r < runs[s].Count; r++)
            {
                var (run, keep) = runs[s][r];
                if (!keep)
                {
                    clauses.AddRange(FixAnswer(text, env, run, answers?[s][r], segmentBefore + string.Concat(clauses.Select(c => c.First)), use));
                    continue;
                }
                // ユーザー辞書に英字のまま登録した読み (zh → ←) はここでも引く
                Clause kept = new Clause.Japanese(run, ClauseCandidates.Distinct([.. env.Sources.UserDictionary?.Lookup(run) ?? [], run, .. env.Sources.Candidates?.Lookup(run) ?? [], CompositionText.ToFullWidth(run)]));
                // 記号だけを打って変換したときは、覚えた候補 (? → ⁉)。英数字と一緒に打った記号は打ったまま (#519)
                if (!TypedLetterOrDigit(text) && env.LearnedConversion(run) is { } learned) kept = ClauseCandidates.Prefer(kept, learned);
                clauses.Add(kept);
            }
            var japanese = PostProcessJapaneseClauses(clauses, env, segmentBefore);
            result.Add(japanese);
            foreach (var clause in japanese) before.Append(clause.First);
        }
        return result;
    }

    /// <summary>
    /// 区間の並び (英語の区間は英字、日本語の区間はかな) の区間ごとの文字。日本語の区間は変換した文字 (変換できなければかなのまま) で、答えは直さない。
    /// <see cref="ConvertSegments"/> と同じく、変換エンジンには入力全体を 1 回で頼む。
    /// </summary>
    internal static List<string> ConvertSpanTexts(ConversionEnv env, IReadOnlyList<TextSpan> spans, ConversionUse use)
    {
        var runs = spans.Select(EngineRuns).ToList();
        var answers = EngineAnswers(env, runs, use);
        return [.. spans.Select((s, i) => s.Kind != SpanKind.Japanese ? s.Text
            : string.Concat(runs[i].Select((r, k) => !r.Keep && answers?[i][k] is { Count: > 0 } a ? NormalizeHalfWidth(string.Concat(a.Select(c => c.Text)), r.Text) : r.Text)))];
    }

    /// <summary>区間の、変換エンジンに渡す部分 (<see cref="Runs"/>)。英語の区間はそのまま (Keep)、保護区間 (URL・メールアドレスなど) は変換エンジンに渡さない (INV-01)。</summary>
    private static List<(string Text, bool Keep)> EngineRuns(TextSpan span) => span.Kind switch
    {
        SpanKind.Japanese => Runs(span.Text),
        SpanKind.Protected => [("", true)],
        _ => [(span.Text, true)],
    };

    /// <summary>
    /// かなの区間を、変換エンジンに渡す部分と、そのままの文節にする部分 (Keep) に分ける。ローマ字として読めずに残った英字と半角の記号は、
    /// 変換エンジンが別の記号 (© ．．． ＠) にするのでそのまま。数字は、記号・英字とつながっていればそのまま (3.0 の 3 を 1 文字だけ変換すると ❸ にされる)、
    /// それ以外は変換エンジンに渡す (2026ねん → 2026年)。打った対になる記号は、1 つずつの部分にする (変換で記号の幅を選び直すとき、対の相手を同じ幅にする: Choose)。
    /// </summary>
    private static List<(string Text, bool Keep)> Runs(string kana)
    {
        var keep = new bool[kana.Length];
        for (var i = 0; i < kana.Length; i++) keep[i] = kana[i] is >= '!' and <= '~' && !char.IsAsciiDigit(kana[i]);
        for (var i = 0; i < kana.Length; i++)
        {
            if (!char.IsAsciiDigit(kana[i])) continue;
            var end = i;
            while (end < kana.Length && char.IsAsciiDigit(kana[end])) end++;
            var touches = (i > 0 && keep[i - 1]) || (end < kana.Length && keep[end]);
            for (var k = i; k < end; k++) keep[k] = touches;
            i = end - 1;
        }
        var runs = new List<(string, bool)>();
        var start = 0;
        for (var i = 1; i <= kana.Length; i++)
        {
            if (i < kana.Length && keep[i] == keep[start] && !(keep[i] && (NotationRules.IsPairedSymbol(kana[i]) || NotationRules.IsPairedSymbol(kana[i - 1])))) continue;
            runs.Add((kana[start..i], keep[start]));
            start = i;
        }
        return runs;
    }

    /// <summary>
    /// 区間の部分 (runs。Keep の部分は打ったままの文字) をつなげた入力全体を 1 回で変換エンジンに頼み、変換する部分ごとの答えに切り分ける (Keep の部分は null)。
    /// Mozc は読みの英字の後ろのかなを付属語として変換し (githubに|ｐｕｓｈする)、打った ! ? で文節の区切りを変えるので、区間ごとに頼むより区切りと漢字が正しい。
    /// 変換エンジンが答えなければ null。
    /// </summary>
    private static List<List<IReadOnlyList<ConversionClause>?>>? EngineAnswers(ConversionEnv env, IReadOnlyList<List<(string Text, bool Keep)>> runs, ConversionUse use)
    {
        if (!runs.Any(r => r.Any(p => !p.Keep && p.Text.Length > 0))) return null;
        var parts = EngineParts(runs);
        var answer = Engine(env, string.Concat(parts.Select(p => p.Text)), env.Context().PrecedingText, use);
        if (answer is null) return null;
        var split = SplitAnswer(answer, parts);
        var index = 0;
        return [.. runs.Select(r => r.Select(_ => split[index++]).ToList())];
    }

    /// <summary>区間の並び spans を変換エンジンに頼むときの読みと前の文脈 (<see cref="EngineAnswers"/>・<see cref="Engine"/>)。ライブ変換が、答えが控えにあるかを確かめるのに使う。</summary>
    internal static (string Reading, string? Before) EngineRequest(ConversionEnv env, IReadOnlyList<TextSpan> spans) =>
        EngineRequest(string.Concat(EngineParts([.. spans.Select(EngineRuns)]).Select(p => p.Text)), env.Context().PrecedingText);

    /// <summary>
    /// 読み kana を変換エンジンに頼むときの読みと前の文脈。前の文字の最後の英数字の語 (python + なら・2026 + ねん) は読みの頭に付けて、前の文脈からは除く。
    /// Mozc は前の文字列のうち最後の英数字の語しか文脈にせず、それも後ろのかなを付属語にしない (python + なら → 奈良) が、読みに入れれば付属語にする (pythonなら)。
    /// </summary>
    private static (string Reading, string? Before) EngineRequest(string kana, string? before)
    {
        var word = TrailingAsciiWord(before ?? "");
        return (word + kana, before?[..^word.Length]);
    }

    /// <summary>
    /// 変換エンジンに渡す部分の並び (区間の部分 runs。<see cref="EngineText"/>)。
    /// 最後の変換する部分より後ろの区間 (打っている途中の英単語) は渡さない (空にする)。後ろの英単語は前のかなの変換をほとんど変えず、
    /// 渡すと英字を打つたびに読みが変わって、変換エンジンの控えの答えを使えない。
    /// </summary>
    private static List<(string Text, bool Keep)> EngineParts(IReadOnlyList<List<(string Text, bool Keep)>> runs)
    {
        var last = -1;
        for (var s = 0; s < runs.Count; s++)
            if (runs[s].Any(p => !p.Keep && p.Text.Length > 0)) last = s;
        return [.. runs.SelectMany((r, s) => r.Select(p => (s > last ? "" : EngineText(p), p.Keep)))];
    }

    /// <summary>
    /// 部分の、変換エンジンに渡す読み。打った対になる記号 (( ) { } [ ] ' ") は 、 にして渡す。Mozc は記号で囲んだ語をかなのままにする ((にほん) → (にほん)) が、
    /// 打った記号は語を区切るためのもので、中の語は変換する ((日本))。、 なら Mozc は両側を文の区切りとして変換し、読みの文字の数も変わらない
    /// (空白では、後ろの語を語の頭として変換しない: (きょう) → 強)。
    /// </summary>
    private static string EngineText((string Text, bool Keep) run) => run.Keep && run.Text is [var c] && NotationRules.IsPairedSymbol(c) ? "、" : run.Text;

    /// <summary>text の最後の英数字の語 (python・2026)。英数字で終わっていなければ空。</summary>
    private static string TrailingAsciiWord(string text)
    {
        var start = text.Length;
        while (start > 0 && char.IsAsciiLetterOrDigit(text[start - 1])) start--;
        return text[start..];
    }

    /// <summary>
    /// 入力全体の答えを、部分 (parts) ごとの文節に切り分ける (Keep の部分は null)。
    /// 文節が英字・記号の部分にまたがる (githubに・面白いね!日本語?: Zenzai の答えは読み全体で 1 つの文節) なら、英字・記号を目印に文節の文字を分ける
    /// (Mozc は英字を全角にすることがあるので半角にそろえて比べる)。分けられない (変換する部分が目印なしに続く・候補に目印が無い) 文節は、かなのまま。
    /// </summary>
    private static List<IReadOnlyList<ConversionClause>?> SplitAnswer(IReadOnlyList<ConversionClause> answer, List<(string Text, bool Keep)> parts)
    {
        var reading = string.Concat(parts.Select(p => p.Text));
        var bounds = new List<(int Start, int End)>();
        var offset = 0;
        foreach (var part in parts)
        {
            bounds.Add((offset, offset + part.Text.Length));
            offset += part.Text.Length;
        }
        var result = parts.Select(p => p.Keep ? null : new List<ConversionClause>()).ToList();
        // 答えの読みの文字の数が入力全体と合わなければ、どの部分も変換しない (かなのまま)。
        // Mozc は読みの文字を置き換えて返すことがある (ー → -、（ → () ので、文字ではなく数で突き合わせ、文節の読みは入力全体のものを使う
        if (answer.Sum(c => c.Reading.Length) != reading.Length) return [.. result.Select(r => r is null ? null : (IReadOnlyList<ConversionClause>?)[])];
        var position = 0;
        foreach (var clause in answer)
        {
            var (start, end) = (position, position + clause.Reading.Length);
            position = end;
            // 文節にかかる部分と、その部分の読み
            var pieces = Enumerable.Range(0, parts.Count).Where(i => parts[i].Text.Length > 0 && start < bounds[i].End && end > bounds[i].Start)
                .Select(i => (Index: i, Text: reading[Math.Max(start, bounds[i].Start)..Math.Min(end, bounds[i].End)])).ToList();
            var converted = pieces.Where(p => !parts[p.Index].Keep).ToList();
            if (converted.Count == 0) continue;
            if (pieces.Count == 1)
            {
                result[converted[0].Index]!.Add(clause with { Reading = converted[0].Text });
                continue;
            }
            // 英数字のある部分は文字そのまま、記号だけの部分は同じ数の記号 (変換エンジン・学習は記号を別の記号にする: 、 → ・)、変換する部分は 1 文字以上の文字にする
            var pattern = new System.Text.RegularExpressions.Regex("^" + string.Concat(pieces.Select(p => !parts[p.Index].Keep ? "(.+?)"
                : p.Text.Any(char.IsAsciiLetterOrDigit) ? System.Text.RegularExpressions.Regex.Escape(p.Text) : $"[^\\p{{L}}\\p{{N}}]{{{p.Text.Length}}}")) + "$",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Singleline);
            var adjacent = pieces.Zip(pieces.Skip(1)).Any(p => !parts[p.First.Index].Keep && !parts[p.Second.Index].Keep);
            var matches = adjacent ? [] : new[] { clause.Text }.Concat(clause.Candidates ?? []).Select(c => (Candidate: c, Match: pattern.Match(HalfWidth(c)))).Where(m => m.Match.Success).ToList();
            var answered = matches.Count > 0 && matches[0].Candidate == clause.Text;
            for (var k = 0; k < converted.Count; k++)
            {
                var group = k + 1;
                List<string> texts = answered ? [.. matches.Select(m => m.Candidate.Substring(m.Match.Groups[group].Index, m.Match.Groups[group].Length)).Distinct()] : [];
                result[converted[k].Index]!.Add(answered ? clause with { Reading = converted[k].Text, Text = texts[0], Candidates = texts } : new ConversionClause(converted[k].Text, converted[k].Text));
            }
        }
        return [.. result.Select(r => (IReadOnlyList<ConversionClause>?)r)];

        static string HalfWidth(string text) => string.Concat(text.Select(c => c is >= '！' and <= '～' ? (char)(c - 0xFEE0) : c));
    }

    /// <summary>日本語のかなの変換エンジンの答え (無ければかなのまま) を直す (<see cref="AnswerFixes.Fix"/>)。</summary>
    private static List<Clause> FixAnswer(CompositionTextState text, ConversionEnv env, string kana, IReadOnlyList<ConversionClause>? answer, string before, ConversionUse use)
    {
        IReadOnlyList<ConversionClause> parts = answer is { Count: > 0 } ? answer : [.. SplitAtMarks(new ConversionClause(kana, kana))];
        var context = new AnswerContext(EngineClauses.CueBefore(env) + EnglishInComposition(text, env), env.Context().FollowingText ?? "", env.Context().PrecedingText ?? "", TypedLetterOrDigit(text),
            ContextRule: (reading, surrounding, text) => env.Sources.ContextRules?.Choose(reading, surrounding, text, t => Standalone(env, t)),
            Learned: env.LearnedConversion,
            UserWords: reading => env.Sources.UserDictionary?.Lookup(reading) ?? [],
            IsListedReading: reading => env.Sources.Candidates?.Contains(reading) == true,
            Convert: (reading, text) => Convert(env, reading, text, use));
        return [.. AnswerFixes.Fix(parts, kana, before, context).Select(a => (Clause)new Clause.Japanese(a.Reading, [.. a.Candidates])
        {
            EngineAnswer = a.Engine, Zenzai = a.Zenzai,
            EngineCandidates = answer is { Count: > 0 } ? a.EngineCandidates ?? [] : null,
        })];
    }

    /// <summary>打ったものに英数字があるか (打った記号を戻すか決める <see cref="AnswerFixes"/>・<see cref="KeepTypedSymbols"/> が見る。ライブ変換の控えの key にも入れる)。</summary>
    internal static bool TypedLetterOrDigit(CompositionTextState text) => text.TypedRaw.Any(char.IsLetterOrDigit);

    /// <summary>1 つの文節の最初の候補を決める所 (Reconvert・WholeClause) の最後に呼ぶ。打った記号を最初の候補に戻す (<see cref="AnswerFixes.KeepTypedSymbols"/>)。</summary>
    internal static Clause KeepTypedSymbols(CompositionTextState text, Clause clause, string reading)
    {
        if (!TypedLetterOrDigit(text)) return clause;
        var answer = new FixedAnswer(reading, clause.Engine ?? clause.First, clause.Built, clause.ZenzaiText);
        if (AnswerFixes.KeepTypedSymbols([answer], reading) is not [var kept] || ReferenceEquals(kept, answer)) return clause;
        return clause is Clause.Japanese japanese ? japanese with { Built = [.. kept.Candidates], Zenzai = kept.Zenzai } : clause with { Built = [.. kept.Candidates] };
    }

    /// <summary>
    /// 確定し直しで英語に戻さない、する活用のローマ字。
    /// sure は make sure で英文に直す必要があるので入れない (すれ と読めても除外)。
    /// </summary>
    private static readonly HashSet<string> SuruRomajiKeepJapanese =
        ["site", "sita", "suru", "shite", "shita", "shimasu", "shinai", "shiyou", "shiro", "sezu"];

    internal static bool IsSuruRomajiKeepJapanese(ConversionEnv env, string raw)
    {
        var lower = raw.ToLowerInvariant();
        if (!SuruRomajiKeepJapanese.Contains(lower)) return false;
        var reading = env.Detector.Romaji.ConvertLenient(lower, final: true);
        return WordJudge.IsSuruForm(reading);
    }

    /// <summary>
    /// 打った記号の文節 (対になる記号・句読点・全角にした記号) の最初の候補を、打っている間の表示と同じ形にする
    /// (英語を囲む記号の間の句読点と記号は、打った半角のまま: "google."・(Go!))。
    /// 形は文の並び全体で決まる (<see cref="NotationRules.Show"/>。"google" の " は半角、「きょう」の [ は「) ので、文節の並びの文字をつないで決める。
    /// chosen は、ユーザーが選び直した文節の文字 (選び直した記号の形に、対の相手を合わせる)。
    /// </summary>
    internal static List<Clause> WithSymbolWidths(CompositionTextState text, ConversionEnv env, IReadOnlyList<Clause> clauses, Func<Clause, string?>? chosen = null)
    {
        var state = CompositionText.Read(text, env);
        bool Decides(Clause c) => chosen?.Invoke(c) is null && c is Clause.Japanese && (IsPairedSymbol(c) || IsTypedSymbols(c, state.Symbols));
        if (!clauses.Any(Decides)) return [.. clauses];
        var parts = clauses.Select(c => !Decides(c) ? ClauseText.Candidate(c, chosen?.Invoke(c) ?? c.First) : ComposedText.Reading(c.Reading)).ToList();
        var shown = NotationRules.Show(ComposedText.Concat(parts), CompositionText.TypedForNotation(state), state.Symbols).Text;
        // 文節ごとに切り分けるので、表記の規則は文字の数を変えない
        if (shown.Length != parts.Sum(p => p.Length)) throw new InvalidOperationException($"記号の形を決めたら文字の数が変わった: {string.Concat(parts.Select(p => p.Text))} → {shown}");
        var result = new List<Clause>();
        var offset = 0;
        for (var i = 0; i < clauses.Count; i++)
        {
            var part = shown.Substring(offset, parts[i].Length);
            offset += parts[i].Length;
            result.Add(Decides(clauses[i]) && part != clauses[i].First ? ClauseCandidates.Prefer(clauses[i], part) : clauses[i]);
        }
        return result;
    }

    /// <summary>
    /// 句読点か打った記号だけの文節で、最初の候補の文字がどれも、打った文字のままか打っている間の表示と同じ形 (句読点は , . にした形も) のもの。
    /// 変換エンジン・学習で選んだ別の記号は変えない。
    /// </summary>
    private static bool IsTypedSymbols(Clause clause, SymbolStyle symbols) =>
        clause.Reading.Length > 0 && clause.First.Length == clause.Reading.Length &&
        clause.Reading.Zip(clause.First).All(p => ComposedText.IsMark(p.First) ? p.Second == p.First || p.Second == (p.First == '、' ? ',' : '.')
            : NotationRules.IsTypedSymbol(p.First) && (p.Second == p.First || p.Second == NotationRules.Symbol(p.First, symbols)));

    /// <summary>
    /// 変換エンジンで文節に区切って変換する。use は頼む用途。打っている間に見せる答え (env.ShownConversion) なら、その問い合わせを通す。
    /// そうでなければ env.Deadline まで待つ。前の文字の最後の英数字の語は読みに入れて頼む (<see cref="EngineRequest(string, string?)"/>)。
    /// </summary>
    private static List<ConversionClause>? Engine(ConversionEnv env, string kana, string? before, ConversionUse use)
    {
        var (reading, context) = EngineRequest(kana, before);
        var result = env.ShownConversion is { } shown ? shown.Convert(reading, context, use) : env.Conversion.Convert(reading, context, use, env.Deadline);
        if (result is null) return null;
        List<ConversionClause> clauses = [.. result.SelectMany(SplitAtMarks)];
        // 読みの頭に付けた英数字の語の分を除く
        return reading.Length == kana.Length ? clauses : [.. SplitAnswer(clauses, [(reading[..^kana.Length], true), (kana, false)])[1]!];
    }

    /// <summary>
    /// 変換エンジンの文節を、打った句読点 (読みの 、。) だけの文節とほかの文節に分ける。Mozc は自分で分けるので、分けるのは読み全体で 1 つの文節の Zenzai の答えなど。
    /// 読みと文字の句読点が合わない文節・ユーザー辞書の語 (読みに 、。 を入れて登録した語) は分けない。
    /// </summary>
    internal static IEnumerable<ConversionClause> SplitAtMarks(ConversionClause clause)
    {
        if (clause.UserWord || !clause.Reading.Any(ComposedText.IsMark)) return [clause];
        var (readings, texts) = (Runs(clause.Reading), Runs(clause.Text));
        return readings.Count > 1 && readings.Where(Marks).SequenceEqual(texts.Where(Marks)) && readings.Select(Marks).SequenceEqual(texts.Select(Marks))
            ? readings.Zip(texts, (reading, text) => clause with { Reading = reading, Text = text, Candidates = null })
            : [clause];

        static List<string> Runs(string text) => [.. System.Text.RegularExpressions.Regex.Matches(text, "[、。]+|[^、。]+").Select(m => m.Value)];
        static bool Marks(string run) => ComposedText.IsMark(run[0]);
    }

    /// <summary>読み全体を変換した文字列と、Zenzai の答え (すべての文節が Zenzai の答えのとき。そうでなければ null)。変換できなければかなのまま。</summary>
    internal static (string Text, string? Zenzai) ConvertWithAttribution(ConversionEnv env, string kana, string? before, ConversionUse use)
    {
        var clauses = Engine(env, kana, before, use);
        var text = NormalizeHalfWidth(clauses is { Count: > 0 } ? string.Concat(clauses.Select(c => c.Text)) : kana, kana);
        return (text, clauses is { Count: > 0 } && clauses.All(c => c.Zenzai) ? text : null);
    }

    /// <summary>読み全体を変換した文字列。変換できなければかなのまま。</summary>
    internal static string Convert(ConversionEnv env, string kana, string? before, ConversionUse use) => ConvertWithAttribution(env, kana, before, use).Text;

    /// <summary>
    /// 文の中での変換結果がある文節の候補に足す「その読みだけの変換」(前の文脈なし)。
    /// 最初の候補は文の中での変換結果なので変わらない。
    /// </summary>
    internal static string Standalone(ConversionEnv env, string kana) => Convert(env, kana, null, ConversionUse.Standalone);

    /// <summary>
    /// 同じ変換ボックスの英字の区間 (ph|しけんし の ph)。文脈の手がかりは同じ日本語の区間の文節しか見ないので、英字の区間を足す (issue #1276)。
    /// 続いた英字の区間 (gra|ph) は 1 語のままにし、日本語の区間を空白にする (英字の手がかりは英単語の境界で当てるため)。
    /// </summary>
    internal static string EnglishInComposition(CompositionTextState text, ConversionEnv env) =>
        string.Concat(CompositionText.ConversionSegments(CompositionText.Read(text, env), env).Select(s => s.IsEnglish ? s.Raw : " "));

    /// <summary>
    /// 変換ボックスの一部の読みを変換するときの、キャレットの前の文字列: 入力欄のキャレットの前に、変換ボックスの中でその読みより前に出ている文字を足したもの。
    /// </summary>
    internal static string SegmentBefore(ConversionEnv env, string inComposition) => (env.Context().PrecedingText ?? "") + inComposition;

    /// <summary>
    /// 文脈の手がかり (ContextRules) を探すキャレットの前: 近くの 20 文字だけ。手がかりは同じ話題の近くの語 (気温 → 暑い) で、
    /// 入力欄の前のほうにある語まで見ると、別の話題の語でも当たる。
    /// </summary>
    internal static string CueBefore(ConversionEnv env) => env.Context().PrecedingText is { } before ? before[^Math.Min(20, before.Length)..] : "";
}
