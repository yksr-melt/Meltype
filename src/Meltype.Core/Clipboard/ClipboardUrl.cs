// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Net;
using System.Text.RegularExpressions;

namespace Meltype.Clipboard;

internal sealed record ClipboardLinkMeta(string? Title, string? ImageUrl);

internal static partial class ClipboardUrl
{
    public static bool IsNetworkUrl(string value) =>
        value.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || value.StartsWith("http://", StringComparison.OrdinalIgnoreCase);

    public static string StripParameters(string value)
    {
        int index = value.AsSpan().IndexOfAny('?', '#');
        return index < 0 ? value : value[..index];
    }

    public static string? ExtractHost(string value)
    {
        var text = value.Trim();
        return IsNetworkUrl(text) && Uri.TryCreate(text, UriKind.Absolute, out var url) && url.Host.Length > 0 ? url.Host : null;
    }

    public static bool IsSafePreviewHttpsUrl(string value)
    {
        var text = value.Trim();
        if (!text.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            !Uri.TryCreate(text, UriKind.Absolute, out var url) || url.HostNameType != UriHostNameType.Dns)
            return false;

        // UserInfo は空の資格情報と資格情報なしを区別しない。元の authority で @ を調べる。
        var authority = text.AsSpan(8);
        var end = authority.IndexOfAny('/', '?', '#');
        if (end >= 0) authority = authority[..end];
        if (authority.IndexOfAny('@', '\\') >= 0) return false;

        var host = url.IdnHost.TrimEnd('.');
        return host.Contains('.', StringComparison.Ordinal) &&
            !host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) &&
            !host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) &&
            !host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase) &&
            !IPAddress.TryParse(host, out _);
    }

    public static bool IsPublicPreviewAddress(string value)
    {
        if (!IPAddress.TryParse(value, out var address)) return false;
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        var bytes = address.GetAddressBytes();
        byte first = bytes[0], second = bytes[1], third = bytes[2];
        // IANA の特別用途範囲を除く。IPv6 はグローバルユニキャストに限り、変換・トンネルと文書用も除外する。
        if (bytes.Length == 16)
            return address.ScopeId == 0 && first is >= 0x20 and <= 0x3f &&
                !(first == 0x20 && second == 1 && (third <= 1 || (third == 0x0d && bytes[3] == 0xb8))) &&
                !(first == 0x20 && second == 2) &&
                !(first == 0x3f && second == 0xff && third < 0x10);
        return first switch
        {
            0 or 10 or 127 or >= 224 => false,
            100 => second is < 64 or > 127,
            169 => second != 254,
            172 => second is < 16 or > 31,
            192 => second != 168 && !(second == 0 && third is 0 or 2) && !(second == 88 && third == 99),
            198 => second is not (18 or 19) && !(second == 51 && third == 100),
            203 => second != 0 || third != 113,
            _ => true,
        };
    }

    public static ClipboardLinkMeta ParseHtml(string html)
    {
        string? title = null;
        string? image = null;
        string? fallback = null;
        foreach (Match tag in MetadataTags().Matches(html))
        {
            if (tag.Groups["title"].Success)
            {
                fallback ??= PlainTitle(tag.Groups["title"].Value);
                continue;
            }
            if (!tag.Groups["meta"].Success) continue;

            var attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match attribute in Attributes().Matches(tag.Groups["meta"].Value))
                attrs[attribute.Groups["key"].Value] = attribute.Groups["value"].Value;

            attrs.TryGetValue("content", out var content);
            var name = attrs.GetValueOrDefault("property") ?? attrs.GetValueOrDefault("name");
            switch (name?.ToLowerInvariant())
            {
                case "og:title":
                case "twitter:title":
                    title ??= PlainTitle(content);
                    break;
                case "og:image":
                case "og:image:url":
                case "twitter:image":
                    image ??= WebUtility.HtmlDecode(content)?.Trim();
                    break;
            }
            if (title is not null && image is not null) break;
        }
        return new(title ?? fallback, image);
    }

    private static string? PlainTitle(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var title = Whitespace().Replace(WebUtility.HtmlDecode(Tags().Replace(value, " ")), " ").Trim();
        if (title.Length == 0) return null;
        // 途中でサロゲートペアを切ると境界の絵文字が壊れる。
        const int limit = 160;
        return title.Length <= limit ? title : title[..(char.IsHighSurrogate(title[limit - 1]) ? limit - 1 : limit)];
    }

    // 引用符内の > でタグを閉じない。コメントと script 内のメタデータは表示しない。
    [GeneratedRegex("""<!--.*?-->|<script\b[^>]*>.*?</script\s*>|<title\b[^>]*>(?<title>.*?)</title\s*>|<meta\b(?<meta>(?:[^"'<>]|"[^"]*"|'[^']*')*)>""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline, matchTimeoutMilliseconds: 250)]
    private static partial Regex MetadataTags();

    [GeneratedRegex("""(?<key>[\w:-]+)\s*=\s*(?:"(?<value>[^"]*)"|'(?<value>[^']*)'|(?<value>[^\s"'=<>]+))""",
        RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex Attributes();

    [GeneratedRegex(@"</?[a-z][^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex Tags();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex Whitespace();
}
