// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text;
using Meltype.Conversion.Utility;
using Meltype.Detection;
using Meltype.Libraries.Chars;
using Meltype.Rewriting;

namespace Meltype.Conversion;

/// <summary>変換を始めたときの文節 (<see cref="Sentences.Start"/>)。種類ごとに、前に選んだ候補の当て方が違う。</summary>
internal abstract record StartedSentence
{
    private StartedSentence() { }

    /// <summary>入力の全体に一致したユーティリティ変換の Replace の文節。前に選んだ候補は、候補の順 (注記と同じ順) を変えずに選択だけ戻す。</summary>
    public sealed record Fixed(Clause.Fixed Utility) : StartedSentence;

    /// <summary>打った英字全体がユーザー辞書の読みか子音の略入力の読みの、1 つの文節。前に選んだ候補を当てない。</summary>
    public sealed record Registered(Clause.English Word) : StartedSentence;

    /// <summary>区切りを変換した文節の並び (英日の区切りの別案があれば文全体の文節 1 つ)。</summary>
    public sealed record Built(List<Clause> Clauses) : StartedSentence;
}

/// <summary>変換を始める: 打ったものから文の案 (文節の並び) を組み立てる。英日の区切りの別案・ユーティリティ変換・登録した読み・ローマ字の文の変換。</summary>
internal static class Sentences
{
    internal static bool HasRegisteredReading(CompositionTextState text, ConversionEnv env) =>
        !text.Options.KanaInput && text.Mode == DisplayMode.Auto && TypedText.Of(text, env).Raw is { Length: >= 2 } raw && raw.All(char.IsAsciiLetter) &&
        (env.Sources.UserDictionary?.Lookup(raw.ToLowerInvariant()) is { Count: > 0 } ||
         env.Settings.ConsonantAbbreviations && env.Sources.Candidates?.Lookup(raw.ToLowerInvariant()) is { Count: > 0 });

    /// <summary>ローマ字のまま入った文か (英字を含み、半角の英数字・記号・空白だけ)。</summary>
    internal static bool IsRomajiText(string text) =>
        text.Any(char.IsAsciiLetter) && text.All(c => c is >= ' ' and <= '~') && text.Trim().Length > 0;

    /// <summary>
    /// ローマ字の文を、打ったときと同じ判定で日本語にする。空白で区切った語ごとに英語 / 日本語を判定し (前の語が英語かも手がかりにする)、
    /// 続く日本語の語はつなげて 1 つの文として変換する (asita no → 明日の)。英語の語は前後に空白を残す
    /// (asita no meeting de review shimasu → 明日の meeting で review します)。
    /// </summary>
    internal static string ConvertRomajiText(ConversionEnv env, string text)
    {
        var output = new StringBuilder();
        var kana = new StringBuilder();
        var englishWords = 0;
        foreach (var word in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            // 前の語が日本語でも「日本語の続き」とはしない (空白で区切って打った語なので、語の途中ではない)。
            // 英語の語が 2 語以上続いた後は、打つときと同じく英文の続き (this is + a)
            var context = TextContext.None with { PrecedingEnglish = englishWords > 0 ? true : null, PrecedingEnglishSentence = englishWords >= 2 };
            var typedEnv = env.ForFragment() with { Context = () => context };
            var segments = TypedText.TypedOf(TextEdits.OfLetters(word), typedEnv).Segments();
            var shown = TextComposer.TypedSpans(segments, env);
            for (var i = 0; i < segments.Count; i++)
            {
                var segment = segments[i];
                if (!segment.IsEnglish)
                {
                    kana.Append(segment.Kana);
                    continue;
                }
                // 英語の語: 前の日本語をまとめて変換してから、空白で区切って足す
                if (kana.Length > 0) output.Append(EngineClauses.Convert(env, kana.ToString(), EngineClauses.SegmentBefore(env, output.ToString()), ConversionUse.Sentence));
                kana.Clear();
                if (output.Length > 0 && output[^1] != ' ') output.Append(' ');
                output.Append(shown[i].Text).Append(' ');
            }
            englishWords = segments.Count > 0 && segments[^1].IsEnglish ? (segments.Count == 1 ? englishWords + 1 : 1) : 0;
        }
        if (kana.Length > 0) output.Append(EngineClauses.Convert(env, kana.ToString(), EngineClauses.SegmentBefore(env, output.ToString()), ConversionUse.Sentence));
        return output.ToString().TrimEnd();
    }

