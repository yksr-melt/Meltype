// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Buffers;
using System.Text;
using Meltype.Libraries.Chars;
using Meltype.Libraries.Lexicon;

namespace Meltype.Rewriting;

/// <summary>
/// 敬語モード: 変換した後の日本語の文節の並びを、丁寧語・謙譲語・ビジネス敬語に書き換える規則。
/// 隣り合う 2〜3 文節の定型句は 1 文節にまとめて書き換える ([うちの, 会社] → 弊社)。
/// 語彙や変換表は dictionaries/tables/keigo.txt から読み込み、コードは読み込みと適用規則のみを持つ。
/// </summary>
internal static class KeigoRule
{
    private static readonly Rules LoadedRules = LoadRules();

    private static ImmutableArray<string> AlreadyKeigoEndings => LoadedRules.AlreadyKeigoEndings;
    private static ImmutableArray<string> AlreadyPoliteEndings => LoadedRules.AlreadyPoliteEndings;
    private static FrozenDictionary<string, string> ReadingWords => LoadedRules.ReadingWords;
    private static FrozenDictionary<string, string> RespectfulReadingMap => LoadedRules.RespectfulReadingMap;
    private static FrozenDictionary<char, ImmutableArray<(string Suffix, string Replacement)>> RespectfulTextSuffixBuckets => LoadedRules.RespectfulTextSuffixBuckets;
    private static ImmutableArray<string> OtherSubjectTokens => LoadedRules.OtherSubjectTokens;
    private static ImmutableArray<string> SelfSubjectTokens => LoadedRules.SelfSubjectTokens;
    private static SearchValues<string> SubjectSearchValues => LoadedRules.SubjectSearchValues;
    private static FrozenDictionary<string, string> QuestionReadingMap => LoadedRules.QuestionReadingMap;
    private static FrozenDictionary<char, ImmutableArray<(string Suffix, string Replacement)>> QuestionSuffixBuckets => LoadedRules.QuestionSuffixBuckets;
    private static FrozenDictionary<string, string> TailReadingMap => LoadedRules.TailReadingMap;
    private static FrozenDictionary<char, ImmutableArray<(string Suffix, string Replacement)>> MidClauseSuffixBuckets => LoadedRules.MidClauseSuffixBuckets;
    private static FrozenDictionary<char, ImmutableArray<(string Suffix, string Replacement)>> RespectfulMidClauseSuffixBuckets => LoadedRules.RespectfulMidClauseSuffixBuckets;
    private static ImmutableArray<(string Suffix, string RespectfulStem)> TekureteVerbs => LoadedRules.TekureteVerbs;
    private static ImmutableArray<string> GratitudeFollowingReadings => LoadedRules.GratitudeFollowingReadings;
    private static ImmutableArray<(string From, string To, bool RequireEndBoundary)> InTextReplacements => LoadedRules.InTextReplacements;
    private static SearchValues<string> InTextSearchValues => LoadedRules.InTextSearchValues;
    private static ImmutableArray<string> Particles => LoadedRules.Particles;
    private static FrozenDictionary<char, ImmutableArray<(string ReadingPrefix, string KeigoPrefix, bool AllowsParticle)>> ReadingPrefixBuckets => LoadedRules.ReadingPrefixBuckets;
    private static FrozenDictionary<char, ImmutableArray<(string Suffix, string Replacement)>> TailTextSuffixBuckets => LoadedRules.TailTextSuffixBuckets;
    private static ImmutableArray<(string Suffix, string SuruReplacement, string? GodanSaReplacement)> SuruOrGodanSuffixes => LoadedRules.SuruOrGodanSuffixes;
    private static ImmutableArray<string> PoliteAdjectiveEndings => LoadedRules.PoliteAdjectiveEndings;
    private static ImmutableArray<string> NonRequestTeEndings => LoadedRules.NonRequestTeEndings;

    private sealed class Rules
    {
        public required ImmutableArray<string> AlreadyKeigoEndings { get; init; }
        public required ImmutableArray<string> AlreadyPoliteEndings { get; init; }
        public required FrozenDictionary<string, string> ReadingWords { get; init; }
        public required FrozenDictionary<string, string> RespectfulReadingMap { get; init; }
        public required FrozenDictionary<char, ImmutableArray<(string Suffix, string Replacement)>> RespectfulTextSuffixBuckets { get; init; }
        public required ImmutableArray<string> OtherSubjectTokens { get; init; }
        public required ImmutableArray<string> SelfSubjectTokens { get; init; }
        public required SearchValues<string> SubjectSearchValues { get; init; }
        public required FrozenDictionary<string, string> QuestionReadingMap { get; init; }
        public required FrozenDictionary<char, ImmutableArray<(string Suffix, string Replacement)>> QuestionSuffixBuckets { get; init; }
        public required FrozenDictionary<string, string> TailReadingMap { get; init; }
        public required FrozenDictionary<char, ImmutableArray<(string Suffix, string Replacement)>> MidClauseSuffixBuckets { get; init; }
        public required FrozenDictionary<char, ImmutableArray<(string Suffix, string Replacement)>> RespectfulMidClauseSuffixBuckets { get; init; }
        public required ImmutableArray<(string Suffix, string RespectfulStem)> TekureteVerbs { get; init; }
        public required ImmutableArray<string> GratitudeFollowingReadings { get; init; }
        public required ImmutableArray<(string From, string To, bool RequireEndBoundary)> InTextReplacements { get; init; }
        public required SearchValues<string> InTextSearchValues { get; init; }
        public required ImmutableArray<string> Particles { get; init; }
        public required FrozenDictionary<char, ImmutableArray<(string ReadingPrefix, string KeigoPrefix, bool AllowsParticle)>> ReadingPrefixBuckets { get; init; }
        public required FrozenDictionary<char, ImmutableArray<(string Suffix, string Replacement)>> TailTextSuffixBuckets { get; init; }
        public required ImmutableArray<(string Suffix, string SuruReplacement, string? GodanSaReplacement)> SuruOrGodanSuffixes { get; init; }
        public required ImmutableArray<string> PoliteAdjectiveEndings { get; init; }
        public required ImmutableArray<string> NonRequestTeEndings { get; init; }
    }

