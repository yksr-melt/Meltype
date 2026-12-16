// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Runtime.CompilerServices;

namespace Meltype.Tests;

internal static class ThreadPoolSetup
{
    // テストは並列に動き、裏の処理の答えをスレッドを止めて待つ。止まったスレッドでプールが埋まると、
    // .NET は 1 秒に 1〜2 本しか足さないので、裏の処理 (Task.Run) が始まる前にテストの待つ時間 (5 秒) が過ぎる
    [ModuleInitializer]
    internal static void Initialize()
    {
        ThreadPool.GetMinThreads(out var workers, out var io);
        ThreadPool.SetMinThreads(Math.Max(workers, 64), io);
    }
}
