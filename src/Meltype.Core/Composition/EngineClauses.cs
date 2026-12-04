// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Detection;
using Meltype.Engine;
using Meltype.Notation;
using Meltype.Rewriting;
using static Meltype.Libraries.Chars.TextChars;

namespace Meltype.Composition;

/// <summary>読みの区間を変換エンジンで文節にし、変換エンジンの答えを直す (打った記号を残す・記号の幅)。変換エンジンへの要求はここから出す。</summary>
internal static class EngineClauses
{
    /// <summary>打った対になる記号 1 つだけの文節か。</summary>
    internal static bool IsPairedSymbol(Clause clause) => clause is Clause.Japanese && clause.Reading is [var c] && NotationRules.IsPairedSymbol(c);

    /// <summary>
    /// 区切りの 1 案の文節。英語区間はそのまま、日本語区間は文脈を付けて変換エンジンで文節に区切って変換する。
    /// 英語区間も、ローマ字として読めれば日本語の候補 (go → 語 ご ゴ) を後ろに足す。preferJapanese (Shift+Space) なら前に出す。
    /// zenzai は Zenzai にも頼むか (英日の区切りの案の 2 番目以降は頼まない: <see cref="ConversionStart.OtherAlternatives"/>)。
    /// </summary>
    internal static List<Clause> BuildClauses(CompositionInput input, CompositionEnv env, IReadOnlyList<CompositionSegment> segments, bool preferJapanese, bool zenzai)
    {
        var clauses = new List<Clause>();
        var rewritten = CompositionText.Rewritten(segments, env);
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
                var english = ClauseCandidates.Distinct([.. env.Services.UserDictionary?.Lookup(segment.Raw.ToLowerInvariant()) ?? [], .. ClauseCandidates.EnglishCandidates(env, rewritten[s])]);
                // 子音の略入力 (ast → 明日): 英字のまま見える語にも、candidates.txt の英字の読みの候補を足す (issue #62)
                if (env.Settings.ConsonantAbbreviations && segment.Raw.Length >= 2 && segment.Raw.All(char.IsAsciiLetter) && env.Services.Candidates is { } abbreviations)
                {
                    foreach (var word in abbreviations.Lookup(segment.Raw.ToLowerInvariant()))
                    {
                        if (!english.Contains(word)) english.Add(word);
                    }
                }
                // 記号だけの英語区間にも、同梱の記号候補 (... → …) を出す。
                if (segment.Raw.All(c => !char.IsLetterOrDigit(c)))
                    english = ClauseCandidates.Distinct([.. english, .. env.Services.Candidates?.Lookup(segment.Raw) ?? []]);
                var reading = ClauseCandidates.RomajiReading(env, segment.Raw);
                List<string> romaji = reading is null ? [] : ClauseCandidates.JapaneseCandidates(env, reading, null, SegmentBefore(env, string.Concat(clauses.Select(c => c.First))), zenzai);
                // カタカナ表記 (export → エクスポート) は候補の最後。英字・ローマ字として読んだ候補の順は変えず、選んだときだけカタカナにする
                var katakana = (env.Services.Candidates?.KatakanaSpellings(segment.Raw.ToLowerInvariant()) ?? []).Where(k => !romaji.Contains(k)).ToList();
                // カタカナ表記を選んでも、英語の綴りは日本語の読みでないので、その語を日本語として覚えない (覚えると次から export が えxぽrt になる)
                clauses.Add(new Clause.English(segment.Raw, preferJapanese && romaji.Count > 0
                    ? ClauseCandidates.Distinct([.. romaji, .. english, .. katakana])
                    : ClauseCandidates.Distinct([.. english, .. romaji, .. katakana]))
                { RomajiKana = CompositionText.KanaForSegment(CompositionText.Read(input.Text, env), env, segments, s), NotLearned = [.. katakana] });
                continue;
            }
            if (segment.Kana.Length == 0) continue;
            var before = SegmentBefore(env, string.Concat(clauses.Select(c => c.First)));
            var japanese = PostProcessJapaneseClauses(ConvertJapaneseSegment(input, env, segment.Kana, s > 0 && segments[s - 1].IsEnglish, before, zenzai), env, before);
            // 候補の最後に、打ったままの英字 (あぴ → api) と全角の英字も出す (Space を連打して英字に戻せる)。
            var offset = 0;
            foreach (var converted in japanese)
            {
                var clause = converted with { Raw = CompositionText.RawForReading(CompositionText.Read(input.Text, env), env, segments, s, offset, converted.Reading.Length) };
                offset += clause.Reading.Length;
                // 書き換えた文節は 1 つのまとまりで、書き換えた形と元の文字のほかの候補を足さない
                clauses.Add(clause.IsUnit ? clause : ClauseCandidates.WithTypedCandidates(input, env, ClauseCandidates.AddCandidates(env, clause)));
            }
        }
        return WithSymbolWidths(input, env, clauses);
    }

    /// <summary>
    /// 変換エンジンが返した文節の並びに、書き換えの規則 (<see cref="RewriteRules.Converted"/>: 敬語) を当てる。
    /// 書き換えた文節は、書き換えた形と元の文字だけを候補にする 1 つのまとまり (<see cref="Clause.Rewritten"/>)。
    /// </summary>
    internal static List<Clause> PostProcessJapaneseClauses(IReadOnlyList<Clause> clauses, CompositionEnv env, string? before) =>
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
    /// 英日の区間分けの日本語の区間を変換エンジンで変換する。英字・記号の部分はそのままの文節にする。Space の変換もライブ変換も、区間ごとにこれを通す。
    /// afterEnglish は、区間が英語の区間のすぐ後ろか (英単語の後ろの付属語の直し)。
    /// </summary>
    internal static List<Clause> ConvertJapaneseSegment(CompositionInput input, CompositionEnv env, string kana, bool afterEnglish, string before, bool zenzai)
    {
        // ローマ字として読めずに残った英字 (こほぃc の c) と半角の記号 (... @) は、変換エンジンに渡すと別の記号 (© ．．． ＠) にされるので、
        // そのままの文節にする。数字は、記号・英字とつながっていればそのまま (3.0 の 3 を 1 文字だけ渡すと ❸ にされる)、
        // それ以外は変換エンジンに渡す (2026ねん → 2026年)。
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
        if (keep.Any(k => k))
        {
            var result = new List<Clause>();
            var start = 0;
            for (var i = 1; i <= kana.Length; i++)
            {
                // 打った対になる記号は、1 つずつの文節にする (変換で記号の幅を選び直すとき、対の相手を同じ幅にする: Choose)
                if (i < kana.Length && keep[i] == keep[start] && !(keep[i] && (NotationRules.IsPairedSymbol(kana[i]) || NotationRules.IsPairedSymbol(kana[i - 1])))) continue;
                var run = kana[start..i];
                // ユーザー辞書に英字のまま登録した読み (zh → ←) はここでも引く
                if (keep[start]) result.Add(new Clause.Japanese(run, ClauseCandidates.Distinct([.. env.Services.UserDictionary?.Lookup(run) ?? [], run, .. env.Services.Candidates?.Lookup(run) ?? [], CompositionText.ToFullWidth(run)])));
                else result.AddRange(ConvertJapaneseSegment(input, env, run, afterEnglish && start == 0, before + string.Concat(result.Select(c => c.First)), zenzai));
                start = i;
            }
            return result;
        }
        return ConvertWithEngine(input, env, kana, afterEnglish, before, zenzai);
    }

    /// <summary>日本語のかなを変換エンジンで文節に区切って変換し、変換エンジンの答えを直す (<see cref="AnswerFixes.Fix"/>)。</summary>
    private static List<Clause> ConvertWithEngine(CompositionInput input, CompositionEnv env, string kana, bool afterEnglish, string before, bool zenzai)
    {
        var result = Engine(env, kana, before, zenzai);
        IReadOnlyList<ConversionClause> parts = result ?? [.. SplitAtMarks(new ConversionClause(kana, kana))];
        var context = new AnswerContext(EngineClauses.CueBefore(env) + OtherSegments(input, env, kana), env.Context().FollowingText ?? "", env.Context().PrecedingText ?? "", afterEnglish, TypedLetterOrDigit(input),
            ContextRule: (reading, surrounding, text) => env.Services.ContextRules?.Choose(reading, surrounding, text, t => Standalone(env, t)),
            Learned: env.Learning.LearnedConversion,
            UserWords: reading => env.Services.UserDictionary?.Lookup(reading) ?? [],
            IsListedReading: reading => env.Services.Candidates?.Contains(reading) == true,
            Convert: (reading, text) => Convert(env, reading, text, zenzai),
            StartsWithSuruForm: reading => WordJudge.SuruForms.Any(reading.StartsWith));
        return [.. AnswerFixes.Fix(parts, kana, before, context).Select(a => (Clause)new Clause.Japanese(a.Reading, [.. a.Candidates])
        {
            EngineAnswer = a.Engine, Zenzai = a.Zenzai,
            EngineCandidates = result is not null ? a.EngineCandidates ?? [] : null,
        })];
    }

    /// <summary>打ったものに英数字があるか (打った記号を戻すか決める <see cref="AnswerFixes"/>・<see cref="KeepTypedSymbols"/> が見る。ライブ変換の控えの key にも入れる)。</summary>
    internal static bool TypedLetterOrDigit(CompositionInput input) => input.Text.TypedRaw.Any(char.IsLetterOrDigit);

    /// <summary>1 つの文節の最初の候補を決める所 (Reconvert・WholeClause) の最後に呼ぶ。打った記号を最初の候補に戻す (<see cref="AnswerFixes.KeepTypedSymbols"/>)。</summary>
    internal static Clause KeepTypedSymbols(CompositionInput input, Clause clause, string reading)
    {
        if (!TypedLetterOrDigit(input)) return clause;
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

    internal static bool IsSuruRomajiKeepJapanese(CompositionEnv env, string raw)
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
    internal static List<Clause> WithSymbolWidths(CompositionInput input, CompositionEnv env, IReadOnlyList<Clause> clauses, Func<Clause, string?>? chosen = null)
    {
        bool Decides(Clause c) => chosen?.Invoke(c) is null && c is Clause.Japanese && (IsPairedSymbol(c) || IsTypedSymbols(c));
        if (!clauses.Any(Decides)) return [.. clauses];
        var state = CompositionText.Read(input.Text, env);
        var parts = clauses.Select(c => !Decides(c) ? ClauseText.Candidate(c, chosen?.Invoke(c) ?? c.First)
            : IsPairedSymbol(c) ? ComposedText.Reading(c.Reading) : ComposedText.Converted(c.Reading, c.Reading)).ToList();
        var shown = NotationRules.Show(ComposedText.Concat(parts), CompositionText.TypedForNotation(state), CompositionText.Symbols(state)).Text;
        // 文節ごとに切り分けるので、表記の規則は文字の数を変えない
        if (shown.Length != parts.Sum(p => p.Length)) throw new InvalidOperationException($"記号の形を決めたら文字の数が変わった: {string.Concat(parts.Select(p => p.Text))} → {shown}");
        var result = new List<Clause>();
        var offset = 0;
        for (var i = 0; i < clauses.Count; i++)
        {
            var text = shown.Substring(offset, parts[i].Length);
            offset += parts[i].Length;
            result.Add(Decides(clauses[i]) && text != clauses[i].First ? ClauseCandidates.Prefer(clauses[i], text) : clauses[i]);
        }
        return result;
    }

    /// <summary>
    /// 句読点か、日本語の中で全角にした記号 (！ ？) だけの文節で、最初の候補が読みのままか、打っている間の表示と同じ半角に決めたものか。
    /// 変換エンジン・学習で選んだ別の記号は変えない。
    /// </summary>
    private static bool IsTypedSymbols(Clause clause) =>
        clause.Reading.Length > 0 && clause.Reading.All(c => ComposedText.IsMark(c) || c is >= '！' and <= '～' && !char.IsLetterOrDigit(c)) &&
        (clause.First == clause.Reading || clause.First == CompositionText.SymbolsToHalfWidth(clause.Reading).Replace('、', ',').Replace('。', '.'));

    /// <summary>変換エンジンで文節に区切って変換する (待つのは env.Deadline まで)。zenzai は Zenzai にも頼むか (<see cref="ConversionRequest.Zenzai"/>)。</summary>
    private static List<ConversionClause>? Engine(CompositionEnv env, string kana, string? before, bool zenzai)
    {
        var request = new ConversionRequest(kana, string.IsNullOrEmpty(before) ? null : before) { Zenzai = zenzai, Deadline = env.Deadline };
        var result = env.Converter.Convert(request);
        return result?.SelectMany(SplitAtMarks).ToList();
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
    internal static (string Text, string? Zenzai) ConvertWithAttribution(CompositionEnv env, string kana, string? before, bool zenzai)
    {
        var clauses = Engine(env, kana, before, zenzai);
        var text = NormalizeHalfWidth(clauses is { Count: > 0 } ? string.Concat(clauses.Select(c => c.Text)) : kana, kana);
        return (text, clauses is { Count: > 0 } && clauses.All(c => c.Zenzai) ? text : null);
    }

    /// <summary>読み全体を変換した文字列。変換できなければかなのまま。</summary>
    internal static string Convert(CompositionEnv env, string kana, string? before, bool zenzai) => ConvertWithAttribution(env, kana, before, zenzai).Text;

    /// <summary>
    /// 文の中での変換結果がある文節の候補に足す「その読みだけの変換」(前の文脈なし)。Zenzai には頼まない (<see cref="ConversionRequest.Zenzai"/>)。
    /// 最初の候補は文の中での変換結果なので変わらない。
    /// </summary>
    internal static string Standalone(CompositionEnv env, string kana) => Convert(env, kana, null, zenzai: false);

    // 打ちかけのローマ字 (いんさつすr の r)。付けたまま頼むと、区間そのものの変換と別の要求になり、子音を打つたびに手がかりの答えを待つ
    private static readonly char[] PendingLetters = [.. "abcdefghijklmnopqrstuvwxyz"];

    /// <summary>
    /// 同じ変換ボックスの、kana を含む区間のほかの区間 (ph|しけんし の ph、かみは|PDF|をいんさつする の PDFを印刷する)。
    /// 日本語の区間は区間ごとに変換するので、文脈の手がかりに足す (issue #1276・#2701)。
    /// 続いた英字の区間 (gra|ph) は 1 語のままにし、kana を含む区間は空白にする (英字の手がかりは英単語の境界で当てるため)。
    /// kana を含む区間が分からなければ、日本語の区間はすべて空白にする (その区間の変換結果を、その区間の手がかりにしないため)。
    /// </summary>
    internal static string OtherSegments(CompositionInput input, CompositionEnv env, string kana)
    {
        var segments = CompositionText.ConversionSegments(CompositionText.Read(input.Text, env), env);
        var own = segments.ToList().FindIndex(s => !s.IsEnglish && s.Kana.Contains(kana, StringComparison.Ordinal));
        return string.Concat(segments.Select((s, i) => s.IsEnglish ? s.Raw : own < 0 || i == own ? " " : CueText(env, s.Kana.TrimEnd(PendingLetters))));
    }

    /// <summary>
    /// 手がかりにする区間の変換結果。答えがまだなら、答えのある一番長い先頭の部分 (いんさつする の答えを待つ間は いんさつす) の変換結果。
    /// 打つたびに手がかりが消えると、前の区間の表示が揺れる (紙 → 神 → 紙)。
    /// </summary>
    private static string CueText(CompositionEnv env, string kana)
    {
        if (!env.LateResults || env.Deadline != 0)
            return Engine(env, kana, null, zenzai: false) is { } answer ? string.Concat(answer.Select(c => c.Text)) : " ";

        // ライブ変換は、表示する区間の変換で読み全体を頼む。手がかりを探すだけの問い合わせでその依頼を上書きしない。
        for (var length = kana.Length; length > 0; length--)
        {
            var request = new ConversionRequest(kana[..length], null) { Zenzai = false, Deadline = 0 };
            if (env.Converter.Cached(request) is { } clauses) return string.Concat(clauses.Select(c => c.Text));
        }
        return " ";
    }

    /// <summary>
    /// <see cref="OtherSegments"/> の結果を決める、変換する前の区間の並び。ライブ変換の控えの key に入れる (変換エンジンに頼まずに控えを引くため)。
    /// </summary>
    internal static string CueSegments(CompositionInput input, CompositionEnv env) =>
        string.Join('|', CompositionText.ConversionSegments(CompositionText.Read(input.Text, env), env).Select(s => s.IsEnglish ? s.Raw : s.Kana));

    /// <summary>
    /// 変換ボックスの日本語の区間を変換するときの、キャレットの前の文字列: 入力欄のキャレットの前に、変換ボックスの中でその区間より前に出ている文字
    /// (英語の区間は英字のまま) を足したもの (github + にpushした の に は、github の後ろとして変換する)。
    /// </summary>
    internal static string SegmentBefore(CompositionEnv env, string inComposition) => (env.Context().PrecedingText ?? "") + inComposition;

    /// <summary>
    /// 文脈の手がかり (ContextRules) を探すキャレットの前: 近くの 20 文字だけ。手がかりは同じ話題の近くの語 (気温 → 暑い) で、
    /// 入力欄の前のほうにある語まで見ると、別の話題の語でも当たる。
    /// </summary>
    internal static string CueBefore(CompositionEnv env) => env.Context().PrecedingText is { } before ? before[^Math.Min(20, before.Length)..] : "";
}
