// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Immutable;

namespace Meltype.Conversion.Utility;

/// <summary>「こみけ」に、開催中か次のコミックマーケットの回・初日までの日数・会期を出す。</summary>
internal sealed class ComiketConversion : IUtilityConversion
{
    private sealed record Comiket(int Number, DateOnly Start, DateOnly End);

    // 準備会が発表した会期を開催順に並べる。日数は回によって違うので、最終日も公式の案内に合わせる。
    // https://www.comiket.co.jp/info-a/C109/C109Info.html
    private static readonly ImmutableArray<Comiket> Schedule =
    [
        new(109, new(2026, 12, 29), new(2026, 12, 31)),
        new(110, new(2027, 8, 14), new(2027, 8, 15)),
    ];

    public UtilityCandidates? Convert(UtilityInput input)
    {
        if (input.Reading != "こみけ") return null;
        var today = DateOnly.FromDateTime(input.Context.Now);
        foreach (var (number, start, end) in Schedule)
        {
            if (end < today) continue;
            var name = $"C{number}";
            var candidates = new List<string> { name };
            if (today < start) candidates.Add($"{name}まであと{start.DayNumber - today.DayNumber}日");
            candidates.Add($"{start.Year}年{MonthDay(start)}～{MonthDay(end)}");
            return new(candidates, UtilityPlacement.AfterFirst);
        }
        return null;
    }

    private static string MonthDay(DateOnly date) =>
        $"{date.Month}月{date.Day}日({UtilityConversions.WeekDays[(int)date.DayOfWeek]})";
}
