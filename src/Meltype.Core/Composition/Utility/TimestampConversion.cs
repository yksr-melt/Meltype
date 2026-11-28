// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 yksr-melt

using System.Globalization;

namespace Meltype.Composition.Utility;

/// <summary>
/// ISO 8601 と UNIX 時刻を、入力された表記または現在時刻から候補にする。
/// 関数記法 (iso(…)・unix(…)・epoch(…)) は <see cref="UtilityConversions.Functions"/> から、名前だけ・読み (たいむすたんぷ・いま) は <see cref="UtilityConversions.All"/> から呼ぶ。
/// </summary>
internal sealed class TimestampConversion : IUtilityConversion, IFunctionConversion
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    private static readonly string[] ZonedFormats = ["yyyy-MM-dd'T'HH:mm:ssK", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK"];
    private static readonly string[] CalendarFormats = ["yyyy-MM-dd", "yyyyMMdd", "yyyyMMddHHmmss", "yyyy-MM-dd HH:mm:ss"];

    public UtilityCandidates? Convert(UtilityInput input)
    {
        var now = input.Context.Now;
        var raw = CompositionText.Raw(input.Text);
        if (input.Reading is "たいむすたんぷ" or "えぽっく" || !input.Text.KanaInput && IsName(raw))
            return new(Format(new DateTimeOffset(now), unixFirst: false), UtilityPlacement.Append);
        if (input.Reading is "いま" or "なう")
            return new([now.ToString("yyyy-MM-dd'T'HH:mm:ss", Invariant)], UtilityPlacement.Append);
        return null;
    }

    public Func<DateTime, IReadOnlyList<FunctionCandidate>>? Parse(string name, string args)
    {
        if (!IsName(name)) return null;
        // 引数を読めるかは今の時刻によらないので、変換を始めるかはここで決め、候補は変換を始めた時刻で作る
        if (!TryTimestamp(args, DateTime.Now, out _, out _)) return null;
        return now => TryTimestamp(args, now, out var timestamp, out var numeric)
            ? Format(timestamp, !numeric && name != "iso").Select(text => new FunctionCandidate(text)).ToList()
            : [];
    }

    internal static bool IsName(string raw) =>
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
            case "tomorrow" when now.Date < DateTime.MaxValue.Date: result = new(now.Date.AddDays(1)); return true;
            case "yesterday" when now.Date > DateTime.MinValue: result = new(now.Date.AddDays(-1)); return true;
        }
        if (DateTimeOffset.TryParseExact(input.ToUpperInvariant(), ZonedFormats, Invariant, DateTimeStyles.AssumeLocal, out result)) return true;
        if (DateTime.TryParseExact(input, CalendarFormats, Invariant, DateTimeStyles.None, out var date))
        {
            result = new(date);
            return true;
        }
        if (!long.TryParse(input, NumberStyles.AllowLeadingSign, Invariant, out var value)) return false;
        numeric = true;
        // 8 桁・14 桁の実在する日付は先に扱う。その他は桁数を見て秒・ミリ秒・マイクロ秒・ナノ秒を区別する。
        var digits = input.TrimStart('-', '+').Length;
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