    /// <summary>
    /// 区切りを文節にして変換する (<see cref="EngineClauses.BuildClauses"/>)。英日の区切りの別案か読み全体の分野の語があれば、文全体を 1 つの文節にして、案ごとの文を候補にする。
    /// F6〜F8 でかなにして見せているときは、打った英字をすべてローマ字として読んで変換する。文節が無ければ null。direct は英数 (Composition の CompositionState.Direct) か。
    /// </summary>
    internal static StartedSentence? Start(CompositionTextState text, ConversionEnv env, bool preferJapanese, bool direct, string? selectionAtStart = null)
    {
        var asKana = text.Mode.IsKana();
        var typed = TypedText.Of(text, env);
        var segments = asKana ? typed.AllJapaneseSegments() : typed.ConversionSegments();
        var utility = Utilities(text, env, segments, direct, selectionAtStart);
        if (utility is { Placement: UtilityPlacement.Replace })
        {
            return new StartedSentence.Fixed(new Clause.Fixed(utility.Reading ?? typed.Raw, utility.Reading is null, [.. utility.Candidates])
            {
                Raw = typed.Raw,
                FixedColors = utility.Colors,
                NotLearned = [.. utility.NotLearned],
            });
        }
        // 打った英字全体がユーザー辞書の読み (helloworld → 登録した語) か子音の略入力の読み (ast → 明日。issue #62) なら、
        // 区間に分けずに 1 つの文節にして、その語を候補の先頭にする。ローマ字として読めれば、その読みの漢字も出す (go → 後・語・碁)
        if (HasRegisteredReading(text, env))
        {
            var typedRaw = typed.Raw;
            var lower = typedRaw.ToLowerInvariant();
            List<string> registered = [.. env.Sources.UserDictionary?.Lookup(lower) ?? [], .. env.Settings.ConsonantAbbreviations ? env.Sources.Candidates?.Lookup(lower) ?? [] : []];
            var reading = ClauseCandidates.RomajiReading(env, typedRaw);
            List<string> romaji = reading is null ? [] : ClauseCandidates.JapaneseCandidates(env, reading, null, EngineClauses.SegmentBefore(env, ""), ConversionUse.Sentence);
            var english = ClauseCandidates.EnglishCandidates(env, RewriteRules.Word(typedRaw, env.Rewriting));
            return new StartedSentence.Registered(new Clause.English(typedRaw, preferJapanese
                ? ClauseCandidates.Distinct([.. registered, .. romaji, .. english])
                : ClauseCandidates.Distinct([.. registered, .. english, .. romaji]))
            { Raw = typedRaw, RomajiKana = reading });
        }
        // 区切りの別案があれば、別案ごとに変換した文を 1 つの文節の候補にする (issue #1737)
        var alternatives = utility is null && !asKana ? typed.ConversionSegmentAlternatives(MaxSegmentationAlternatives) : [segments];
        var clauses = EngineClauses.BuildClauses(text, env, alternatives[0], preferJapanese, ConversionUse.Sentence);
        if (clauses.Count == 0) return null;
        List<List<Clause>> others = alternatives.Count > 1 ? OtherAlternatives(text, env, alternatives, preferJapanese) : [];
        if (utility is null && DomainWord(text, env, clauses) is { } word) others.Add([word]);
        if (others.Count > 0 && WholeSentenceClause(text, env, [clauses, .. others]) is { } whole)
            clauses = [whole];
        if (utility is not null) clauses = [WithUtility(text, env, clauses, utility, segments[0].Kana)];
        return new StartedSentence.Built(clauses);
    }

    /// <summary>
    /// 変換を始めたときに選ぶ文節。打った記号だけの文節 ("kyou" の "・kyou! の !) と保護区間 ("@user" の @user。打ったままの 1 つしか候補が無い) は飛ばす
    /// (選び直したいのはたいてい中の語)。
    /// </summary>
    internal static int InitialClause(ConversionEnv env, IReadOnlyList<Clause> clauses)
    {
        var words = Enumerable.Range(0, clauses.Count).Where(i => !EngineClauses.IsSymbols(clauses[i]) && clauses[i] is not Clause.English { Built: [_] }).ToList();
        if (words.Count == 0) return env.Settings.ConversionStartsAtLastClause ? clauses.Count - 1 : 0;
        return env.Settings.ConversionStartsAtLastClause ? words[^1] : words[0];
    }

