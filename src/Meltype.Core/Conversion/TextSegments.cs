// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Frozen;
using System.Text;
using Meltype.Detection;
using Meltype.Dictionary;
using Meltype.Notation;

namespace Meltype.Conversion;

/// <summary>区間分けのキャッシュ。Reasons は区切りを選んだ理由 (確定のログ用)。</summary>
internal sealed record SegmentsReading(LanguageMemory? Memory, IReadOnlyList<CompositionSegment> Segments, List<Func<bool, string>> Reasons);

/// <summary>未確定の入力の英日の区切り (表示と確定・変換で同じ区切り) と、保護区間 (メンション・URL・パス)。</summary>
internal static class TextSegments
{
    /// <summary>自動判定の区間分け (Mode が Auto のときに使う)。入力中の表示と、Space・Enter で確定・変換するときで同じ区切りになる。</summary>
    public static IReadOnlyList<CompositionSegment> Segments(this TypedText text)
    {
        // 1 キーごとに、表示・Space の扱いなどで何度も呼ばれる。区間分けは重い (打った文字のあらゆる区間を調べる) ので、
        // 打った内容と判定の条件が同じなら前の結果を使い回す。
        var key = SegmentsKey(text);
        return CachedSegments(text, key) is { } cached ? cached.Segments : ComputeSegmentsKept(text, key).Segments;
    }

    private static SegmentsReading? CachedSegments(TypedText text, string key) =>
        text.SegmentsCache is { } cache && cache.TryGetValue(key, out var cached) && ReferenceEquals(cached.Memory, text.Env.LearnedMemory) ? cached : null;

    private static SegmentsReading ComputeSegmentsKept(TypedText text, string key)
    {
        // 区切りを選んだ理由も、区切りと同じ計算から取る (確定のログが、実際に確定した区切りと食い違わないように。issue #1644)
        var reasons = new List<Func<bool, string>>();
        var reading = new SegmentsReading(text.Env.LearnedMemory, Adjusted(text, ComputeSegments(text, reasons)[0], reasons), reasons);
        text.SegmentsCache?.Set(key, reading);
        return reading;
    }

    /// <summary>
    /// 区間分けに、設定「記号の形」の区間の直しをかける: 形を決めた対になる記号だけの英語の区間 (GitHub(ぎっと) の ( ) を日本語にし、英単語のすぐ後ろでもその形にする。
    /// 対にならない記号 (Hello! の !・and/or の /) は、英語の中の記号として打ったままにする。直したら理由を reasons に足す。
    /// </summary>
    private static IReadOnlyList<CompositionSegment> Adjusted(TypedText text, IReadOnlyList<CompositionSegment> result, List<Func<bool, string>> reasons)
    {
        bool Fixes(CompositionSegment s) => s.IsEnglish && s.Raw is [var c] && NotationRules.IsPairedSymbol(c) && text.Symbols.IsFixed(c);
        if (result.Any(Fixes))
        {
            result = [.. result.Select(s => Fixes(s) ? new CompositionSegment(false, s.Raw, s.Raw) : s)];
            reasons.Add(_ => "設定「記号の形」で形を決めた記号を日本語に");
        }
        return result;
    }

    /// <summary>
    /// 区間分けと、その英日の区切りの別案 (軽い順に count 案まで。先頭は <see cref="Segments"/> と同じ区切り)。
    /// 案は <see cref="Segments"/> と同じ順番で作る (<see cref="ComputeSegments"/> → <see cref="Adjusted"/>)。区切りの理由は捨てる。
    /// </summary>
    public static IEnumerable<IReadOnlyList<CompositionSegment>> SegmentAlternatives(this TypedText text, int count) =>
        ComputeSegments(text, [], count).Select(a => Adjusted(text, a, []));

