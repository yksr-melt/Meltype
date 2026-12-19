// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Meltype.Config;

namespace Meltype.SettingsApp;

/// <summary>
/// 設定の「更新」の「今すぐ更新を確認」(どの OS も)。Windows のインストール版は新しい版をダウンロードして、その場で更新できる。
/// Mac・Linux・Windows のポータブル版は Meltype が入れ替えないので、入れ方 (<see cref="InstallSource"/>) の更新のコマンドかリリースのページを案内する。
/// </summary>
internal static class UpdateItem
{
    private static bool Installs => OperatingSystem.IsWindows() && !AppPaths.IsPortable;

    public static Border Item(Window owner, SettingsStore store)
    {
        var message = Pages.Message();
        var result = new StackPanel { Spacing = 8 };
        Button? check = null;
        check = SettingEditors.Button("確認", async () =>
        {
            check!.IsEnabled = false;
            result.Children.Clear();
            try
            {
                await Check(owner, store.Current, message, result);
            }
            finally
            {
                check.IsEnabled = true;
            }
        });
        return Pages.Item("今すぐ更新を確認", new StackPanel { Spacing = 4, Children = { message, result } }, check);
    }

    private static async Task Check(Window owner, Settings settings, TextBlock message, StackPanel result)
    {
        var current = ProjectInfo.CoreVersion;
        // 公開 (1.0.0) まではリポジトリが非公開で、確認しても見つからない
        if (!ProjectInfo.IsPublicRelease(current))
        {
            Pages.Show(message, $"Meltype {current} はテスト版です。更新の確認は公開版 (1.0.0) から使えます。新しいテスト版は配布元から受け取ってください。");
            return;
        }
        // 「プレリリース版も含める」は Windows だけ。Mac・Linux のパッケージマネージャーに出るのは正式版だけなので、正式版だけ見る
        var prerelease = OperatingSystem.IsWindows() && settings.UpdatePrerelease;
        if (Installs)
        {
            Pages.Show(message, "確認しています。新しい版があれば、ダウンロードまでするので数分かかることがあります。");
            var update = WindowsUpdate.Installed;
            switch (await update.DownloadAsync(prerelease, wait: true))
            {
                case UpdateResult.UpToDate: Pages.Show(message, $"Meltype {current} は最新です。"); break;
                case UpdateResult.Failed failed: Pages.Show(message, $"更新を確認できませんでした: {failed.Message}", error: true); break;
                case UpdateResult.Ready or UpdateResult.Busy:
                    // Busy は wait では返らない。Ready でも「プレリリース版も含める」を OFF にしていれば、ダウンロード済みのプレリリース版は使わない
                    if (update.Staged(prerelease) is not { } staged)
                    {
                        Pages.Show(message, $"Meltype {current} は最新です。");
                        break;
                    }
                    Pages.Show(message, $"Meltype {staged.Version} を準備しました。更新すると、Meltype とこの画面を閉じてから入れ替え、Meltype を起動し直します。");
                    result.Children.Add(Pages.Row(SettingEditors.Button($"Meltype {staged.Version} に更新", () =>
                    {
                        if (!update.Apply(prerelease)) Pages.Show(message, "更新を始められませんでした。ログを確認してください。", error: true);
                    })));
                    break;
                default: throw new InvalidOperationException();
            }
            return;
        }

        Pages.Show(message, "確認しています。");
        Release? release;
        try
        {
            release = await ReleaseCheck.FindNewerAsync(current, prerelease);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidDataException)
        {
            Pages.Show(message, $"更新を確認できませんでした: {ex.Message}", error: true);
            return;
        }
        if (release is null)
        {
            Pages.Show(message, $"Meltype {current} は最新です。");
            return;
        }
        if (InstallSources.Guide(InstallSources.Current) is { } guide)
        {
            Pages.Show(message, $"Meltype {release.Version} が出ています。次のコマンドで更新できます。");
            var command = new SelectableTextBlock { Text = guide.Command, FontFamily = new FontFamily("monospace"), TextWrapping = TextWrapping.Wrap };
            var copy = SettingEditors.Button("コピー", async () =>
            {
                if (TopLevel.GetTopLevel(owner)?.Clipboard is { } clipboard) await clipboard.SetTextAsync(guide.Command);
            });
            result.Children.Add(Pages.Row(command, copy));
            if (guide.After is { } after) result.Children.Add(Pages.Hint(after));
            return;
        }
        Pages.Show(message, $"Meltype {release.Version} が出ています。リリースのページからダウンロードして入れ直してください。");
        result.Children.Add(Pages.Row(SettingEditors.Button("リリースのページを開く", async () =>
        {
            if (!await owner.Launcher.LaunchUriAsync(new Uri(ProjectInfo.ReleaseUrl(release.Version))))
                Pages.Show(message, $"ブラウザーを開けませんでした。{ProjectInfo.ReleaseUrl(release.Version)} を開いてください。", error: true);
        })));
    }
}
