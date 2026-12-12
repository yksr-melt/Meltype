// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Immutable;
using Meltype.Conversion;
using Meltype.Notation;

namespace Meltype.Composition;

/// <summary>
/// 変換を始める: <see cref="Sentences.Start"/> の文節に、前に選んだ候補 (<see cref="CompositionInput.KeptChoices"/>) を当てて変換にする。
/// 文全体の文節を選んでいる案の文節に分ける。ローマ字の再変換を始める。キーや表示の処理は呼ばない。
/// </summary>
internal static class ConversionStart
{
    /// <summary>
    /// ローマ字のまま入った文を選んで変換キーを押したとき (Meltype が止まっていた・ターミナルで打った: issue #288)。
    /// Meltype の判定で日本語の所だけを日本語にした文を候補として見せ、Enter で選んだ文字と置き換える。
    /// 候補は 日本語にした文 → 選んだままの文。日本語にする所が無ければ何もしない。
    /// </summary>
    internal static void StartRomajiReconversion(CompositionState state, CompositionEnv env, ReconversionSelection selection)
    {
        var converted = Sentences.ConvertRomajiText(env, selection.Text);
        if (converted == selection.Text)
        {
            Diagnostics.Log.Info("再変換: 選んだ文字に、日本語にする所がありませんでした。");
            return;
        }
        var begun = CompositionLifecycle.Begin(state, env, reconversion: selection);
        var input = CompositionLifecycle.UpdateInput(state, begun, begun with { Text = CompositionText.AppendReading(begun.Text, converted) with { Mode = DisplayMode.Hiragana } }).Input;
        CompositionLifecycle.Convert(state, input, new Conversion([new Clause.Japanese(converted, [converted, selection.Text])], ConversionTrigger.Other, preferJapanese: false));
    }

    /// <summary>区切りを文節にして変換する (<see cref="Sentences.Start"/>)。</summary>
    internal static CompositionScene.Converting? StartConversion(CompositionState state, CompositionInput input, CompositionEnv env, ConversionTrigger trigger = ConversionTrigger.Other, bool preferJapanese = false)
        => CompositionLifecycle.Convert(state, input, BuildConversion(input, env, trigger, preferJapanese, state.Direct));

    /// <summary>今開いている変換を変えずに、新しい文節と候補を組み立てる。背景の結果は、採用を決めてから置き換える。direct は英数 (<see cref="CompositionState.Direct"/>) か。</summary>
    internal static Conversion? BuildConversion(CompositionInput input, CompositionEnv env, ConversionTrigger trigger, bool preferJapanese, bool direct) =>
        Sentences.Start(input.Text, env, preferJapanese, direct, trigger == ConversionTrigger.Space ? input.SelectionAtStart : null) switch
        {
            null => null,
            StartedSentence.Fixed { Utility: var utility } => KeepChoice(input, new Conversion([utility], trigger, preferJapanese), utility),
            StartedSentence.Registered { Word: var word } => new Conversion([word], trigger, preferJapanese),
            StartedSentence.Built { Clauses: var built } => KeepChoices(input, env, built, trigger, preferJapanese),
            var other => throw new InvalidOperationException($"不明な StartedSentence: {other}"),
        };

    /// <summary>
    /// 変換したあとに続けて打っていたら、前に選んでいた候補を同じ読みの文節で使う。
    /// 1 つのまとまりの文節 (Clause.Rewritten など) は候補の順 (末尾が元の文字) を変えずに選択だけ戻す。
    /// </summary>
    private static Conversion KeepChoices(CompositionInput input, CompositionEnv env, List<Clause> built, ConversionTrigger trigger, bool preferJapanese)
    {
        List<Clause> clauses = [.. built.Select(c => !c.IsUnit && input.KeptChoices.TryGetValue(c.Reading, out var kept) && c.Built.Contains(kept) ? ClauseCandidates.Prefer(c, kept) : c)];
        // 打ち始めの ・ は、Space で / にする。
        if (CompositionText.IsSlashAtStart(CompositionText.Read(input.Text, env)) && clauses is [var slash]) clauses = [ClauseCandidates.Prefer(slash, "/")];
        var conversion = new Conversion(clauses, trigger, preferJapanese, Sentences.InitialClause(env, clauses));
        foreach (var clause in clauses.Where(c => c.IsUnit))
            conversion = KeepChoice(input, conversion, clause);
        return conversion;
    }

