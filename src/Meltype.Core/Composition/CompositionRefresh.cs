// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Conversion;

namespace Meltype.Composition;

/// <summary>後から届いた変換結果の反映。ユーザーが選んだ候補・文節の区切りを維持する。</summary>
internal static class CompositionRefresh
{
    internal static bool Refresh(CompositionState state, CompositionEnv env)
    {
        env.Conversion.Accept();
        if (state.Scene is not CompositionScene.WithInput { Input: var input } scene || scene is CompositionScene.Converting open && !RefreshOpenConversion(state, open, env)) return false;
        // 文節が分かると最後の文節の予測が出せる。予測を選んでいる間は、選んでいる候補を置き換えない
        if (input.Predictions is not { Index: >= 0 }) CompositionLifecycle.UpdateInput(state, input, input with { Predictions = null });
        CompositionPresentation.UpdateView(state, env);
        return true;
    }

    /// <summary>
    /// 候補を開いた後に届いた答えを反映する。文節の区切りを動かしたあとは置き換えない。
    /// 文節の並びが変わる答えは、候補を選び直したか、別の文節へ移動したあとなら置き換えない (選んでいる文節がずれる)。
    /// 候補を選び直した文節は、選んでいる候補を変えずに、新しい候補を上に入れる。何も変わらなければ false。
    /// 英日の区切りの案を候補にした文全体の文節を選び直したあとも置き換えない。作り直すと選んだ文が新しい案に無くなることがあり、
    /// その案の文節に分けられなくなる (← → で選び直せず、文節ごとの学習もできない)。
    /// </summary>
    private static bool RefreshOpenConversion(CompositionState state, CompositionScene.Converting scene, CompositionEnv env)
    {
        var open = scene.Conversion;
        if (open.Edits.Resized || scene.Input.Reconversion is not null || open.ChosenClauses is [{ Clause: Clause.Whole, Changed: true }]) return false;
        var incoming = ConversionStart.BuildConversion(scene.Input, env.WithoutWaiting(), open.StartedBy, open.PreferJapanese, state.Direct);
        var merged = Merge(open, incoming, ConversionStart.InitialClause(env, open.Clauses));
        if (ReferenceEquals(merged, open)) return false;
        CompositionLifecycle.Convert(state, scene.Input, merged);
        return true;
    }

    /// <summary>
    /// 新しい文節に選び直した候補を引き継ぐ。採用しないときは open をそのまま返す。
    /// 入力欄の状態・表示・変換エンジンに触れず、前の変換を書き換えない。
    /// </summary>
    private static Conversion? Merge(Conversion open, Conversion? incoming, int initialClause)
    {
        var old = open.ChosenClauses;
        var freshClauses = incoming?.ChosenClauses ?? [];
        var sameClauses = freshClauses.Count == old.Count && freshClauses.Zip(old).All(p => p.First.Reading == p.Second.Reading);
        var nothingNew = sameClauses && freshClauses.Zip(old).All(p => p.First.Text == p.Second.Text && p.First.Candidates.All(p.Second.Candidates.Contains));
        if (nothingNew || !sameClauses && (open.Selected != initialClause || old.Any(c => c.Changed))) return open;
        if (incoming is null || !sameClauses) return incoming;
        var merged = incoming;
        foreach (var (fresh, previous) in freshClauses.Zip(old))
        {
            if (!previous.Changed) continue;
            // 選び直した文節が、新しい答えでは別の種類 (書き換えた文節と、書き換えなかった文節) になったら、新しい答えを当てない
            if (fresh.Clause.GetType() != previous.Clause.GetType()) return open;
            var clause = fresh.Clause with
            {
                Built = ClauseCandidates.Distinct([.. fresh.Candidates, .. previous.Candidates]),
                Translations = fresh.Translations.Union(previous.Translations),
                UtilityRankingKeys = fresh.UtilityRankingKeys.AddRange(previous.UtilityRankingKeys.Where(p => !fresh.UtilityRankingKeys.Any(f => f.Text == p.Text))),
                NotLearned = fresh.NotLearned.Union(previous.NotLearned),
            };
            merged = merged.Replace(fresh.Clause, clause).WithEdit(clause, fresh.Edit with { Choice = previous.Text, Changed = true });
        }
        return merged.WithSelected(open.Selected);
    }
}
