// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Learning;

namespace Meltype.Ime.Features;

/// <summary>
/// 入力欄ごとの入力モード。入力欄に入ってまだ何も打たないうちに切り替えたら、その入力欄のモードとして覚え、次に入ったらそのモードにする。
/// 打ち始めたら (文字のキー・確定) 覚えない (英単語を 1 つだけ英数で打つ、などの一時的な切り替え)。
/// 切り替えを覚えるため、入力モードを切り替えるミドルウェア (Alt・モードのキー) より前に置く。
/// 仕様と OS ごとの事実は docs/dev/TEXT_ENTRY.md。変更したら同じ PR で更新する。
/// </summary>
internal sealed class FieldModeMemory : SessionMiddleware<FieldModeMemory.State, SessionCore>
{
    /// <summary>入力欄に入ってから、まだ何も打っていないか。入力欄の本体はキーで作るので、作ったときはまだ何も打っていない。</summary>
    internal sealed record State(bool FreshFocus);

    public override State Initial { get; } = new(FreshFocus: true);

    public override (State, TurnOutput) Handle(State state, Turn<SessionCore> turn, Next<SessionCore> next)
    {
        var core = turn.Core;
        var (modes, key) = Of(core.Env, core.State.Field);
        // 入力欄に入った: まだ何も打っていないことにし、前にこの入力欄で切り替えたモードにする。受け持たない・ゲームなら切り替えない
        if (turn.Event is ImeEvent.WithCaret { Caret.FocusEntered: true })
        {
            state = new(FreshFocus: true);
            if (turn.Active && !ImeFields.IsGame(core.State.Field) && !core.IsComposing && LearnedMode(core.Env, core.State.Field) is { } learned &&
                learned != core.ShowsJapanese())
                core.Switch(learned, toggle: false);
        }
        var wasJapanese = core.ShowsJapanese();
        var output = next(turn);
        if (!state.FreshFocus) return (state, output);
        var japanese = core.ShowsJapanese();
        if (output.SwitchedFromJapanese is not null && japanese != wasJapanese && key is not null) modes?.Remember(key, japanese);
        var typed = core.IsComposing || output.Result.Commits.Count > 0 || turn.Event is ImeEvent.KeyPressed { Key.Ch: > 0 } or ImeEvent.KeyPressed { Key.Text: not null };
        return (typed ? new(FreshFocus: false) : state, output);
    }

    /// <summary>入力欄で前に切り替えたモード (日本語なら true)。覚えていない・ゲームなら null。入力欄の本体を作る前の出来事 (ImeHost) でも読む。</summary>
    public static bool? LearnedMode(ImeEnv env, ImeField? field) =>
        !ImeFields.IsGame(field) && Of(env, field) is ({ } modes, { } key) ? modes.Get(key) : null;

    /// <summary>入力欄ごとのモードの記憶と、その入力欄の鍵。学習しない入力欄・学習が OFF なら記憶は null。</summary>
    private static (FieldModes? Modes, string? Key) Of(ImeEnv env, ImeField? field) =>
        (ImeFields.ForbidsLearning(field) || !env.Settings.ForApp(field?.App).LearningEnabled ? null : env.Parts.Services.FieldModes,
         FieldModes.KeyOf(field?.App, field?.Element?.ClassName));
}
