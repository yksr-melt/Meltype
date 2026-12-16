// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Diagnostics;

namespace Meltype.Input;

/// <summary>前面アプリの情報 (アプリ別設定と、保留してよいかの判断に使う)。</summary>
public sealed record AppInfo(IntPtr Window, uint ProcessId, string ProcessName, bool? IsElevated, bool IsOwnProcess, bool LooksLikeGame = false)
{
    public static AppInfo None { get; } = new(IntPtr.Zero, 0, "", false, false);
}

/// <summary>
/// 前面ウィンドウごとにプロセス名・権限をキャッシュする。
/// フックのスレッドから呼ばれるので、取得は前面ウィンドウが変わったときの 1 回だけにする。
/// </summary>
internal sealed class ForegroundTracker
{
    private static readonly uint OwnProcessId = (uint)Environment.ProcessId;
    internal static readonly bool SelfElevated = QueryElevation(Process.GetCurrentProcess().Handle) ?? false;
    private readonly object _gate = new();
    private AppInfo _current = AppInfo.None;

    /// <summary>
    /// Meltype 自身のウィンドウのうち、Meltype キーボードで入力してよいもの (ユーザー辞書・定型文・プロファイルの名前など、日本語を打つ画面)。
    /// ほかの自分のウィンドウ (設定画面など) では横取りしない。
    /// </summary>
    public static System.Collections.Concurrent.ConcurrentDictionary<IntPtr, bool> TypingAllowedWindows { get; } = new();

    /// <summary>入力してよい画面の中で、横取りしない欄 (英数のまま打つ定型文の名前・選ぶだけのドロップダウンなど)。</summary>
    public static System.Collections.Concurrent.ConcurrentDictionary<IntPtr, bool> DirectInputControls { get; } = new();

    /// <summary>
    /// Meltype 自身の画面 form でも、Meltype キーボードで日本語を打てるようにする (窓ができたら登録し、閉じたら外す)。
    /// direct の欄では横取りしない。
    /// </summary>
    public static void AllowTyping(Form form, params Control[] direct)
    {
        Track(form, TypingAllowedWindows);
        foreach (var control in direct) Track(control, DirectInputControls);
    }

    private static void Track(Control control, System.Collections.Concurrent.ConcurrentDictionary<IntPtr, bool> handles)
    {
        if (control.IsHandleCreated) handles[control.Handle] = true;
        control.HandleCreated += (_, _) => handles[control.Handle] = true;
        control.HandleDestroyed += (_, _) => handles.TryRemove(control.Handle, out _);
    }

    /// <summary>Meltype 自身のウィンドウで、入力してよい画面 (ユーザー辞書など) ではないもの。</summary>
    public static bool IsOwnWindow(IntPtr window)
    {
        if (window == IntPtr.Zero) return false;
        if (Native.GetWindowThreadProcessId(window, out var processId) == 0) return false;
        return processId == OwnProcessId && !TypingAllowedWindows.ContainsKey(window);
    }

    /// <summary>このアプリに SendInput の入力が届くか (管理者として動くアプリには、Meltype も管理者でなければ届かない: UIPI)。</summary>
    public static bool CanSendInputTo(AppInfo app) => app.IsElevated == false || SelfElevated;

    public AppInfo Current
    {
        get
        {
            var window = Native.GetForegroundWindow();
            AppInfo cached;
            lock (_gate) cached = _current;
            return cached.Window == window ? cached : Refresh(window);
        }
    }

    public AppInfo Refresh(IntPtr window)
    {
        var info = Describe(window);
        lock (_gate) _current = info;
        return info;
    }

    private static AppInfo Describe(IntPtr window)
    {
        if (window == IntPtr.Zero) return AppInfo.None;
        if (Native.GetWindowThreadProcessId(window, out var processId) == 0) return AppInfo.None;
        if (processId == OwnProcessId) return new AppInfo(window, processId, "Meltype.exe", false, !TypingAllowedWindows.ContainsKey(window));

        var name = "";
        bool? elevated = null;
        var looksLikeGame = false;
        var process = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (process != IntPtr.Zero)
        {
            try
            {
                var buffer = new char[1024];
                var size = buffer.Length;
                if (Native.QueryFullProcessImageName(process, 0, buffer, ref size))
                {
                    var path = new string(buffer, 0, size);
                    name = Path.GetFileName(path);
                    looksLikeGame = LooksLikeGame(path) || IsGameWindow(window);
                }
                elevated = QueryElevation(process);
            }
            finally
            {
                Native.CloseHandle(process);
            }
        }
        return new AppInfo(window, processId, name, elevated, false, looksLikeGame);
    }

