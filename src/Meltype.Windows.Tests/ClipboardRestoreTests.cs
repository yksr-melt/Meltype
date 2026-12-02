// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Reflection;
using System.Runtime.InteropServices;
using Meltype.Composition;
using Meltype.Config;

namespace Meltype.Tests;

internal static class ClipboardRestoreTests
{
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();

    [Test]
    public static void Dispose_RestoresClipboardWithoutWaitingForTimer()
    {
        // 貼り付けの直後 (500ms の復元タイマーが動いている間) に終了しても、元のクリップボードの中身に戻す (#2353)
        using var invoker = new Control();
        invoker.CreateControl();
        using var runtime = TestRuntime.Create();
        var composition = new CompositionService(invoker, runtime, () => new Settings());
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;

        // テストが実行者のクリップボードを上書きしないように、実行前の中身を保存して最後に戻す
        var before = CompositionService.CopyClipboard();
        try
        {
            // TryPaste と同じ状態を作る (Ctrl+V は送らない)
            Clipboard.SetText("元の中身");
            var saved = typeof(CompositionService).GetMethod("CopyClipboard", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null);
            typeof(CompositionService).GetField("_savedClipboard", flags)!.SetValue(composition, saved);
            Clipboard.SetText("確定文字列");
            typeof(CompositionService).GetField("_pastedSequence", flags)!.SetValue(composition, GetClipboardSequenceNumber());
            var timer = new System.Windows.Forms.Timer { Interval = 500 };
            timer.Start();
            typeof(CompositionService).GetField("_restoreClipboard", flags)!.SetValue(composition, timer);

            composition.Dispose();

            Assert.Equal("元の中身", Clipboard.GetText(), "終了時に、貼り付けの復元を待たずに元の中身へ戻す");
        }
        finally
        {
            if (before is not null) Clipboard.SetDataObject(before, copy: true);
            else Clipboard.Clear();
        }
    }
}
