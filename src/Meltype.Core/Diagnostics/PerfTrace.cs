// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Concurrent;
using System.Diagnostics;

namespace Meltype.Diagnostics;

/// <summary>計測用 (perf/tip-latency-trace): QPC の µs と出来事を %LOCALAPPDATA%\Meltype\perf-server.log に書く。</summary>
public static class PerfTrace
{
    private static readonly ConcurrentQueue<string> Lines = new();
    private static readonly Thread Writer = StartWriter();

    public static void Mark(string what, long extra = 0)
    {
        var us = Stopwatch.GetTimestamp() * 1_000_000 / Stopwatch.Frequency;
        Lines.Enqueue($"{us}\tsrv\t{Environment.ProcessId}\t{Environment.CurrentManagedThreadId}\t{what}\t{extra}");
    }

    private static Thread StartWriter()
    {
        var thread = new Thread(() =>
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Meltype", "perf-server.log");
            while (true)
            {
                Thread.Sleep(200);
                if (Lines.IsEmpty) continue;
                using var writer = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite));
                while (Lines.TryDequeue(out var line)) writer.WriteLine(line);
            }
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "PerfTrace" };
        thread.Start();
        return thread;
    }
}
