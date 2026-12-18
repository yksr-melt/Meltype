// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Dictionary;
using Meltype.Libraries.Chars;
using Meltype.Notation;
using Meltype.Rewriting;
using static Meltype.Libraries.Chars.TextChars;

namespace Meltype.Conversion;

/// <summary>文節の候補の元の一覧: 候補を足す (打ったまま・全角・英訳・古いかな・絵文字)、並べる、変換エンジンの一覧を入れる。</summary>
internal static class ClauseCandidates
{
    /// <summary>
    /// 日本語の文節の候補の後ろに、打った英字と読みから決まる候補 (ゐ・ゑ の古いかな・英訳・打ったままの英字と全角の英字・英語を含む区切り・略語に正式名を添えた形) を足し、絵文字を最後に回す。
    /// 文節を作るとき (<see cref="EngineClauses.BuildClauses"/>・<see cref="Sentences"/> の WholeClause) と、区切りを動かして読み直した文節 (Composition の ClauseResize.RestoreRaw) の両方がこれを通す。
    /// </summary>
    internal static Clause WithTypedCandidates(CompositionTextState text, ConversionEnv env, Clause clause) =>
        MoveEmojiLast(env, AddAbbreviations(AddRawCandidates(text, env, AddTranslations(env, AddOldKana(clause)))));

    /// <summary>候補の略語・正式名に、もう一方を添えた形 (NATO(北大西洋条約機構)) を候補の後ろに足す (<see cref="Abbreviations"/>)。</summary>
    private static Clause AddAbbreviations(Clause clause) => clause with { Built = [.. clause.Built, .. Abbreviations.Spelled(clause.Built)] };

    /// <summary>
    /// 英訳の候補 (複雑な → complex, complicated …) を、日本語の候補の後ろに足す。
    /// 選んだことのある英訳は前に出す: 1 回なら英訳の中の先頭、2 回以上なら 2 番目 (変換エンジンの 1 番目の候補は動かさない)。
    /// </summary>
    private static Clause AddTranslations(ConversionEnv env, Clause clause)
    {
        if (clause.IsEnglish || env.Sources.Translations is not { } dictionary) return clause;
        var words = dictionary.Lookup(clause.First, clause.Reading).Where(w => !clause.Built.Contains(w)).ToList();
        if (words.Count == 0) return clause;
        var learned = env.Sources.TranslationHistory?.Get(clause.Reading) ?? [];
        // 選んだ回数の多い順に前へ
        words = learned.Select(l => l.Word).Where(words.Contains).Concat(words.Where(w => !learned.Any(l => l.Word == w))).ToList();
        var translations = clause.Translations.Union(words);
        var built = clause.Built.ToList();
        var often = learned.FirstOrDefault(l => l.Count >= 2 && words.Contains(l.Word)).Word;
        if (often is not null)
        {
            built.Insert(Math.Min(1, built.Count), often);
            words.Remove(often);
        }
        built.AddRange(words);
        return clause with { Built = built, Translations = translations };
    }

    /// <summary>打った英字を英語寄りに区切り直して、英語と日本語が混ざる形 (midiか) になれば返す。</summary>
    private static string? EnglishSplit(ConversionEnv env, string raw)
    {
        var typed = TypedText.Fragment(raw, env);
        if (typed.Pending.Length > 0) return null;
        var segments = env.Detector.SegmentLeaningEnglish(env.LearnedLanguages, TypedMarks.Read(typed));
        if (!segments.Any(s => s.IsEnglish) || segments.All(s => s.IsEnglish)) return null;
        return string.Concat(segments.Select(s => s.IsEnglish ? s.Raw : s.Kana));
    }