    private static Rules LoadRules()
    {
        var alreadyKeigo = new List<string>();
        var alreadyPolite = new List<string>();
        var readingWords = new Dictionary<string, string>(StringComparer.Ordinal);
        var respectfulReadings = new Dictionary<string, string>(StringComparer.Ordinal);
        var respectfulSuffixes = new List<(string Suffix, string Replacement)>();
        var otherSubjectMarkers = new List<string>();
        var selfSubjectMarkers = new List<string>();
        var questionReadings = new Dictionary<string, string>(StringComparer.Ordinal);
        var questionSuffixes = new List<(string Suffix, string Replacement)>();
        var tailReadings = new Dictionary<string, string>(StringComparer.Ordinal);
        var midClauseSuffixes = new List<(string Suffix, string Replacement)>();
        var respectfulMidClauseSuffixes = new List<(string Suffix, string Replacement)>();
        var tekureteVerbs = new List<(string Suffix, string RespectfulStem)>();
        var gratitudeFollowing = new List<string>();
        var inTextReplacements = new List<(string From, string To, bool RequireEndBoundary)>();
        var particles = new List<string>();
        var readingPrefixes = new List<(string ReadingPrefix, string KeigoPrefix, bool AllowsParticle)>();
        var tailTextSuffixes = new List<(string Suffix, string Replacement)>();
        var suruOrGodanSuffixes = new List<(string Suffix, string SuruReplacement, string? GodanSaReplacement)>();
        var politeAdjectives = new List<string>();
        var nonRequestTe = new List<string>();

        // keigo.txt の節の名前 → その節の 1 行に要る欄の数と、行を読み込む先
        var sections = new Dictionary<string, (int Fields, Action<string[]> Add)>(StringComparer.Ordinal)
        {
            ["already_keigo"] = (1, f => alreadyKeigo.Add(f[0])),
            ["already_polite"] = (1, f => alreadyPolite.Add(f[0])),
            ["particles"] = (1, f => particles.Add(f[0])),
            ["other_subjects"] = (1, f => otherSubjectMarkers.Add(f[0])),
            ["self_subjects"] = (1, f => selfSubjectMarkers.Add(f[0])),
            ["gratitude_following"] = (1, f => gratitudeFollowing.Add(f[0])),
            ["polite_adjectives"] = (1, f => politeAdjectives.Add(f[0])),
            ["non_request_te"] = (1, f => nonRequestTe.Add(f[0])),
            ["reading_words"] = (2, f => readingWords[f[0]] = f[1]),
            ["respectful_readings"] = (2, f => respectfulReadings[f[0]] = f[1]),
            ["respectful_suffixes"] = (2, f => respectfulSuffixes.Add((f[0], f[1]))),
            ["question_readings"] = (2, f => questionReadings[f[0]] = f[1]),
            ["question_suffixes"] = (2, f => questionSuffixes.Add((f[0], f[1]))),
            ["tail_readings"] = (2, f => tailReadings[f[0]] = f[1]),
            ["mid_clause_suffixes"] = (2, f => midClauseSuffixes.Add((f[0], f[1]))),
            ["respectful_mid_clause_suffixes"] = (2, f => respectfulMidClauseSuffixes.Add((f[0], f[1]))),
            ["tekurete_verbs"] = (2, f => tekureteVerbs.Add((f[0], f[1]))),
            ["tail_text_suffixes"] = (2, f => tailTextSuffixes.Add((f[0], f[1]))),
            ["reading_prefixes"] = (3, f => readingPrefixes.Add((f[0], f[1], f[2] == "1"))),
            ["in_text_replacements"] = (3, f => inTextReplacements.Add((f[0], f[1], f[2] == "1"))),
            ["suru_or_godan_suffixes"] = (2, f => suruOrGodanSuffixes.Add((f[0], f[1], f.Length > 2 ? f[2] : null))),
        };

        var section = "";
        foreach (var raw in DictionarySource.ReadEmbedded("keigo.txt").Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var trimmed = line.Trim();
            if (trimmed.Length == 0) continue;
            if (trimmed.StartsWith('#'))
            {
                if (trimmed.Length > 3 && trimmed[1..].TrimStart() is ['[', ..] header && header.EndsWith(']'))
                    section = header[1..^1];
                continue;
            }

            var fields = line.Split('\t');
            if (sections.TryGetValue(section, out var target) && fields.Length >= target.Fields) target.Add(fields);
        }

        string[] alreadyKeigoArr = [.. alreadyKeigo];
        string[] otherSubjects = BuildSubjectTokens([.. otherSubjectMarkers]);
        string[] selfSubjects = BuildSubjectTokens([.. selfSubjectMarkers]);
        var inTextArray = inTextReplacements.ToArray();

        return new Rules
        {
            AlreadyKeigoEndings = [.. alreadyKeigoArr],
            AlreadyPoliteEndings = [.. alreadyKeigoArr, .. alreadyPolite],
            ReadingWords = readingWords.ToFrozenDictionary(readingWords.Comparer),
            RespectfulReadingMap = respectfulReadings.ToFrozenDictionary(respectfulReadings.Comparer),
            RespectfulTextSuffixBuckets = BuildSuffixBuckets([.. respectfulSuffixes]),
            OtherSubjectTokens = [.. otherSubjects],
            SelfSubjectTokens = [.. selfSubjects],
            SubjectSearchValues = SearchValues.Create([.. otherSubjects, .. selfSubjects], StringComparison.Ordinal),
            QuestionReadingMap = questionReadings.ToFrozenDictionary(questionReadings.Comparer),
            QuestionSuffixBuckets = BuildSuffixBuckets([.. questionSuffixes]),
            TailReadingMap = tailReadings.ToFrozenDictionary(tailReadings.Comparer),
            MidClauseSuffixBuckets = BuildSuffixBuckets([.. midClauseSuffixes]),
            RespectfulMidClauseSuffixBuckets = BuildSuffixBuckets([.. respectfulMidClauseSuffixes]),
            TekureteVerbs = [.. tekureteVerbs],
            GratitudeFollowingReadings = [.. gratitudeFollowing],
            InTextReplacements = [.. inTextArray],
            InTextSearchValues = SearchValues.Create([.. inTextArray.Select(x => x.From)], StringComparison.Ordinal),
            Particles = [.. particles],
            ReadingPrefixBuckets = readingPrefixes.GroupBy(x => x.ReadingPrefix[0]).ToFrozenDictionary(g => g.Key, g => g.ToImmutableArray()),
            TailTextSuffixBuckets = BuildSuffixBuckets([.. tailTextSuffixes]),
            SuruOrGodanSuffixes = [.. suruOrGodanSuffixes],
            PoliteAdjectiveEndings = [.. BuildAdjectiveEndings([.. politeAdjectives])],
            NonRequestTeEndings = [.. nonRequestTe],
        };
    }

    private static FrozenDictionary<char, ImmutableArray<(string Suffix, string Replacement)>> BuildSuffixBuckets(
        (string Suffix, string Replacement)[] suffixes) =>
        suffixes.GroupBy(x => x.Suffix[^1]).ToFrozenDictionary(g => g.Key, g => g.ToImmutableArray());

