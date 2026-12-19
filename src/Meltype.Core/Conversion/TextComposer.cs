// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text;
using Meltype.Detection;
using Meltype.Dictionary;
using Meltype.Libraries.Chars;
using Meltype.Notation;
using Meltype.Rewriting;

namespace Meltype.Conversion;

/// <summary>未確定の入力の読み (<see cref="TypedText"/>) を、表示する文字・文節・変換に渡す読み・打った英字に直す。</summary>
internal static class TextComposer
{
    /// <summary>
    /// 変換用の区間分け segments (<see cref="ConversionSegmentAlternatives"/> の 1 案) の segmentIndex 番目 (日本語の区間) の読みのうち [start, start + length) に対応する、打った英字
    /// (あぴ → api)。変換の候補に「打ったままの英字」を出すのに使う。読みの区切りが 1 音の区切りと合わないときや、かな入力では null。
    /// </summary>
    public static string? RawForReading(this TypedText text, IReadOnlyList<CompositionSegment> segments, int segmentIndex, int start, int length)
    {
        if (text.KanaInput) return null;
        if (segmentIndex < 0 || segmentIndex >= segments.Count) return null;
        var from = segments.Take(segmentIndex).Sum(s => s.Raw.Length);
        return RawInPieces(Pieces(text, from, from + segments[segmentIndex].Raw.Length), start, length);
    }

    /// <summary>打った英字の [from, to) の、読みの 1 音ずつと打った英字の組。入力途中の子音は、確定するときの読みにする。</summary>
    private static List<(string Kana, string Raw)> Pieces(TypedText text, int from, int to)
    {
        var units = text.UnitsInRawRange(TypedMarks.Read(text), from, to, out var pending);
        var pieces = new List<(string Kana, string Raw)>();
        foreach (var unit in units) pieces.Add((unit.Kana, unit.Raw));
        if (pending.Length > 0) pieces.Add((text.Env.Detector.Romaji.ConvertLenient(pending.ToLowerInvariant(), final: true), pending));
        return pieces;
    }

    private static string? RawInPieces(List<(string Kana, string Raw)> pieces, int start, int length)
    {
        var builder = new StringBuilder();
        var position = 0;
        foreach (var (kana, raw) in pieces)
        {
            var end = position + kana.Length;
            if (end > start && position < start + length)
            {
                // 1 音の途中で区切れているなら、打った英字に対応させられない。
                if (position < start || end > start + length) return null;
                builder.Append(raw);
            }
            position = end;
        }
        return builder.Length > 0 ? builder.ToString() : null;
    }

    /// <summary>
    /// 文全体のかなを kanas の順に区切ったときの、各区切りに対応する打った英字。区切りは <see cref="RawForReading"/> と同じく 1 音の途中に入ると null。
    /// かな入力のときと、kanas をつないだものが文全体のかな (<see cref="KanaForSegment"/> を全区間つないだもの) と一致しないときは、すべて null を返す。
    /// 変換中に文節の区切りを動かしたあとで、文節ごとの打った英字を取り直すのに使う。
    /// </summary>
    public static IReadOnlyList<string?> RawForKanas(this TypedText text, IReadOnlyList<string> kanas)
    {
        var none = new string?[kanas.Count];
        if (text.KanaInput) return none;
        var pieces = Pieces(text, 0, text.Raw.Length);
        if (string.Concat(pieces.Select(piece => piece.Kana)) != string.Concat(kanas)) return none;

        var raws = new string?[kanas.Count];
        var start = 0;
        for (var i = 0; i < kanas.Count; i++)
        {
            raws[i] = RawInPieces(pieces, start, kanas[i].Length);
            start += kanas[i].Length;
        }
        return raws;
    }