    private static Clause AddRawCandidates(CompositionTextState text, ConversionEnv env, Clause clause)
    {
        var built = clause.Built.ToList();
        // 子音の略入力 (ast → 明日): 打った英字を読みとする候補 (ユーザーの candidates.txt の英字の読み) を足す (issue #62)
        if (env.Settings.ConsonantAbbreviations && clause.Raw is { Length: >= 2 } abbreviation && abbreviation.All(char.IsAsciiLetter) && env.Sources.Candidates is { } abbreviations)
        {
            foreach (var word in abbreviations.Lookup(abbreviation.ToLowerInvariant()))
            {
                if (!built.Contains(word)) built.Add(word);
            }
        }
        // 入力中の表示が半角の記号 (* が 2 個以上・---) のときは、最初の候補も同じ半角にする。
        if (text.Mode == DisplayMode.Auto && built.Count > 0 &&
            TypedText.Of(text, env).AsDisplayedHalfWidth(built[0], clause.Raw) is var shown && shown != built[0])
        {
            built.Remove(shown);
            built.Insert(0, shown);
        }
        // 全角にした記号 (＃ （ ％) は、半角に戻した候補も出す (Space を続けて押すと半角の # ( %)。
        if (built.Count > 0 && TextChars.SymbolsToHalfWidth(built[0]) is var half && half != built[0] && !built.Contains(half))
        {
            built.Add(half);
        }
        if (clause.Raw is { } raw && raw.Any(c => c is >= '!' and <= '~'))
        {
            // 英語を含む区切り (midika → 身近 の候補に midiか)
            if (raw.All(char.IsAsciiLetter) && EnglishSplit(env, raw) is { } split && !built.Contains(split)) built.Add(split);
            foreach (var candidate in new[] { raw, TextChars.ToFullWidth(raw) })
            {
                if (!built.Contains(candidate)) built.Add(candidate);
            }
        }
        return clause with { Built = built };
    }

    /// <summary>
    /// wi / we で打った うぃ / うぇ は、ゐ / ゑ (ヰ / ヱ) にした候補も出す (うぃすきー → ゐすきー、ヰスキー)。
    /// 候補の中の うぃ ウィ うぇ ウェ を置き換えた形を、打ったままの英字の候補より前に足す。
    /// </summary>
    private static Clause AddOldKana(Clause clause)
    {
        if (clause.IsEnglish || clause.Raw is not { } raw) return clause;
        var lower = raw.ToLowerInvariant();
        if (!lower.Contains("wi") && !lower.Contains("we")) return clause;
        if (!clause.Reading.Contains("うぃ") && !clause.Reading.Contains("うぇ")) return clause;
        static string Old(string text) => text.Replace("うぃ", "ゐ").Replace("うぇ", "ゑ").Replace("ウィ", "ヰ").Replace("ウェ", "ヱ");
        var added = new List<string>();
        foreach (var candidate in clause.Built.Concat([clause.Reading, KanaChars.ToKatakana(clause.Reading)]))
        {
            var old = Old(candidate);
            if (old != candidate && !clause.Built.Contains(old) && !added.Contains(old)) added.Add(old);
        }
        return clause with { Built = [.. clause.Built, .. added] };
    }

    internal static Clause Prefer(Clause clause, string text) => clause with { Built = [text, .. clause.Built.Where(c => c != text)] };

    /// <summary>
    /// 日本語の文節に候補を足す (Space で変換を始めたとき。ライブ変換の表示は最初の候補だけを使うので足さない)。
    /// 候補は <see cref="JapaneseCandidates"/> の順で、文節を作るときに選び直した候補 (文脈の手がかり・学習など) は先頭のまま。
    /// </summary>
    internal static Clause AddCandidates(ConversionEnv env, Clause clause)
    {
        if (clause.Engine is not { } engine) return clause;
        var chosen = clause.Built;
        return clause with { Built = [.. chosen, .. JapaneseCandidates(env, clause.Reading, engine, null, ConversionUse.Standalone).Where(c => !chosen.Contains(c))] };
    }

