// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Immutable;
using Meltype.Input;

namespace Meltype.Ime;

/// <summary>キーの読み方 (入力モードを切り替えるキー・修飾キー・仮想キーコード・キーの位置)。状態を読まない関数だけを置き、どの層からも使う。</summary>
internal static class InputModes
{
    /// <summary>CapsLock・NumLock・ScrollLock。</summary>
    internal static bool IsLockKey(int vk) => vk is 0x14 or 0x90 or 0x91;

    internal static ShortcutModifiers Modifiers(ImeKey key) =>
        (key.Shift ? ShortcutModifiers.Shift : 0) | (key.Ctrl ? ShortcutModifiers.Control : 0) |
        (key.Alt ? ShortcutModifiers.Alt : 0) | (key.Command ? ShortcutModifiers.Win : 0);

    /// <summary>設定によらず受け取る、モードを切り替えるキー (半角/全角 の 3 つのキーコード・英数・かな・変換・無変換・ImeOn・ImeOff)。</summary>
    internal static readonly ImmutableArray<int> ModeKeys =
        [ToggleShortcut.Hankaku, VirtualKeys.OemAuto, VirtualKeys.OemEnlw, VirtualKeys.OemAttn, VirtualKeys.Kana, VirtualKeys.Convert, VirtualKeys.NonConvert, VirtualKeys.ImeOn, VirtualKeys.ImeOff];

    /// <summary>文字を入力するキーの仮想キーコード。特別な扱いのない文字 (記号など) は 0x07 (本体は文字だけを見る)。</summary>
    internal static int VirtualKeyOf(int ch) => ch switch
    {
        >= 'a' and <= 'z' => ch - 0x20,
        >= 'A' and <= 'Z' or >= '0' and <= '9' or ' ' => ch,
        ',' => VirtualKeys.OemComma,
        '.' => VirtualKeys.OemPeriod,
        '-' => VirtualKeys.OemMinus,
        '/' => VirtualKeys.Oem2,
        '[' => 0xDB,
        ']' => 0xDD,
        _ => 0x07,
    };

    /// <summary>
    /// キーの位置 (<see cref="Composition.KeyPress.Position"/>)。物理キーが分からないフロント (端末・Android) と文字の無いキーは、仮想キーコードの位置のキーとみなす
    /// (Vk を文字から決めたなら、QWERTY のキーボードでその文字を打つキー)。
    /// </summary>
    internal static int Position(int vk, PhysicalKey? physical) => physical?.JisPosition() ?? vk;
}
