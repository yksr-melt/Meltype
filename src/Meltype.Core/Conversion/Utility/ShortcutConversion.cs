// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Immutable;

namespace Meltype.Conversion.Utility;

/// <summary>「しょーとかっと」では操作名も付け、操作名で変換したときはキーだけを出す。</summary>
internal sealed class ShortcutConversion : IUtilityConversion
{
    private static readonly ImmutableArray<(string Reading, string Name, char Key)> Commands =
    [
        ("こぴー", "コピー", 'C'),
        ("ぺーすと", "ペースト", 'V'),
        ("きりとり", "切り取り", 'X'),
        ("もとにもどす", "元に戻す", 'Z'),
        ("すべてせんたく", "すべて選択", 'A'),
        ("ほぞん", "保存", 'S'),
        ("けんさく", "検索", 'F'),
    ];

    public UtilityCandidates? Convert(UtilityInput input)
    {
        var modifier = OperatingSystem.IsMacOS() ? "Command" : "Ctrl";
        if (input.Reading == "しょーとかっと")
            return new(Commands.Select(c => $"{c.Name}：{modifier}+{c.Key}").ToList(), UtilityPlacement.Append);
        var reading = input.Reading == "はりつけ" ? "ぺーすと" : input.Reading;
        foreach (var command in Commands)
        {
            if (command.Reading == reading) return new([$"{modifier}+{command.Key}"], UtilityPlacement.Append);
        }
        return null;
    }
}
