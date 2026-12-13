// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Globalization;

namespace Meltype.Conversion.Utility;

/// <summary>
/// ことし に今年の西暦・和暦と、今年の経過の割合・残りの日数を出す (2026年 / 令和8年 / 今年は94.2%経過 / 今年は残り21日)。
/// 経過は 1 月 1 日から今日の 0 時までの日数を 1 年の日数で割る。残りは今日を含めて 12 月 31 日までの日数。
/// </summary>
internal sealed class YearProgressConversion : IUtilityConversion
{
    public UtilityCandidates? Convert(UtilityInput input) =>
        input.Reading == "ことし" ? new(Candidates(input.Context.Now), UtilityPlacement.Append) : null;

    internal static string[] Candidates(DateTime now)
    {
        var days = DateTime.IsLeapYear(now.Year) ? 366 : 365;
        var elapsed = now.DayOfYear - 1;
        // 切り上げると年末に 100.0% になるので、切り捨てる (12 月 31 日は 99.7%)
        var percent = Math.Floor(elapsed * 1000.0 / days) / 10;
        return [FormattableString.Invariant($"{now.Year}年"), EraConversion.LatestEraYear(now.Year),
            $"今年は{percent.ToString("0.0", CultureInfo.InvariantCulture)}%経過", FormattableString.Invariant($"今年は残り{days - elapsed}日")];
    }
}
