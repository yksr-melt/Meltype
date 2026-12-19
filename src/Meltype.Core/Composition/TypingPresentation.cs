// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Conversion;
using Meltype.Notation;

namespace Meltype.Composition;

/// <summary>打っている間の変換ボックスの表示 (予測の候補・入力中の文節の候補・案内も)。</summary>
internal static class TypingPresentation
{
    /// <summary>
    /// 打っている間の案内: 手動の英字の提案 (Suggestion) と書き間違いの修正 (Misspelling)。どちらかがある間は予測を出さないため、contextHint の両方の案内は同時に出ない。
    /// 予測の候補は、これを見て表示の前に場面に入れる (<see cref="CompositionPresentation.UpdateView"/>)。
    /// </summary>
    internal readonly record struct TypingHints(string? Suggestion, string? Misspelling)
    {
        public bool BlocksPredictions => Suggestion is not null || Misspelling is not null;
    }

    internal static TypingHints Hints(CompositionInput input, CompositionEnv env) =>
        new(TypedText.Of(input.Text, env).Suggestion(), CompositionSpelling.MisspellingSuggestion(input, env));

    /// <summary>打っている間の表示。input は予測の候補と入力中の文節の候補を入れた入力、hints はその入力の案内 (<see cref="Hints"/>)。</summary>
    internal static ComposedView TypingView(CompositionInput input, TypingHints hints, CompositionEnv env)
    {
        var (suggestion, misspelling) = hints;
        // 書き間違いの修正・英字の提案・予測の候補があれば、Tab はそちらに使う (HandleKey の Tab の順)
        var predictions = input.Predictions?.Items ?? [];
        var predictionIndex = input.Predictions?.Index ?? -1;
        var tabConverts = env.Settings.TabConversion && misspelling is null && suggestion is null && predictions.Count == 0;
        var baseHint = TypedText.Of(input.Text, env).IsAlphanumeric() ? "Enter 確定　Space 確定+空白　Shift+Space 日本語で変換　半角/全角 日本語に" : (tabConverts ? "Space/Tab 変換" : "Space 変換") + "　←→ 文節　Enter 確定　F7 カタカナ　F10 英字";
        var actionHint = predictions.Count > 0 ? "Tab 予測の候補を選ぶ" : suggestion is null ? null : $"Tab → {suggestion} (英字に)";
        var contextHint = ViewParts.JoinHints(env.Settings.KeigoMode ? "リアルタイム敬語変換 ON" : null, actionHint);
        var hint = ViewParts.PrependContextHint(contextHint, baseHint, actionHint is not null ? "　" : " · ");
        var selected = predictionIndex >= 0 ? CompositionPredictions.PredictionText(predictions[predictionIndex]) : null;
        var display = selected ?? LiveConversion.CurrentComposed(input.Text, env, final: false);
        // OS が表示のまま確定する場面ではかなの末尾も表示どおり残す。Enter の確定は全文を変換する。
        var committed = env.Settings.LiveConversion && env.Settings.KeepLiveKanaTail ? display
            : selected ?? LiveConversion.CurrentComposed(input.Text, env, final: true);
        // 入力中の文節の候補は、予測の候補の後ろに同じ一覧として並べる。タップした番号は CommitPredictionAt で読み分ける
        List<ComposedText> listed = [.. predictions.Select(p => ComposedText.Of(SpanKind.Japanese, p.Text)),
            .. input.ShownTypingCandidates is { SelectedClause: var clause } ? clause.Candidates.Select(c => ClauseText.Candidate(clause.Clause, c)) : []];
        return new ComposedView(display, [], -1, false, hint,
            Suggestion: ViewParts.Suggestion(misspelling),
            Predictions: listed.Count > 0 ? listed : null, SelectedPrediction: predictionIndex, Typed: ViewParts.TypedKeys(input, null, env),
            Committed: committed, ContextHint: contextHint,
            CaretBack: selected is null ? input.Text.TailText.Length : 0);
    }
}
