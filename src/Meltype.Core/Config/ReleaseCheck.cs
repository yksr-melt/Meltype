// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Meltype.Config;

/// <summary>今の版より新しいリリース。WindowsSetup は Windows のインストーラー (Meltype-&lt;版&gt;-setup.exe) の URL (無ければ null)。</summary>
public sealed record Release(string Version, Uri? WindowsSetup);

/// <summary>GitHub のリリースに、今の版より新しい版があるか確かめる (どの OS も。設定アプリの「今すぐ更新を確認」と、Windows の自動更新)。</summary>
public static partial class ReleaseCheck
{
    /// <summary>新しい版を見に行く GitHub のリポジトリ (公開されている必要がある)。</summary>
    public const string Repository = "meltype/Meltype";

    /// <summary>リリースの一覧を読むのを待つ時間。インストーラーのダウンロードは数分かかるので、HttpClient の Timeout はそちらに合わせる。</summary>
    private static readonly TimeSpan ApiTimeout = TimeSpan.FromSeconds(30);

    internal static readonly HttpClient Client = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Meltype-Updater", "1"));
        return client;
    }

    /// <summary>
    /// current より新しい版のリリース (無ければ null)。prerelease なら、プレリリース版 (1.3.1-pre.4) も含めて一番新しい版を見る。
    /// 通信できない・GitHub が答えない・答えを読めないときは例外 (HttpRequestException・TaskCanceledException・JsonException・InvalidDataException) にする。
    /// </summary>
    public static async Task<Release?> FindNewerAsync(string current, bool prerelease, HttpClient? client = null, CancellationToken cancel = default)
    {
        // releases/latest はプレリリースを返さないので、プレリリースも見るときは最近のリリースから一番新しい版を選ぶ
        var url = $"https://api.github.com/repos/{Repository}/releases" + (prerelease ? "?per_page=30" : "/latest");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(ApiTimeout);
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var response = await (client ?? Client).SendAsync(request, timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false));
        var release = prerelease ? Newest(document.RootElement) : document.RootElement;
        if (release is not { } chosen) return null;
        var version = VersionOf(chosen) ?? throw new InvalidDataException($"リリースの版を読めません: {chosen.GetProperty("tag_name")}");
        if ((ProjectInfo.CompareVersions(version, current) ?? throw new InvalidDataException($"版を比べられません: {version} と {current}")) <= 0) return null;
        return new Release(version, SetupOf(chosen, version));
    }

    /// <summary>リリースの一覧から一番新しい版 (下書きと、版として読めないタグは除く)。</summary>
    private static JsonElement? Newest(JsonElement releases)
    {
        JsonElement? newest = null;
        foreach (var release in releases.EnumerateArray())
        {
            if (release.GetProperty("draft").GetBoolean() || VersionOf(release) is not { } version) continue;
            if (newest is not { } other || ProjectInfo.CompareVersions(version, VersionOf(other)!) > 0) newest = release;
        }
        return newest;
    }

    /// <summary>タグ (v1.3.1・v1.3.1-pre.4) の版。版として読めないタグは null。</summary>
    private static string? VersionOf(JsonElement release) =>
        release.GetProperty("tag_name").GetString() is { } tag && TagPattern().IsMatch(tag) ? tag.TrimStart('v') : null;

    /// <summary>Windows のインストーラーの URL。タグの版と違う版のインストーラーを入れないよう、名前が完全に一致するものだけを使う。</summary>
    private static Uri? SetupOf(JsonElement release, string version)
    {
        foreach (var asset in release.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() == $"Meltype-{version}-setup.exe")
                return new Uri(asset.GetProperty("browser_download_url").GetString()!);
        }
        return null;
    }

    [GeneratedRegex(@"^v?\d+(\.\d+){1,3}(-[0-9A-Za-z.]+)?$")]
    private static partial Regex TagPattern();
}
