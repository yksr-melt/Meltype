// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Composition;
using Meltype.Input;

namespace Meltype.Ime.Features;

/// <summary>
/// ゲーム (<see cref="ImeFields.IsGame"/>) の入力モード。ゲームに入ったら英数にし、チャット欄を開いたら日本語にする。Enter で確定・Esc で取り消したら英数に戻す。
/// 仕様と OS ごとの事実は docs/dev/TEXT_ENTRY.md。変更したら同じ PR で更新する。
/// </summary>
internal sealed class GameChat : SessionMiddleware<GameChat.State, SessionCore>
{
    /// <summary>前の出来事の入力欄がゲーム (チャット欄の外) だったか・ゲームのチャット欄だったか。</summary>
    internal sealed record State(bool Game, bool Chat);

    public override State Initial { get; } = new(Game: false, Chat: false);

    public override (State, TurnOutput) Handle(State state, Turn<SessionCore> turn, Next<SessionCore> next)
    {
        var core = turn.Core;
        var game = ImeFields.IsGame(core.State.Field);
        var chat = ImeFields.IsGameChat(core.State.Field);
        if (game && !state.Game) CompositionController.SetDirect(core.State.Composition, true);
        // Meltype IME は、チャット欄が閉じている間はキーも出来事も届かないので、ゲームの外から入ったようにも見える
        else if (chat && !state.Chat) CompositionController.SetDirect(core.State.Composition, false);
        var composing = core.IsComposing;
        var output = next(turn);
        // ゲーム (Minecraft 26.2 までの GLFW など) はチャットを閉じたことを知らせてこないので、日本語のままだと閉じたあとの移動のキー (WASD) が変換中の文字になる。
        // チャットを送る・閉じる前の Enter・Esc を区切りにする
        if (game && composing && !core.IsComposing && turn.Event is ImeEvent.KeyPressed { Key.Vk: VirtualKeys.Return or VirtualKeys.Escape })
            CompositionController.SetDirect(core.State.Composition, true);
        return (new(game, chat), output);
    }
}
