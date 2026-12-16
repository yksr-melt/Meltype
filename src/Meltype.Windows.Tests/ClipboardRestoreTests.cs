// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Reflection;
using Meltype.Composition;
using Meltype.Config;

namespace Meltype.Tests;

/// <summary>
/// 貼り付けのあとのクリップボードの復元。テストは実行者のクリップボードを実際に書き換えるので、
/// 専用の環境 (GitHub Actions の Windows ランナー、または MELTYPE_CLIPBOARD_TESTS=1) でだけ動かす。
/// 普段の Windows でテストを流してもコピーしていた中身を失わないようにするため。
/// </summary>
public static class ClipboardRestoreTests
{
    [StaFact]
    public static void Dispose_RestoresClipboardWithoutWaitingForTimer()
    {
        // 貼り付けの直後 (500ms の復元タイマーが動いている間) に終了しても、元のクリップボードの中身に戻す (#2353)
        if (!DedicatedEnvironment()) return;
        Run(saved: "元の中身", pasted: "確定文字列", userCopied: null, expected: "元の中身", "終了時に、貼り付けの復元を待たずに元の中身へ戻す");
    }

    [StaFact]
    public static void Dispose_KeepsWhatUserCopiedAfterPaste()
    {
        // 貼り付けのあとにユーザーがコピーした中身は、古い元の中身で上書きしない (RestoreClipboard の番号の検査)
        if (!DedicatedEnvironment()) return;
        Run(saved: "元の中身", pasted: "確定文字列", userCopied: "ユーザーがコピーした文字", expected: "ユーザーがコピーした文字", "貼り付けのあとにコピーした中身を残す");
    }

    private static bool DedicatedEnvironment()
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" || Environment.GetEnvironmentVariable("MELTYPE_CLIPBOARD_TESTS") == "1") return true;
        Console.WriteLine("        クリップボードを使うので、この環境では実行しません (MELTYPE_CLIPBOARD_TESTS=1 で実行)");
        return false;
    }

    private static void Run(string saved, string pasted, string? userCopied, string expected, string message)
    {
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
            Clipboard.SetText(saved);
            typeof(CompositionService).GetField("_savedClipboard", flags)!.SetValue(composition, CompositionService.CopyClipboard());
            Clipboard.SetDataObject(CompositionService.PasteData(pasted), copy: true);
            typeof(CompositionService).GetField("_pastedSequence", flags)!.SetValue(composition, Native.GetClipboardSequenceNumber());
            if (userCopied is not null) Clipboard.SetText(userCopied);
            var timer = new System.Windows.Forms.Timer { Interval = 500 };
            timer.Start();
            typeof(CompositionService).GetField("_restoreClipboard", flags)!.SetValue(composition, timer);

            composition.Dispose();

            Assert.Equal(expected, Clipboard.GetText(), message);
        }
        finally
        {
            if (before is not null) Clipboard.SetDataObject(before, copy: true);
            else Clipboard.Clear();
        }
    }
}
