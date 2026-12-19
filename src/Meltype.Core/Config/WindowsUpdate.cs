// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Diagnostics;
using Meltype.Diagnostics;

namespace Meltype.Config;

/// <summary>Windows のインストール版の更新の確認の結果。</summary>
public abstract record UpdateResult
{
    private UpdateResult() { }

    public sealed record UpToDate : UpdateResult;

    /// <summary>新しい版のインストーラーをダウンロードした (前にダウンロードしてあったものも)。</summary>
    public sealed record Ready(string Version) : UpdateResult;

    /// <summary>ほかのプロセス (Meltype.exe の定期の確認か設定アプリ) が確認・ダウンロードしている。</summary>
    public sealed record Busy : UpdateResult;

    public sealed record Failed(string Message) : UpdateResult;
}

/// <summary>
/// Windows のインストール版の更新。新しい版のインストーラー (setup.exe) を directory にダウンロードしておき、
/// 次に Meltype を起動したとき (Windows へのサインイン時) か、設定アプリ・更新の通知から、インストーラーを /VERYSILENT で実行する。
/// ファイルの場所と ready.txt の形式 (版 TAB インストーラーの場所) は前の版と同じにして、前の版がダウンロードしておいたインストーラーもそのまま使う。
/// </summary>
public sealed class WindowsUpdate(string directory, string currentVersion)
{
    /// <summary>このインストールの更新 (データフォルダーの update)。</summary>
    public static WindowsUpdate Installed => new(Path.Combine(AppPaths.DataDirectory, "update"), ProjectInfo.CoreVersion);

    private string ReadyFile => Path.Combine(directory, "ready.txt");
    private string ApplyingFile => Path.Combine(directory, "applying.txt");
    private string LockFile => Path.Combine(directory, "update.lock");
    public string InstallLog => Path.Combine(directory, "install.log");

