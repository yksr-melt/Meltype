// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors


namespace Meltype.Composition;

/// <summary>変換ボックスの表示を場面ごとに作って出す。確定やキーの処理は呼ばない。</summary>
internal static class CompositionPresentation
{
    internal static void UpdateView(CompositionState state, CompositionEnv env)
    {
        // 英数状態の判定中は何も表示しない (英語ならそのまま出るだけ)。
        var view = state.Scene.Match(new CompositionScene.Cases<ComposedView?>
        {
            Japanese = _ => null,
            Direct = _ => null,
            Judging = _ => null,
            EnglishWord = _ => null,
            Typing = typing => TypingPresentation.TypingView(state, typing, env),
            Converting = converting => ConvertingPresentation.ConvertingView(ConvertingPresentation.ExpandSelected(state, converting, env), env),
        });
        if (view is null) CompositionOutput.Hide(state.Out);
        else CompositionOutput.Show(state.Out, env, view);
    }
}