    /// <summary>
    /// 文節の候補: 文の中での変換結果 → その文節だけでの変換結果 → 補助辞書の語 (<see cref="Dictionary.CandidateDictionary"/>)
    /// → ひらがな → 全角カタカナ → 半角カタカナ → 絵文字・顔文字 (逆順)。
    /// 絵文字・顔文字は最後に逆順で並べるので、変換してすぐ ↑ を押すと、いちばんよく使う絵文字 (えがお → 😊) になる (issue #133)。
    /// </summary>
    /// <param name="before">文の中での変換結果 (inContext) が無いときに、その読みだけの変換に渡す文脈 (<see cref="EngineClauses.SegmentBefore"/>)。inContext があれば null。</param>
    internal static List<string> JapaneseCandidates(ConversionEnv env, string reading, string? inContext, string? before, ConversionUse use)
    {
        // 文の中での変換結果が無いとき (文節の区切りを変えた・英語の文節をローマ字として読んだ) は、その読みだけの変換が最初の候補になるので、文と同じ用途 (use) で頼む
        var standalone = inContext is null ? EngineClauses.Convert(env, reading, before, use) : EngineClauses.Standalone(env, reading);
        return CandidateList(env, reading, inContext, standalone);
    }

    /// <summary>
    /// 日本語の文節の候補の並び。inContext は文の中での変換結果、standalone はその読みだけの変換 (どちらも無ければ null)。
    /// ここでは変換エンジンに頼まない (入力中の候補も、この並びに変換エンジンの候補を足して作る: Composition の TypingCandidates.BuildTypingConversion)。
    /// </summary>
    internal static List<string> CandidateList(ConversionEnv env, string reading, string? inContext, string? standalone)
    {
        var katakana = KanaChars.ToKatakana(reading);
        // ユーザー辞書に登録した単語は、文の中での変換結果の次に出す (文節の区切りを変えて読みが一致したときなど)。
        return DistinctShown(env, reading, english: false, [inContext, .. env.Sources.UserDictionary?.Lookup(reading) ?? [], standalone, .. env.Sources.Candidates?.LookupWords(reading) ?? [],
            reading, katakana, KanaChars.ToHalfWidthKatakana(katakana), .. EmojiBlock(env, reading)]);
    }

    /// <summary>
    /// 入力欄に出る文字 (<see cref="NotationRules.Write"/>) が同じ候補は、最初の 1 つだけ残す。「，．」の設定では、打った 、 の候補と、変換エンジンが返す ， の候補が同じ ， になる。
    /// 変換エンジンの候補が入る所 (この関数を呼ぶ所) だけで重複を消す。
    /// </summary>
    private static List<string> DistinctShown(ConversionEnv env, string reading, bool english, IEnumerable<string?> candidates)
    {
        var shown = new HashSet<string>(StringComparer.Ordinal);
        return [.. candidates.OfType<string>().Where(c => c.Length > 0 && shown.Add(NotationRules.Write(english ? ComposedText.English(c) : ComposedText.Converted(reading, c), env.Settings.Punctuation)))];
    }

    /// <summary>絵文字・顔文字の候補を、最後に並べる順 (逆順: いちばんよく使うものが最後) で。</summary>
    private static IEnumerable<string> EmojiBlock(ConversionEnv env, string reading) =>
        (env.Sources.Candidates?.LookupEmoji(reading) ?? []).Reverse();

    /// <summary>
    /// 絵文字・顔文字の候補を候補の一覧の最後に移す (英訳・打ったままの英字を足した後に呼ぶ)。
    /// 変換エンジンが最初の候補に絵文字を返したときなど、今選んでいる候補は動かさない。
    /// </summary>
    private static Clause MoveEmojiLast(ConversionEnv env, Clause clause)
    {
        var block = EmojiBlock(env, clause.Reading).Where(e => clause.Built.Skip(1).Contains(e)).ToList();
        if (block.Count == 0) return clause;
        return clause with { Built = [.. clause.Built.Where(c => !block.Contains(c)), .. block] };
    }

    /// <summary>英語の文節の候補: 書き換えた形 (iPhone など自動で大文字小文字を直す固有名詞) → 打ったまま → 固有名詞の正しい形 → 先頭だけ大文字 → すべて大文字 → 全角。</summary>
    internal static List<string> EnglishCandidates(ConversionEnv env, Rewritten word)
    {
        var raw = word.Original[0].Text;
        var canonical = env.Detector.ProperNouns.Canonical(raw.ToLowerInvariant());
        var capitalized = raw.Length > 0 ? char.ToUpperInvariant(raw[0]) + raw[1..] : raw;
        return Distinct([.. word.Candidates, canonical, capitalized, raw.ToUpperInvariant(), TextChars.ToFullWidth(raw)]);
    }

