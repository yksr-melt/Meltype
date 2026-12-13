// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Composition;
using Meltype.Input;

namespace Meltype.Ime.Features;

/// <summary>
/// ゲーム (<see cref="ImeFields.IsGame"/>) の入力モード。ゲームに入ったら英数にし、チャット欄を開いたら日本語にする。Enter で確定・Esc で取り消したら英数に戻す。
/// 仕様と OS ごとの事実は docs/dev/TEXT_ENTRY.md。変更したら同じ PR で更新する。
/// </summary>
internal sealed class GameChat : ISessionFeature
{
    public void Begin(ImeSessionState state, ImeEnv env, SessionTurn turn)
    {
        var game = ImeFields.IsGame(env.Settings, state.Field);
        if (game && !state.Game) CompositionController.SetDirect(state.Composition, true);
        else if (state.Game && ImeFields.IsGameChat(env.Settings, state.Field)) CompositionController.SetDirect(state.Composition, false);
        state.Game = game;
    }

    /// <summary>
    /// ゲーム (Minecraft 26.2 までの GLFW など) はチャットを閉じたことを知らせてこないので、
    /// 日本語のままだと閉じたあとの移動のキー (WASD) が変換中の文字になる。チャットを送る・閉じる前の Enter・Esc を区切りにする。
    /// </summary>
    public void End(ImeSessionState state, ImeEnv env, SessionTurn turn, TurnOutcome outcome)
    {
        if (state.Game && outcome.WasComposing && !ImeSession.IsComposing(state) && turn.Event is ImeEvent.KeyPressed { Key.Vk: VirtualKeys.Return or VirtualKeys.Escape })
            CompositionController.SetDirect(state.Composition, true);
    }
}
