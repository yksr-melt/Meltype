// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Globalization;
using Meltype.Libraries.Chars;

namespace Meltype.Conversion.Utility;

/// <summary>
/// いま・なう に今の日時を出す (issue #208)。17:22 / 17時22分 / 午後5時22分 / 2026年10月9日(金) 17時22分 / 10月9日(金) 17:22 …
/// なう には、今再生している曲を時刻より先に出す (issue #1400)。
/// </summary>
internal sealed class NowConversion : IUtilityConversion
{
    public UtilityCandidates? Convert(UtilityInput input)
    {
        if (input.Reading is not ("いま" or "なう")) return null;
        var times = DatePatterns.Custom("now-time", input.Context.Settings.TimePatterns, input.Context.Now)
            ?? UtilityCandidates.Rankable("now-time", Times(input.Context.Now));
        if (input.Reading == "なう" && input.Context.Settings.NowPlayingCandidates && Songs(input.Context.NowPlaying()) is { Count: > 0 } songs)
            return times with { Candidates = [.. songs, .. times.Candidates] };
        return times;
    }

    private static (string Format, string Text)[] Times(DateTime now)
    {
        var day = UtilityConversions.WeekDays[(int)now.DayOfWeek];
        var date = $"{now.Year}年{now.Month}月{now.Day}日";
        var monthDay = $"{now.Month}月{now.Day}日";
        var slashDate = $"{now.Year:D4}/{now.Month:D2}/{now.Day:D2}";
        var clock = $"{now.Hour:D2}:{now.Minute:D2}";
        var time = $"{now.Hour}時{now.Minute}分";
        return [("HH:mm", clock), ("H時m分", time), ("午前h時m分", $"{(now.Hour < 12 ? "午前" : "午後")}{now.Hour % 12}時{now.Minute}分"),
            ("yyyy年M月d日(ddd) H時m分", $"{date}({day}) {time}"), ("M月d日(ddd) H時m分", $"{monthDay}({day}) {time}"),
            ("yyyy年M月d日(ddd) HH:mm", $"{date}({day}) {clock}"), ("yyyy/MM/dd HH:mm", $"{slashDate} {clock}"),
            ("ISO 8601", now.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture))];
    }

    /// <summary>今再生している曲の候補 (曲名 / アーティスト、曲名)。読めない・候補に出せない曲名なら空。</summary>
    private static List<string> Songs((string Title, string Artist)? playing)
    {
        if (playing is not { } song || TextChars.CandidateLine(song.Title) is not { } title) return [];
        var artist = TextChars.CandidateLine(song.Artist) ?? "";
        return artist.Length > 0 ? [$"{title} / {artist}", title, $"#NowPlaying {title} / {artist}"] : [title, $"#NowPlaying {title}"];
    }
}