    /// <summary>今の区切り (Segments) を選んだ理由。確定のログに書く (issue #1644)。</summary>
    public static string ExplainSegments(this TypedText text)
    {
        var key = SegmentsKey(text);
        var reasons = CachedSegments(text, key)?.Reasons ?? ComputeSegmentsKept(text, key).Reasons;
        return string.Join("; ", reasons.Select(r => r(text.Env.Settings.LogTypedText)));
    }

    /// <summary>区間分けの結果を決めるもの (打った単位・入力途中の子音・前後・自動判定を使うか・学習した語の版) をつないだもの。</summary>
    private static string SegmentsKey(TypedText text)
    {
        var env = text.Env;
        var context = env.Context();
        var key = new StringBuilder();
        foreach (var unit in text.Units) key.Append(unit.Kana).Append('\u0001').Append(unit.Raw).Append('\u0002');
        key.Append('\u0003').Append(text.Pending).Append('\u0003')
            .Append(context.PrecedingEnglish switch { true => 'E', false => 'J', null => '-' })
            .Append(context.FollowingEnglish switch { true => 'E', false => 'J', null => '-' })
            .Append(context.PrecedingEnglishSentence ? 'S' : '-').Append(context.EndsWithEnglishAndSpace ? 'P' : '-').Append(text.KanaInput ? 'K' : '-')
            .Append(context.PrecedingEnglishName ? 'N' : '-').Append(text.Symbols.Key)
            .Append(text.EffectiveManual ? 'M' : '-').Append(':').Append(env.LearnedMemory?.Version ?? -1).Append(':').Append(env.LearningContext switch { true => 'e', false => 'j', null => '-' });
        return key.ToString();
    }

    /// <summary>
    /// 名前を紹介する英文の名前か。辞書にないローマ字の名前も英字で残す。
    /// 手動・かな入力・明示的な日本語学習・後ろの日本語は優先する。
    /// </summary>
    private static bool IsNameInEnglishSentence(TypedText text)
    {
        if (text.KanaInput) return false;
        var context = text.Env.Context();
        return context.PrecedingEnglishName && context.FollowingEnglish != false && !text.EffectiveManual &&
            text.Raw is { Length: > 0 } raw && raw.All(char.IsAsciiLetter) && text.Env.LearnedLanguages.Get(raw.ToLowerInvariant()) != false;
    }

    /// <summary>
    /// 区間分けと、その英日の区切りの別案 (軽い順に count 案まで。先頭が表示・確定に使う区切り)。reasons には先頭の区切りの理由を足す。
    /// 別案は <see cref="CompositionDetector.SegmentAlternatives"/> の案。
    /// 英文の中の名前・保護区間・半角の開き括弧・手動のように、ラティスの外の決まりで区切ったときは別案を出さない
    /// (決まりで決めた区切りを、ラティスの案で崩さない)。
    /// </summary>
    private static IReadOnlyList<IReadOnlyList<CompositionSegment>> ComputeSegments(TypedText text, List<Func<bool, string>> reasons, int count = 1)
    {
        if (IsNameInEnglishSentence(text))
        {
            reasons.Add(_ => "名前を紹介する英文の続きなので英字のまま");
            return [[new CompositionSegment(true, "", text.Raw)]];
        }
        var alternatives = SegmentWithProtection(text, TypedMarks.Read(text), reasons, text.EffectiveManual ? 1 : count);
        if (HalfWidthWordPrefixes(text, alternatives[0]) is { Count: > 0 } halfWidth)
        {
            // 区切り直した結果だけが確定するので、最初の区切りの理由は捨てる
            reasons.Clear();
            reasons.Add(_ => "後ろが英語なので語の頭の記号を半角にして区切り直した");
            return SegmentWithProtection(text, TypedMarks.Read(text, halfWidth), reasons, 1);
        }
        return alternatives;
    }