    /// <summary>
    /// 変換用の区間分け segments の segmentIndex 番目の区間を、打った英字をローマ字として読んだかな (thin → てぃん)。
    /// 英語の区間を日本語の文節として読み直すのに使う。ローマ字として読めない英字はそのまま残る。かな入力では打ったかな。
    /// </summary>
    public static string? KanaForSegment(this TypedText text, IReadOnlyList<CompositionSegment> segments, int segmentIndex)
    {
        if (segmentIndex < 0 || segmentIndex >= segments.Count) return null;
        var start = segments.Take(segmentIndex).Sum(segment => segment.Raw.Length);
        var end = start + segments[segmentIndex].Raw.Length;
        var unitsEnd = text.Raw.Length - text.Pending.Length;
        var builder = new StringBuilder();
        if (UnitIndexAt(text, start) is int first && UnitIndexAt(text, Math.Min(end, unitsEnd)) is int last)
        {
            foreach (var unit in TypedMarks.Read(text).Take(first..last)) builder.Append(unit.Kana);
            builder.Append(PendingText(text, start, end, final: true));
        }
        else
        {
            // ラティスが単位の途中で区切った (medals|ha の sha): 区間の打った英字を読み直す
            var fragment = TypedText.Fragment(text.Raw[start..end], text.Env);
            foreach (var unit in TypedMarks.Read(fragment)) builder.Append(unit.Kana);
            builder.Append(PendingText(fragment, final: true));
        }
        return builder.Length > 0 ? builder.ToString() : null;
    }

    /// <summary>打った英字の offset 文字目が単位の境目なら、そこから始まる単位の番号 (末尾なら単位の数)。</summary>
    private static int? UnitIndexAt(TypedText text, int offset)
    {
        var at = 0;
        for (var i = 0; at <= offset; i++)
        {
            if (at == offset) return i;
            if (i == text.Units.Count) break;
            at += text.Units[i].Raw.Length;
        }
        return null;
    }

    /// <summary><see cref="Compose"/> の文字。</summary>
    public static string Display(this TypedText text, bool final) => text.Compose(final).Text;

    /// <summary>変換していないときの変換ボックスの表示 (確定するときの文字にもする)。<see cref="Clauses"/> の並びを見せる。</summary>
    /// <param name="final">確定・変換のときは true (語末の n を ん にする)。</param>
    /// <param name="answer"><see cref="Clauses"/> の answer。</param>
    public static ComposedText Compose(this TypedText text, bool final, Func<string, string, IReadOnlyList<TypingClause.Japanese>>? answer = null) =>
        text.Shown(text.Clauses(final, answer));

    /// <summary>表示の形 (<see cref="DisplayMode"/>) を選んだ入力の文字。自動の表示なら null。</summary>
    private static ComposedText? Formed(TypedText text, bool final) =>
        text.Mode == DisplayMode.Auto ? null
        // 打った記号の形を決めてから、かなの形にする (「 → ｢)
        : text.Mode.IsKana() ? ComposedText.Kana(Form(text.Mode, NotationRules.Show(ComposedText.Reading(text.AllKana(final)), "", text.Symbols, text.OpenQuotes).Text))
        : ComposedText.English(Form(text.Mode, ApplyCase(text.Raw, text.Case)));

    /// <summary>表示の形 mode がかなの形 (F6〜F8) か。</summary>
    public static bool IsKana(this DisplayMode mode) => mode is DisplayMode.Hiragana or DisplayMode.Katakana or DisplayMode.HalfWidthKatakana;

    /// <summary>表示の形 mode (F6〜F10) にした文字。text は、かなの形 (<see cref="IsKana"/>) なら読み (ひらがな)、英数の形なら打った英字。</summary>
    public static string Form(DisplayMode mode, string text) => mode switch
    {
        DisplayMode.Hiragana => text,
        DisplayMode.Katakana => KanaChars.ToKatakana(text),
        DisplayMode.HalfWidthKatakana => KanaChars.ToHalfWidthKatakana(KanaChars.ToKatakana(text)),
        DisplayMode.FullWidthAlphanumeric => TextChars.ToFullWidth(text),
        DisplayMode.HalfWidthAlphanumeric => text,
        _ => throw new InvalidOperationException($"表示の形でない DisplayMode: {mode}"),
    };

    /// <summary>
    /// 変換中の文節の読みを、打っている間の表示と同じ形の記号にしたもの (設定「打ったキーを表示」)。readings は文節ごとの、英語か・読み。
    /// </summary>
    public static string ShownReadings(this TypedText text, IEnumerable<(bool English, string Reading)> readings) =>
        NotationRules.Show(ComposedText.Concat(readings.Select(r => r.English ? ComposedText.English(r.Reading) : ComposedText.Reading(r.Reading))), text.TypedForNotation, text.Symbols, text.OpenQuotes).Text;