    private static string[] BuildSubjectTokens(string[] markers)
    {
        var list = new List<string>(markers.Length * 3);
        foreach (var marker in markers)
        {
            list.Add(marker + "は");
            list.Add(marker + "が");
            list.Add(marker + "も");
        }
        return [.. list];
    }

    private static string[] BuildAdjectiveEndings(string[] adjectives)
    {
        var list = new List<string>(adjectives.Length * 2);
        foreach (var adj in adjectives)
        {
            list.Add(adj);
            list.Add(adj[..^1] + "かった");
        }
        return [.. list];
    }

    /// <summary>
    /// 書き換える途中の、元の文節の Start から Count 文節のまとまり。Text は書き換えた形 (書き換えていなければ元の文字)。
    /// Forms は書き換えた形の新しい順 (定型句でまとめた形をさらに書き換えると 2 つ)。
    /// </summary>
    private sealed class Span(int start, int count, string reading, string text, bool english)
    {
        public int Start { get; } = start;
        public int Count { get; } = count;
        public string Reading { get; } = reading;
        public string Original { get; } = text;
        public List<string> Forms { get; } = [];
        public string Text
        {
            get => Forms.Count > 0 ? Forms[0] : Original;
            set => Forms.Insert(0, value);
        }
        public bool IsEnglish { get; } = english;
    }

    /// <summary>文節の並びと直前の文脈 (確定した文字) から、敬語に書き換える案を返す。</summary>
    public static IEnumerable<Rewrite> Propose(IReadOnlyList<RewriteClause> clauses, string? before)
    {
        if (clauses.Count == 0) return [];
        var spans = Convert([.. clauses.Select((c, i) => new Span(i, 1, c.Reading, c.Text, c.Kind != RewriteClauseKind.Japanese))], before);
        return spans.Where(s => s.Count > 1 || s.Text != s.Original).Select(s => new Rewrite(s.Start, s.Count, s.Forms.Count > 0 ? s.Forms : [s.Original], RewriteClauseKind.Japanese));
    }

    /// <summary>まとめた定型句と、書き換えた形を入れたまとまりの並び。</summary>
    private static List<Span> Convert(List<Span> clauses, string? before)
    {
        // 隣接する 2〜3 文節を連結した読みが定型句に一致する場合、1 文節に統合して変換する
        // (例: [うちの, 会社] → 弊社、[忙しい, ところ] → お忙しいところ恐れ入りますが、[ちょっと, 待ってて] → 少々お待ちください)
        var result = MergeMultiClauseIdioms(clauses);

        var lastContentIndex = result.Count - 1;
        while (lastContentIndex >= 0 && IsPunctuationOnly(result[lastContentIndex].Text))
            lastContentIndex--;

        // 単文節かつ先行文脈なしの高頻度ケースは StringBuilder を確保せず処理する
        if (result.Count == 1 && string.IsNullOrEmpty(before))
        {
            ConvertSingle(result[0]);
            return result;
        }

        // 直前の確定済みテキストからは「最後の文」だけを引き継ぐ (前の文の主語が改行や句点をまたいで残らないようにする)
        var lastBefore = LastSentenceOf(before);
        var currentSentence = new StringBuilder().Append(lastBefore);
        var quoteDepth = UpdateQuoteDepth(0, lastBefore);

        for (var i = 0; i < result.Count; i++)
        {
            var clauseText = result[i].Text;
            var clauseReading = result[i].Reading;
            currentSentence.Append(clauseText);

            var startsInQuote = quoteDepth > 0;
            quoteDepth = UpdateQuoteDepth(quoteDepth, clauseText);

            if (result[i].IsEnglish) continue;

            if (IsPunctuationOnly(clauseText) && IsPunctuationOnly(clauseReading))
            {
                if (HasSentenceBreak(clauseText) || (HasClauseComma(clauseText) && (i == 0 || !EndsWithSubjectToken(result[i - 1].Text))))
                    currentSentence.Clear();
                continue;
            }

            // 引用 (「...」/『...』) の内側にある語句は地の文としてそのまま残す
            if ((startsInQuote && quoteDepth > 0) || IsFullyQuoted(clauseText)) continue;

            ConvertInSentence(result, i, lastContentIndex, currentSentence);
        }
        return result;
    }

    private static void ConvertSingle(Span c)
    {
        if (IsPunctuationOnly(c.Text) && IsPunctuationOnly(c.Reading)) return;
        var role = DetectSubjectRole(c.Text);
        if (ConvertClause(c.Reading, c.Text, isSentenceEnd: true, nextIsQuestion: false, gratitudeFollows: false, role, prevReading: "", hasNextContent: false) is { } singleConverted && singleConverted != c.Text)
            c.Text = singleConverted;
    }

    /// <summary>
    /// result[i] を、前後の文節と currentSentence (今の文の、ここまでの文字) から書き換える。文がここで終われば currentSentence を空にする。
    /// lastContentIndex は句読点だけでない最後の文節。
    /// </summary>
    private static void ConvertInSentence(List<Span> result, int i, int lastContentIndex, StringBuilder currentSentence)
    {
        var clauseText = result[i].Text;
        var clauseReading = result[i].Reading;
        var hasSentenceBreak = HasSentenceBreak(clauseText) || HasSentenceBreak(clauseReading);
        var nextIsPunct = i + 1 < result.Count && IsPunctuationOnly(result[i + 1].Text);
        var nextIsSentenceBreak = nextIsPunct && HasSentenceBreak(result[i + 1].Text);
        var hasNextContent = i < lastContentIndex;
        // 読点 (、) の後ろに続きの文節があるときは途中節なので文末扱いにしない (「見て、連絡する」を「ご覧ください、ご連絡いたします」にしない)
        var isSentenceEnd = !hasNextContent || hasSentenceBreak || nextIsSentenceBreak;
        var nextIsQuestion = nextIsPunct && IsQuestion(result[i + 1].Text);

        var prevReading = i > 0 ? result[i - 1].Reading : "";
        var nextReading = i + 1 < result.Count ? result[i + 1].Reading : "";
        var nextText = i + 1 < result.Count ? result[i + 1].Text : "";

        // 次の文節と合わせてすでに敬語になっている場合は二重敬語を防ぐ
        if (!nextIsPunct && IsAlreadyFollowedByPolite(clauseReading, nextReading, nextText)) return;

        var subjectRole = DetectSubjectRole(currentSentence, clauseText);
        var gratitudeFollows = i + 1 < result.Count && IsGratitudeFollowing(nextReading, nextText);

        if (ConvertClause(clauseReading, clauseText, isSentenceEnd, nextIsQuestion, gratitudeFollows, subjectRole, prevReading, hasNextContent) is { } converted && converted != clauseText)
        {
            result[i].Text = converted;
        }

        if (hasSentenceBreak || (HasClauseComma(clauseText) && !EndsWithSubjectToken(clauseText)))
        {
            currentSentence.Clear();
        }
    }

