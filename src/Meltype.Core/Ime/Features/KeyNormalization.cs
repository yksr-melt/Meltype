// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Config;
using Meltype.Input;

namespace Meltype.Ime.Features;

/// <summary>押したキーを、CapsLock・仮想キーコード・かな配列のキーの位置を反映した <see cref="SessionKey"/> にして、Turn.Key に入れる。</summary>
internal sealed class KeyNormalization : StatelessMiddleware<SessionCore>
{
    public override TurnOutput Handle(Turn<SessionCore> turn, Next<SessionCore> next)
    {
        if (turn.Event is not ImeEvent.KeyPressed { Key: var original }) return next(turn);
        var settings = turn.Core.Settings;
        var key = CapsLockApplied(original, settings);
        var vk = key.Vk != 0 ? ToggleShortcut.NormalizeKey(key.Vk) : InputModes.VirtualKeyOf(key.Ch);
        return next(turn with { Key = new SessionKey(key, vk, KeyPosition(vk, key, settings), original.Ch) });
    }

    /// <summary>
    /// フロントは CapsLock を反映した文字を送る。設定が OFF なら、CapsLock が ON の英字の大小を Shift の側にそろえる
    /// (CapsLock を ON のままでも日本語に変換したい人と、日本語入力中も CapsLock で大文字を打ちたい人がいる)。
    /// </summary>
    private static ImeKey CapsLockApplied(ImeKey key, Settings settings)
    {
        if (!key.CapsLock || settings.CapsLockTypesCapitals || key.Ch is not (>= 'A' and <= 'Z' or >= 'a' and <= 'z')) return key;
        var c = (char)key.Ch;
        return key with { Ch = key.Shift ? char.ToUpperInvariant(c) : char.ToLowerInvariant(c) };
    }

    /// <summary>かな配列で使う、押したキーの位置 (<see cref="InputModes.Position"/>)。</summary>
    private static int KeyPosition(int vk, ImeKey key, Settings settings)
    {
        var position = InputModes.Position(vk, key.Physical);
        if (settings.InputStyle != InputStyle.Kana || settings.KanaLayout != KanaLayout.Jis) return position;
        // US 配列のバッククォートはかな配列の位置にだけ対応づける。ショートカット用の仮想キーは変えない。
        if (key.Ch is '`' or '~' && (key.Physical?.IsGravePosition == true || key.Physical is null && key.Vk == 0)) return 0xE2;
        // US 配列の Shift+- は _。JIS かなでは、US 配列にない ¥ キーの長音をこの位置で打てるようにする。
        return position == VirtualKeys.OemMinus && key.Shift && key.Ch == '_' ? 0xDC : position;
    }
}
