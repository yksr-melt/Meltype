// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Input;

namespace Meltype.Ime.Features;

/// <summary>左右の Alt の単独押し (設定「左 Alt で英数 / 右 Alt で日本語」)。</summary>
internal sealed class AltKeys : SessionMiddleware<AltKeys.State, SessionCore>
{
    /// <summary>押している左右の Alt (仮想キーコード。押していなければ 0) と、単独押しにしない理由 (null なら、まだ単独押しの途中)。</summary>
    internal sealed record State(int Down, string? NotAlone);

    public override State Initial { get; } = new(0, null);

    public override (State, TurnOutput) Handle(State state, Turn<SessionCore> turn, Next<SessionCore> next)
    {
        state = NoteInterruption(state, turn.Event);
        // 左右の Alt の押下は、単独押しかを見分けるためだけに受け取る (変換中の文字はそのまま。アプリに通す)
        if (turn.Active && turn.Key is { Vk: VirtualKeys.LMenu or VirtualKeys.RMenu } pressed)
            return (Pressed(state, pressed.Key, pressed.Vk), turn.Core.PassThrough());
        if (turn.Active && turn.Event is ImeEvent.KeyReleased { Key: { Vk: VirtualKeys.LMenu or VirtualKeys.RMenu } released })
            return (Initial, Released(state, turn.Core, released));
        return (state, next(turn));
    }

    private static State Pressed(State state, ImeKey key, int vk)
    {
        if (key.Repeat && state.Down == vk) return state;
        var notAlone = state.Down != 0 && state.Down != vk ? "左右の Alt を両方押した"
            : key.Shift || key.Ctrl || key.Command ? "Shift・Ctrl・Windows キーと一緒に押した"
            : null;
        return new(vk, notAlone);
    }

    /// <summary>Alt を押している間のほかの出来事 (アプリに通したキー・クリック・フォーカスの移動など) があれば、単独押しにしない。</summary>
    private static State NoteInterruption(State state, ImeEvent e)
    {
        if (state.Down == 0 || state.NotAlone is not null ||
            e is ImeEvent.KeyPressed { Key.Vk: VirtualKeys.LMenu or VirtualKeys.RMenu } or ImeEvent.KeyReleased { Key.Vk: VirtualKeys.LMenu or VirtualKeys.RMenu } or
                ImeEvent.StateRequested or ImeEvent.ConversionFinished) return state;
        return state with { NotAlone = $"押している間に {e.GetType().Name} があった" };
    }

    private static TurnOutput Released(State state, SessionCore core, ImeKeyRelease key)
    {
        var vk = key.Vk;
        var notAlone = !core.Settings.AltKeysSwitchKeyboard ? "設定が OFF"
            : state.Down != vk ? "押したことを受け取っていない"
            : state.NotAlone ?? (key.Interrupted ? "押している間にほかのキー・マウスのボタンを押した" : null);
        var side = vk == VirtualKeys.RMenu ? "右" : "左";
        if (notAlone is not null)
        {
            Diagnostics.Log.Decision($"{side} Alt: 単独押しにしません ({notAlone})");
            return core.PassThrough();
        }
        Diagnostics.Log.Decision($"{side} Alt の単独押しで{(vk == VirtualKeys.RMenu ? "日本語" : "英数")}にします");
        return core.Switch(vk == VirtualKeys.RMenu, toggle: false);
    }
}