    /// <summary>数字だけの入力 (<see cref="TypedText.IsNumeric"/>) の表示。読点のほかは打った半角のまま (10:00、-)。英文の続きと、, から始まる入力 (1 を確定した後の ,000) は、すべて打ったまま。</summary>
    private static ComposedText Numeric(TypedText text) =>
        text.Env.Context().EndsWithEnglishAndSpace || text.Units[0].Raw == "," ? ComposedText.English(text.Raw)
        : ComposedText.Concat(TypedMarks.Read(text).Select(unit => unit.Kana == "、" ? ComposedText.Kana(unit.Kana) : ComposedText.English(unit.Raw)));

    /// <summary>英字の大文字・小文字を変える (ai → AI / Ai)。</summary>
    public static string ApplyCase(string text, LetterCase letterCase) => letterCase switch
    {
        LetterCase.Upper => text.ToUpperInvariant(),
        LetterCase.Capitalized => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..].ToLowerInvariant(),
        _ => text,
    };

    /// <summary>今の表示が英字 (か数字) だけか (Space で「確定して空白」にするかどうか)。</summary>
    public static bool IsAlphanumeric(this TypedText text) => text.IsAlphanumericAt(final: false);

    /// <summary>今の表示が英字 (か数字) だけか。final なら打ち終わったとみなして判定する (Space・Enter のとき)。</summary>
    public static bool IsAlphanumericAt(this TypedText text, bool final) => text.Mode switch
    {
        DisplayMode.HalfWidthAlphanumeric or DisplayMode.FullWidthAlphanumeric => true,
        DisplayMode.Auto => text.IsNumeric ? Numeric(text).Spans[^1].Kind == SpanKind.English : text.Segments().All(s => s.IsEnglish),
        _ => false,
    };

    /// <summary>変換の最初の候補を、入力中の表示と同じ半角にする (* が 2 個以上・---)。当てはまらなければそのまま返す。</summary>
    public static string AsDisplayedHalfWidth(this TypedText text, string candidate, string? clauseRaw) =>
        text.IsHorizontalRule ? clauseRaw ?? candidate : NotationRules.Show(ComposedText.Of(SpanKind.Japanese, candidate), text.TypedForNotation, text.Symbols, text.OpenQuotes).Text;

    /// <summary>区間ごとの打った文字 (区間と同じ数・順)。英語の区間は書き換えてある。</summary>
    public static IReadOnlyList<TextSpan> TypedSpans(IReadOnlyList<CompositionSegment> segments, TextEnv env) =>
        [.. Rewritten(segments, env).Select(r => new TextSpan(r.Kind switch
        {
            RewriteClauseKind.Japanese => SpanKind.Japanese,
            RewriteClauseKind.English => SpanKind.English,
            RewriteClauseKind.Protected => SpanKind.Protected,
            var kind => throw new InvalidOperationException($"不明な RewriteClauseKind: {kind}"),
        }, r.Text))];

    /// <summary>区間ごとの打った文字を書き換えた文節 (区間と同じ数・順)。区間を 1 つの文節として書き換えの規則に渡す (<see cref="RewriteClause"/>)。</summary>
    public static IReadOnlyList<Rewritten> Rewritten(IReadOnlyList<CompositionSegment> segments, TextEnv env)
    {
        var rewritten = RewriteRules.Typed([.. segments.Select(s => new RewriteClause(s.IsProtected ? RewriteClauseKind.Protected : s.IsEnglish ? RewriteClauseKind.English : RewriteClauseKind.Japanese, s.Raw))],
            env.Rewriting);
        // 区間と同じ数・順で返すので、文節をまとめる書き換えは当てられない
        if (rewritten.Count != segments.Count) throw new InvalidOperationException("書き換えが区間の数を変えた");
        return rewritten;
    }

    /// <summary>
    /// 変換していないときの文節の並び。F6〜F10 などで表示の形を選んだ入力は、その形にした 1 文節。
    /// 自動の表示では、英語の区間は英字のまま、日本語の区間はかな (answer があれば answer の文節)。数字だけ・水平線・保護区間だけの入力は、打ったままの 1 文節。
    /// </summary>
    /// <param name="answer">日本語の区間 (かな, 並びのその区間より前の文字) の文節を返す関数 (ライブ変換)。null ならかなのまま。</param>
    public static IReadOnlyList<TypingClause> Clauses(this TypedText text, bool final, Func<string, string, IReadOnlyList<TypingClause.Japanese>>? answer)
    {
        if (Formed(text, final) is { } formed) return [new TypingClause.Formed(text.AllKana(final), formed)];
        if (text.IsNumeric) return Literal(text, final, Numeric(text));
        if (text.IsHorizontalRule) return Literal(text, final, ComposedText.English(text.Raw));
        // 保護範囲 (技術的な文字列) は、幅変換・かな化・漢字変換をせずに原文のまま出す (INV-01)。
        if (text.IsProtectedRaw()) return [new TypingClause.Literal(text.Raw, ComposedText.Of(SpanKind.Protected, text.Raw))];
        return [.. SegmentClauses(text, text.Segments(), final, answer).SelectMany(clauses => clauses)];
    }

    private static IReadOnlyList<TypingClause.Japanese> AnswerSegment(string kana, StringBuilder before,
        Func<string, string, IReadOnlyList<TypingClause.Japanese>>? answer, bool keepTail)
    {
        if (kana.Length == 0) return [];
        if (answer is null) return [new TypingClause.Kana(kana)];
        if (!keepTail || !KanaChars.IsKana(kana[^1])) return answer(kana, before.ToString());
        // 直近の 2 文字はまだ単語の途中で変換が揺れやすい。拗音・長音は前の文字と離さない。
        var end = Math.Max(0, kana.Length - 2);
        while (end > 0 && (KanaChars.IsSmallKana(kana[end]) || kana[end] == 'ー')) end--;
        return end == 0 ? [new TypingClause.Kana(kana)] : [.. answer(kana[..end], before.ToString()), new TypingClause.Kana(kana[end..])];
    }

    /// <summary>
    /// 区間分け segments の区間ごとの文節 (区間と同じ数・順)。英語の区間は 1 つの文節、日本語の区間は answer の文節 (null ならかな)。
    /// 入力途中の子音は、最後の区間に入っている分だけをその区間の最後の文節が持つ (#2417)。Space の変換の読み (<see cref="ConversionSegments"/>) もここから作る。
    /// </summary>
    private static List<IReadOnlyList<TypingClause>> SegmentClauses(TypedText text, IReadOnlyList<CompositionSegment> segments, bool final,
        Func<string, string, IReadOnlyList<TypingClause.Japanese>>? answer)
    {
        var result = new List<IReadOnlyList<TypingClause>>(segments.Count);
        // 並びのその区間より前の文字 (answer に渡す)
        var before = new StringBuilder();
        var typed = TypedSpans(segments, text.Env);
        var units = text.Units;
        for (var i = 0; i < segments.Count; i++)
        {
            var segment = segments[i];
            if (segment.IsEnglish)
            {
                result.Add([new TypingClause.Typed(segment.Kana, typed[i]) { Raw = segment.Raw }]);
                before.Append(typed[i].Text);
                continue;
            }
            var isLast = i == segments.Count - 1;
            var kana = segment.Kana;
            var pending = isLast ? PendingText(text, segment, final) : "";
            if (final && isLast && pending == "ん")
            {
                kana += pending;
                pending = "";
            }
            // 打っている途中の w の連続 (くさ + www) は、確定のときと同じく笑いの w で見せる (ww を っw にしない。wwa = っわ は続きで読む)
            if (!final && isLast && text.Mode == DisplayMode.Auto && !text.KanaInput && pending is "w" or "W")
            {
                var laughter = 0;
                while (laughter < units.Count && units[^(laughter + 1)] is { Raw: "w" or "W", Kana: "っ" }) laughter++;
                if (laughter > 0 && kana.Length >= laughter)
                {
                    pending = string.Concat(units.Skip(units.Count - laughter).Select(u => u.Raw)) + pending;
                    kana = kana[..^laughter];
                }
            }
            var answered = AnswerSegment(kana, before, answer, isLast && !final && text.Env.Settings.KeepLiveKanaTail);
            // 入力途中の子音だけの区間 (bug|w の w) は、読みが空の文節が子音を持つ
            if (pending.Length > 0) answered = answered.Count > 0 ? [.. answered.Take(answered.Count - 1), answered[^1].WithPending(pending)] : [new TypingClause.Kana("", pending)];
            result.Add(answered);
            foreach (var clause in answered) before.Append(clause.Shown.Text);
        }
        return result;
    }

    private static IReadOnlyList<TypingClause> Literal(TypedText text, bool final, ComposedText shown) =>
        [new TypingClause.Literal(text.AllKana(final), shown)];

    /// <summary>文節の並びの見せる文字。打ったままの入力と表示の形を選んだ入力のほかは、見せる表記の規則を当てる。</summary>
    public static ComposedText Shown(this TypedText text, IReadOnlyList<TypingClause> clauses) => clauses switch
    {
        [TypingClause.Literal literal] => literal.Text,
        [TypingClause.Formed formed] => formed.Text,
        _ => NotationRules.Show(ComposedText.Concat(clauses.Select(c => c.Shown)), text.TypedForNotation, text.Symbols, text.OpenQuotes),
    };

    /// <summary>英語判定を無視してすべてかなにしたもの (F6)。</summary>
    public static string AllKana(this TypedText text, bool final) => string.Concat(TypedMarks.Read(text).Select(u => u.Kana)) + PendingText(text, final);

    private static string PendingText(TypedText text, bool final) =>
        text.Pending.Length == 0 ? "" : text.Env.Detector.Romaji.ConvertLenient(text.Pending.ToLowerInvariant(), final);

    /// <summary>
    /// 打った英字の [start, end) に入っている、入力途中の子音の読み。
    /// 区間分けは入力途中の子音の途中でも区切る (bug|w の g は英語の区間、w は日本語の区間) ので、区間には入力途中の子音の一部だけが入ることがある (#2417)。
    /// </summary>
    private static string PendingText(TypedText text, int start, int end, bool final)
    {
        var pending = text.Pending;
        var unitsEnd = text.Raw.Length - pending.Length;
        var inRange = pending[Math.Clamp(start - unitsEnd, 0, pending.Length)..Math.Clamp(end - unitsEnd, 0, pending.Length)];
        return inRange.Length == 0 ? "" : text.Env.Detector.Romaji.ConvertLenient(inRange.ToLowerInvariant(), final);
    }

    /// <summary>最後の区間 last に入っている、入力途中の子音の読み。</summary>
    private static string PendingText(TypedText text, CompositionSegment last, bool final)
    {
        var length = text.Raw.Length;
        return PendingText(text, length - last.Raw.Length, length, final);
    }

    /// <summary>変換用の区間分け。末尾の入力途中の子音は確定扱い (n → ん) にして日本語区間の読みに含める。</summary>
    public static IReadOnlyList<CompositionSegment> ConversionSegments(this TypedText text) => ConversionReadings(text, text.Segments());

    /// <summary>
    /// 変換用の区間分けと、その英日の区切りの別案 (軽い順に count 案まで。先頭は <see cref="ConversionSegments"/>)。
    /// 別案の区切りの理由は確定のログに書かない (確定のログは <see cref="TextSegments.Segments"/> の理由)。
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<CompositionSegment>> ConversionSegmentAlternatives(this TypedText text, int count)
    {
        var alternatives = new List<IReadOnlyList<CompositionSegment>>();
        foreach (var segments in text.SegmentAlternatives(count).Select(a => ConversionReadings(text, a)))
            if (!alternatives.Any(a => a.SequenceEqual(segments))) alternatives.Add(segments);
        return alternatives;
    }

    /// <summary>日本語の区間の読みを、確定するときの文節の並び (<see cref="SegmentClauses"/>) の読みと入力途中の子音にする。</summary>
    private static List<CompositionSegment> ConversionReadings(TypedText text, IReadOnlyList<CompositionSegment> segments)
    {
        var clauses = SegmentClauses(text, segments, final: true, answer: null);
        return [.. segments.Select((segment, i) => segment.IsEnglish ? segment : segment with { Kana = string.Concat(clauses[i].OfType<TypingClause.Japanese>().Select(c => c.Reading + c.Pending)) })];
    }

    /// <summary>打った英字をすべてローマ字として読んだ、日本語の 1 区間の区間分け (botto → ぼっと)。ローマ字として読めない英字は残る (google → ごおgぇ)。</summary>
    public static IReadOnlyList<CompositionSegment> AllJapaneseSegments(this TypedText text) => [new CompositionSegment(false, text.AllKana(final: true), text.Raw)];

    /// <summary>自動判定を使わないとき、自動判定なら英字にする部分 (提案)。無ければ null。</summary>
    public static string? Suggestion(this TypedText text)
    {
        if (text.Mode != DisplayMode.Auto || !text.EffectiveManual || text.IsNumeric) return null;
        var env = text.Env;
        var suggested = env.Detector.Segment(env.LearnedLanguages, TypedMarks.Read(text), text.Pending, env.Context().PrecedingEnglish, env.Context().FollowingEnglish, false, env.Context().PrecedingEnglishSentence, text.KanaInput, !env.Context().EndsWithEnglishAndSpace, text.EnglishMentions);
        if (!suggested.Any(s => s.IsEnglish) || suggested.SequenceEqual(text.Segments())) return null;
        return string.Join(" ", TypedSpans(suggested, env).Where(s => s.Kind != SpanKind.Japanese).Select(s => s.Text));
    }

    /// <summary>
    /// 日本語の部分の読みに書き間違い (ブレスレッド) があれば、その位置 (単位の範囲) と正しい読みを返す。
    /// 英語として見せている部分や、入力途中の子音は見ない。読みの区切りが単位の区切りと合わないときも null。
    /// </summary>
    public static (int Start, int End, Misspelling Misspelling)? FindMisspelling(this TypedText text, MisspellingDictionary dictionary)
    {
        var count = text.Units.Count;
        if (text.Mode != DisplayMode.Auto || count == 0) return null;
        var english = UnitIsEnglish(text);
        // 保護区間の ASCII 原文を、日本語の誤字候補としてかなへ書き換えない。
        // 英語と同じく検索対象から外す。保護区間の外の日本語は従来どおり検査する。
        var spans = text.ProtectedSpans();
        var rawOffset = 0;
        var spanIndex = 0;
        for (var i = 0; i < count; i++)
        {
            var end = rawOffset + text.Units[i].Raw.Length;
            while (spanIndex < spans.Count && spans[spanIndex].End <= rawOffset) spanIndex++;
            if (spanIndex < spans.Count && spans[spanIndex].Start < end) english[i] = true;
            rawOffset = end;
        }
        // 日本語の単位が続く範囲ごとに探す。
        var units = TypedMarks.Read(text);
        var start = 0;
        while (start < count)
        {
            if (english[start])
            {
                start++;
                continue;
            }
            var end = start;
            while (end < count && !english[end]) end++;
            var offsets = new List<int>();
            var reading = new StringBuilder();
            for (var i = start; i < end; i++)
            {
                offsets.Add(reading.Length);
                reading.Append(units[i].Kana);
            }
            offsets.Add(reading.Length);
            // 語末の入力途中の子音も、確定したときの読みにする (しゅみれーしょn の n は ん)。
            if (end == count && text.Env.Detector.Romaji.AnalyzeFragment(text.Pending.ToLowerInvariant(), final: true) is { IsValid: true, Partial: "", Kana: { Length: > 0 } tail })
            {
                reading.Append(tail);
                offsets.Add(reading.Length);
            }
            if (dictionary.Find(reading.ToString()) is { } found)
            {
                var first = offsets.IndexOf(found.Start);
                var last = offsets.IndexOf(found.Start + found.Length);
                if (first >= 0 && last > first) return (start + first, start + last, found);
            }
            start = end;
        }
        return null;
    }

    /// <summary>単位ごとに、英語として見せている区間に入っているか。</summary>
    private static bool[] UnitIsEnglish(TypedText text)
    {
        var result = new bool[text.Units.Count];
        var unit = 0;
        foreach (var segment in text.Segments())
        {
            var remaining = segment.Raw.Length;
            while (unit < text.Units.Count && remaining > 0)
            {
                result[unit] = segment.IsEnglish;
                remaining -= text.Units[unit].Raw.Length;
                unit++;
            }
        }
        return result;
    }
}
