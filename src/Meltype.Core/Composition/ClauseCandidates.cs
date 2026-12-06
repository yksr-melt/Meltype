// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Immutable;
using Meltype.Engine;
using Meltype.Notation;
using Meltype.Rewriting;
using static Meltype.Libraries.Chars.TextChars;

namespace Meltype.Composition;

/// <summary>文節の候補の一覧: 候補を足す (打ったまま・全角・英訳・古いかな・絵文字)、並べる、一覧を開く、候補を選ぶ。</summary>
internal static class ClauseCandidates
{
    /// <summary>候補の一覧の 1 ページの数 (変換ボックス・Linux の候補の一覧と合わせる)。数字キー 1〜9 でこのページの中から選ぶ。</summary>
    internal const int CandidatePageSize = 9;

    /// <summary>
    /// 日本語の文節の候補の後ろに、打った英字と読みから決まる候補 (ゐ・ゑ の古いかな・英訳・打ったままの英字と全角の英字・英語を含む区切り) を足し、絵文字を最後に回す。
    /// 文節を作るとき (<see cref="EngineClauses.BuildClauses"/>・<see cref="ConversionStart.WholeClause"/>) と、区切りを動かして読み直した文節 (<see cref="ClauseResize.RestoreRaw"/>) の両方がこれを通す。
    /// </summary>
    internal static Clause WithTypedCandidates(CompositionInput input, CompositionEnv env, Clause clause) =>
        MoveEmojiLast(env, AddRawCandidates(input, env, AddTranslations(env, AddOldKana(clause))));