    private static List<Span> MergeMultiClauseIdioms(IReadOnlyList<Span> clauses)
    {
        var mergedList = new List<Span>(clauses);
        for (var i = 0; i < mergedList.Count - 1; i++)
        {
            var maxSpan = Math.Min(3, mergedList.Count - i);
            for (var span = maxSpan; span >= 2; span--)
            {
                // 句読点・記号だけの文節はまとめず、そのままの文節に残す (打った記号の形は書き換えの後で決める)
                if (IsPunctuationOnly(mergedList[i + span - 1].Reading)) continue;
                var reading = string.Concat(mergedList.Skip(i).Take(span).Select(c => c.Reading));
                var (core, trail) = SplitTrailingPunctuation(reading);
                if (IsQuestion(trail)) continue;

                var isAtEnd = i + span == mergedList.Count || IsPunctuationOnly(mergedList[i + span].Text) || HasSentenceBreak(trail);
                string? matched = null;
                if (ReadingWords.TryGetValue(core, out var w)) matched = w;
                else if (isAtEnd && TailReadingMap.TryGetValue(core, out var t)) matched = t;

                if (matched is null) continue;

                var parts = mergedList.Skip(i).Take(span).ToList();
                var merged = new Span(parts[0].Start, parts.Sum(p => p.Count), reading, string.Concat(parts.Select(c => c.Text)), english: false) { Text = matched + trail };
                mergedList.RemoveRange(i, span);
                mergedList.Insert(i, merged);
                break;
            }
        }
        return mergedList;
    }

    private static bool IsGratitudeFollowing(string nextReading, string nextText)
    {
        if (nextReading.Length == 0) return false;
        foreach (var g in GratitudeFollowingReadings)
            if (nextReading.StartsWith(g, StringComparison.Ordinal)) return true;
        return nextText.StartsWith("感謝", StringComparison.Ordinal) || nextText.StartsWith("恐縮", StringComparison.Ordinal);
    }

    private static bool HasClauseComma(string text) =>
        text.Length > 0 && text[^1] is '、' or '，' or ',';

    private static bool EndsWithSubjectToken(ReadOnlySpan<char> text)
    {
        var core = text.TrimEnd(['、', '，', ',']);
        foreach (var token in OtherSubjectTokens)
            if (core.EndsWith(token, StringComparison.Ordinal)) return true;
        foreach (var token in SelfSubjectTokens)
            if (core.EndsWith(token, StringComparison.Ordinal)) return true;
        return false;
    }

    private static ReadOnlySpan<char> LastSentenceOf(string? before)
    {
        if (string.IsNullOrEmpty(before)) return [];
        var lastBreak = before.LastIndexOfAny(['\r', '\n', '。', '！', '？', '!', '?']);
        var sentence = lastBreak >= 0 ? before.AsSpan(lastBreak + 1) : before.AsSpan();
        // 「お客様がお越しになりますので、」のように読点で節が切れている場合は主語を引き継がない (「お客様は、」のような主語直後は保持)
        var lastComma = sentence.LastIndexOfAny(['、', '，', ',']);
        if (lastComma >= 0 && !EndsWithSubjectToken(sentence[..lastComma]))
            return sentence[(lastComma + 1)..];
        return sentence;
    }

    private static bool HasSentenceBreak(string text) =>
        text.Length > 0 && text[^1] is '。' or '！' or '？' or '!' or '?';

    // 主語の種類: 相手・目上が主語 / 自分側が主語 / すぐ前の「名詞 + が」が主語 (サーバーが・電車が。相手でも自分側でもない) / 主語の手がかりなし
    private enum SubjectRole { Unknown, Other, Self, Stated }

    /// <summary>
    /// 文節 clause の主語の種類。sentence は、今の文の clause の終わりまで。
    /// 「ですが」「ませんが」の が は主語ではないので、が の前が名詞の文字のときだけ主語とみなす。
    /// </summary>
    private static SubjectRole DetectSubjectRole(StringBuilder sentence, string clause)
    {
        var role = DetectSubjectRole(sentence);
        var end = sentence.Length - clause.Length;
        return role == SubjectRole.Unknown && end >= 2 && sentence[end - 1] == 'が' && IsNominalStem(sentence[end - 2]) ? SubjectRole.Stated : role;
    }

    private static SubjectRole DetectSubjectRole(StringBuilder sentence)
    {
        var len = sentence.Length;
        if (len < 2) return SubjectRole.Unknown;
        if (len <= 256)
        {
            Span<char> buf = stackalloc char[len];
            sentence.CopyTo(0, buf, len);
            return DetectSubjectRole(buf);
        }
        return DetectSubjectRole(sentence.ToString());
    }

    private static SubjectRole DetectSubjectRole(ReadOnlySpan<char> text)
    {
        if (text.Length < 2 || !text.ContainsAny(SubjectSearchValues))
            return SubjectRole.Unknown;
        var lastOther = LastTokenEnd(text, OtherSubjectTokens);
        var lastSelf = LastTokenEnd(text, SelfSubjectTokens);
        if (lastOther < 0 && lastSelf < 0) return SubjectRole.Unknown;
        return lastOther > lastSelf ? SubjectRole.Other : SubjectRole.Self;
    }

    private static int LastTokenEnd(ReadOnlySpan<char> text, ImmutableArray<string> tokens)
    {
        var best = -1;
        foreach (var token in tokens)
        {
            var idx = text.LastIndexOf(token, StringComparison.Ordinal);
            if (idx >= 0)
            {
                var end = idx + token.Length;
                if (end > best) best = end;
            }
        }
        return best;
    }

    /// <summary>
    /// 読みが Readings の文節の後ろに、読みが NextReadings・文字が NextTexts のどれかで始まる文節が続くと、すでに敬語になっている。
    /// </summary>
    private static readonly ImmutableArray<(ImmutableArray<string> Readings, ImmutableArray<string> NextReadings, ImmutableArray<string> NextTexts)> PoliteFollowers =
    [
        // ありがとう + ございます / よろしく + お願いします / お疲れ + 様です / 大丈夫 + ですか
        (["ありがとう", "ありがと"], ["ござい"], []),
        (["よろしく", "おねがい"], ["おねがい", "いたし"], []),
        (["おつかれ", "おつかれさま"], ["さま", "です"], []),
        (["だいじょうぶ", "もんだいない"], ["です"], ["です"]),
        // お世話 + になっております / お待たせ + いたしました / 失礼 + いたします / お先に + 失礼します 等での重複表現を防ぐ
        (["おせわ"], ["にな"], ["にな"]),
        (["おまたせ", "しつれい"], ["いたし", "しま"], []),
        (["おわび", "かんしゃ"], ["もうし", "いたし", "しま"], []),
        (["おてすう"], ["をおかけ", "ですが"], []),
        (["おさきに"], ["しつれい"], ["失礼"]),
        (["りょうかい"], ["いたし", "しま", "です"], []),
    ];

