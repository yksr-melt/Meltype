// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace Meltype.Conversion.Utility;

/// <summary>西暦と和暦を換算し、年だけが分かるときは誕生日の前後の年齢を出す。</summary>
internal sealed partial class EraConversion : IUtilityConversion
{
    // 元号と、元年の西暦。改元の年は前後 2 つの元号に属する (2019 年は平成 31 年と令和元年)。
    // ICU の ja-JP (JapaneseCalendar の元号名) が無い環境でも動くよう、表で持つ。
    private static readonly ImmutableArray<(string Reading, string Name, int Start)> Eras =
        [("めいじ", "明治", 1868), ("たいしょう", "大正", 1912), ("しょうわ", "昭和", 1926), ("へいせい", "平成", 1989), ("れいわ", "令和", 2019)];

    [GeneratedRegex("^(?<era>めいじ|たいしょう|しょうわ|へいせい|れいわ)?(?<year>[0-9０-９]{1,4}|がん)ねん$")]
    private static partial Regex YearReading();

    public UtilityCandidates? Convert(UtilityInput input)
    {
        if (input.Reading is not { } reading || YearReading().Match(reading) is not { Success: true } match) return null;
        var eraReading = match.Groups["era"].Value;
        var number = match.Groups["year"].Value;
        var year = number == "がん" ? 1 : UtilityConversions.Number(number);
        if (year == 0) return null;

        var result = new List<string>();
        if (eraReading.Length > 0)
        {
            var i = Eras.IndexOf(Eras.First(e => e.Reading == eraReading));
            year += Eras[i].Start - 1;
            if (i + 1 < Eras.Length && year > Eras[i + 1].Start) return null;
            result.Add(FormattableString.Invariant($"{year}年"));
        }
        else
        {
            if (number == "がん" || year < Eras[0].Start) return null;
            // 年末の元号を先に出す
            for (var i = Eras.Length - 1; i >= 0; i--)
                if (Eras[i].Start <= year && (i + 1 == Eras.Length || year <= Eras[i + 1].Start))
                    result.Add(EraYear(Eras[i], year));
        }
        var age = input.Context.Now.Year - year;
        if (age is >= 0 and <= 150)
            result.Add(age > 0 ? FormattableString.Invariant($"今年{age}歳（{age - 1}〜{age}歳）") : "今年0歳");
        return new(result, UtilityPlacement.Append);
    }

    /// <summary>西暦 year の、年末の元号での年 (2019 → 令和元年、2026 → 令和8年)。</summary>
    internal static string LatestEraYear(int year) => EraYear(Eras.Last(e => e.Start <= year), year);

    private static string EraYear((string Reading, string Name, int Start) era, int year) =>
        era.Name + (year == era.Start ? "元" : FormattableString.Invariant($"{year - era.Start + 1}")) + "年";
}
