// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Conversion;
using Meltype.Notation;

namespace Meltype.Composition;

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
        var clause = conversion.SelectedClause;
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
        // 選んでいた候補が並びから消えたら (入力欄に出る文字が同じ候補をまとめた)、最初の候補を選ぶ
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
    private static IReadOnlyList<string> Expanded(CompositionEnv env, ChosenClause chosen, IReadOnlyList<string>? engineCandidates) =>
        // 文全体の文節は、文節が 1 つの案のその文節の一覧を足す
        chosen.Clause is Clause.Whole whole ? ConversionStart.WithSingleClauseCandidates(whole, chosen.Candidates, chosen.Expansions)
        : ClauseCandidates.WithEngineCandidates(env, chosen.Clause, chosen.Candidates, engineCandidates);
}
