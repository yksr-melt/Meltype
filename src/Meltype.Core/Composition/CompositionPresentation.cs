// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors


namespace Meltype.Composition;

/// <summary>変換ボックスの表示を場面ごとに作って出す。確定やキーの処理は呼ばない。</summary>
internal static class CompositionPresentation
{
    /// <summary>
    /// 表示に要る値 (予測の候補・選んでいる文節の候補の一覧) を場面に入れてから、表示を作って出す。表示は場面と env だけから作る
    /// (<see cref="TypingPresentation.TypingView"/>・<see cref="ConvertingPresentation.ConvertingView"/>)。英数状態の判定中は何も表示しない (英語ならそのまま出るだけ)。
    /// </summary>
    internal static void UpdateView(CompositionState state, CompositionEnv env)
    {
        var view = state.Scene.Match(new CompositionScene.Cases<ComposedView?>
        {
            Idle = _ => null,
            Judging = _ => null,
            EnglishWord = _ => null,
            Typing = typing => TypingView(state, typing, env),
            Converting = converting => ConvertingPresentation.ConvertingView(Expanded(state, converting, env), env),
        });
        if (view is null) CompositionOutput.Hide(env);
        else CompositionOutput.Show(env, view);
    }

    /// <summary>予測の候補と入力中の文節の候補を今の打ちかけから作り直して場面に入れ、打っている間の表示を作る。</summary>
    private static ComposedView TypingView(CompositionState state, CompositionScene.Typing scene, CompositionEnv env)
    {
        var hints = TypingPresentation.Hints(scene.Input, env);
        var predicted = CompositionPredictions.WithPredictions(scene.Input, env, state.Direct, blocked: hints.BlocksPredictions);
        var typing = TypingCandidates.TypingConversion(predicted, env);
        var shown = typing is null && predicted.ShownTypingCandidates is null ? predicted : predicted with { ShownTypingCandidates = typing };
        var input = ReferenceEquals(shown, scene.Input) ? scene.Input : CompositionLifecycle.UpdateInput(state, scene.Input, shown).Input;
        return TypingPresentation.TypingView(input, hints, env);
    }

    /// <summary>選んでいる文節の候補の一覧をすべて開いて場面に入れる (Space を 1 回押しただけでは一部しか出ず、選び間違えやすかった)。</summary>
    private static CompositionScene.Converting Expanded(CompositionState state, CompositionScene.Converting scene, CompositionEnv env) =>
        CandidateChoice.ExpandSelected(scene.Conversion, env) is var expanded && !ReferenceEquals(expanded, scene.Conversion)
            ? CompositionLifecycle.Update(state, scene, expanded)
            : scene;
}