    // 変換の候補に出す英日の区切りの案の数 (いちばん良い案を含む)
    private const int MaxSegmentationAlternatives = 4;

    /// <summary>英日の区切りの案のうち 2 番目以降の文節。空になった案は除く。</summary>
    private static List<List<Clause>> OtherAlternatives(CompositionTextState text, ConversionEnv env, IReadOnlyList<IReadOnlyList<CompositionSegment>> alternatives, bool preferJapanese) =>
        [.. alternatives.Skip(1).Select(a => EngineClauses.BuildClauses(text, env, a, preferJapanese, ConversionUse.Alternative)).Where(c => c.Count > 0)];

    /// <summary>
    /// 日本語だけの 2 つ以上の文節に分けた読みの全体が分野の辞書の語 (先端|巨大|性 → 先端巨大症) なら、その語を候補にした 1 つの文節。
    /// 文全体の文節の案にするだけで、最初の候補は変換エンジンの文のまま (読み全体を分野の語に決めると、絵|描く が駅名の 永覚 になる)。
    /// 助詞などを補って引くと文の一部だけが一致した語になるので、読み全体が一致した語だけを使う。
    /// </summary>
    private static Clause.Japanese? DomainWord(CompositionTextState text, ConversionEnv env, List<Clause> clauses)
    {
        if (clauses.Count < 2 || !clauses.All(c => c is Clause.Japanese)) return null;
        var reading = string.Concat(clauses.Select(c => c.Reading));
        var sentence = string.Concat(clauses.Select(c => c.First));
        var words = (env.Sources.Candidates?.LookupExactDomain(reading) ?? []).Where(w => w != sentence).ToList();
        return words.Count == 0 ? null : new Clause.Japanese(reading, words) { Raw = TypedText.Of(text, env).Raw };
    }

    /// <summary>
    /// 区切りの案ごとの文節 (先頭がいちばん良い案) を、文全体の 1 つの文節にする。候補は案ごとの文 (botto → botと、ボット) の後ろに、
    /// 文節が 1 つの案のその文節の候補 (sushi → 寿司 の 鮨・すし)。案の文がすべて同じなら null。
    /// </summary>
    private static Clause? WholeSentenceClause(CompositionTextState text, ConversionEnv env, List<List<Clause>> alternatives)
    {
        var texts = new Dictionary<string, IReadOnlyList<Clause>>(StringComparer.Ordinal);
        foreach (var clauses in alternatives) texts.TryAdd(string.Concat(clauses.Select(c => c.First)), clauses);
        if (texts.Count < 2) return null;
        var typed = TypedText.Of(text, env);
        var whole = new Clause.Whole(typed.AllKana(final: true), [.. texts.Keys], texts) { Raw = typed.Raw };
        return whole with { Built = WithSingleClauseCandidates(whole, whole.Built, c => c.Built) };
    }

    /// <summary>
    /// 文全体の文節の候補 candidates の後ろに、文節が 1 つの案のその文節の候補を足した並び。listed は文節の候補の一覧
    /// (Composition が変換エンジンの一覧を開いていれば、その一覧の候補)。
    /// </summary>
    internal static List<string> WithSingleClauseCandidates(Clause.Whole whole, IReadOnlyList<string> candidates, Func<Clause, IReadOnlyList<string>> listed) =>
        ClauseCandidates.Distinct([.. candidates, .. whole.Alternatives.Values.Where(c => c is [_]).SelectMany(c => listed(c[0]))]);

    /// <summary>入力の全体に一致したユーティリティ変換の候補。一致しなければ null。</summary>
    private static UtilityCandidates? Utilities(CompositionTextState text, ConversionEnv env, IReadOnlyList<CompositionSegment> segments, bool direct, string? selectionAtStart)
    {
        var reading = segments is [{ IsEnglish: false, Kana.Length: > 0 } only] ? only.Kana : null;
        return UtilityConversions.Convert(UtilityInputOf(text, env, reading, direct, selectionAtStart));
    }

