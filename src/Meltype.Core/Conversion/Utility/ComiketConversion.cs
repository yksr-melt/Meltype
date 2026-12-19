// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Immutable;
using System.Globalization;

namespace Meltype.Conversion.Utility;

/// <summary>
/// 「こみけ」に、開催中か次のコミックマーケットの回・初日までの日数・会期を出す。
/// 会期はリリースのときに tools/make-comiket.ts で dictionaries/tables/comiket.txt に書いて同梱する。使うときにネットにはつながない。
/// </summary>
internal sealed class ComiketConversion : IUtilityConversion
{
    internal sealed record Comiket(int Number, DateOnly Start, DateOnly End);

    private static readonly Lazy<ImmutableArray<Comiket>> Bundled = new(() => Parse(Libraries.Lexicon.DictionarySource.ReadEmbedded("comiket.txt")));

    /// <summary>comiket.txt (「回&lt;Tab&gt;初日&lt;Tab&gt;最終日」の行。開催順) を読む。</summary>
    internal static ImmutableArray<Comiket> Parse(string text) =>
    [
        .. text.Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && line[0] != '#')
            .Select(line => line.Split('\t') is [var number, var start, var end]
                ? new Comiket(int.Parse(number, CultureInfo.InvariantCulture), Day(start), Day(end))
                : throw new FormatException($"comiket.txt の行の形式が違います: {line}")),
    ];

    private static DateOnly Day(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    public UtilityCandidates? Convert(UtilityInput input) =>
        input.Reading == "こみけ" && Candidates(DateOnly.FromDateTime(input.Context.Now), Bundled.Value) is { } candidates
            ? new(candidates, UtilityPlacement.AfterFirst)
            : null;

    /// <summary>today に開催中か、次に開催する回の候補。同梱した会期がすべて過ぎていれば null。</summary>
    internal static List<string>? Candidates(DateOnly today, ImmutableArray<Comiket> schedule)
    {
        if (schedule.FirstOrDefault(c => today <= c.End) is not var (number, start, end)) return null;
        var name = $"C{number}";
        List<string> candidates = [name];
        if (today < start) candidates.Add($"{name}まであと{start.DayNumber - today.DayNumber}日");
        candidates.Add($"{start.Year}年{MonthDay(start)}～{MonthDay(end)}");
        return candidates;
    }

    private static string MonthDay(DateOnly date) =>
        $"{date.Month}月{date.Day}日({UtilityConversions.WeekDays[(int)date.DayOfWeek]})";
}
