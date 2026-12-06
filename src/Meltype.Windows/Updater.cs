// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Diagnostics;
using System.Security.Cryptography;
using Meltype.Diagnostics;

namespace Meltype;

/// <summary>
/// 自動更新。GitHub のリリースに新しい版があれば、同梱の update.ps1 でインストーラー (setup.exe) をダウンロードしておき、
/// 次に Meltype を起動したとき (Windows へのサインイン時) か、トレイの「更新して再起動」でインストーラーを /VERYSILENT で実行する。
/// ネットワークの処理は PowerShell に任せる (同梱の .NET ランタイムを小さく削っているため)。
/// </summary>
internal sealed class Updater : IDisposable
{
    /// <summary>最初の確認は起動の 2 分後、その後は 6 時間ごと。</summary>
    private static readonly TimeSpan FirstCheck = TimeSpan.FromMinutes(2), Interval = TimeSpan.FromHours(6);

    private const string ReadyFileName = "ready.txt";
    private static string Directory => Path.Combine(Config.AppPaths.DataDirectory, "update");
    private static string ReadyFile => Path.Combine(Directory, ReadyFileName);
    private static string ApplyingFile => Path.Combine(Directory, "applying.txt");
    internal static string InstallLog => Path.Combine(Directory, "install.log");

    /// <summary>
    /// 起動時に見つけた、前回インストールに失敗した版 (無ければ null)。トレイを出してから通知で知らせる
    /// (起動の前にダイアログを出すと、サインイン直後に OK を押すまで入力できないため)。
    /// </summary>
    internal static string? FailedVersion { get; private set; }
    private static string Script => Path.Combine(AppContext.BaseDirectory, "update.ps1");
    internal static string PowerShell => Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");

    private readonly System.Threading.Timer _timer;
    private readonly Func<bool> _enabled;
    private readonly Func<bool> _prerelease;
    private int _running;

    /// <summary>新しい版をダウンロードし終えた (UI スレッドとは限らない)。引数は版。</summary>
    public event Action<string>? Ready;

    /// <param name="prerelease">プレリリース版も更新の対象にするか (issue #1206)。</param>
    public Updater(Func<bool> enabled, Func<bool> prerelease)
    {
        _enabled = enabled;
        _prerelease = prerelease;
        _timer = new System.Threading.Timer(_ => Check(), null, FirstCheck, Interval);
    }

    /// <summary>
    /// ダウンロード済みで、今より新しい版とそのインストーラー・SHA-256 (無ければ null)。
    /// allowPrerelease は設定の「プレリリース版も自動で更新する」。OFF なら、ON の間にダウンロードしておいたプレリリース版は使わない。
    /// </summary>
    public static (string Version, string Setup, string Sha256)? Staged(bool allowPrerelease)
    {
        try
        {
            return ReadStaged(Directory, AppInfo.Version, allowPrerelease);
        }
        catch (Exception ex)
        {
            Log.Warn($"更新の状態を読めませんでした: {ex.Message}");
            return null;
        }
    }

