// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Concurrent;
using System.Text;

namespace Meltype.Diagnostics;

/// <summary>
/// 作ってから <see cref="Dispose"/> までに書いた <see cref="Log"/> を、path のファイルに 1 秒ごとにまとめて追記する
/// (ログを書くスレッドでは I/O をしない)。5 MB を超えたら .old に移してから書く。
/// </summary>
public sealed class LogFile : IDisposable
{
    // ログに外部の文字列が混ざっても、孤立サロゲートだけを U+FFFD に置き換えてバッチ全体を保存する (#2668)。
    private static readonly UTF8Encoding FileEncoding = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);
    private readonly string _path;
    private readonly ConcurrentQueue<LogEntry> _queue = new();
    private readonly object _gate = new();
    private readonly Timer _timer;

    public LogFile(string path)
    {
        _path = path;
        Log.Written += _queue.Enqueue;
        _timer = new Timer(_ => Flush(), null, 1000, 1000);
    }

    public void Flush()
    {
        // タイマーと終了時などの明示的な書き出しが、同じファイルの追記・ローテーションを同時に行わないようにする。
        lock (_gate)
        {
            if (_queue.IsEmpty) return;
            var builder = new StringBuilder();
            while (_queue.TryDequeue(out var entry)) builder.AppendLine(entry.ToString());
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                if (File.Exists(_path) && new FileInfo(_path).Length > 5 * 1024 * 1024) File.Move(_path, _path + ".old", overwrite: true);
                File.AppendAllText(_path, builder.ToString(), FileEncoding);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 書けないときもタイマーから例外を漏らさず、ログへの再帰を避ける (#2667)。
            }
        }
    }

    /// <summary>
    /// path のログ (<see cref="LogEntry.ToString"/> の行) の最後の max 行。decisionsOnly なら Info 以外 (判定・警告・エラー) の行だけ。ファイルが無ければ空。
    /// 書いている Meltype が追記・.old への移動をしていても読めるように、書き込み・削除を共有して開く。
    /// </summary>
    public static string[] ReadTail(string path, int max, bool decisionsOnly)
    {
        if (!File.Exists(path)) return [];
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, FileEncoding);
        var lines = new Queue<string>(max);
        while (reader.ReadLine() is { } line)
        {
            if (decisionsOnly && LevelOf(line) is null or LogLevel.Info) continue;
            if (lines.Count == max) lines.Dequeue();
            lines.Enqueue(line);
        }
        return [.. lines];
    }

    /// <summary>
    /// <see cref="LogEntry.ToString"/> の行 (HH:mm:ss.fff [Level] 本文) の Level。本文が改行を含むときの 2 行目からは null。
    /// </summary>
    internal static LogLevel? LevelOf(string line)
    {
        const int start = 14; // 「HH:mm:ss.fff [」の長さ
        var end = line.IndexOf("] ", StringComparison.Ordinal);
        return end > start && line.AsSpan(12, 2) is " [" && Enum.TryParse<LogLevel>(line.AsSpan(start, end - start), out var level) ? level : null;
    }

    /// <summary>まだ書いていない分を書いてから、受け取るのをやめる。</summary>
    public void Dispose()
    {
        Log.Written -= _queue.Enqueue;
        _timer.Dispose();
        Flush();
    }
}