    /// <summary>ゲームのストアのインストール先にある実行ファイルか (Steam・Epic・Riot・EA・Ubisoft・Battle.net・Xbox)。</summary>
    private static readonly string[] GameFolders =
    [
        @"\steamapps\common\", @"\Epic Games\", @"\Riot Games\", @"\EA Games\", @"\Electronic Arts\",
        @"\Ubisoft Game Launcher\games\", @"\Battle.net\", @"\XboxGames\", @"\GOG Galaxy\Games\", @"\Origin Games\",
        // 専用のランチャーから入れるゲーム (PSO2 NGS: …\PHANTASYSTARONLINE2_JP\pso2_bin\pso2.exe)
        @"\pso2_bin\",
        // ストアにないゲーム (Minecraft の Java 版など) は、フォルダーではなく、ウィンドウのクラスで見分ける (IsGameWindow)
    ];

    /// <summary>そのプロセスの実行ファイルがゲームのフォルダーにあるか。調べられなければ false。</summary>
    public static bool LooksLikeGame(uint processId) => ImagePath(processId) is { } path && LooksLikeGame(path);

    /// <summary>ゲームエンジンのウィンドウか (<see cref="IsGameWindowClass"/>)。</summary>
    public static bool IsGameWindow(IntPtr window)
    {
        var className = new char[16];
        var length = Native.GetClassName(window, className, className.Length);
        return length > 0 && IsGameWindowClass(new string(className, 0, length));
    }

    /// <summary>
    /// ゲームエンジンが作るウィンドウのクラスか。ストアにないゲームも、ランチャーや入れた場所によらず、このクラスで見分ける。
    /// GLFW30 は LWJGL 3 (GLFW。Minecraft の Java 版 1.13 から)、LWJGL は LWJGL 2 (Minecraft 1.12.2 まで)、SDL_app は SDL (Minecraft 26.3 から・Counter-Strike 2)、
    /// UnityWndClass は Unity のプレイヤー、UnrealWindow は Unreal Engine。ゲーム以外のアプリが使っても、入力欄を開いたときに入力コンテキストを結び付けるなら、
    /// チャット欄と同じく受け持つ (docs/dev/TEXT_ENTRY.md)。
    /// </summary>
    public static bool IsGameWindowClass(string className) => className is "GLFW30" or "LWJGL" or "SDL_app" or "UnityWndClass" or "UnrealWindow";

    /// <summary>
    /// shell32 の「ファイル名を指定して実行」のダイアログか。タイトルは表示言語で変わるので、打ち込む欄の ID で見分ける。
    /// 12298 は shell32 の中ではこのダイアログのコンボボックスだけが使う (Windows 11 の日本語・英語のリソースで確認)。
    /// </summary>
    public static bool IsRunDialog(IntPtr window) => ClassName(window) == "#32770" && ClassName(Native.GetDlgItem(window, 12298)) == "ComboBox";

    // 見分けるクラス名より長い名前は途中で切れるが、どれとも一致しないので困らない
    private static string ClassName(IntPtr window)
    {
        var className = new char[16];
        return new string(className, 0, Native.GetClassName(window, className, className.Length));
    }

    /// <summary>前面のウィンドウが、そのプロセスのゲームエンジンのウィンドウか。</summary>
    public static bool IsForegroundGameWindow(uint processId)
    {
        var window = Native.GetForegroundWindow();
        return window != IntPtr.Zero && Native.GetWindowThreadProcessId(window, out var foreground) != 0 &&
               foreground == processId && IsGameWindow(window);
    }

    private static string? ImagePath(uint processId)
    {
        var process = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (process == IntPtr.Zero) return null;
        try
        {
            var buffer = new char[1024];
            var size = buffer.Length;
            return Native.QueryFullProcessImageName(process, 0, buffer, ref size) ? new string(buffer, 0, size) : null;
        }
        finally
        {
            Native.CloseHandle(process);
        }
    }

    public static bool LooksLikeGame(string path) =>
        GameFolders.Any(folder => path.Contains(folder, StringComparison.OrdinalIgnoreCase)) &&
        // ランチャー本体 (Steam のクライアントなど) は除く。ストアの画面の検索欄では Meltype を使える
        !Path.GetFileName(path).Equals("steam.exe", StringComparison.OrdinalIgnoreCase) &&
        !path.Contains(@"\Launcher\", StringComparison.OrdinalIgnoreCase);

    private static bool? QueryElevation(IntPtr process)
    {
        if (!Native.OpenProcessToken(process, Native.TOKEN_QUERY, out var token)) return null;
        try
        {
            return Native.GetTokenInformation(token, Native.TokenElevation, out var elevation, sizeof(int), out _) ? elevation != 0 : null;
        }
        finally
        {
            Native.CloseHandle(token);
        }
    }
}
