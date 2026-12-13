// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Input;

namespace Meltype.Ime.Features;

/// <summary>左右の Alt の単独押し (設定「左 Alt で英数 / 右 Alt で日本語」)。</summary>
internal sealed class AltKeys : ISessionFeature
{
    /// <summary>Alt を押している間のほかの出来事 (アプリに通したキー・クリック・フォーカスの移動など) があれば、単独押しにしない。</summary>
    public void Begin(ImeSessionState state, ImeEnv env, SessionTurn turn)
    {
        var alt = state.Alt;
        if (alt.Down == 0 || alt.NotAlone is not null ||
            turn.Event is ImeEvent.KeyPressed { Key.Vk: VirtualKeys.LMenu or VirtualKeys.RMenu } or ImeEvent.KeyReleased { Key.Vk: VirtualKeys.LMenu or VirtualKeys.RMenu } or
                ImeEvent.StateRequested or ImeEvent.ConversionFinished) return;
        alt.NotAlone = $"押している間に {turn.Event.GetType().Name} があった";
    }

    /// <summary>左右の Alt の押下は、単独押しかを見分けるためだけに受け取る (変換中の文字はそのまま。アプリに通す)。</summary>
    public Handled? Key(ImeSessionState state, ImeEnv env, SessionTurn turn, ImeKey key, int vk)
    {
        if (vk is not (VirtualKeys.LMenu or VirtualKeys.RMenu)) return null;
        var alt = state.Alt;
        if (!(key.Repeat && alt.Down == vk))
        {
            alt.NotAlone = alt.Down != 0 && alt.Down != vk ? "左右の Alt を両方押した"
                : key.Shift || key.Ctrl || key.Command ? "Shift・Ctrl・Windows キーと一緒に押した"
                : null;
            alt.Down = vk;
        }
        return ImeSession.PassThrough(state, env);
    }

    public Handled? KeyUp(ImeSessionState state, ImeEnv env, SessionTurn turn, ImeKeyRelease key)
    {
        var vk = key.Vk;
        if (vk is not (VirtualKeys.LMenu or VirtualKeys.RMenu)) return null;
        var alt = state.Alt;
        var notAlone = !env.App.AltKeysSwitchKeyboard ? "設定が OFF"
            : alt.Down != vk ? "押したことを受け取っていない"
            : alt.NotAlone ?? (key.Interrupted ? "押している間にほかのキー・マウスのボタンを押した" : null);
        Forget(state);
        var side = vk == VirtualKeys.RMenu ? "右" : "左";
        if (notAlone is not null)
        {
            Diagnostics.Log.Decision($"{side} Alt: 単独押しにしません ({notAlone})");
            return ImeSession.PassThrough(state, env);
        }
        Diagnostics.Log.Decision($"{side} Alt の単独押しで{(vk == VirtualKeys.RMenu ? "日本語" : "英数")}にします");
        return InputModes.Switch(state, env, vk == VirtualKeys.RMenu, turn.Before, toggle: false);
    }

    public void Forget(ImeSessionState state)
    {
        state.Alt.Down = 0;
        state.Alt.NotAlone = null;
    }
}

/// <summary><see cref="AltKeys"/> の状態。</summary>
internal sealed class AltKeyState
{
    /// <summary>押している左右の Alt (仮想キーコード。押していなければ 0)。</summary>
    public int Down;

    /// <summary>単独押しにしない理由。null なら、まだ単独押しの途中。</summary>
    public string? NotAlone;
}