    internal static (string Version, string Setup, string Sha256)? ReadStaged(string directory, string currentVersion, bool allowPrerelease)
    {
        var ready = Path.Combine(directory, ReadyFileName);
        if (!File.Exists(ready)) return null;
        // update.ps1 は「版 TAB SHA-256」を書く。ハッシュの無い旧形式は次の更新確認でダウンロードし直す。
        if (File.ReadAllText(ready).Split('\t') is not [var version, { Length: 64 } hash] || !hash.All(char.IsAsciiHexDigit)) return null;
        // 版からファイル名を作るので、パスに使ってよい文字だけを受け入れる。
        if (!version.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '+') ||
            !(Config.ProjectInfo.CompareVersions(version, currentVersion) > 0) ||
            (!allowPrerelease && Config.ProjectInfo.IsPrerelease(version))) return null;
        var setup = Path.Combine(directory, $"Meltype-{version}-setup.exe");
        return File.Exists(setup) ? (version, setup, hash) : null;
    }

    internal static bool MatchesSha256(Stream installer, string expected) =>
        string.Equals(Convert.ToHexString(SHA256.HashData(installer)), expected, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 起動時: ダウンロード済みの新しい版があればインストールを始める (true なら Meltype はそのまま終了する。インストーラーが新しい版を起動する)。
    /// 前回インストールに失敗していた (同じ版のまま起動した) ときは、繰り返さない。
    /// </summary>
    public static bool ApplyStagedAtStartup(Func<bool> enabled, bool allowPrerelease)
    {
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
                    FailedVersion = tried;
                    return false;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"更新の状態を読めませんでした: {ex.Message}");
        }
        return enabled() && Apply(allowPrerelease);
    }

    /// <summary>
    /// ダウンロード済みの新しい版のインストールを始める。インストーラーが動いている Meltype を終了させてから入れ替え、起動する。
    /// 登録済みの Meltype IME を更新できなければ (UAC を断った・失敗した)、インストーラーは本体も入れ替えず、前の版を起動し直す。
    /// </summary>
    public static bool Apply(bool allowPrerelease)
    {
        if (Staged(allowPrerelease) is not { } staged) return false;
        try
        {
            // ダウンロード後、実行までにファイルが変わっていないことを確かめる。起動完了までは上書き・削除を許さない。
            using var installer = File.OpenRead(staged.Setup);
            if (!MatchesSha256(installer, staged.Sha256))
            {
                Log.Warn($"Meltype {staged.Version} のインストーラーの SHA-256 が一致しません。");
                return false;
            }
            File.WriteAllText(ApplyingFile, staged.Version);
            // インストーラーが Meltype を止めるため、ここでは終了を待たない。失敗の内容は、Meltype を再起動したあとでも確認できるようにログに残す
            var start = new ProcessStartInfo(staged.Setup) { UseShellExecute = false, WorkingDirectory = Path.GetTempPath() };
            foreach (var arg in new[] { "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", $"/LOG={InstallLog}" }) start.ArgumentList.Add(arg);
            Process.Start(start);
            Log.Info($"Meltype {staged.Version} に更新します。");
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"更新を始められませんでした: {ex.Message}");
            // 始められなかったので、次の起動で「更新に失敗した」と扱わないよう消しておく
            try { File.Delete(ApplyingFile); } catch { }
            return false;
        }
    }

    /// <summary>今すぐ確認する (トレイの「更新を確認」)。結果は Ready か戻り値の文言で返す。</summary>
    public Task<string> CheckNowAsync() => AppInfo.IsPublicRelease
        ? Task.Run(() => Run() ?? "更新を確認できませんでした。")
        : Task.FromResult($"Meltype {AppInfo.Version} はテスト版です。自動更新は公開版 (1.0.0) から使えます。新しいテスト版は配布元から受け取ってください。");

    private void Check()
    {
        // 公開 (1.0.0) まではリポジトリが非公開で、確認しても見つからない (ログに 404 が残るだけ) ので確認しない
        if (!_enabled() || !AppInfo.IsPublicRelease) return;
        Run();
    }

    /// <summary>update.ps1 を実行する。戻り値は利用者に見せる結果。</summary>
    private string? Run()
    {
        if (!File.Exists(Script) || AppInfo.Version == "?") return null;
        if (Interlocked.Exchange(ref _running, 1) == 1) return null;
        try
        {
            var start = new ProcessStartInfo(PowerShell)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
            };
            foreach (var arg in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Script,
                "-Repository", AppInfo.UpdateRepository, "-CurrentVersion", AppInfo.Version, "-Directory", Directory })
            {
                start.ArgumentList.Add(arg);
            }
            if (_prerelease()) start.ArgumentList.Add("-Prerelease");
            using var process = Process.Start(start)!;
            var output = ReadOutput(process, 15 * 60 * 1000)?.Trim();
            if (output is null)
            {
                Log.Warn("更新の確認が時間内に終わりませんでした。");
                return null;
            }
            var line = output.Split('\n').LastOrDefault()?.Trim() ?? "";
            if (line.StartsWith("ready ", StringComparison.Ordinal))
            {
                var version = line[6..];
                Log.Info(_enabled() ? $"Meltype {version} をダウンロードしました。次の起動時に更新します。" : $"Meltype {version} をダウンロードしました。トレイの「更新」→「Meltype {version} に更新して再起動」で更新できます。");
                Ready?.Invoke(version);
                return $"Meltype {version} をダウンロードしました。";
            }
            if (line == "none") return $"Meltype {AppInfo.Version} は最新です。";
            Log.Warn($"更新を確認できませんでした: {line}");
            return $"更新を確認できませんでした: {(line.StartsWith("error ", StringComparison.Ordinal) ? line[6..] : line)}";
        }
        catch (Exception ex)
        {
            Log.Warn($"更新を確認できませんでした: {ex.Message}");
            return null;
        }
        finally
        {
            Volatile.Write(ref _running, 0);
        }
    }

    /// <summary>標準出力を読みながら終わるのを待つ。時間内に終わらなければ子プロセスごと終了させて null。</summary>
    internal static string? ReadOutput(Process process, int timeout)
    {
        // 先に ReadToEnd すると、PowerShell が止まったときに戻らず、時間で区切れない
        var output = process.StandardOutput.ReadToEndAsync();
        if (!process.WaitForExit(timeout))
        {
            process.Kill(entireProcessTree: true);
            return null;
        }
        return output.Result;
    }

    /// <summary>今の版より新しいか (1.3.1-pre.3 → 1.3.1-pre.4 → 1.3.1 の順)。</summary>
    private static bool IsNewer(string version) => Config.ProjectInfo.CompareVersions(version, AppInfo.Version) > 0;

    public void Dispose() => _timer.Dispose();
}
