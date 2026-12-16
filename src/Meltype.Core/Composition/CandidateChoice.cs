// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Conversion;
using Meltype.Notation;

namespace Meltype.Composition;

/// <summary>文節の候補と一緒に出す、読み全体に一致する分野の語。</summary>
internal sealed record DomainCandidates(Clause Anchor, string Reading, IReadOnlyList<string> Words, IReadOnlyList<string> Candidates);

/// <summary>変換中の文節の候補の選択: 一覧を開く (変換エンジンの一覧を入れる)、次の候補・ページに進む、候補を選ぶ。</summary>
internal static class CandidateChoice
{
    /// <summary>候補の一覧の 1 ページの数 (変換ボックス・Linux の候補の一覧と合わせる)。数字キー 1〜9 でこのページの中から選ぶ。</summary>
    internal const int CandidatePageSize = 9;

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
        // 一覧を行き来しても、分野の語を選んでいる間だけ 1 文節にする。
        conversion = conversion.BeforeDomain ?? conversion;
        var clause = conversion.SelectedClause;
        if (clause.Domain is { } menu && menu.Words.Contains(text))
        {
            var word = new Clause.Japanese(menu.Reading, menu.Words) { Raw = TypedText.Of(input.Text, env).Raw };
            var whole = new Conversion([word], conversion.StartedBy, conversion.PreferJapanese)
            {
                BeforeDomain = conversion,
                Expansions = conversion.Expansions.SetItem(word, clause.Candidates),
            };
            // 後から届く変換結果で元の区切りに戻らないよう、手で区切りを変えたときと同じ扱いにする。
            whole = whole with { Edits = whole.Edits with { Resized = true } };
            return whole.WithEdit(word, ClauseEdit.None with { Choice = text, Changed = true });
        }
        conversion = conversion.WithEdit(clause.Clause, clause.Edit with { Choice = text, Changed = true });
        if (!EngineClauses.IsPairedSymbol(clause.Clause)) return conversion;
        var edits = conversion.Edits;
        var clauses = conversion.Clauses;
        var decided = EngineClauses.WithSymbolWidths(input.Text, env, clauses, c => edits.Of(c).Choice);
        for (var i = 0; i < clauses.Count; i++)
            if (!ReferenceEquals(decided[i], clauses[i])) conversion = conversion.Replace(clauses[i], decided[i]);
        return conversion;
    }

    /// <summary>
    /// 変換中に文節を選んだときに、変換エンジンの候補の一覧 (はし → 橋 端 箸 …) を足す (<see cref="ClauseCandidates.WithEngineCandidates"/>)。
    /// 打つたびには呼ばない (時間がかかることがあるため。ライブ変換では呼ばない)。今選んでいる候補はそのまま選んだ状態にする。
    /// </summary>
    internal static Conversion ExpandSelected(Conversion conversion, CompositionEnv env)
    {
        var clause = conversion.SelectedClause;
        if (clause.Expansion is not null) return conversion;
        var expanded = Expand(env, conversion, clause);
        if (WholeReadingCandidates(env, expanded) is { } menu) expanded = expanded with { Domain = menu };
        // 選んでいた候補が並びから消えたら (入力欄に出る文字が同じ候補をまとめた)、最初の候補を選ぶ
        return clause.Edit.Choice is { } choice && !expanded.SelectedClause.Candidates.Contains(choice)
            ? expanded.WithEdit(clause.Clause, clause.Edit with { Choice = null })
            : expanded;
    }

    /// <summary>
    /// 読み全体を強制的にまとめると「絵|描く」が駅名の「永覚」になる。最初に開く一覧にだけ別案を足し、
    /// 英語やユーザーが動かした区切りはまたがない。
    /// </summary>
    private static DomainCandidates? WholeReadingCandidates(CompositionEnv env, Conversion conversion)
    {
        var clauses = conversion.Clauses;
        if (clauses.Count < 2 || conversion.Edits.Resized || !clauses.All(c => c is Clause.Japanese) ||
            conversion.Selected != Sentences.InitialClause(env, clauses)) return null;

        var reading = string.Concat(clauses.Select(c => c.Reading));
        if (env.Services.Candidates?.LookupExactDomain(reading) is not { Count: > 0 } matches) return null;

        var selected = conversion.SelectedClause;
        var original = string.Concat(clauses.Select(c => c.First));
        var words = matches.Where(w => w != original && !selected.Candidates.Contains(w)).ToList();
        if (words.Count == 0) return null;

        // ふだんの候補の順を保ち、最初のページに少なくとも 1 語出す。
        var candidates = selected.Listed.ToList();
        candidates.InsertRange(Math.Min(CandidatePageSize - 1, candidates.Count), words);
        return new(selected.Clause, reading, words, candidates);
    }

    /// <summary>chosen の文節に、変換エンジンの一覧を入れた並びを持たせた変換 (<see cref="Conversion.Expansions"/>)。</summary>
    internal static Conversion Expand(CompositionEnv env, Conversion conversion, ChosenClause chosen)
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
        return conversion with { Expansions = conversion.Expansions.SetItem(chosen.Clause, [.. Expanded(env, chosen)]) };
    }

    /// <summary><see cref="Expand"/> の並び。足す一覧が無ければ今の並び (キーで選んだ一覧に無い形を含む) のまま。</summary>
    private static IReadOnlyList<string> Expanded(CompositionEnv env, ChosenClause chosen) =>
        // 文全体の文節は、文節が 1 つの案のその文節の一覧を足す
        chosen.Clause is Clause.Whole whole ? ConversionStart.WithSingleClauseCandidates(whole, chosen.Candidates, chosen.Expansions)
        : ClauseCandidates.WithEngineCandidates(env, chosen.Clause, chosen.Candidates);
}