    /// <summary>
    /// 文節を表示の形 mode (F6〜F10) にした文字。英語の文節は、打った英字 (Reading) を英数に、ローマ字として読んだかな (Kana) をかなにする。
    /// 打った英字や読みが分からない文節 (かな入力、1 音の途中で区切れた文節) は null。
    /// </summary>
    public static string? Form(Clause clause, DisplayMode mode)
    {
        var source = mode.IsKana() ? clause.IsEnglish ? clause.Kana : clause.Reading : clause.IsEnglish ? clause.Reading : clause.Raw;
        return source is null ? null : TextComposer.Form(mode, source);
    }

    /// <summary>
    /// 候補 candidate の幅の注記: candidate と幅だけが違う候補があるとき (# と ＃、、 と ､、「選択」 と ｢選択｣ は見分けにくい)。
    /// </summary>
    public static CandidateNote WidthNote(IReadOnlyList<string> candidates, string candidate) =>
        candidates.Select(other => WidthAgainst(candidate, other)).FirstOrDefault(note => note != CandidateNote.None);

    /// <summary>
    /// candidate と other が同じ位置の字の幅だけで違うとき、candidate の幅 (全角・半角)。
    /// 全角の字と半角の字の両方で違う・幅でない違いがある・同じ字なら None。
    /// </summary>
    private static CandidateNote WidthAgainst(string candidate, string other)
    {
        if (candidate.Length != other.Length) return CandidateNote.None;
        var (full, half) = (false, false);
        for (var i = 0; i < candidate.Length; i++)
        {
            if (candidate[i] == other[i]) continue;
            if (HalfWidth(candidate[i]) == other[i]) full = true;
            else if (HalfWidth(other[i]) == candidate[i]) half = true;
            else return CandidateNote.None;
        }
        return full == half ? CandidateNote.None : full ? CandidateNote.FullWidth : CandidateNote.HalfWidth;
    }

    /// <summary>
    /// 幅だけを半角にした字 (＃ → #)。句読点・中黒・カギ括弧 (。、・「」) は半角カタカナの形 (｡､･｢｣) にする。
    /// かなの候補には半角カタカナの候補が必ずあるので、かな (ア → ｱ) は半角にしない (注記がすべての候補に付く)。
    /// </summary>
    private static char HalfWidth(char c) =>
        "。、・「」".IndexOf(c) is >= 0 and var i ? "｡､･｢｣"[i] : TextChars.ToHalfWidth(c.ToString())[0];

    /// <summary>英語と判定した語を、ローマ字として読んだかな (go → ご)。読み切れなければ null。</summary>
    internal static string? RomajiReading(ConversionEnv env, string raw)
    {
        // 大文字だけで打った語 (TEN) は、最後の n を ん と読む (TEN → てん: issue #833)。小文字の英文の中の語 (pen) は日本語にしない
        return env.Detector.Romaji.AnalyzeFragment(raw.ToLowerInvariant(), final: raw.All(char.IsAsciiLetterUpper)) is { IsValid: true, Partial: "", Kana: { Length: > 0 } kana } ? kana : null;
    }

    /// <summary>日本語の候補 (かな・漢字) か。英語の文節で選ばれたら、その語を日本語として覚える。</summary>
    internal static List<string> Distinct(params string?[] candidates)
    {
        var list = new List<string>();
        foreach (var candidate in candidates)
        {
            if (!string.IsNullOrEmpty(candidate) && !list.Contains(candidate)) list.Add(candidate);
        }
        return list;
    }

    /// <summary>
    /// 候補の一覧で、ユーザー辞書・補助辞書 (<see cref="Dictionary.CandidateDictionary"/>) の語のうち、読み (かな) の候補より前にある最後のものの位置。
    /// 無ければ 0 (最初の候補)。読みより後ろに回した辞書の語 (記号の 、 など) は数えない。
    /// </summary>
    private static int DictionaryWordsEnd(ConversionEnv env, IReadOnlyList<string> candidates, string reading)
    {
        var kana = IndexOf(candidates, reading);
        var limit = kana < 0 ? candidates.Count : kana;
        var words = (env.Sources.UserDictionary?.Lookup(reading) ?? []).Concat(env.Sources.Candidates?.LookupWords(reading) ?? []);
        return Math.Max(0, words.Select(word => IndexOf(candidates, word)).Where(index => index < limit).DefaultIfEmpty(-1).Max());
    }

