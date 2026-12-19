// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text.RegularExpressions;
using Meltype.Libraries.Chars;

namespace Meltype.Conversion.Utility;

/// <summary>時刻の範囲と所要時間、4 桁の時刻に「はつ」「ちゃく」を付けた発着時刻。</summary>
internal sealed partial class TimeRangeConversion : IUtilityConversion
{
    // コロンがない時刻は 4 桁に限る。1-2 など短い式や番号には出さない。
    [GeneratedRegex(@"\A(?<start>[0-9]{1,2}:|[0-9]{2})(?<from>[0-9]{2})[-~〜～](?<end>[0-9]{1,2}:|[0-9]{2})(?<to>[0-9]{2})\z")]
    private static partial Regex Range();

    [GeneratedRegex(@"\A(?<hour>[0-9０-９]{2})(?<minute>[0-9０-９]{2})(?<suffix>はつ|ちゃく)\z")]
    private static partial Regex Station();

    public UtilityCandidates? Convert(UtilityInput input)
    {
        if (input.Reading is { } reading && Station().Match(reading) is { Success: true } station)
        {
            var hour = UtilityConversions.Number(station.Groups["hour"].Value);
            var minute = UtilityConversions.Number(station.Groups["minute"].Value);
            if (hour > 23 || minute > 59) return null;
            var suffix = station.Groups["suffix"].Value == "はつ" ? "発" : "着";
            return new([$"{hour}:{minute:D2}{suffix}", $"{hour}時{minute:D2}分{suffix}"], UtilityPlacement.Append);
        }

        var raw = input.Text.Raw;
        if (input.Text.KanaInput || input.Text.Mode != DisplayMode.Auto || Range().Match(raw) is not { Success: true } range) return null;
        var start = UtilityConversions.Number(range.Groups["start"].Value.TrimEnd(':'));
        var from = UtilityConversions.Number(range.Groups["from"].Value);
        var end = UtilityConversions.Number(range.Groups["end"].Value.TrimEnd(':'));
        var to = UtilityConversions.Number(range.Groups["to"].Value);
        // 翌日の 0:00 を 24:00 とも書けるのは終了時刻だけ。
        if (start > 23 || from > 59 || end > 24 || to > 59 || (end == 24 && to != 0)) return null;
        var elapsed = (end - start) * 60 + to - from;
        if (elapsed == 0) return null;
        if (elapsed < 0) elapsed += 24 * 60;
        var duration = elapsed < 60 ? $"{elapsed}分" : elapsed % 60 == 0 ? $"{elapsed / 60}時間" : $"{elapsed / 60}時間{elapsed % 60}分";
        var wave = $"{start}:{from:D2}〜{end}:{to:D2}";
        var arrow = $"{start}:{from:D2}→{end}:{to:D2}";
        // 引き算と重なるので CalculatorConversion の後で打ったままを先頭に加える。
        return new([raw, $"{wave} ({duration})", $"{arrow} ({duration})", wave, arrow, duration, TextChars.ToFullWidth(raw)], UtilityPlacement.Replace);
    }
}
