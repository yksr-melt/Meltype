// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Meltype.Conversion.Engines;

/// <summary>
/// 変換ヘルパーとの 1 行ずつのやり取り (UTF-8。要求と応答の形は native/zenzai/meltype_zenzai_helper.cpp の先頭)。
/// <see cref="ZenzaiConverter"/> が 1 つずつ順に呼ぶ (同時には呼ばない)。テストでは偽のヘルパーに替える。
/// ヘルパーが動かない・止まった・答えないのは普通に起こるので、例外ではなく戻り値 (false・null) で返す。
/// </summary>
internal interface ILineHelper : IDisposable
{
    /// <summary>ヘルパーがあるか (動かせるかは使ってみるまで分からない)。</summary>
    bool IsInstalled { get; }

    /// <summary>動いていなければ動かす。動かせなければ false (理由はログに書く)。</summary>
    bool Start();

    /// <summary>1 行送って 1 行受け取る。動いていなければ動かしてから送る。動かせない・やり取りが切れた・応答が無ければ null。</summary>
    string? Send(string request);

    /// <summary>やり取りに失敗した。動いているヘルパーを止め、次の <see cref="Start"/> で動かし直す。</summary>
    void Reset();

    /// <summary>
    /// ヘルパーが動いているか。<see cref="Send"/> が null を返したあとに、答えが遅い (動いている) のか、終わった (落ちた・起動できない) のかを見分ける。
    /// </summary>
    bool IsRunning { get; }

}