    /// <summary>
    /// 文節 clause の候補の一覧 candidates に、変換エンジンの候補の一覧 (はし → 橋 端 箸 …) を入れた並び。
    /// 変換エンジンの一覧は、文節が変換エンジンの答えと一緒に持っている一覧 (<see cref="Clause.Japanese.EngineCandidates"/>)。
    /// 持っていなければ (区切りを変えた文節・英語の文節) 読みだけで変換した答えから作る (<see cref="AnswerCandidates"/>)。
    /// 日本語の文節は、最初の候補とユーザー辞書・同梱の辞書の語の後ろに足す (DictionaryWordsEnd)。
    /// 英語の文節は、ローマ字として読んだかなで一覧を引き、かなの候補 (go → ご) の後ろに足す。
    /// 足す一覧が無ければ candidates のまま。
    /// </summary>
    internal static IReadOnlyList<string> WithEngineCandidates(ConversionEnv env, Clause clause, IReadOnlyList<string> candidates)
    {
        var reading = clause.IsEnglish ? RomajiReading(env, clause.Reading) : clause.Reading;
        if (reading is null) return candidates;
        // 変換エンジンの候補は、日本語の文節では、最初の候補とユーザー辞書・同梱の辞書の語の後ろに入れる。
        // 最初の候補のすぐ後ろに入れると、変換エンジンが知っている読みでは、辞書の語が候補の一覧の後ろに押しやられる (saiki → PSYQUI が 58 件中 51 番目: issue #1681)
        var anchor = clause.IsEnglish ? IndexOf(candidates, reading) : Math.Max(DictionaryWordsEnd(env, candidates, reading), clause.Leading - 1);
        if (anchor < 0) return candidates;
        var engine = clause is Clause.Japanese { EngineCandidates: { } own } ? own : AnswerCandidates(env.Conversion.Convert(reading, null, ConversionUse.Standalone, env.Deadline));
        var merged = DistinctShown(env, clause.Reading, clause.IsEnglish, [.. candidates.Take(anchor + 1), .. engine.Select(c => NormalizeHalfWidth(c, reading)), .. candidates.Skip(anchor + 1)]);
        // 変換エンジンの一覧で初めて出た略語・正式名 (なとー → NATO) にも、もう一方を添えた形を足す。最後に並べた絵文字の前に入れる (↑ でいちばんよく使う絵文字になるように)。
        // 英語の文節には足さない。英語の文節で日本語を含む候補を選ぶと、その語を日本語として覚えるので (英語の文節の候補は文節を作るときに足し、学習しないようにしている: EngineClauses.BuildClauses)
        if (clause.IsEnglish) return merged;
        var emoji = EmojiBlock(env, clause.Reading).ToHashSet(StringComparer.Ordinal);
        var tail = merged.Count - merged.AsEnumerable().Reverse().TakeWhile(emoji.Contains).Count();
        return [.. merged.Take(tail), .. Abbreviations.Spelled(merged), .. merged.Skip(tail)];
    }

    /// <summary>
    /// 1 つの読みの変換の答え answer を 1 つの文節の候補にした一覧。変換エンジンが 2 つ以上の文節に分けて答えたら、前の文節は最初の候補のまま、
    /// 最後の文節の候補を並べる (をとる → を + 取る・撮る)。
    /// </summary>
    internal static IReadOnlyList<string> AnswerCandidates(IReadOnlyList<Engines.ConversionClause>? answer) =>
        answer is [.., { Candidates: { } last }] ? [.. last.Select(c => string.Concat(answer.SkipLast(1).Select(s => s.Text)) + c)] : [];

    private static int IndexOf(IReadOnlyList<string> candidates, string text)
    {
        for (var i = 0; i < candidates.Count; i++)
        {
            if (candidates[i] == text) return i;
        }
        return -1;
    }
}