    /// <summary>
    /// 英訳の候補 (複雑な → complex, complicated …) を、日本語の候補の後ろに足す。
    /// 選んだことのある英訳は前に出す: 1 回なら英訳の中の先頭、2 回以上なら 2 番目 (変換エンジンの 1 番目の候補は動かさない)。
    /// </summary>
    private static Clause AddTranslations(CompositionEnv env, Clause clause)
    {
        if (clause.IsEnglish || env.Services.Translations is not { } dictionary) return clause;
        var words = dictionary.Lookup(clause.First, clause.Reading).Where(w => !clause.Built.Contains(w)).ToList();
        if (words.Count == 0) return clause;
        var learned = env.Services.TranslationHistory?.Get(clause.Reading) ?? [];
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
    private static string? EnglishSplit(CompositionEnv env, string raw)
    {
        var typedEnv = CompositionText.FragmentEnv(env);
        var typed = CompositionText.Typed(CompositionText.OfLetters(raw), typedEnv);
        if (CompositionText.Pending(typed).Length > 0) return null;
        var segments = env.Detector.SegmentLeaningEnglish(CompositionText.LearnedLanguages(env), TypedMarks.Read(typed, typedEnv), env.Settings.JapanesePunctuationAfterEnglish);
        if (!segments.Any(s => s.IsEnglish) || segments.All(s => s.IsEnglish)) return null;
        return string.Concat(segments.Select(s => s.IsEnglish ? s.Raw : s.Kana));
    }

    private static Clause AddRawCandidates(CompositionInput input, CompositionEnv env, Clause clause)
    {
        var built = clause.Built.ToList();
        // 子音の略入力 (ast → 明日): 打った英字を読みとする候補 (candidates.txt の英字の読み) を足す (issue #62)
        if (env.Settings.ConsonantAbbreviations && clause.Raw is { Length: >= 2 } abbreviation && abbreviation.All(char.IsAsciiLetter) && env.Services.Candidates is { } abbreviations)
        {
            foreach (var word in abbreviations.Lookup(abbreviation.ToLowerInvariant()))
            {
                if (!built.Contains(word)) built.Add(word);
            }
        }
        // 入力中の表示が半角の記号 (* が 2 個以上・---) のときは、最初の候補も同じ半角にする。
        if (input.Text.Mode == DisplayMode.Auto && built.Count > 0 &&
            CompositionText.AsDisplayedHalfWidth(CompositionText.Read(input.Text, env), built[0], clause.Raw) is var shown && shown != built[0])
        {
            built.Remove(shown);
            built.Insert(0, shown);
        }
        // 全角にした記号 (＃ （ ％) は、半角に戻した候補も出す (Space を続けて押すと半角の # ( %)。
        if (built.Count > 0 && CompositionText.SymbolsToHalfWidth(built[0]) is var half && half != built[0] && !built.Contains(half))
        {
            built.Add(half);
        }
        if (clause.Raw is { } raw && raw.Any(c => c is >= '!' and <= '~'))
        {
            // 英語を含む区切り (midika → 身近 の候補に midiか)
            if (raw.All(char.IsAsciiLetter) && EnglishSplit(env, raw) is { } split && !built.Contains(split)) built.Add(split);
            foreach (var candidate in new[] { raw, CompositionText.ToFullWidth(raw) })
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
        foreach (var candidate in clause.Built.Concat([clause.Reading, CompositionText.ToKatakana(clause.Reading)]))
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
    internal static Clause AddCandidates(CompositionEnv env, Clause clause)
    {
        if (clause.Engine is not { } engine) return clause;
        var chosen = clause.Built;
        return clause with { Built = [.. chosen, .. JapaneseCandidates(env, clause.Reading, engine, null, ZenzaiUse.MozcOnly).Where(c => !chosen.Contains(c))] };
    }

    /// <summary>
    /// 文節の候補: 文の中での変換結果 → その文節だけでの変換結果 → 補助辞書の同音異義語 → ひらがな → 全角カタカナ → 半角カタカナ
    /// → 分野の辞書の語 → 絵文字・顔文字 (逆順)。
    /// 分野の辞書の語 (病名・駅名など) は、使わない人には要らない候補なので、ふだんの候補 (変換エンジンの候補・ひらがな・カタカナ) を
    /// 1 つも後ろに押さないよう、その後ろに並べる。こうすれば誰にとっても困らないので、分野ごとに外す設定は作らない (#1650)。
    /// 絵文字・顔文字は最後に逆順で並べるので、変換してすぐ ↑ を押すと、いちばんよく使う絵文字 (えがお → 😊) になる (issue #133)。
    /// </summary>
    /// <param name="before">文の中での変換結果 (inContext) が無いときに、その読みだけの変換に渡す文脈 (<see cref="EngineClauses.SegmentBefore"/>)。inContext があれば null。</param>
    internal static List<string> JapaneseCandidates(CompositionEnv env, string reading, string? inContext, string? before, ZenzaiUse zenzai)
    {
        // 文の中での変換結果が無いとき (文節の区切りを変えた・英語の文節をローマ字として読んだ) は、その読みだけの変換が最初の候補になるので、Zenzai も使う (Convert)
        var standalone = inContext is null ? EngineClauses.Convert(env, reading, before, zenzai) : EngineClauses.Standalone(env, reading);
        return CandidateList(env, reading, inContext, standalone);
    }

    /// <summary>
    /// 日本語の文節の候補の並び。inContext は文の中での変換結果、standalone はその読みだけの変換 (どちらも無ければ null)。
    /// ここでは変換エンジンに頼まない (入力中の候補も、この並びに変換エンジンの候補を足して作る: <see cref="TypingCandidates.BuildTypingConversion"/>)。
    /// </summary>
    internal static List<string> CandidateList(CompositionEnv env, string reading, string? inContext, string? standalone)
    {
        var katakana = CompositionText.ToKatakana(reading);
        // ユーザー辞書に登録した単語は、文の中での変換結果の次に出す (文節の区切りを変えて読みが一致したときなど)。
        return DistinctShown(env, reading, english: false, [inContext, .. env.Services.UserDictionary?.Lookup(reading) ?? [], standalone, .. env.Services.Candidates?.LookupWords(reading) ?? [],
            reading, katakana, CompositionText.ToHalfWidthKatakana(katakana), .. env.Services.Candidates?.LookupDomain(reading) ?? [], .. EmojiBlock(env, reading)]);
    }

    /// <summary>
    /// 入力欄に出る文字 (<see cref="NotationRules.Write"/>) が同じ候補は、最初の 1 つだけ残す。「，．」の設定では、打った 、 の候補と、変換エンジンが返す ， の候補が同じ ， になる。
    /// 変換エンジンの候補が入る所 (この関数を呼ぶ所) だけで重複を消す。
    /// </summary>
    private static List<string> DistinctShown(CompositionEnv env, string reading, bool english, IEnumerable<string?> candidates)
    {
        var shown = new HashSet<string>(StringComparer.Ordinal);
        return [.. candidates.OfType<string>().Where(c => c.Length > 0 && shown.Add(NotationRules.Write(english ? ComposedText.English(c) : ComposedText.Converted(reading, c), env.Settings.Punctuation)))];
    }

    /// <summary>絵文字・顔文字の候補を、最後に並べる順 (逆順: いちばんよく使うものが最後) で。</summary>
    private static IEnumerable<string> EmojiBlock(CompositionEnv env, string reading) =>
        (env.Services.Candidates?.LookupEmoji(reading) ?? []).Reverse();

    /// <summary>
    /// 絵文字・顔文字の候補を候補の一覧の最後に移す (英訳・打ったままの英字を足した後に呼ぶ)。
    /// 変換エンジンが最初の候補に絵文字を返したときなど、今選んでいる候補は動かさない。
    /// </summary>
    private static Clause MoveEmojiLast(CompositionEnv env, Clause clause)
    {
        var block = EmojiBlock(env, clause.Reading).Where(e => clause.Built.Skip(1).Contains(e)).ToList();
        if (block.Count == 0) return clause;
        return clause with { Built = [.. clause.Built.Where(c => !block.Contains(c)), .. block] };
    }

    /// <summary>英語の文節の候補: 書き換えた形 (iPhone など自動で大文字小文字を直す固有名詞) → 打ったまま → 固有名詞の正しい形 → 先頭だけ大文字 → すべて大文字 → 全角。</summary>
    internal static List<string> EnglishCandidates(CompositionEnv env, Rewritten word)
    {
        var raw = word.Original[0].Text;
        var canonical = env.Detector.ProperNouns.Canonical(raw.ToLowerInvariant());
        var capitalized = raw.Length > 0 ? char.ToUpperInvariant(raw[0]) + raw[1..] : raw;
        return Distinct([.. word.Candidates, canonical, capitalized, raw.ToUpperInvariant(), CompositionText.ToFullWidth(raw)]);
    }

    /// <summary>英語と判定した語を、ローマ字として読んだかな (go → ご)。読み切れなければ null。</summary>
    internal static string? RomajiReading(CompositionEnv env, string raw)
    {
        // 大文字だけで打った語 (TEN) は、最後の n を ん と読む (TEN → てん: issue #833)。小文字の英文の中の語 (pen) は日本語にしない
        var finalN = raw.All(char.IsAsciiLetterUpper);
        if (env.Detector.Romaji.AnalyzeFragment(raw.ToLowerInvariant()) is not { IsValid: true } analysis || analysis.Partial != "" && !(finalN && analysis.Partial == "n") ||
            analysis.Kana.Length == 0 && analysis.Partial.Length == 0) return null;
        return analysis.Kana + (analysis.Partial == "n" ? "ん" : "");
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

    /// <summary>候補の一覧の次 (前) のページの最初の候補を選ぶ。最後のページの次は最初のページに戻る。</summary>
    internal static Conversion NextCandidatePage(CompositionInput input, Conversion conversion, CompositionEnv env, int step)
    {
        if (!conversion.SelectedClause.IsEnglish) conversion = ExpandSelected(conversion, env);
        var clause = conversion.SelectedClause;
        var candidates = clause.Candidates;
        var pages = (candidates.Count + CandidatePageSize - 1) / CandidatePageSize;
        if (pages <= 1) return conversion;
        var page = (Math.Max(0, clause.Index) / CandidatePageSize + step + pages) % pages;
        return Choose(input, conversion, env, candidates[page * CandidatePageSize]);
    }

    internal static Conversion NextCandidate(CompositionInput input, Conversion conversion, CompositionEnv env, int step)
    {
        conversion = ExpandSelected(conversion, env);
        var clause = conversion.SelectedClause;
        var candidates = clause.Candidates;
        return Choose(input, conversion, env, candidates[(clause.Index + step + candidates.Count) % candidates.Count]);
    }

    /// <summary>
    /// 選んでいる文節で text を選び直す (確定したら学習する)。打った対になる記号の文節なら、選び直していない対の相手を同じ形にする
    /// (" を半角にしたら閉じの ” も "、″ のような組の決まらない形なら相手は初めの形: <see cref="NotationRules.Show"/>)。
    /// </summary>
    internal static Conversion Choose(CompositionInput input, Conversion conversion, CompositionEnv env, string text)
    {
        var clause = conversion.SelectedClause;
        conversion = conversion.WithEdit(clause.Clause, clause.Edit with { Choice = text, Changed = true });
        if (!EngineClauses.IsPairedSymbol(clause.Clause)) return conversion;
        var edits = conversion.Edits;
        var clauses = conversion.Clauses;
        var decided = EngineClauses.WithSymbolWidths(input, env, clauses, c => edits.Of(c).Choice);
        for (var i = 0; i < clauses.Count; i++)
            if (!ReferenceEquals(decided[i], clauses[i])) conversion = conversion.Replace(clauses[i], decided[i]);
        return conversion;
    }

    /// <summary>
    /// 候補の一覧で、ユーザー辞書・同梱の辞書 (candidates.txt・brands.txt) の語のうち、読み (かな) の候補より前にある最後のものの位置。
    /// 無ければ 0 (最初の候補)。読みより後ろに回した辞書の語 (記号の 、 など) は数えない。
    /// </summary>
    private static int DictionaryWordsEnd(CompositionEnv env, IReadOnlyList<string> candidates, string reading)
    {
        var kana = IndexOf(candidates, reading);
        var limit = kana < 0 ? candidates.Count : kana;
        var words = (env.Services.UserDictionary?.Lookup(reading) ?? []).Concat(env.Services.Candidates?.LookupWords(reading) ?? []);
        return Math.Max(0, words.Select(word => IndexOf(candidates, word)).Where(index => index < limit).DefaultIfEmpty(-1).Max());
    }

    /// <summary>
    /// 変換中に文節を選んだときに、変換エンジンの候補の一覧 (はし → 橋 端 箸 …) を足す。
    /// 日本語の文節は、最初の候補とユーザー辞書・同梱の辞書の語の後ろに足す (DictionaryWordsEnd)。
    /// 英語の文節は、ローマ字として読んだかなで一覧を引き、かなの候補 (go → ご) の後ろに足す。
    /// 打つたびには呼ばない (時間がかかることがあるため。ライブ変換では呼ばない)。今選んでいる候補はそのまま選んだ状態にする。
    /// </summary>
    internal static Conversion ExpandSelected(Conversion conversion, CompositionEnv env)
    {
        var clause = conversion.SelectedClause;
        if (clause.Expansion is not null) return conversion;
        var expanded = Expand(env, conversion, clause);
        // 選んでいた候補が並びから消えたら (入力欄に出る文字が同じ候補をまとめた: DistinctShown)、最初の候補を選ぶ
        return clause.Edit.Choice is { } choice && !expanded.SelectedClause.Candidates.Contains(choice)
            ? expanded.WithEdit(clause.Clause, clause.Edit with { Choice = null })
            : expanded;
    }

    /// <summary>chosen の文節に、変換エンジンの一覧を入れた並びを持たせた変換 (<see cref="Conversion.Expansions"/>)。</summary>
    internal static Conversion Expand(CompositionEnv env, Conversion conversion, ChosenClause chosen, IReadOnlyList<string>? engineCandidates = null)
    {
        // 1 つのまとまりの文節 (ユーティリティ変換の Replace・書き換えた文節) は候補を足さないので、変換エンジンの一覧も頼まない (候補の一覧は Built のまま)
        if (chosen.Clause.IsUnit) return conversion;
        // 文全体の文節は、文節が 1 つの案のその文節の一覧を先に開いて、その候補を足す
        if (chosen.Clause is Clause.Whole { Alternatives: var alternatives })
        {
            foreach (var only in alternatives.Values.Where(c => c.Count == 1).Select(c => c[0]).Where(c => !conversion.Expansions.ContainsKey(c)))
                conversion = Expand(env, conversion, new ChosenClause(only, ClauseEdit.None, conversion.Expansions));
            chosen = chosen with { Expansions = conversion.Expansions };
        }
        return conversion with { Expansions = conversion.Expansions.SetItem(chosen.Clause, [.. Expanded(env, chosen, engineCandidates)]) };
    }

    /// <summary><see cref="Expand"/> の並び。足す一覧が無ければ今の並び (キーで選んだ一覧に無い形を含む) のまま。</summary>
    private static IReadOnlyList<string> Expanded(CompositionEnv env, ChosenClause chosen, IReadOnlyList<string>? engineCandidates)
    {
        var clause = chosen.Clause;
        var candidates = chosen.Candidates;
        // 文全体の文節は、文節が 1 つの案のその文節の一覧を足す
        if (clause is Clause.Whole whole) return ConversionStart.WithSingleClauseCandidates(whole, candidates, chosen.Expansions);
        var more = env.Services.MoreCandidates;
        if (engineCandidates is null && more is null) return candidates;
        var reading = clause.IsEnglish ? RomajiReading(env, clause.Reading) : clause.Reading;
        if (reading is null) return candidates;
        // 変換エンジンの候補は、日本語の文節では、最初の候補とユーザー辞書・同梱の辞書の語の後ろに入れる。
        // 最初の候補のすぐ後ろに入れると、変換エンジンが知っている読みでは、辞書の語が候補の一覧の後ろに押しやられる (saiki → PSYQUI が 58 件中 51 番目: issue #1681)
        var anchor = clause.IsEnglish ? IndexOf(candidates, reading) : Math.Max(DictionaryWordsEnd(env, candidates, reading), clause.Leading - 1);
        if (anchor < 0) return candidates;
        var engine = engineCandidates ?? more!(reading, env.Deadline);
        return DistinctShown(env, clause.Reading, clause.IsEnglish, [.. candidates.Take(anchor + 1), .. engine.Select(c => NormalizeHalfWidth(c, reading)), .. candidates.Skip(anchor + 1)]);
    }

    private static int IndexOf(IReadOnlyList<string> candidates, string text)
    {
        for (var i = 0; i < candidates.Count; i++)
        {
            if (candidates[i] == text) return i;
        }
        return -1;
    }
}
