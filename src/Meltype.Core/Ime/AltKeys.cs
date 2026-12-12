// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Config;
using Meltype.Input;

namespace Meltype.Ime;

/// <summary>左右の Alt の単独押し (設定「左 Alt で英数 / 右 Alt で日本語」)。</summary>
internal static class AltKeys
{
    internal static void AltPressed(ImeSessionState state, ImeKey key, int vk)
    {
        if (key.Repeat && state.Field.AltDown == vk) return;
        state.Field.AltNotAlone = state.Field.AltDown != 0 && state.Field.AltDown != vk ? "左右の Alt を両方押した"
            : key.Shift || key.Ctrl || key.Command ? "Shift・Ctrl・Windows キーと一緒に押した"
            : null;
        state.Field.AltDown = vk;
    }

    /// <summary>Alt を押している間のほかの出来事 (アプリに通したキー・クリック・フォーカスの移動など) があれば、単独押しにしない。</summary>
    internal static void NoteAltInterruption(ImeSessionState state, ImeEvent e)
    {
        if (state.Field.AltDown == 0 || state.Field.AltNotAlone is not null ||
            e is ImeEvent.KeyPressed { Key.Vk: VirtualKeys.LMenu or VirtualKeys.RMenu } or ImeEvent.KeyReleased { Key.Vk: VirtualKeys.LMenu or VirtualKeys.RMenu } or
                ImeEvent.StateRequested or ImeEvent.ConversionFinished) return;
        state.Field.AltNotAlone = $"押している間に {e.GetType().Name} があった";
    }

    internal static Handled AltReleased(ImeSessionState state, ImeEnv env, ImeKeyRelease key, string? before)
    {
        var vk = key.Vk;
        var notAlone = !env.App.AltKeysSwitchKeyboard ? "設定が OFF"
            : state.Field.AltDown != vk ? "押したことを受け取っていない"
            : state.Field.AltNotAlone ?? (key.Interrupted ? "押している間にほかのキー・マウスのボタンを押した" : null);
        state.Field.AltDown = 0;
        state.Field.AltNotAlone = null;
        var side = vk == VirtualKeys.RMenu ? "右" : "左";
        if (notAlone is not null)
        {
            Diagnostics.Log.Decision($"{side} Alt: 単独押しにしません ({notAlone})");
            return ImeSession.PassThrough(state, env);
        }
        Diagnostics.Log.Decision($"{side} Alt の単独押しで{(vk == VirtualKeys.RMenu ? "日本語" : "英数")}にします");
        return InputModes.Switch(state, env, vk == VirtualKeys.RMenu, before, toggle: false);
    }
}
