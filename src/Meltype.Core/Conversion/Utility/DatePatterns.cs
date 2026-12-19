// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Globalization;
using System.Text;

namespace Meltype.Conversion.Utility;

/// <summary>「書式|言語タグ|暦」をセミコロンで区切った日付・時刻の候補。空欄なら組み込みを使う。</summary>
internal static class DatePatterns
{
    public static UtilityCandidates? Custom(string id, string formats, DateTime now)
    {
        if (string.IsNullOrWhiteSpace(formats)) return null;
        var candidates = new List<(string Format, string Text)>();
        foreach (var item in formats.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var fields = item.Split('|', StringSplitOptions.TrimEntries);
            if (fields.Length > 3 || fields[0].Length == 0) continue;
            try
            {
                var culture = fields.Length > 1 && fields[1].Length > 0 ? CultureInfo.GetCultureInfo(fields[1]) : CultureInfo.CurrentCulture;
                var info = culture.DateTimeFormat;
                if (fields.Length == 3 && fields[2].Length > 0)
                {
                    Calendar? calendar = fields[2] switch
                    {
                        "gregory" => new GregorianCalendar(),
                        "japanese" => new JapaneseCalendar(),
                        _ => null,
                    };
                    if (calendar is null) continue;
                    info = (DateTimeFormatInfo)info.Clone();
                    info.Calendar = calendar;
                }
                if (Render(fields[0], now, info) is { Length: > 0 } text) candidates.Add((item, text));
            }
            catch (ArgumentException)
            {
                // OS に無いロケールや、その言語で使えない暦の指定は、その候補だけを除く。
            }
        }
        return UtilityCandidates.Rankable(id, candidates);
    }

    // LDML のうち日付と時刻の基本の記号。/ と : は地域の区切り文字に置換しない。
    private static string? Render(string pattern, DateTime date, DateTimeFormatInfo info)
    {
        var value = new StringBuilder();
        var quoted = false;
        var calendar = info.Calendar;
        for (var i = 0; i < pattern.Length;)
        {
            var c = pattern[i++];
            if (c == '\'')
            {
                if (i < pattern.Length && pattern[i] == c) { value.Append(c); i++; }
                else quoted = !quoted;
                continue;
            }
            if (quoted || !char.IsAsciiLetter(c)) { value.Append(c); continue; }
            var start = i - 1;
            while (i < pattern.Length && pattern[i] == c) i++;
            var width = i - start;
            var token = c switch
            {
                'G' when width <= 4 => info.GetEraName(calendar.GetEra(date)),
                'y' when width <= 4 => (width == 2 ? calendar.GetYear(date) % 100 : calendar.GetYear(date)).ToString("D" + width, CultureInfo.InvariantCulture),
                'E' when width <= 3 => info.GetAbbreviatedDayName(date.DayOfWeek),
                'E' when width == 4 => info.GetDayName(date.DayOfWeek),
                'a' => date.Hour < 12 ? info.AMDesignator : info.PMDesignator,
                'M' when width <= 4 => date.ToString(width == 1 ? "%M" : pattern[start..i], info),
                'd' or 'H' or 'h' or 'm' or 's' when width <= 2 => date.ToString(width == 1 ? "%" + c : pattern[start..i], info),
                _ => null,
            };
            if (token is null) return null;
            value.Append(token);
        }
        return quoted ? null : value.ToString();
    }
}
