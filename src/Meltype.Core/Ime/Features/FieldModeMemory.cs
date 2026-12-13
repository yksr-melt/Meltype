// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Learning;

namespace Meltype.Ime.Features;

/// <summary>
/// 入力欄ごとの入力モード。入力欄に入ってまだ何も打たないうちに切り替えたら、その入力欄のモードとして覚え、次に入ったらそのモードにする。
/// 打ち始めたら (文字のキー・確定) 覚えない (英単語を 1 つだけ英数で打つ、などの一時的な切り替え)。
/// 仕様と OS ごとの事実は docs/dev/TEXT_ENTRY.md。変更したら同じ PR で更新する。
/// </summary>
internal sealed class FieldModeMemory : ISessionFeature
{
    /// <summary>入力欄に入った: まだ何も打っていないことにし、前にこの入力欄で切り替えたモードにする。受け持たない・ゲームなら切り替えない。</summary>
    public void Begin(ImeSessionState state, ImeEnv env, SessionTurn turn)
    {
        if (turn.Event is not ImeEvent.WithCaret { Caret.FocusEntered: true }) return;
        state.FreshFocus = true;
        if (turn.Active && !ImeSession.IsComposing(state) && LearnedMode(env, state.Field) is { } learned && learned != InputModes.ShowsJapanese(state, turn.Before, env.App))
            InputModes.Switch(state, env, learned, turn.Before, toggle: false);
    }

    public void End(ImeSessionState state, ImeEnv env, SessionTurn turn, TurnOutcome outcome)
    {
        if (!state.FreshFocus) return;
        var japanese = InputModes.ShowsJapanese(state, turn.Before, env.App);
        if (outcome.Handled.ExplicitChange && japanese != outcome.WasJapanese && Of(env, state.Field) is ({ } modes, { } key)) modes.Remember(key, japanese);
        if (ImeSession.IsComposing(state) || outcome.Result.Commits.Count > 0 || turn.Event is ImeEvent.KeyPressed { Key.Ch: > 0 } or ImeEvent.KeyPressed { Key.Text: not null })
            state.FreshFocus = false;
    }

    /// <summary>入力欄で前に切り替えたモード (日本語なら true)。覚えていない・ゲームなら null。</summary>
    public static bool? LearnedMode(ImeEnv env, ImeField? field) =>
        !ImeFields.IsGame(env.Settings, field) && Of(env, field) is ({ } modes, { } key) ? modes.Get(key) : null;

    /// <summary>入力欄ごとのモードの記憶と、その入力欄の鍵。学習しない入力欄・学習が OFF なら記憶は null。</summary>
    private static (FieldModes? Modes, string? Key) Of(ImeEnv env, ImeField? field) =>
        (ImeFields.ForbidsLearning(field) || !env.Settings.ForApp(field?.App).LearningEnabled ? null : env.Parts.Services.FieldModes,
         FieldModes.KeyOf(field?.App, field?.Element?.ClassName));
}