    private static bool IsAlreadyFollowedByPolite(string reading, string nextReading, string nextText) =>
        nextReading.Length > 0 && PoliteFollowers.Any(rule => rule.Readings.Contains(reading) &&
            (rule.NextReadings.Any(prefix => nextReading.StartsWith(prefix, StringComparison.Ordinal)) || rule.NextTexts.Any(prefix => nextText.StartsWith(prefix, StringComparison.Ordinal))));

    private static string? ConvertClause(string reading, string text, bool isSentenceEnd, bool nextIsQuestion, bool gratitudeFollows, SubjectRole subjectRole, string prevReading, bool hasNextContent)
    {
        var (readingCore, readingPunct) = SplitTrailingPunctuation(reading);
        var (textCore, textPunct) = SplitTrailingPunctuation(text);
        var punct = textPunct.Length > 0 ? textPunct : readingPunct;
        if (readingCore.Length == 0) return null;

        var prevEndsWithTe = prevReading.EndsWith('て') || prevReading.EndsWith('で');
        var isQuestion = IsQuestion(punct) || nextIsQuestion;

        // 0. 前の文節が「〜て / 〜で」で、この文節が補助動詞のとき (調べて + みる → 調べてみます、書いて + みた？ → 書いてみましたでしょうか？)
        if (isSentenceEnd && prevEndsWithTe && TryConvertTeAuxiliary(readingCore, punct, isQuestion) is { } teAux)
            return teAux;

        // 0.2 疑問文 (？ / ?) は主語に応じて切り替える (自分主語「私が送った？」→ お送りいたしましたでしょうか？ / それ以外 → 尊敬・相手への質問)
        if (isSentenceEnd && isQuestion)
            return ConvertQuestion(readingCore, textCore, punct, subjectRole);

        // 0.3 「〜てくれて」の振り分け (後ろに感謝・助かりが続く → 「〜いただき」、目上主語や経過接続 → 「〜くださり / くださいまして」)
        if (textCore.EndsWith("くれて", StringComparison.Ordinal) || readingCore.EndsWith("くれて", StringComparison.Ordinal))
        {
            if (TryConvertTekurete(textCore, gratitudeFollows, subjectRole) is { } tekurete)
                return tekurete + punct;
        }

        // 0.5 相手・目上が主語の文末は尊敬語を優先する (社長が見る → ご覧になります、お客様が来ている → お越しになっています)
        // 漢字変換済みの同音異義語 (着た vs 来た) を区別するため、テキスト末尾ルールを先に照合する
        if (isSentenceEnd && subjectRole == SubjectRole.Other && !IsAlreadyKeigo(textCore) &&
            (ReplaceSuffix(ApplyInTextReplacements(textCore), RespectfulTextSuffixBuckets) ?? RespectfulReadingMap.GetValueOrDefault(readingCore)) is { } respectful)
            return respectful + punct;

        // 1. 単体の定型句・単語・接頭辞の完全一致
        if (ReadingWords.TryGetValue(readingCore, out var word))
            return word + punct;
        if (isSentenceEnd && TailReadingMap.TryGetValue(readingCore, out var tailWord) && !IsAmbiguousKanjiTailReading(readingCore, textCore))
            return tailWord + punct;

        // 3. 語頭接頭辞 (+ 助詞) の一致と、残りの部分の再帰変換 (きょうはいく → 本日は + 伺います)
        if (TryConvertWithReadingPrefix(readingCore, rest => ConvertReadingRemainder(rest, isSentenceEnd)) is { } prefixed)
            return prefixed + punct;

        // 4. 変換後テキスト内の語彙と文末表現・複文途中節の変換
        var rewritten = RewriteText(textCore, punct, isSentenceEnd, subjectRole, prevReading, hasNextContent);
        return rewritten != textCore ? rewritten + punct : null;
    }

    private static string RewriteText(string textCore, string punct, bool isSentenceEnd, SubjectRole subjectRole, string prevReading, bool hasNextContent)
    {
        var rewritten = ApplyInTextReplacements(textCore);

        // 途中の文節だけでなく、「修正したから、」のように読点直後でまだ続きを打っていない段階でも複文接続を即時適用する
        var hasTrailingComma = punct is "、" or "，" or ",";
        if ((!isSentenceEnd || hasTrailingComma) && rewritten.Length >= 2)
        {
            rewritten = ApplyMidClausePolite(rewritten, subjectRole, prevReading);
        }

        return isSentenceEnd && !hasTrailingComma ? PoliteSentenceEnd(rewritten, subjectRole, hasNextContent) : rewritten;
    }

    /// <summary>
    /// text の末尾が buckets の語尾に一致すれば、最初に一致した語尾を置き換えた形。無ければ null。
    /// replacesOneCharWord が false なら、1 文字の語尾が text 全体のとき (だ だけの文節) は置き換えない。
    /// </summary>
    private static string? ReplaceSuffix(string text, FrozenDictionary<char, ImmutableArray<(string Suffix, string Replacement)>> buckets, bool replacesOneCharWord = true)
    {
        if (text.Length == 0 || !buckets.TryGetValue(text[^1], out var bucket)) return null;
        foreach (var (suffix, replacement) in bucket)
        {
            if (text.EndsWith(suffix, StringComparison.Ordinal) && (replacesOneCharWord || text.Length > suffix.Length || suffix.Length >= 2))
                return AppendWithoutDuplicatePrefix(text[..^suffix.Length], replacement);
        }
        return null;
    }

    /// <summary>文末の文節の、語尾を丁寧語・謙譲語にした形。</summary>
    private static string PoliteSentenceEnd(string rewritten, SubjectRole subjectRole, bool hasNextContent)
    {
        if (rewritten.Length > 0 && !IsAlreadyKeigo(rewritten) &&
            (ReplaceSuffix(rewritten, TailTextSuffixBuckets, replacesOneCharWord: false) ?? TrySuruOrGodanSa(rewritten)) is { } replaced)
            return replaced;
        if (IsAlreadyPolite(rewritten)) return rewritten;
        // 名詞・形容動詞語幹 + だ (予定だ → 予定です、テストだ → テストです)。動詞過去形 (読んだ・進んだ) は除外
        if (rewritten.Length >= 2 && rewritten.EndsWith('だ') && IsNominalStem(rewritten[^2])) return rewritten[..^1] + "です";
        // 文末の い形容詞 (難しい → 難しいです、難しかった → 難しかったです)
        if (TryPoliteAdjective(rewritten) is { } politeAdj) return politeAdj;
        // 文末の「〜て」依頼形 (教えて → 教えてください、確認して → 確認してください)。後ろに実質の文節があるときや、名詞+助詞「で」・副詞/接続の「〜て」には付けない。
        // 「エラーが出て」「サーバーが落ちて」のように主語を言っているときは、依頼ではなく状況の説明
        if (!hasNextContent && subjectRole != SubjectRole.Stated && IsRequestTeForm(rewritten)) return rewritten + "ください";
        return rewritten;
    }

