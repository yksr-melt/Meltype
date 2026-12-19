// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text.Json;

namespace Meltype.Config;

/// <summary>入力している Meltype を起動したときに、設定アプリで出す画面 (C API は数で返すので、値を変えない)。</summary>
public enum StartupScreen
{
    None = 0,
    /// <summary>使い方 (設定アプリの --welcome)。</summary>
    Welcome = 1,
    /// <summary>その版のリリースノート (設定アプリの --release-notes)。</summary>
    ReleaseNotes = 2,
}

/// <summary>
/// Meltype が覚えておく状態 (state.json)。ユーザーが選ぶ設定 (config.json) とは別のファイルで、プロファイルにも入れない。
/// 変えたら <see cref="Save"/> で書く。
/// </summary>
public sealed class AppState
{
    /// <summary>初めて起動したときの「使い方」を見せたか (見せたら true にして、次からは出さない)。</summary>
    public bool WelcomeShown { get; set; }

    /// <summary>Meltype IME (TSF) が入っているのを見つけて、動作モードを Meltype IME にしたか (一度だけ切り替える。後でユーザーが戻したら、そのまま)。</summary>
    public bool TsfIntroduced { get; set; }

    /// <summary>Meltype IME を入れるかを聞いたか (Meltype IME が入る前の版から更新した人に、起動したときに一度だけ聞く)。</summary>
    public bool TsfOffered { get; set; }

    /// <summary>リリースノートを最後に見せた版 (更新したあとの初めての起動で一度だけ見せる。issue #1207)。</summary>
    public string? ReleaseNotesShown { get; set; }

    private string? _path;

    /// <summary>
    /// state.json を読む。無ければ、config.json (v8 より前は、これらの値が config.json に入っていた) から読んで、すぐに state.json に書く。
    /// config.json の移行 (<see cref="Settings.Load"/>) が古い値を消すので、それより前に呼ぶ。
    /// </summary>
    public static AppState Load(string path, string configPath)
    {
        var state = new AppState();
        if (File.Exists(path))
        {
            DataFile.Load(path, "state.json ", json => state = Parse(json));
        }
        else if (File.Exists(configPath))
        {
            var read = DataFile.Load(configPath, "config.json の状態の値", json =>
            {
                state = Parse(json);
                // 動作モードが IME 自動切替 (消した) だった: 初めて起動したときと同じく、
                // 使えれば入力方式も Meltype IME にする (TrayApplicationContext.IntroduceTsf)
                if (Settings.TopLevelStringIs(json, nameof(Settings.Mode), "AutoSwitch")) state.TsfIntroduced = false;
            });
            state._path = path;
            // 読めなかったら state.json を作らない (作ると、次の起動で移行しない)
            if (read == DataFileRead.Loaded) state.Save();
        }
        state._path = path;
        return state;
    }

    /// <summary>
    /// 入力している Meltype を起動したときに設定アプリで出す画面を決めて、出したことを state.json に残す。
    /// 初めての起動は使い方、更新したあとの初めての起動はその版のリリースノート (issue #1207)。
    /// 初めて起動した人・設定で自動表示を OFF にした人も、その版のリリースノートは見せたことにする (あとで ON に戻しても、その版のは自動では出さない)。
    /// 版が分からない (開発中のビルドの "?") ときはリリースノートを出さない。
    /// 使い方を出す前の Mac・Linux 版は <see cref="WelcomeShown"/> を書いていないので、その版から更新した人にも一度だけ使い方を出す。
    /// </summary>
    public StartupScreen TakeStartupScreen(string version, bool autoShowReleaseNotes)
    {
        if (WelcomeShown && ReleaseNotesShown == version) return StartupScreen.None;
        var firstRun = !WelcomeShown;
        var releaseNotes = !firstRun && autoShowReleaseNotes && ReleaseNotesShown != version && version != "?";
        (WelcomeShown, ReleaseNotesShown) = (true, version);
        Save();
        return firstRun ? StartupScreen.Welcome : releaseNotes ? StartupScreen.ReleaseNotes : StartupScreen.None;
    }

    /// <summary>データフォルダーの state.json を読んで <see cref="TakeStartupScreen(string, bool)"/> を呼ぶ (Mac・Linux の IME の起動)。</summary>
    public static StartupScreen TakeStartupScreenOf(string dataDirectory, string version, bool autoShowReleaseNotes) =>
        Load(Path.Combine(dataDirectory, "state.json"), Path.Combine(dataDirectory, "config.json")).TakeStartupScreen(version, autoShowReleaseNotes);

    private static AppState Parse(string json) => JsonSerializer.Deserialize(json, AppStateJsonContext.Default.AppState) ?? new AppState();

    public void Save()
    {
        if (_path is not { } path) return;
        try
        {
            DataFile.Write(path, temp => File.WriteAllText(temp, JsonSerializer.Serialize(this, AppStateJsonContext.Default.AppState)));
        }
        catch (Exception ex) when (DataFile.IsFileError(ex))
        {
            Diagnostics.Log.Warn($"state.json を保存できませんでした: {ex.Message}");
        }
    }
}