    /// <summary>
    /// ダウンロード済みで、今より新しい版とそのインストーラー (無ければ null)。
    /// allowPrerelease は設定 Settings.UpdatePrerelease。OFF なら、ON の間にダウンロードしておいたプレリリース版は使わない。
    /// </summary>
    public (string Version, string Setup)? Staged(bool allowPrerelease)
    {
        try
        {
            if (!File.Exists(ReadyFile)) return null;
            var parts = File.ReadAllText(ReadyFile).Trim().Split('\t');
            if (parts.Length != 2 || !IsNewer(parts[0]) || !File.Exists(parts[1])) return null;
            if (ProjectInfo.IsPrerelease(parts[0]) && !allowPrerelease) return null;
            return (parts[0], parts[1]);
        }
        catch (Exception ex) when (DataFile.IsFileError(ex))
        {
            Log.Warn($"更新の状態を読めませんでした: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 新しい版があれば、インストーラーをダウンロードしておく。wait なら、ほかのプロセスが確認し終えるのを待ってから確かめる
    /// (設定アプリの「今すぐ更新を確認」。Meltype.exe の定期の確認は待たずに Busy を返す)。
    /// </summary>
    public async Task<UpdateResult> DownloadAsync(bool prerelease, bool wait, HttpClient? client = null, CancellationToken cancel = default)
    {
        Directory.CreateDirectory(directory);
        using var held = await Lock(wait, cancel).ConfigureAwait(false);
        if (held is null) return new UpdateResult.Busy();
        try
        {
            if (await ReleaseCheck.FindNewerAsync(currentVersion, prerelease, client, cancel).ConfigureAwait(false) is not { } release) return new UpdateResult.UpToDate();
            if (release.WindowsSetup is not { } url) return new UpdateResult.Failed($"リリース {release.Version} にインストーラーがありません。");
            var setup = Path.Combine(directory, $"Meltype-{release.Version}-setup.exe");
            var ready = $"{release.Version}\t{setup}";
            if (File.Exists(ReadyFile) && File.ReadAllText(ReadyFile).Trim() == ready && File.Exists(setup)) return new UpdateResult.Ready(release.Version);

            var download = setup + ".download";
            using (var response = await (client ?? ReleaseCheck.Client).GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                await using var file = File.Create(download);
                await response.Content.CopyToAsync(file, cancel).ConfigureAwait(false);
            }
            File.Move(download, setup, overwrite: true);
            // 前の版のインストーラーと、1.6.0 以前の Meltype が展開した zip を片付ける
            foreach (var entry in new DirectoryInfo(directory).EnumerateFileSystemInfos())
            {
                if (entry.FullName == setup || entry.Name is "ready.txt" or "applying.txt" or "install.log" or "update.lock") continue;
                try
                {
                    if (entry is DirectoryInfo folder) folder.Delete(recursive: true);
                    else entry.Delete();
                }
                catch (Exception ex) when (DataFile.IsFileError(ex))
                {
                    Log.Warn($"古い更新のファイルを消せませんでした: {ex.Message}");
                }
            }
            File.WriteAllText(ReadyFile, ready);
            Log.Info($"Meltype {release.Version} をダウンロードしました。");
            return new UpdateResult.Ready(release.Version);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidDataException || DataFile.IsFileError(ex))
        {
            Log.Warn($"更新を確認できませんでした: {ex.Message}");
            return new UpdateResult.Failed(ex.Message);
        }
    }

    /// <summary>
    /// 確認・ダウンロードを 1 つのプロセスだけにする (Meltype.exe の定期の確認と設定アプリが同じファイルに書くため)。
    /// 取れなければ、wait なら取れるまで待ち、wait でなければ null。
    /// </summary>
    private async Task<FileStream?> Lock(bool wait, CancellationToken cancel)
    {
        while (true)
        {
            try
            {
                return new FileStream(LockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (wait)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), cancel).ConfigureAwait(false);
            }
            catch (IOException)
            {
                return null;
            }
        }
    }

    /// <summary>
    /// 起動時: ダウンロード済みの新しい版があればインストールを始める (true なら Meltype はそのまま終了する。インストーラーが新しい版を起動する)。
    /// 前回インストールに失敗していた (同じ版のまま起動した) ときは、繰り返さずに failedVersion に入れる。
    /// </summary>
    public bool ApplyStagedAtStartup(bool enabled, bool allowPrerelease, out string? failedVersion)
    {
        failedVersion = null;
        try
        {
            if (File.Exists(ApplyingFile))
            {
                var tried = File.ReadAllText(ApplyingFile).Trim();
                File.Delete(ApplyingFile);
                if (IsNewer(tried))
                {
                    Log.Warn($"Meltype {tried} への更新に失敗したようです。もう一度ダウンロードするまで、自動では更新しません。");
                    File.Delete(ReadyFile);
                    failedVersion = tried;
                    return false;
                }
            }
        }
        catch (Exception ex) when (DataFile.IsFileError(ex))
        {
            Log.Warn($"更新の状態を読めませんでした: {ex.Message}");
        }
        return enabled && Apply(allowPrerelease);
    }

    /// <summary>
    /// ダウンロード済みの新しい版のインストールを始める。インストーラーが動いている Meltype・設定アプリを終了させてから入れ替え、Meltype を起動する。
    /// 登録済みの Meltype IME を更新できなければ (UAC を断った・失敗した)、インストーラーは本体も入れ替えず、前の版を起動し直す。
    /// </summary>
    public bool Apply(bool allowPrerelease)
    {
        if (Staged(allowPrerelease) is not { } staged) return false;
        try
        {
            File.WriteAllText(ApplyingFile, staged.Version);
            // インストーラーが Meltype を止めるため、ここでは終了を待たない。失敗の内容は、Meltype を再起動したあとでも確認できるようにログに残す
            var start = new ProcessStartInfo(staged.Setup) { UseShellExecute = false, WorkingDirectory = Path.GetTempPath() };
            foreach (var arg in new[] { "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", $"/LOG={InstallLog}" }) start.ArgumentList.Add(arg);
            Process.Start(start)?.Dispose();
            Log.Info($"Meltype {staged.Version} に更新します。");
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || DataFile.IsFileError(ex))
        {
            Log.Warn($"更新を始められませんでした: {ex.Message}");
            // 始められなかったので、次の起動で「更新に失敗した」と扱わないよう消しておく
            try { File.Delete(ApplyingFile); } catch (Exception e) when (DataFile.IsFileError(e)) { }
            return false;
        }
    }

    /// <summary>今の版より新しいか (1.3.1-pre.3 → 1.3.1-pre.4 → 1.3.1 の順)。</summary>
    private bool IsNewer(string version) => ProjectInfo.CompareVersions(version, currentVersion) > 0;
}