    private static string? TryConvertTeAuxiliary(string readingCore, string punct, bool isQuestion)
    {
        if (isQuestion)
        {
            return readingCore switch
            {
                "ほしい" or "くれ" or "ちょうだい" or "もらえる" or "もらえます" or "もらえますか" or "くれます" or "くれますか" => "いただけますでしょうか" + punct,
                "くれない" or "くれませんか" or "もらえない" or "もらえませんか" => "いただけませんでしょうか" + punct,
                "いい" or "いいです" or "いいですか" or "よい" or "よいです" or "よいですか" => "よろしいでしょうか" + punct,
                "いる" or "います" or "るの" or "いるの" => "おりますでしょうか" + punct,
                "いた" or "いました" or "たの" or "いたの" => "おりましたでしょうか" + punct,
                "みる" or "みます" => "みますでしょうか" + punct,
                "みた" or "みました" => "みましたでしょうか" + punct,
                "ある" or "あります" or "あるの" => "ありますでしょうか" + punct,
                "あった" or "ありました" or "あったの" => "ありましたでしょうか" + punct,
                "おく" or "おきます" => "おきますでしょうか" + punct,
                "おいた" or "おきました" => "おきましたでしょうか" + punct,
                _ => null,
            };
        }

        return readingCore switch
        {
            "ほしい" or "くれ" or "ちょうだい" or "もらえる" => "いただけますでしょうか" + punct,
            "くれない" or "もらえない" => "いただけませんでしょうか" + punct,
            "いい" => "よろしいでしょうか" + punct,
            "いる" or "る" or "います" => "おります" + punct,
            "いた" or "た" or "いました" => "おりました" + punct,
            "いない" or "ない" or "いません" => "おりません" + punct,
            "いなかった" or "なかった" or "いませんでした" => "おりませんでした" + punct,
            "もらう" or "もらいます" => "いただきます" + punct,
            "もらった" or "もらいました" => "いただきました" + punct,
            "くれる" or "くれます" => "くださいます" + punct,
            "くれた" or "くれました" => "くださいました" + punct,
            "みる" or "みます" => "みます" + punct,
            "みた" or "みました" => "みました" + punct,
            "みて" => "みてください" + punct,
            "ある" or "あります" => "あります" + punct,
            "あった" or "ありました" => "ありました" + punct,
            "おく" or "おきます" => "おきます" + punct,
            "おいた" or "おきました" => "おきました" + punct,
            "いく" or "いきます" => "まいります" + punct,
            "いった" or "いきました" => "まいりました" + punct,
            "くる" or "きます" => "まいります" + punct,
            "きた" or "きました" => "まいりました" + punct,
            "しまう" or "しまいます" => "しまいます" + punct,
            "しまった" or "しまいました" => "しまいました" + punct,
            _ => null,
        };
    }

    private static bool IsRequestTeForm(string text)
    {
        if (text.Length < 2) return false;
        foreach (var nonRequest in NonRequestTeEndings)
        {
            if (text.EndsWith(nonRequest, StringComparison.Ordinal)) return false;
        }
        if (text.EndsWith("して", StringComparison.Ordinal)) return true;
        if (IsKanaOnly(text)) return false;
        // 「会議で」「予定で」のような名詞+助詞「で」の誤爆を防ぐため、「で」は五段撥音便・イ音便 (んで/いで) のみ対象にする
        if (text.EndsWith('で'))
            return text.EndsWith("んで", StringComparison.Ordinal) || text.EndsWith("いで", StringComparison.Ordinal);
        return text.EndsWith('て');
    }

    private static string ApplyMidClausePolite(string text, SubjectRole subjectRole, string prevReading)
    {
        var prevEndsWithTe = prevReading.EndsWith('て') || prevReading.EndsWith('で');
        if (!prevEndsWithTe)
        {
            if (text is "あれば" or "あったら") return "ございましたら";
            if (text is "なければ" or "なかったら") return "ございませんでしたら";
        }
        if (subjectRole == SubjectRole.Other && RespectfulMidClauseSuffixBuckets.TryGetValue(text[^1], out var respBucket))
        {
            foreach (var (suffix, replacement) in respBucket)
            {
                if (text.EndsWith(suffix, StringComparison.Ordinal))
                    return AppendWithoutDuplicatePrefix(text[..^suffix.Length], replacement);
            }
        }
        if (MidClauseSuffixBuckets.TryGetValue(text[^1], out var bucket))
        {
            foreach (var (suffix, replacement) in bucket)
            {
                if (!text.EndsWith(suffix, StringComparison.Ordinal)) continue;
                var stem = text[..^suffix.Length];
                // 「だけど」「だから」は名詞・形容動詞語幹のみ (動詞過去形「読んだから」を誤変換しない)
                if (suffix is "だけど" or "だけれど" or "だから" && (stem.Length == 0 || !IsNominalStem(stem[^1])))
                    continue;
                return stem + replacement;
            }
        }
        // サ変動詞の複文接続 (修正したから → 修正いたしましたので、完了したけど → 完了いたしましたが)
        foreach (var (suffix, replacement) in (ReadOnlySpan<(string, string)>)[("したので", "いたしましたので"), ("したから", "いたしましたので"), ("したけど", "いたしましたが"), ("したけれど", "いたしましたが"), ("するので", "いたしますので"), ("するから", "いたしますので"), ("するけど", "いたしますが")])
        {
            if (text.EndsWith(suffix, StringComparison.Ordinal) && IsVerbalNounStem(text.AsSpan(0, text.Length - suffix.Length)))
                return text[..^suffix.Length] + replacement;
        }
        return text;
    }

