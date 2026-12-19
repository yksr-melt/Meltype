// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Conversion.Utility;

/// <summary>
/// きょう に今日の日付を出す (issue #208)。
/// 2026年10月9日 / 2026年10月9日(金) / 10月9日(金) / 2026/10/09 / 2026/10/09(金) / 10/9(金) / 2026-10-09 / 金曜日 / 20261009 …
/// 区切りの / と : は、Windows の地域の設定に左右されないように数字から組み立てる (DateTime の書式の / : は地域の区切りになる)。
/// </summary>
internal sealed class TodayConversion : IUtilityConversion
{
    public UtilityCandidates? Convert(UtilityInput input)
    {
        if (input.Reading != "きょう") return null;
        var now = input.Context.Now;
        if (DatePatterns.Custom("today", input.Context.Settings.TodayPatterns, now) is { } custom) return custom;
        var day = UtilityConversions.WeekDays[(int)now.DayOfWeek];
        var date = $"{now.Year}年{now.Month}月{now.Day}日";
        var monthDay = $"{now.Month}月{now.Day}日";
        var slashDate = $"{now.Year:D4}/{now.Month:D2}/{now.Day:D2}";
        return UtilityCandidates.Rankable("today", [("yyyy年M月d日", date), ("yyyy年M月d日(ddd)", $"{date}({day})"), ("M月d日", monthDay), ("M月d日(ddd)", $"{monthDay}({day})"),
            ("yyyy/MM/dd", slashDate), ("yyyy/MM/dd(ddd)", $"{slashDate}({day})"), ("M/d(ddd)", $"{now.Month}/{now.Day}({day})"),
            ("yyyy-MM-dd", $"{now.Year:D4}-{now.Month:D2}-{now.Day:D2}"), ("dddd", $"{day}曜日"), ("yyyyMMdd", $"{now.Year:D4}{now.Month:D2}{now.Day:D2}")]);
    }
}