    /// <summary>保護区間を英字のまま区切る。保護区間があれば別案は出さない (1 案だけ)。</summary>
    private static IReadOnlyList<IReadOnlyList<CompositionSegment>> SegmentWithProtection(TypedText text, IReadOnlyList<CompositionUnit> units, List<Func<bool, string>> reasons, int count)
    {
        var env = text.Env;
        var context = env.Context();
        // 英単語のすぐ後ろの , . を句読点にするか。キャレットの前が空白で終わる英語なら英文の続きなので半角のまま。
        var punctuateAfterEnglish = !context.EndsWithEnglishAndSpace;
        var spans = text.ProtectedSpans();
        if (spans.Count == 0)
            return env.Detector.SegmentAlternatives(env.LearnedLanguages, units, text.Pending, context.PrecedingEnglish, context.FollowingEnglish, text.EffectiveManual, context.PrecedingEnglishSentence, text.KanaInput, punctuateAfterEnglish, text.EnglishMentions, count, reasons);
        var raw = text.Raw;
        var result = new List<CompositionSegment>();
        var start = 0;
        foreach (var span in spans)
        {
            AddGap(start, span.Start);
            result.Add(new CompositionSegment(true, "", raw.Substring(span.Start, span.Length)) { IsProtected = true });
            var length = span.Length;
            reasons.Add(_ => $"保護区間 ({length} 文字。メンション・URL・メール・パス) は英字のまま");
            start = span.End;
        }
        AddGap(start, raw.Length);
        return [result];

        void AddGap(int from, int to)
        {
            if (from == to) return;
            var gapUnits = text.UnitsInRawRange(units, from, to, out var pending);
            var segments = env.Detector.Segment(env.LearnedLanguages, gapUnits, pending, from == 0 ? env.Context().PrecedingEnglish : false,
                to == raw.Length ? env.Context().FollowingEnglish : false, text.EffectiveManual,
                from == 0 && env.Context().PrecedingEnglishSentence, text.KanaInput, !env.Context().EndsWithEnglishAndSpace, text.EnglishMentions, reasons);
            // 内部の区切りの子音は後の保護文字列とは結合しない。末尾の Pending は表示側が扱う。
            if (to < raw.Length && pending.Length > 0 && !segments[^1].IsEnglish)
                segments = [.. segments.Take(segments.Count - 1), segments[^1] with
                    { Kana = segments[^1].Kana + env.Detector.Romaji.ConvertLenient(pending.ToLowerInvariant(), final: true) }];
            result.AddRange(segments);
        }
    }

    /// <summary>
    /// 単位 units のうち、打った英字の [from, to) に入るもの。pending は、その範囲の最後の単位の後ろに入る入力途中の子音。
    /// 範囲の境が単位の途中に入ったら、範囲の打った英字を断片として読み直す。
    /// </summary>
    public static List<CompositionUnit> UnitsInRawRange(this TypedText text, IReadOnlyList<CompositionUnit> units, int from, int to, out string pending)
    {
        var selected = new List<CompositionUnit>();
        var offset = 0;
        var partial = false;
        foreach (var unit in units)
        {
            var end = offset + unit.Raw.Length;
            if (offset < to && end > from)
            {
                partial |= offset < from || end > to;
                selected.Add(unit);
            }
            offset = end;
        }
        if (partial)
        {
            // 構造の境界がローマ字単位の途中に入った場合だけ、その区間の原文を読み直す。
            var fragment = TypedText.Fragment(text.Raw[from..to], text.Env);
            pending = fragment.Pending;
            return [.. TypedMarks.Read(fragment)];
        }
        pending = to > offset ? text.Raw[Math.Max(from, offset)..to] : "";
        return selected;
    }

    /// <summary>語の頭に付ける記号 (--expect のオプション、/repro のコマンド)。</summary>
    // 語の途中の - (こーひー|shop) は対象にしない
    private static readonly FrozenSet<string> WordPrefixes = ["-", "/"];

