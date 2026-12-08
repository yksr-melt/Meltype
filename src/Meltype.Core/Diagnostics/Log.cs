// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Diagnostics;

public enum LogLevel { Info, Decision, Warn, Error }

public readonly record struct LogEntry(DateTime Time, LogLevel Level, string Message)
{
    public override string ToString() => $"{Time:HH:mm:ss.fff} [{Level}] {Message}";
}

/// <summary>
/// プロセスのログ。最近の <see cref="Capacity"/> 件をメモリに残す (「ログ / 判定理由」・報告)。ファイルには <see cref="LogFile"/> が書く。
/// キーボードフックのスレッドからも呼ばれるので、呼び出し側では I/O をしない。
/// </summary>
public static class Log
{
    private const int Capacity = 1000;
    private static readonly object Gate = new();
    private static readonly LogEntry[] Ring = new LogEntry[Capacity];
    private static int _next;
    private static int _count;
    private static long _version;

    public static long Version => Interlocked.Read(ref _version);

    /// <summary>書いた (書いたスレッドで呼ぶので、受け手は I/O をしない)。</summary>
    internal static event Action<LogEntry>? Written;

    /// <summary>
    /// 入力した文字 (確定した文字列・打った英字・読み・直した語) をログに出すときに使う。
    /// record (設定「ログに入力した文字を残す」 <see cref="Config.Settings.LogTypedText"/>) が false なら「(n 文字)」にする。
    /// </summary>
    public static string Text(string text, bool record) => record ? $"「{text}」" : $"({text.Length} 文字)";

    public static void Info(string message) => Write(LogLevel.Info, message);
    public static void Decision(string message) => Write(LogLevel.Decision, message);
    public static void Warn(string message) => Write(LogLevel.Warn, message);
    public static void Error(string message) => Write(LogLevel.Error, message);

    public static void Write(LogLevel level, string message)
    {
        var entry = new LogEntry(DateTime.Now, level, message);
        lock (Gate)
        {
            Ring[_next] = entry;
            _next = (_next + 1) % Capacity;
            if (_count < Capacity) _count++;
        }
        Interlocked.Increment(ref _version);
        Written?.Invoke(entry);
        if (Captured.Value is { } captured) lock (captured) captured.Add(entry);
    }

    private static readonly AsyncLocal<List<LogEntry>?> Captured = new();

    /// <summary>
    /// action の中 (同じスレッドと、そこから始めた非同期の処理) で書いたログ。
    /// テストが、並列に動くほかのテストのログと混ぜずに読む (<see cref="Snapshot"/> はプロセスのすべてのログ)。
    /// </summary>
    internal static List<LogEntry> Capture(Action action)
    {
        var previous = Captured.Value;
        var entries = new List<LogEntry>();
        Captured.Value = entries;
        try
        {
            action();
        }
        finally
        {
            Captured.Value = previous;
        }
        lock (entries) return [.. entries];
    }

    public static LogEntry[] Snapshot()
    {
        lock (Gate)
        {
            var result = new LogEntry[_count];
            var start = (_next - _count + Capacity) % Capacity;
            for (var i = 0; i < _count; i++) result[i] = Ring[(start + i) % Capacity];
            return result;
        }
    }
}
