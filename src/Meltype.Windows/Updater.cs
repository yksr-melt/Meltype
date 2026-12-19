// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Config;

namespace Meltype;

/// <summary>
/// 自動更新の定期の確認。自動更新が ON なら、新しい版のインストーラーをダウンロードしておく (<see cref="WindowsUpdate"/>)。
/// インストールは、次に Meltype を起動したとき (Windows へのサインイン時)・更新の通知のクリック・設定アプリの「今すぐ更新を確認」で行う。
/// </summary>
internal sealed class Updater : IDisposable
{
    /// <summary>最初の確認は起動の 2 分後、その後は 6 時間ごと。</summary>
    private static readonly TimeSpan FirstCheck = TimeSpan.FromMinutes(2), Interval = TimeSpan.FromHours(6);

    /// <summary>
    /// 起動時に見つけた、前回インストールに失敗した版 (無ければ null)。トレイを出してから通知で知らせる
    /// (起動の前にダイアログを出すと、サインイン直後に OK を押すまで入力できないため)。
    /// </summary>
    internal static string? FailedVersion { get; private set; }

    private readonly System.Threading.Timer _timer;
    private readonly Func<bool> _enabled;
    private readonly Func<bool> _prerelease;

    /// <summary>新しい版をダウンロードし終えた (UI スレッドとは限らない)。引数は版。</summary>
    public event Action<string>? Ready;

    /// <param name="prerelease">プレリリース版も更新の対象にするか (issue #1206)。</param>
    public Updater(Func<bool> enabled, Func<bool> prerelease)
    {
        _enabled = enabled;
        _prerelease = prerelease;
        _timer = new System.Threading.Timer(_ => _ = Check(), null, FirstCheck, Interval);
    }

    /// <summary>起動時: ダウンロード済みの新しい版があればインストールを始める (true なら Meltype はそのまま終了する)。</summary>
    public static bool ApplyStagedAtStartup(bool enabled, bool allowPrerelease)
    {
        var applied = WindowsUpdate.Installed.ApplyStagedAtStartup(enabled, allowPrerelease, out var failed);
        FailedVersion = failed;
        return applied;
    }

    private async Task Check()
    {
        // 公開 (1.0.0) まではリポジトリが非公開で、確認しても見つからない (ログに 404 が残るだけ) ので確認しない
        if (!_enabled() || !AppInfo.IsPublicRelease) return;
        // 設定アプリが確認しているときは、そちらに任せる
        if (await WindowsUpdate.Installed.DownloadAsync(_prerelease(), wait: false).ConfigureAwait(false) is UpdateResult.Ready ready) Ready?.Invoke(ready.Version);
    }

    public void Dispose() => _timer.Dispose();
}
