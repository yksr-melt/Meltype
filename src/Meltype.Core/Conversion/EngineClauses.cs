// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Frozen;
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

    /// <summary>打った記号だけの文節か (変換エンジンに渡さず、記号だけの文節にする: <see cref="ConvertJapaneseSegment"/>)。</summary>
    internal static bool IsSymbols(Clause clause) => clause is Clause.Japanese && clause.Reading.Length > 0 && clause.Reading.All(NotationRules.IsTypedSymbol);

    /// <summary>
    /// 区切りの 1 案の文節。英語区間はそのまま、日本語区間は文脈を付けて変換エンジンで文節に区切って変換する。
    /// 英語区間も、ローマ字として読めれば日本語の候補 (go → 語 ご ゴ) を後ろに足す。preferJapanese (Shift+Space) なら前に出す。
    /// use は変換エンジンに頼む用途 (英日の区切りの案の 2 番目以降は <see cref="ConversionUse.Alternative"/>: <see cref="Sentences"/> の OtherAlternatives)。
    /// </summary>
    internal static List<Clause> BuildClauses(CompositionTextState text, ConversionEnv env, IReadOnlyList<CompositionSegment> segments, bool preferJapanese, ConversionUse use)
    {
        var clauses = new List<Clause>();
        var rewritten = TextComposer.Rewritten(segments, env);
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
                // 子音の略入力 (ast → 明日): 英字のまま見える語にも、ユーザーの candidates.txt の英字の読みの候補を足す (issue #62)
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
                { RomajiKana = TypedText.Of(text, env).KanaForSegment(segments, s), NotLearned = [.. katakana] });
                continue;
            }
            if (segment.Kana.Length == 0) continue;
            var before = SegmentBefore(env, string.Concat(clauses.Select(c => c.First)));
            var japanese = PostProcessJapaneseClauses(ConvertJapaneseSegment(text, env, segment.Kana, before, use), env, before);
            // 候補の最後に、打ったままの英字 (あぴ → api) と全角の英字も出す (Space を連打して英字に戻せる)。
            var offset = 0;
            foreach (var converted in japanese)
            {
                var clause = converted with { Raw = TypedText.Of(text, env).RawForReading(segments, s, offset, converted.Reading.Length) };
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
    /// 英日の区間分けの日本語の区間を変換エンジンで変換する。英字・記号の部分はそのままの文節にする。Space の変換もライブ変換も、区間ごとにこれを通す。
    /// </summary>
    internal static List<Clause> ConvertJapaneseSegment(CompositionTextState text, ConversionEnv env, string kana, string before, ConversionUse use)
    {
        var keep = KeptChars(kana);
        if (keep.Any(k => k))
        {
            var result = new List<Clause>();
            var start = 0;
            for (var i = 1; i <= kana.Length; i++)
            {
                // 打った対になる記号は、1 つずつの文節にする (変換で記号の幅を選び直すとき、対の相手を同じ幅にする: Choose)
                if (i < kana.Length && keep[i] == keep[start] && !(keep[i] && (NotationRules.IsPairedSymbol(kana[i]) || NotationRules.IsPairedSymbol(kana[i - 1])))) continue;
                var run = kana[start..i];
                if (keep[start]) result.Add(KeptClause(text, env, run));
                else result.AddRange(ConvertWithEngine(text, env, run, before + string.Concat(result.Select(c => c.First)), use, i < kana.Length ? kana[i] : null));
                start = i;
            }
            return result;
        }
        return ConvertWithEngine(text, env, kana, before, use);
    }

    /// <summary>
    /// 変換エンジンに渡さずにそのままの文節にする文字。ローマ字として読めずに残った英字 (こほぃc の c) と半角の記号 (... @) は、
    /// 変換エンジンに渡すと別の記号 (© ．．． ＠) にされるので、そのままの文節にする。数字は、記号・英字とつながっていればそのまま
    /// (3.0 の 3 を 1 文字だけ渡すと ❸ にされる)、それ以外は変換エンジンに渡す (2026ねん → 2026年)。
    /// </summary>
    private static bool[] KeptChars(string kana)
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
        return keep;
    }

    /// <summary>そのままにする英字・記号の文節。ユーザー辞書に英字のまま登録した読み (zh → ←) はここでも引く。</summary>
    private static Clause KeptClause(CompositionTextState text, ConversionEnv env, string run)
    {
        Clause kept = new Clause.Japanese(run, ClauseCandidates.Distinct([.. env.Sources.UserDictionary?.Lookup(run) ?? [], run, .. env.Sources.Candidates?.Lookup(run) ?? [], ToFullWidth(run)]));
        // 記号だけを打って変換したときは、覚えた候補 (? → ⁉)。英数字と一緒に打った記号は打ったまま (#519)
        return !TypedLetterOrDigit(text) && env.LearnedConversion(run) is { } learned ? ClauseCandidates.Prefer(kept, learned) : kept;
    }

    /// <summary>日本語のかなを変換エンジンで文節に区切って変換し、変換エンジンの答えを直す (<see cref="AnswerFixes.Fix"/>)。</summary>
    private static List<Clause> ConvertWithEngine(CompositionTextState text, ConversionEnv env, string kana, string before, ConversionUse use, char? following = null)
    {
        var result = Engine(env, kana, before, use, following);
        IReadOnlyList<ConversionClause> parts = result ?? [.. SplitAtMarks(new ConversionClause(kana, kana))];
        var context = new AnswerContext(EngineClauses.CueBefore(env) + EnglishInComposition(text, env), env.Context().FollowingText ?? "", env.Context().PrecedingText ?? "", TypedLetterOrDigit(text),
            ContextRule: (reading, surrounding, text) => env.Sources.ContextRules?.Choose(reading, surrounding, text, t => Standalone(env, t)),
            Learned: env.LearnedConversion,
            IsListedReading: reading => env.Sources.Candidates?.Contains(reading) == true,
            Convert: (reading, text) => Convert(env, reading, text, use));
        return [.. AnswerFixes.Fix(parts, kana, before, context).Select(a => (Clause)new Clause.Japanese(a.Reading, [.. a.Candidates])
        {
            EngineAnswer = a.Engine, Zenzai = a.Zenzai, UserWord = a.UserWord,
            EngineCandidates = result is not null ? a.EngineCandidates : null,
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
    private static readonly FrozenSet<string> SuruRomajiKeepJapanese =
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
        var state = TypedText.Of(text, env);
        bool Decides(Clause c) => chosen?.Invoke(c) is null && c is Clause.Japanese && (IsPairedSymbol(c) || IsTypedSymbols(c, state.Symbols));
        if (!clauses.Any(Decides)) return [.. clauses];
        var parts = clauses.Select(c => !Decides(c) ? ClauseText.Candidate(c, chosen?.Invoke(c) ?? c.First) : ComposedText.Reading(c.Reading)).ToList();
        var shown = NotationRules.Show(ComposedText.Concat(parts), state.TypedForNotation, state.Symbols, state.OpenQuotes).Text;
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
            : NotationRules.IsTypedSymbol(p.First) && (p.Second == p.First || p.Second == NotationRules.Symbol(p.First, symbols, closing: false) || p.Second == NotationRules.Symbol(p.First, symbols, closing: true)));

    /// <summary>
    /// 変換エンジンで文節に区切って変換する。use は頼む用途。打っている間に見せる答え (env.LiveQuery) なら、その問い合わせを通す。
    /// そうでなければ env.Deadline まで待つ。
    /// </summary>
    private static List<ConversionClause>? Engine(ConversionEnv env, string kana, string? before, ConversionUse use, char? following = null)
    {
        // 読みのすぐ後ろに打った ! ? は、変換エンジンに全角で付けて渡し、答えから外す。変換エンジンは文の終わりの ？ ！ で区切りを変える
        // (ちがくない だけでは 土地学内、ちがくない？ なら 違くない？)。答えの最後が付けた記号で終わらなければ、付けずに変換し直す。
        // Mozc は付けた記号の読みを半角 (?) で返す
        if (following is '!' or '?' && (char)(following + 0xFEE0) is var mark && Engine(env, kana + mark, before, use) is [.. var init, var last] &&
            last.Reading is [.., var typed] && (typed == mark || typed == following) && last.Text.EndsWith(mark))
        {
            return last.Reading.Length == 1 ? init : [.. init, last with
            {
                Reading = last.Reading[..^1], Text = last.Text[..^1],
                Candidates = last.Candidates?.Where(c => c.EndsWith(mark)).Select(c => c[..^1]).ToList(),
            }];
        }
        var (reading, context) = EngineRequest(kana, before);
        var result = env.LiveQuery is { } live ? live.Convert(reading, context, use) : env.Conversion.Convert(reading, context, use, env.Deadline);
        if (result is null) return null;
        return (reading.Length == kana.Length ? result : WithoutHead(result, reading[..^kana.Length]) as IReadOnlyList<ConversionClause>)?.SelectMany(SplitAtMarks).ToList();
    }

    /// <summary>
    /// 読み kana を変換エンジンに頼むときの読みと前の文脈。前の文字の最後の英数字の語 (python + なら・2026 + ねん) は読みの頭に付けて、前の文脈からは除く。
    /// Mozc は前の文字列のうち最後の英数字の語しか文脈にせず、それも後ろのかなを付属語にしない (python + なら → 奈良) が、読みに入れれば付属語にする (pythonなら)。
    /// </summary>
    internal static (string Reading, string? Before) EngineRequest(string kana, string? before)
    {
        var start = before?.Length ?? 0;
        while (start > 0 && char.IsAsciiLetterOrDigit(before![start - 1])) start--;
        return (before?[start..] + kana, before?[..start]);
    }

    /// <summary>
    /// 読みの頭に付けた語 head の分を、答えの文節から除く。head の途中で終わる文節は除き、head にまたがる文節は読みと候補から head を除く
    /// (Mozc は英字を全角にするので、半角にそろえて比べる)。head で始まる候補が無い文節は、かなのまま。
    /// </summary>
    private static List<ConversionClause>? WithoutHead(IReadOnlyList<ConversionClause> clauses, string head)
    {
        var rest = head;
        var result = new List<ConversionClause>();
        foreach (var clause in clauses)
        {
            if (rest.Length == 0)
            {
                result.Add(clause);
                continue;
            }
            if (clause.Reading.Length <= rest.Length)
            {
                rest = rest[clause.Reading.Length..];
                continue;
            }
            var (prefix, reading) = (rest, clause.Reading[rest.Length..]);
            rest = "";
            bool StartsWithPrefix(string text) => text.Length > prefix.Length && NormalizeHalfWidth(text[..prefix.Length], prefix).Equals(prefix, StringComparison.OrdinalIgnoreCase);
            List<string> candidates = [.. new[] { clause.Text }.Concat(clause.Candidates ?? []).Where(StartsWithPrefix).Select(c => c[prefix.Length..]).Distinct()];
            result.Add(StartsWithPrefix(clause.Text) ? clause with { Reading = reading, Text = candidates[0], Candidates = candidates } : new ConversionClause(reading, reading));
        }
        return result.Count > 0 ? result : null;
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
    /// 同じ変換ボックスの英字の区間 (ph|しけんし の ph)。日本語の区間は区間ごとに変換するので、文脈の手がかりに足す (issue #1276)。
    /// 続いた英字の区間 (gra|ph) は 1 語のままにし、日本語の区間を空白にする (英字の手がかりは英単語の境界で当てるため)。
    /// </summary>
    internal static string EnglishInComposition(CompositionTextState text, ConversionEnv env) =>
        // A3 の 3 は次の日本語区間の先頭に入る。用紙の大きさなどを文脈の手がかりに使うため、先頭の数字は残す (#2701)。
        string.Concat(TypedText.Of(text, env).ConversionSegments().Select(s => s.IsEnglish ? s.Raw : LeadingDigits(s.Raw) + " "));

    private static string LeadingDigits(string raw)
    {
        var length = 0;
        while (length < raw.Length && char.IsAsciiDigit(raw[length])) length++;
        return raw[..length];
    }

    /// <summary>
    /// 変換ボックスの日本語の区間を変換するときの、キャレットの前の文字列: 入力欄のキャレットの前に、変換ボックスの中でその区間より前に出ている文字
    /// (英語の区間は英字のまま) を足したもの (github + にpushした の に は、github の後ろとして変換する)。
    /// </summary>
    internal static string SegmentBefore(ConversionEnv env, string inComposition) => (env.Context().PrecedingText ?? "") + inComposition;

    /// <summary>
    /// 文脈の手がかり (ContextRules) を探すキャレットの前: 近くの 20 文字だけ。手がかりは同じ話題の近くの語 (気温 → 暑い) で、
    /// 入力欄の前のほうにある語まで見ると、別の話題の語でも当たる。
    /// </summary>
    internal static string CueBefore(ConversionEnv env) => env.Context().PrecedingText is { } before ? before[^Math.Min(20, before.Length)..] : "";
}