    /// <summary>
    /// ユーティリティ変換に渡す入力。reading は入力の全体が日本語の区間 1 つのときの読み (それ以外は null)。
    /// direct は英数 (Composition の <c>CompositionState.Direct</c>) か。
    /// </summary>
    internal static UtilityInput UtilityInputOf(CompositionTextState text, ConversionEnv env, string? reading, bool direct, string? selectionAtStart = null)
    {
        var context = new UtilityContext(env.Settings, env.Sources.Now(), env.Clipboard, env.NowPlaying, env.Sources.GitHubTitles(), env.OtherTipVersion, env.Context().PrecedingText, selectionAtStart);
        return new UtilityInput(TypedText.Of(text, env), reading, direct, context);
    }

    /// <summary>
    /// 読み全体を 1 つの文節にして、普通の変換の候補のかなの後ろ (絵文字・打ったままの英字より前) に、ユーティリティ変換の候補を足す
    /// (Prepend なら普通の変換の候補の前に足して、最初の候補にする。AfterFirst なら最初の候補と辞書の語の後ろ、かなの前に足す)。
    /// Prepend・AfterFirst は、後で足す変換エンジンの候補 (<see cref="ClauseCandidates.WithEngineCandidates"/>) を Leading で前に割り込ませない。
    /// 変換エンジンが文節を分けたら (じこうの|あいさつ)、読み全体をその文節だけで変換し直す。
    /// </summary>
    private static Clause WithUtility(CompositionTextState text, ConversionEnv env, List<Clause> clauses, UtilityCandidates utility, string reading)
    {
        var clause = clauses is [var only] && only.Reading == reading ? only : WholeClause(text, env, clauses, reading);
        var built = clause.Built.ToList();
        var rankingKeys = clause.UtilityRankingKeys;
        var leading = clause.Leading;
        var katakana = KanaChars.ToKatakana(reading);
        var kana = new[] { reading, katakana, KanaChars.ToHalfWidthKatakana(katakana) };
        var at = utility.Placement switch
        {
            UtilityPlacement.Prepend => 0,
            // 最初の候補がかな (いう) でも、その後ろに足す
            UtilityPlacement.AfterFirst => kana.Select(c => built.Count > 1 ? built.IndexOf(c, 1) : -1).Where(i => i >= 0).DefaultIfEmpty(built.Count).Min(),
            _ => kana.Max(built.IndexOf) + 1 is var after && after > 0 ? after : built.Count,
        };
        foreach (var candidate in utility.Candidates)
        {
            if (built.Contains(candidate)) continue;
            built.Insert(at++, candidate);
            if (utility.RankingKeys.TryGetValue(candidate, out var key)) rankingKeys = rankingKeys.Add((candidate, key));
        }
        // 2 回以上選んだ書式のうち、いちばん多く選んだ書式の候補を 2 番目に上げる
        if (env.Sources.UtilityFormats is { } formats && rankingKeys
                .SelectMany(pair => pair.Formats.Select(format => (pair.Text, Count: formats.Get(format.Id).FirstOrDefault(c => c.Word == format.Format).Count)))
                .DefaultIfEmpty().MaxBy(c => c.Count) is { Count: >= 2, Text: var ranked })
        {
            built.Remove(ranked);
            built.Insert(1, ranked);
            leading = 2;
        }
        if (utility.Placement is UtilityPlacement.Prepend or UtilityPlacement.AfterFirst) leading = Math.Max(leading, at);
        return clause with { Built = built, UtilityRankingKeys = rankingKeys, Leading = leading, NotLearned = clause.NotLearned.Union(utility.NotLearned) };
    }

    private static Clause WholeClause(CompositionTextState text, ConversionEnv env, List<Clause> clauses, string reading)
    {
        Clause clause = new Clause.Japanese(reading, ClauseCandidates.JapaneseCandidates(env, reading, string.Concat(clauses.Select(c => c.First)), null, ConversionUse.Sentence)) { Raw = TypedText.Of(text, env).Raw };
        // 文の中の文節と同じく、文脈の手がかりか、前に選び直した語を最初の候補にする (ConvertWithEngine)
        var surrounding = EngineClauses.CueBefore(env) + EngineClauses.EnglishInComposition(text, env) + (env.Context().FollowingText ?? "");
        if ((env.Sources.ContextRules?.Choose(reading, surrounding, clause.First, candidate => EngineClauses.Standalone(env, candidate)) ?? env.LearnedConversion(reading)) is { } preferred)
            clause = ClauseCandidates.Prefer(clause, preferred);
        return ClauseCandidates.WithTypedCandidates(text, env, EngineClauses.KeepTypedSymbols(text, clause, reading));
    }
}
