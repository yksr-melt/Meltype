// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Dictionary;
using Meltype.Notation;

namespace Meltype.Composition;

/// <summary>変換中の表示: 文節・候補の一覧・候補の注記と意味。</summary>
internal static class ConvertingPresentation
{
    /// <summary>選んでいる候補の意味: 日本語の意味 (ウィクショナリー)、無ければ英訳 (JMdict)。</summary>
    private static string? CandidateMeaning(CompositionEnv env, ChosenClause clause) =>
        env.Services.Meanings?.Lookup(clause.Text, clause.IsEnglish ? null : clause.Reading) ?? env.Services.Translations?.Meaning(clause.Text);

    /// <summary>
    /// 候補の右に小さく出す注記: Zenzai の答え、英訳 (complex)、半角 / 全角 (同じ記号・英数字の半角と全角が両方候補にあるとき。# と ＃ は見分けにくい)。
    /// 注記が 1 つも無ければ null。
    /// </summary>
    private static List<CandidateNote>? CandidateNotes(ChosenClause clause)
    {
        // ユーティリティ変換が決めた注記 (括弧の幅。ASCII の幅変換では「」と｢｣の対応を判定できない)
        if (clause.Notes is { } fixedNotes) return [.. fixedNotes];
        var notes = clause.Candidates.Select(c =>
        {
            if (c == clause.ZenzaiText) return CandidateNote.Zenzai;
            if (clause.Translations.Contains(c)) return CandidateNote.Translation;
            var half = ToHalfWidth(c);
            if (half != c && clause.Candidates.Contains(half)) return CandidateNote.FullWidth;
            var full = CompositionText.ToFullWidth(c);
            if (full != c && clause.Candidates.Contains(full)) return CandidateNote.HalfWidth;
            return CandidateNote.None;
        }).ToList();
        return notes.Any(n => n != CandidateNote.None) ? notes : null;
    }

    /// <summary>全角の英数字・記号 (！〜～) と全角の空白を半角にする。</summary>
    private static string ToHalfWidth(string text) =>
        new(text.Select(c => c is >= '！' and <= '～' ? (char)(c - 0xFEE0) : c == '　' ? ' ' : c).ToArray());

    /// <summary>選んでいる文節は、最初から候補の一覧をすべて出す (Space を 1 回押しただけでは一部しか出ず、選び間違えやすかった)。</summary>
    internal static CompositionScene.Converting ExpandSelected(CompositionState state, CompositionScene.Converting scene, CompositionEnv env) =>
        ClauseCandidates.ExpandSelected(scene.Conversion, env) is var expanded && !ReferenceEquals(expanded, scene.Conversion)
            ? CompositionLifecycle.Update(state, scene, expanded)
            : scene;

    internal static ComposedView ConvertingView(CompositionScene.Converting scene, CompositionEnv env)
    {
        var (input, conversion) = (scene.Input, scene.Conversion);
        var selected = conversion.SelectedClause;
        // 出している文節に Zenzai の答えがあれば、説明の頭に「Zenzai」と出す (学習・選び直しで変わった文節は数えない。issue #1152)
        var zenzai = conversion.ChosenClauses.Any(c => c.ZenzaiText is { } z && c.Text == z);
        var contextHint = ViewParts.JoinHints(env.Settings.KeigoMode ? "リアルタイム敬語変換 ON" : null, zenzai ? "Zenzai" : null);
        var clauses = conversion.ChosenClauses.Select(c => ClauseText.Composed([c])).ToList();
        return new ComposedView(
            ComposedText.Concat(clauses),
            [.. selected.Candidates.Select(c => ClauseText.Candidate(selected.Clause, c))],
            selected.Index,
            true,
            ViewParts.PrependContextHint(contextHint, "←→ 文節　Space/↓ 候補　1〜9 選択　Shift+←→ 区切り　Enter 確定　Esc 戻る"),
            clauses,
            conversion.Selected,
            CandidateNotes(selected),
            CandidateMeaning(env, selected),
            ViewParts.Suggestion(CompositionSpelling.MisspellingSuggestion(input, env)),
            Typed: ViewParts.TypedKeys(input, conversion, env),
            Committed: ComposedText.Concat(clauses), ContextHint: contextHint, Colors: selected.Colors);
    }
}