/// <summary>
/// 同梱の変換ヘルパーを別のプロセスで動かし、標準入出力でやり取りする。ヘルパーは起動したら READY を書き、Q か標準入力の終わりで終わる。
/// Meltype が強制終了されても、標準入力が閉じるのでヘルパーは終わる。
/// </summary>
/// <param name="name">ログに書く名前。</param>
/// <param name="helperPath">ヘルパーの実行ファイル。</param>
/// <param name="arguments">ヘルパーに渡す引数。</param>
/// <param name="timeoutMs">1 行の応答を待つ時間。</param>
/// <param name="environment">ヘルパーに足す環境変数 (同じ名前の環境変数があれば、そちらを使う)。</param>
internal sealed class HelperProcess(string name, string helperPath, IReadOnlyList<string> arguments, int timeoutMs,
    IReadOnlyDictionary<string, string> environment) : ILineHelper
{
    private const int StartTimeoutMs = 10000;

    private Process? _process;

    // 要る DLL が無くて起動できない (Visual C++ のランタイムが無いなど)。起動し直しても同じなので、もう試さない
    private volatile bool _missingDependency;

    // Windows: 子プロセスを起動するあいだ、DLL が見つからないときのエラーの画面を出さない (子プロセスはこの設定を引き継ぐ)。
    // 子プロセスが引き継ぐのはプロセス全体の設定だけなので、SetThreadErrorMode では効かない。起動したらすぐ戻す
    private const uint SEM_FAILCRITICALERRORS = 0x0001;
    private const uint SEM_NOOPENFILEERRORBOX = 0x8000;

    [DllImport("kernel32.dll")]
    private static extern uint SetErrorMode(uint mode);

    [DllImport("kernel32.dll")]
    private static extern uint GetErrorMode();

    // STATUS_DLL_NOT_FOUND / STATUS_ENTRYPOINT_NOT_FOUND / STATUS_INVALID_IMAGE_FORMAT (起動のときに DLL を読み込めなかった)
    private static bool IsLoaderFailure(int exitCode) => exitCode is unchecked((int)0xC0000135) or unchecked((int)0xC0000139) or unchecked((int)0xC000007B);

    /// <summary>
    /// ヘルパーのプロセスとのやり取りで、ヘルパーのせいで起きる例外: 起動できない (Win32Exception)・
    /// 終わったプロセスを触った (Process が InvalidOperationException を投げる)・パイプが切れた (IOException・ObjectDisposedException)。
    /// この型で捕まえるのは、Process とその標準入出力を呼ぶ所だけにする (InvalidOperationException はコードの誤りでも出るので、広い範囲を囲まない)。
    /// </summary>
    private static bool IsHelperGone(Exception ex) => ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or ObjectDisposedException;

    public bool IsInstalled => File.Exists(helperPath) && !_missingDependency;


    public bool Start() => Running() is not null;

    public bool IsRunning
    {
        get
        {
            try
            {
                return _process is { HasExited: false };
            }
            catch (Exception ex) when (IsHelperGone(ex))
            {
                return false;
            }
        }
    }

    public string? Send(string request)
    {
        if (Running() is not { } process) return null;
        try
        {
            process.StandardInput.Write(request + "\n");
            process.StandardInput.Flush();
        }
        catch (Exception ex) when (IsHelperGone(ex))
        {
            // ヘルパーが終わっていて、パイプが切れていた
            Diagnostics.Log.Warn($"{name} に送れませんでした: {ex.Message}");
            return null;
        }
        var line = ReadLine(process, timeoutMs);
        if (line is null) Diagnostics.Log.Warn($"{name} が応答しませんでした ({timeoutMs}ms)。");
        return line;
    }

    public void Reset()
    {
        if (_process is not null) Stop(_process);
        _process = null;
    }

    private static void Stop(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill();
        }
        catch (Exception ex) when (IsHelperGone(ex))
        {
            // 止めるあいだに終わった
        }
        process.Dispose();
    }

    /// <summary>動いているヘルパー。動いていなければ起動して READY を待つ。起動できなければ null。</summary>
    private Process? Running()
    {
        if (_process is { HasExited: false } running) return running;
        _process?.Dispose();
        return _process = Launch();
    }

    private Process? Launch()
    {
        var info = new ProcessStartInfo(helperPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = new UTF8Encoding(false),
            WorkingDirectory = Path.GetDirectoryName(helperPath) ?? "",
        };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        foreach (var (key, value) in environment) info.Environment.TryAdd(key, value);
        Process? process;
        // 今の設定に足す (GetErrorMode で読む。SetErrorMode(0) で読むと、一瞬プロセス全体の設定が 0 になる)
        var previousMode = 0u;
        if (OperatingSystem.IsWindows())
        {
            previousMode = GetErrorMode();
            // 戻り値は以前のモード (エラーコードではない)。復元には直前に読んだモードを使う。
            _ = SetErrorMode(previousMode | SEM_FAILCRITICALERRORS | SEM_NOOPENFILEERRORBOX);
        }
        try
        {
            process = Process.Start(info);
        }
        catch (Exception ex) when (IsHelperGone(ex))
        {
            // 実行ファイルを動かせない (権限が無い・壊れている)
            Diagnostics.Log.Warn($"{name} の変換ヘルパーを起動できませんでした: {ex.Message}");
            return null;
        }
        finally
        {
            if (OperatingSystem.IsWindows()) _ = SetErrorMode(previousMode);
        }
        if (process is null) return null;
        // 標準エラーは、起動しなかったときに理由として書く最後の行だけを残す (読まないと溜まってヘルパーが止まる)
        string? lastError = null;
        process.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) lastError = e.Data; };
        process.BeginErrorReadLine();
        var ready = ReadLine(process, StartTimeoutMs);
        if (ready != "READY")
        {
            if (process.WaitForExit(1000) && IsLoaderFailure(process.ExitCode))
            {
                _missingDependency = true;
                Diagnostics.Log.Warn($"{name} の変換ヘルパーを起動できません (DLL を読み込めない: 0x{process.ExitCode:X8}。同梱の Visual C++ のランタイムが無いか壊れている)。");
            }
            else Diagnostics.Log.Warn($"{name} の変換ヘルパーが起動しませんでした: {ready ?? lastError ?? "応答なし"}");
            Stop(process);
            return null;
        }
        Diagnostics.Log.Info($"{name} の変換エンジンを起動しました。");
        return process;
    }

    /// <summary>1 行読む。時間内に答えない・終わった・パイプが切れたら null。</summary>
    private static string? ReadLine(Process process, int timeoutMs)
    {
        var task = process.StandardOutput.ReadLineAsync();
        try
        {
            return task.Wait(timeoutMs) ? task.Result : null;
        }
        catch (AggregateException ex) when (ex.InnerException is { } inner && IsHelperGone(inner))
        {
            return null;
        }
    }

    /// <summary>終わらせる (Q)。</summary>
    public void Dispose()
    {
        if (_process is not { } process) return;
        try
        {
            if (!process.HasExited)
            {
                process.StandardInput.Write("Q\n");
                process.StandardInput.Flush();
                process.WaitForExit(1000);
            }
        }
        catch (Exception ex) when (IsHelperGone(ex))
        {
            // もう終わっていた・パイプが切れていた
        }
        Stop(process);
        _process = null;
    }
}