    /// <summary>
    /// 語の頭に付ける記号 (- /) は、打った時点ではまだ後ろが分からないので長音・中黒 (打ち始めの /) になる。続けて打った同じ記号ごと、
    /// すぐ後ろが英語なら半角にする (ーーexpect: issue #1544、・repro: issue #1736)。半角にする単位の番号を返す。
    /// ほかの記号 (*excel の *) の形は、表示・確定するときに決める (<see cref="NotationRules.Show"/>)。
    /// </summary>
    private static HashSet<int> HalfWidthWordPrefixes(TypedText text, IReadOnlyList<CompositionSegment> segments)
    {
        var units = text.Units;
        if (text.KanaInput || !units.Any(u => WordPrefixes.Contains(u.Raw) && u.Kana != u.Raw)) return [];
        // 打った英字の 1 文字ずつが英語の区間か
        var english = new List<bool>();
        foreach (var segment in segments) foreach (var _ in segment.Raw) english.Add(segment.IsEnglish);
        var offsets = new int[units.Count];
        for (int i = 0, offset = 0; i < units.Count; offset += units[i].Raw.Length, i++) offsets[i] = offset;
        bool IsWordPrefix(int i) => WordPrefixes.Contains(units[i].Raw) && units[i].Kana != units[i].Raw && (i == 0 || units[i - 1].Raw == " ");
        // i 番目の単位 (最後の単位の後ろなら入力途中の子音) が英語の区間の英字で始まるか
        bool StartsEnglish(int i) => i < units.Count ? offsets[i] < english.Count && english[offsets[i]] && char.IsAsciiLetter(units[i].Raw[0])
            : text.Pending.Length > 0 && segments.Count > 0 && segments[^1].IsEnglish;

        var halfWidth = new HashSet<int>();
        for (var i = 0; i < units.Count; i++)
        {
            if (!IsWordPrefix(i)) continue;
            var next = i + 1;
            while (next < units.Count && units[next].Raw == units[i].Raw) next++;
            if (StartsEnglish(next)) halfWidth.UnionWith(Enumerable.Range(i, next - i));
            i = next - 1;
        }
        return halfWidth;
    }

    /// <summary>今の原文の保護区間 (原文が変わったら再計算する)。</summary>
    public static IReadOnlyList<ProtectedSpan> ProtectedSpans(this TypedText text) =>
        ProtectedSpans(text.KanaInput, text.Raw, text.Units is [{ Kana: "・", Raw: "/" }, ..], text.EnglishMentions);

    /// <summary>打った文字 raw の保護区間。slashAtStart なら、先頭の / は打ち始めの / を ・ にしたもの。</summary>
    public static IReadOnlyList<ProtectedSpan> ProtectedSpans(bool kanaInput, string raw, bool slashAtStart, bool englishMentions)
    {
        // かな入力では "@" は濁点などのキーで、ローマ字の原文とは意味が違う。保護判定はローマ字入力だけにする。
        if (kanaInput) return [];
        // 打ち始めの / を ・ にしたときは、続けて打った文字と合わせて / から始まるパス (/kyou) にしない。
        var spans = slashAtStart ? ProtectedSpanScanner.Scan(raw[1..]).Select(s => s with { Start = s.Start + 1 }).ToList() : ProtectedSpanScanner.Scan(raw);
        return englishMentions ? spans : spans.Where(s => s.Kind != ProtectedKind.Mention).ToList();
    }

    /// <summary>原文全体が 1 つの保護区間か (自動変換・幅変換・誤字補正の対象外)。</summary>
    public static bool IsProtectedRaw(this TypedText text)
    {
        var spans = text.ProtectedSpans();
        return !text.IsEmpty && spans.Count == 1 && spans[0].Start == 0 && spans[0].End == text.Raw.Length;
    }

    /// <summary>原文の末尾が保護区間で終わっているか (Space/Enter/Tab/確定で原文のまま確定する)。</summary>
    public static bool HasProtectedTail(this TypedText text) => text.ProtectedSpans() is [.., var last] && last.End == text.Raw.Length;
}
