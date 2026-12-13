// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Immutable;
using System.Runtime.InteropServices;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Meltype.Conversion.Utility;

/// <summary>
/// ISO 8601 と UNIX 時刻を、入力された表記または現在時刻から候補にする。
/// 関数記法 (iso(…)・unix(…)・epoch(…)) は <see cref="UtilityConversions.Functions"/> から、読み (たいむすたんぷ・えぽっく) は <see cref="UtilityConversions.All"/> から呼ぶ。
/// </summary>
internal sealed partial class TimestampConversion : IUtilityConversion, IFunctionConversion
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    // 小数点のカンマは ISO 8601 が認める表記で、GNU date の -Ins が出す
    private static readonly ImmutableArray<string> ZonedFormats = ["yyyy-MM-dd'T'HH:mmK", "yyyy-MM-dd'T'HH:mm:ssK", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK", "yyyy-MM-dd'T'HH:mm:ss,FFFFFFFK"];
    private static readonly ImmutableArray<string> CalendarFormats = ["yyyy-MM-dd", "yyyyMMdd", "yyyyMMddHHmmss"];

    // .NET の時刻は 100 ナノ秒 (小数点以下 7 桁) まで。Go・Docker・Kubernetes・GNU date などが出すナノ秒 (9 桁) は、残りの桁を捨てて読む
    [GeneratedRegex(@"(?<=[.,]\d{7})\d+")]
    private static partial Regex DigitsBelowTick();

    public UtilityCandidates? Convert(UtilityInput input)
    {
        return input.Reading is "たいむすたんぷ" or "えぽっく"
            ? new(Format(new DateTimeOffset(input.Context.Now), unixFirst: false), UtilityPlacement.Append)
            : null;
    }

    public Func<UtilityContext, IReadOnlyList<FunctionCandidate>>? Parse(string name, string args, Config.Settings settings)
    {
        if (!IsName(name)) return null;
        // 引数を読めるかは今の時刻によらないので、変換を始めるかはここで決め、候補は変換を始めた時刻で作る
        if (!TryTimestamp(args, DateTime.Now, out _, out _)) return null;
        return context => TryTimestamp(args, context.Now, out var timestamp, out var numeric)
            ? Format(timestamp, !numeric && !name.Equals("iso", StringComparison.OrdinalIgnoreCase)).Select(text => new FunctionCandidate(text)).ToList()
            : [];
    }

    private static bool IsName(string raw) =>
        raw.Equals("iso", StringComparison.OrdinalIgnoreCase) ||
        raw.Equals("unix", StringComparison.OrdinalIgnoreCase) ||
        raw.Equals("epoch", StringComparison.OrdinalIgnoreCase);

    private static bool TryTimestamp(string input, DateTime now, out DateTimeOffset result, out bool numeric)
    {
        numeric = false;
        switch (input.ToLowerInvariant())
        {
            case "" or "now": result = new(now); return true;
            case "today": result = new(now.Date); return true;
            case "tomorrow": result = new(now.Date.AddDays(1)); return true;
            case "yesterday": result = new(now.Date.AddDays(-1)); return true;
        }
        if (DateTimeOffset.TryParseExact(DigitsBelowTick().Replace(input.ToUpperInvariant(), ""), ImmutableCollectionsMarshal.AsArray(ZonedFormats), Invariant, DateTimeStyles.AssumeLocal, out result)) return true;
        if (DateTime.TryParseExact(input, ImmutableCollectionsMarshal.AsArray(CalendarFormats), Invariant, DateTimeStyles.None, out var date))
        {
            result = new(date);
            return true;
        }
        if (!long.TryParse(input, NumberStyles.AllowLeadingSign, Invariant, out var value)) return false;
        numeric = true;
        // 8 桁・14 桁の実在する日付は先に扱う。その他は桁数を見て秒・ミリ秒・マイクロ秒・ナノ秒を区別する (頭の 0 は桁に数えない)。
        var digits = input.TrimStart('-', '+', '0').Length;
        try
        {
            result = digits switch
            {
                <= 10 => DateTimeOffset.FromUnixTimeSeconds(value),
                <= 13 => DateTimeOffset.FromUnixTimeMilliseconds(value),
                <= 16 => DateTimeOffset.UnixEpoch.AddTicks(checked(value * 10)),
                _ => DateTimeOffset.UnixEpoch.AddTicks(value / 100),
            };
            return true;
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or OverflowException)
        {
            return false;
        }
    }

    private static IReadOnlyList<string> Format(DateTimeOffset timestamp, bool unixFirst)
    {
        var local = timestamp.ToLocalTime();
        var seconds = timestamp.ToUnixTimeSeconds().ToString(Invariant);
        var milliseconds = timestamp.ToUnixTimeMilliseconds().ToString(Invariant);
        var localized = local.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz", Invariant);
        var utc = timestamp.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", Invariant);
        var plain = local.ToString("yyyy-MM-dd HH:mm:ss", Invariant);
        return unixFirst ? [seconds, milliseconds, localized, utc, plain] : [localized, utc, seconds, milliseconds, plain];
    }
}