    /// <summary>
    /// 「〜てくれて」を文脈に応じて振り分ける:
    ///   - 後ろに感謝・恩恵 (ありがとう・助かった・嬉しい等) が続くとき → 「〜いただき」
    ///   - 目上の主語が明示されている経過節のとき → 「〜くださり」
    ///   - それ以外の途中節 → 「〜いただき」(主語を問わず自然で汎用性が高い)
    /// </summary>
    private static string? TryConvertTekurete(string textCore, bool gratitudeFollows, SubjectRole subjectRole)
    {
        var aux = gratitudeFollows ? "いただき" : (subjectRole == SubjectRole.Other ? "くださり" : "いただき");

        foreach (var (suffix, respectfulStem) in TekureteVerbs)
        {
            if (textCore.EndsWith(suffix, StringComparison.Ordinal))
            {
                var head = textCore[..^suffix.Length];
                return AppendWithoutDuplicatePrefix(head, respectfulStem) + aux;
            }
        }

        // 汎用サ変動詞 (修正してくれて → 修正いただき / ご修正くださり 等)
        if (textCore.EndsWith("してくれて", StringComparison.Ordinal))
        {
            var stem = textCore[..^"してくれて".Length];
            if (IsVerbalNounStem(stem))
                return stem + aux;
        }
        // 一般の「〜てくれて / 〜でくれて」(作ってくれて → 作っていただき / 作ってくださり)
        if (textCore.Length > "くれて".Length && (textCore.EndsWith("てくれて", StringComparison.Ordinal) || textCore.EndsWith("でくれて", StringComparison.Ordinal)))
        {
            return textCore[..^"くれて".Length] + aux;
        }
        return null;
    }

    private static string? TrySuruOrGodanSa(string text)
    {
        foreach (var (suffix, suruReplacement, godanSaReplacement) in SuruOrGodanSuffixes)
        {
            if (!text.EndsWith(suffix, StringComparison.Ordinal)) continue;
            var stem = text[..^suffix.Length];
            if (IsVerbalNounStem(stem))
                return stem + suruReplacement;
            if (godanSaReplacement is not null && stem.Length >= 1 && !IsKanaOnly(stem))
                return stem + godanSaReplacement;
            return null;
        }
        return null;
    }

    // サ変動詞の語幹か: 末尾が 2 文字以上の漢字熟語またはカタカナ語 (完了・設定・テスト・ログイン など。押・貸・思い出 などの五段サ行は除外)
    private static bool IsVerbalNounStem(ReadOnlySpan<char> stem)
    {
        if (stem.Length < 2) return false;
        var a = stem[^2];
        var b = stem[^1];
        var bothKanji = KanaChars.IsKanji(a) && KanaChars.IsKanji(b);
        var bothKatakana = IsKatakana(a) && IsKatakana(b);
        return bothKanji || bothKatakana;
    }

    // KanaChars.IsKatakana と違い、長音符 (ー) を含める (サーバー・ユーザー のサ変動詞の語幹)
    private static bool IsKatakana(char c) => c is (>= 'ァ' and <= 'ヺ') or 'ー';

    private static string? ConvertQuestion(string readingCore, string textCore, string punct, SubjectRole subjectRole)
    {
        // 自分が主語の疑問文 (私が送った？ / 弊社が確認した？) は謙譲語 + でしょうか にする
        if (subjectRole == SubjectRole.Self &&
            (TailReadingMap.GetValueOrDefault(readingCore) ?? ReplaceSuffix(ApplyInTextReplacements(textCore), TailTextSuffixBuckets)) is { } humble)
            return humble + "でしょうか" + punct;

        if (QuestionReadingMap.TryGetValue(readingCore, out var qWord))
            return qWord + punct;

        // 語頭接頭辞 + 疑問の残り (きょうはいく？ → 本日は行かれますでしょうか？)
        if (TryConvertWithReadingPrefix(readingCore, tail => QuestionReadingMap.GetValueOrDefault(tail)) is { } prefixedQuestion)
            return prefixedQuestion + punct;

        var text = ApplyInTextReplacements(textCore);
        var rewritten = ReplaceSuffix(text, QuestionSuffixBuckets) ?? PoliteQuestion(text, subjectRole);
        return rewritten != textCore ? rewritten + punct : null;
    }

    private static readonly ImmutableArray<string> PoliteQuestionEndings = ["でしょうか", "ますか", "ましたか", "ですか", "ませんか"];

    /// <summary>疑問文の語尾の表 (QuestionSuffixBuckets) に無い文末を、丁寧な疑問にした形。</summary>
    private static string PoliteQuestion(string text, SubjectRole subjectRole)
    {
        if (PoliteQuestionEndings.Any(ending => text.EndsWith(ending, StringComparison.Ordinal))) return text;
        // サ変動詞 + した？ / する？ (完了した？ → 完了されましたでしょうか？)。
        // 相手でない主語を言っているときは、尊敬語にしない (ビルドが完了した？ → ビルドが完了しましたでしょうか？)
        var suru = subjectRole == SubjectRole.Stated ? "し" : "され";
        if (text.EndsWith("した", StringComparison.Ordinal) && IsVerbalNounStem(text.AsSpan(0, text.Length - 2))) return text[..^2] + suru + "ましたでしょうか";
        if (text.EndsWith("する", StringComparison.Ordinal) && IsVerbalNounStem(text.AsSpan(0, text.Length - 2))) return text[..^2] + suru + "ますでしょうか";
        if (text.Length >= 2 && text.EndsWith('だ') && IsNominalStem(text[^2])) return text[..^1] + "でしょうか";
        if (TryPoliteAdjective(text) is not null) return text + "でしょうか";
        return text;
    }

    /// <summary>「ご連絡」の直後に「ご連絡いたします」が重なって「ごご連絡いたします」になる二重接頭辞を防ぐ。</summary>
    private static string AppendWithoutDuplicatePrefix(string stem, string replacement)
    {
        if (stem.Length > 0 && replacement.Length > 0)
        {
            if ((stem.EndsWith('ご') && replacement.StartsWith('ご')) ||
                (stem.EndsWith('お') && replacement.StartsWith('お')))
            {
                return stem[..^1] + replacement;
            }
        }
        return stem + replacement;
    }

    private static string ApplyInTextReplacements(string text)
    {
        // 高速フィルタ: 候補語彙が 1 つも含まれない大半の文節は 0 アロケーションで即返す
        if (text.Length < 2 || !text.AsSpan().ContainsAny(InTextSearchValues))
            return text;

        var rewritten = text;
        foreach (var (from, to, requireEndBoundary) in InTextReplacements)
        {
            var searchFrom = 0;
            while (searchFrom <= rewritten.Length - from.Length)
            {
                var idx = rewritten.IndexOf(from, searchFrom, StringComparison.Ordinal);
                if (idx < 0) break;
                if (!IsInsideQuotes(rewritten, idx) && IsReplacementBoundary(rewritten, idx) && (!requireEndBoundary || IsReplacementEndBoundary(rewritten, idx + from.Length)))
                {
                    // 「問題ないかも」「問題ないかと存じます」「問題ないでしょう」等を「問題ございません〜」に再置換しない
                    if (from is "問題ない" or "大丈夫" && idx + from.Length < rewritten.Length &&
                        rewritten[idx + from.Length] is 'か' or 'で' or 'だ' or 'と' or 'は' or 'み' or 'そ')
                    {
                        searchFrom = idx + 1;
                        continue;
                    }
                    rewritten = string.Concat(rewritten.AsSpan(0, idx), to, rewritten.AsSpan(idx + from.Length));
                    searchFrom = idx + to.Length;
                }
                else
                {
                    searchFrom = idx + 1;
                }
            }
        }
        return rewritten;
    }

