// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Globalization;

namespace Meltype.Conversion.Utility;

/// <summary>旧暦の月と日の和を 6 で割った余りで六曜を求める。旧暦の元日は先勝。</summary>
internal static class Rokuyo
{
    private static readonly JapaneseLunisolarCalendar Calendar = new();

    internal static (string Format, string Text)[] Candidates(DateTime date) =>
        For(date) is { } rokuyo ? [("yyyy年M月d日(六曜)", $"{date.Year}年{date.Month}月{date.Day}日({rokuyo})")] : [];

    internal static string? For(DateTime date)
    {
        if (date < Calendar.MinSupportedDateTime || date > Calendar.MaxSupportedDateTime) return null;
        // 改元直後の旧暦の年と元号が食い違う日 (1989/1/8 など) も、旧暦の年初なら同じ元号で閏月を調べられる。
        var first = date.AddDays(1 - Calendar.GetDayOfYear(date));
        var leap = Calendar.GetLeapMonth(Calendar.GetYear(first), Calendar.GetEra(first));
        var month = Calendar.GetMonth(date);
        // GetMonth は閏月も 1 か月と数える。六曜では閏月と直前の月は同じ月番号。
        if (leap != 0 && month >= leap) month--;
        return ((month + Calendar.GetDayOfMonth(date)) % 6) switch
        {
            0 => "大安",
            1 => "赤口",
            2 => "先勝",
            3 => "友引",
            4 => "先負",
            _ => "仏滅",
        };
    }
}