    /// <summary>前に選んでいた候補が clause の候補にあれば、候補の順を変えずに選ぶ。</summary>
    private static Conversion KeepChoice(CompositionInput input, Conversion conversion, Clause clause) =>
        input.KeptChoices.TryGetValue(clause.Reading, out var kept) && clause.Built.Contains(kept)
            ? conversion.WithEdit(clause, ClauseEdit.None with { Choice = kept })
            : conversion;

    /// <summary>
    /// 文全体の文節の候補 candidates の後ろに、文節が 1 つの案のその文節の候補を足した並び。
    /// expansions は変換の変換エンジンの一覧 (案の中の文節の一覧を開いていれば、その一覧の候補を足す)。
    /// </summary>
    internal static List<string> WithSingleClauseCandidates(Clause.Whole whole, IReadOnlyList<string> candidates, ImmutableDictionary<Clause, IReadOnlyList<string>>? expansions) =>
        Sentences.WithSingleClauseCandidates(whole, candidates, c => new ChosenClause(c, ClauseEdit.None, expansions).Listed);

    /// <summary>
    /// 文全体の文節 (<see cref="Clause.Whole"/>) を、選んでいる案の文節に分ける。文節ごとに候補を選び直す・区切りを動かす・確定する前に呼ぶ。
    /// 文節が 1 つの案の候補を選んでいれば、その文節でその候補を選ぶ。
    /// 文全体の文節でなければ何もしない。どの案にも無い文 (打ち始めの ・ を Space で / にした文) を選んでいれば、分けずに学習しない文節にする。
    /// 分けたら、後から届いた変換エンジンの答えで文全体の文節に戻さない (<see cref="ConversionEdits.Resized"/>)。
    /// </summary>
    internal static Conversion SplitWholeSentence(Conversion conversion)
    {
        if (conversion.Clauses is not [Clause.Whole { Alternatives: var alternatives } wholeClause]) return conversion;
        var whole = conversion.Chosen(0);
        if (SelectedAlternative(wholeClause, whole) is not { } clauses)
            return conversion.Replace(whole.Clause, whole.Clause with { NotLearned = whole.Clause.NotLearned.Add(whole.Text) });
        var edits = conversion.Edits with { Selected = 0, Resized = true };
        if (!alternatives.ContainsKey(whole.Text) && clauses is [var single])
            edits = edits with { Clauses = edits.Clauses.SetItem(single, edits.Of(single) with { Choice = whole.Text, Changed = whole.Changed }) };
        return conversion with { Clauses = clauses, Edits = edits };
    }

    /// <summary>
    /// 文全体の文節で選んでいる案の文節。文節が 1 つの案の候補を選んでいれば、その文節。どの案にも無い文なら null。
    /// </summary>
    private static IReadOnlyList<Clause>? SelectedAlternative(Clause.Whole clause, ChosenClause whole) =>
        clause.Alternatives.TryGetValue(whole.Text, out var clauses) ? clauses
        : clause.Alternatives.Values.FirstOrDefault(c => c is [var only] && new ChosenClause(only, ClauseEdit.None, whole.Expansions).Listed.Contains(whole.Text));

    /// <summary>文節の読み (英語の文節は打った英字)。文全体の文節は、選んでいる案の読み。</summary>
    internal static string Reading(ChosenClause clause) =>
        clause.Clause is Clause.Whole whole && SelectedAlternative(whole, clause) is { } selected ? string.Concat(selected.Select(c => c.Reading)) : clause.Reading;

    /// <summary>
    /// 選択中の確定済みの文字と、その読み。ローマ字のまま入った文 (kyouhaiitenki) は、読みにせずにそのまま渡す (Meltype の判定で日本語にする: issue #288)。
    /// 読みの句読点は 、。 にする。
    /// </summary>
    internal static ReconversionSelection? ReconversionSelectionNow(CompositionEnv env)
    {
        if (env.Selection is not { Length: > 0 } text) return null;
        var reading = Sentences.IsRomajiText(text) ? text : env.ReadingOf(text) is { } read ? NotationRules.Read(read, env.Settings.Punctuation) : null;
        return reading is { Length: > 0 } ? new ReconversionSelection(text, reading) : null;
    }
}