    /// <summary>「上げた」「言った」「着た」など、同音異義の漢字動詞を読みだけで誤変換しない。</summary>
    private static bool IsAmbiguousKanjiTailReading(string readingCore, string textCore) =>
        (readingCore is "あげる" or "あげます" or "あげた" or "あげました" && !IsKanaOnly(textCore)) ||
        (readingCore is "いった" && textCore.Contains('言')) ||
        (readingCore is "きた" or "きます" or "きました" && !IsKanaOnly(textCore) && !textCore.Contains('来'));

    private static int UpdateQuoteDepth(int depth, ReadOnlySpan<char> text)
    {
        foreach (var c in text)
        {
            if (c is '「' or '『') depth++;
            else if (c is '」' or '』' && depth > 0) depth--;
        }
        return depth;
    }

    private static bool IsFullyQuoted(string text)
    {
        var (core, _) = SplitTrailingPunctuation(text);
        return core.Length >= 2 && ((core[0] == '「' && core[^1] == '」') || (core[0] == '『' && core[^1] == '』'));
    }

    private static bool IsInsideQuotes(string text, int index)
    {
        var depth = 0;
        for (var i = 0; i < index; i++)
        {
            if (text[i] is '「' or '『') depth++;
            else if (text[i] is '」' or '』' && depth > 0) depth--;
        }
        return depth > 0;
    }

    /// <summary>「午後で」「早急に」「只今から」のように別の漢字熟語の途中へ部分一致する誤爆を防ぐ。</summary>
    private static bool IsReplacementBoundary(string text, int index)
    {
        if (index == 0) return true;
        var prev = text[index - 1];
        return prev is '、' or '。' or '，' or '．' or ',' or '.' or '！' or '？' or '!' or '?' or ' ' or '　' or '（' or '('
            or 'は' or 'が' or 'を' or 'に' or 'で' or 'と' or 'も' or 'の' or 'へ' or 'か' or 'て';
    }

    /// <summary>「客室」「観客」「皆既日食」のように後ろに別の漢字が続く熟語への誤爆を防ぐ。</summary>
    private static bool IsReplacementEndBoundary(string text, int endIndex)
    {
        if (endIndex >= text.Length) return true;
        var next = text[endIndex];
        return next is '、' or '。' or '，' or '．' or ',' or '.' or '！' or '？' or '!' or '?' or ' ' or '　' or '」' or '）' or ')'
            or 'は' or 'が' or 'を' or 'に' or 'で' or 'と' or 'も' or 'の' or 'へ' or 'か' or 'だ' or 'で';
    }

    private static string? TryPoliteAdjective(string text)
    {
        if (text.Length < 2 || text[^1] is not ('い' or 'た')) return null;
        foreach (var ending in PoliteAdjectiveEndings)
        {
            if (text.EndsWith(ending, StringComparison.Ordinal))
                return text + "です";
        }
        return null;
    }

    private static bool IsAlreadyKeigo(string text) =>
        text.Length > 0 && text[^1] is 'す' or 'た' or 'ん' or 'か' or 'い' &&
        AlreadyKeigoEndings.Any(e => text.EndsWith(e, StringComparison.Ordinal));

    private static bool IsAlreadyPolite(string text) =>
        text.Length > 0 && text[^1] is 'す' or 'た' or 'ん' or 'か' or 'い' or 'せ' or 'う' &&
        AlreadyPoliteEndings.Any(e => text.EndsWith(e, StringComparison.Ordinal));

    // 「〜だ → 〜です」を安全に適用できる直前文字 (漢字・カタカナ・英数字・一部の記号。ひらがなの「んだ」「まだ」は除外)
    private static bool IsNominalStem(char c) =>
        KanaChars.IsKanji(c) || IsKatakana(c) || c is '%' or '％' or '）' or ')' or '」' || char.IsAsciiLetterOrDigit(c);

    private static bool IsPunctuationChar(char c) =>
        c is '。' or '、' or '．' or '，' or '.' or ',' or '！' or '？' or '!' or '?' or '…' or '‥';

    private static bool IsPunctuationOnly(string text) =>
        text.Length > 0 && text.All(IsPunctuationChar);

    private static bool IsQuestion(string punct) =>
        punct.Contains('？') || punct.Contains('?');

    private static string? ConvertReadingRemainder(string reading, bool isSentenceEnd)
    {
        if (ReadingWords.TryGetValue(reading, out var word)) return word;
        if (isSentenceEnd && TailReadingMap.TryGetValue(reading, out var tail)) return tail;
        return TryConvertWithReadingPrefix(reading, rest => ConvertReadingRemainder(rest, isSentenceEnd));
    }

    private static string? TryConvertWithReadingPrefix(string reading, Func<string, string?> convertRest)
    {
        if (reading.Length == 0 || !ReadingPrefixBuckets.TryGetValue(reading[0], out var bucket))
            return null;
        foreach (var (readingPrefix, keigoPrefix, allowsParticle) in bucket)
        {
            if (!reading.StartsWith(readingPrefix, StringComparison.Ordinal)) continue;
            var rest = reading[readingPrefix.Length..];
            if (rest.Length == 0) return keigoPrefix;
            if (allowsParticle)
            {
                foreach (var particle in Particles)
                {
                    if (!rest.StartsWith(particle, StringComparison.Ordinal)) continue;
                    var tail = rest[particle.Length..];
                    if (tail.Length == 0) return keigoPrefix + particle;
                    if (convertRest(tail) is { } convertedTail)
                        return keigoPrefix + particle + convertedTail;
                }
            }
            if (convertRest(rest) is { } convertedRest)
                return keigoPrefix + convertedRest;
        }
        return null;
    }

    private static bool IsKanaOnly(ReadOnlySpan<char> text)
    {
        foreach (var c in text)
        {
            if (c is not ((>= 'ぁ' and <= 'ゖ') or (>= 'ァ' and <= 'ヺ') or 'ー'))
                return false;
        }
        return true;
    }

    private static (string Core, string Punctuation) SplitTrailingPunctuation(string text)
    {
        if (text.Length == 0 || !IsPunctuationChar(text[^1]))
            return (text, "");
        var end = text.Length - 1;
        while (end > 0 && IsPunctuationChar(text[end - 1]))
            end--;
        return (text[..end], text[end..]);
    }
}
