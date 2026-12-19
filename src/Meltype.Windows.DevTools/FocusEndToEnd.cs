// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Diagnostics;
using Meltype.Composition;

namespace Meltype.DevTools;

/// <summary>
/// 調査用: クリックの直後に打ち始めたときのフォーカスの判定を、実際のウィンドウで確かめる。
///   Meltype.Windows.DevTools --focus-e2e
///   Meltype.Windows.DevTools --focus-e2e --pending-only (未確認のフォーカスだけを確かめる)
/// マウスを SendInput で動かしてクリックするので、数秒間このウィンドウが前面に出る (キーは送らない)。
/// フォーカスの確認とクリック直後の再確認を直接呼び、入力欄と判定するかと待ち時間を測る。
/// </summary>
internal static class FocusEndToEnd
{
    private sealed record Result(bool Captured, bool CapturedBeforeFix, bool ByRecheck, long Waited, long TotalMs, int DelayMs = 0, string Focus = "");

    public static int Run(bool pendingOnly)
    {
        Application.EnableVisualStyles();
        using var form = new Form { Text = "Meltype focus test", Width = 520, Height = 320, StartPosition = FormStartPosition.Manual, Location = new Point(200, 200), TopMost = true };
        var input = new TextBox { Left = 20, Top = 20, Width = 220 };
        var button = new Button { Left = 260, Top = 18, Width = 120, Text = "送信" };
        var password = new TextBox { Left = 20, Top = 70, Width = 220, UseSystemPasswordChar = true };
        // 調べるのが遅いアプリの代わり: フォーカスが来ると UI スレッドが 300ms 止まる (その間 UI Automation の問い合わせも返らない)
        var slow = new TextBox { Left = 20, Top = 120, Width = 220 };
        slow.Enter += (_, _) => Thread.Sleep(300);
        var slowPassword = new TextBox { Left = 260, Top = 120, Width = 220, UseSystemPasswordChar = true };
        form.Controls.AddRange([input, button, password, slow, slowPassword]);
        // 入力欄の無いウィンドウ (ゲームの代わり)
        using var game = new Form { Text = "Meltype focus test (no input)", Width = 300, Height = 200, StartPosition = FormStartPosition.Manual, Location = new Point(760, 200), TopMost = true };
        var gameButton = new Button { Left = 20, Top = 20, Width = 200, Height = 100, Text = "操作" };
        game.Controls.Add(gameButton);

        // 実行中にウィンドウが閉じ、シナリオが終わらなければ成功にしない。
        var failures = 1;
        form.Shown += (_, _) =>
        {
            if (!pendingOnly)
            {
                game.Show();
                Input.ForegroundTracker.TypingAllowedWindows[game.Handle] = true;
            }
            form.Activate();
            Input.ForegroundTracker.TypingAllowedWindows[form.Handle] = true;
            Task.Run(() =>
            {
                using var focus = new FocusInspector();
                try
                {
                    failures = pendingOnly ? PendingFocus(focus, input, slowPassword)
                        : Scenarios(focus, input, button, password, slow, gameButton) + PendingFocus(focus, input, slowPassword);
                }
                catch (Exception ex) { Console.WriteLine($"例外: {ex}"); failures++; }
                if (form.IsHandleCreated) form.BeginInvoke(() => { game.Close(); form.Close(); });
            });
        };
        Application.Run(form);
        Console.WriteLine(failures == 0 ? "すべて期待どおり" : $"期待と違った: {failures} 件");
        return failures == 0 ? 0 : 1;
    }

    private static int Scenarios(FocusInspector focus, TextBox input, Button button, TextBox password, TextBox slow, Button gameButton)
    {
        var failures = 0;
        void Expect(bool ok, string what)
        {
            Console.WriteLine($"  {(ok ? "OK " : "NG ")} {what}");
            if (!ok) failures++;
        }

        // 最初に入力欄を一度選んでおく (ふだん使っているウィンドウ = 入力欄を見たことのあるウィンドウ)
        Settle(focus, input);

        Console.WriteLine("1. ボタンから入力欄をクリックして、すぐ打つ (0・10・30 ms 後、各 10 回)");
        var results = new List<Result>();
        foreach (var delay in new[] { 0, 10, 30 })
        {
            for (var i = 0; i < 10; i++)
            {
                Settle(focus, button);
                results.Add(KeyAfterClick(focus, input, delay));
            }
        }
        Report(results);
        // 6 回流して 174/180 回 (直す前は 9/180 回)。取りこぼした 6 回は最初の 2 回の実行だけで、理由は分かっていない
        Expect(results.Count(r => r.Captured) >= 27, "30 回中 27 回以上、変換ボックスに入る");
        Expect(results.All(r => r.TotalMs <= 130), $"フックで止まった時間は最大 {results.Max(r => r.TotalMs)} ms (130 ms 以下)");

        Console.WriteLine("2. 続けて押した 2 打目は、調べ直さない");
        Settle(focus, button);
        KeyAfterClick(focus, input, 0);
        var second = focus.RecheckAfterClick(out var waited);
        Expect(!second && waited == -1, $"2 打目は待たない (waited={waited})");

        Console.WriteLine("3. 入力欄からボタンをクリックして、すぐ打つ (各 10 回)");
        results.Clear();
        foreach (var delay in new[] { 0, 10, 30 })
        {
            for (var i = 0; i < 10; i++)
            {
                Settle(focus, input);
                results.Add(KeyAfterClick(focus, button, delay));
            }
        }
        Report(results);
        Expect(results.All(r => !r.ByRecheck), "クリック直後の調べ直しで、ボタンを入力欄にしたことは無い");
        Expect(Settled(focus, button) == false, "落ち着いた後、ボタンは入力欄ではない");

        Console.WriteLine("4. 入力欄からパスワード欄をクリックして、すぐ打つ (各 10 回)");
        results.Clear();
        foreach (var delay in new[] { 0, 10, 30 })
        {
            for (var i = 0; i < 10; i++)
            {
                Settle(focus, input);
                results.Add(KeyAfterClick(focus, password, delay));
            }
        }
        Report(results);
        Expect(results.All(r => !r.ByRecheck), "クリック直後の調べ直しで、パスワード欄を入力欄にしたことは無い");
        Expect(Settled(focus, password) == false, "落ち着いた後、パスワード欄は入力欄ではない");

        Console.WriteLine("5. 調べるのが遅い所 (フォーカスが来ると 300ms 止まる) をクリックして、すぐ打つ (5 回)");
        results.Clear();
        var seconds = new List<long>();
        for (var i = 0; i < 5; i++)
        {
            Settle(focus, button);
            results.Add(KeyAfterClick(focus, slow, 0));
            var sw = Stopwatch.StartNew();
            _ = focus.CanCaptureWaiting() || focus.RecheckAfterClick(out _);
            seconds.Add(sw.ElapsedMilliseconds);
            Thread.Sleep(400);
        }
        Report(results);
        Expect(results.All(r => r.TotalMs <= 130), $"1 打目でフックが止まるのは最大 {results.Max(r => r.TotalMs)} ms (130 ms 以下)");
        Expect(seconds.All(ms => ms <= 100), $"2 打目は最大 {seconds.Max()} ms (クリック直後の待ちはしない。CanCaptureWaiting の 80 ms 以内)");

        Console.WriteLine("6. 入力欄の無いウィンドウ (ゲームの代わり) をクリックして、すぐ打つ (10 回)");
        results.Clear();
        Settle(focus, gameButton);
        for (var i = 0; i < 10; i++)
        {
            results.Add(KeyAfterClick(focus, gameButton, 0));
            Thread.Sleep(200);
        }
        Report(results);
        Expect(results.All(r => r.Waited == -1 && !r.Captured), "調べ直さず (待たず)、横取りもしない");
        Expect(results.All(r => r.TotalMs <= 5), $"フックで止まった時間は最大 {results.Max(r => r.TotalMs)} ms");
        return failures;
    }

    private static int PendingFocus(FocusInspector focus, TextBox input, TextBox slowPassword)
    {
        var failures = 0;
        void Expect(bool ok, string what)
        {
            Console.WriteLine($"  {(ok ? "OK " : "NG ")} {what}");
            if (!ok) failures++;
        }
        Console.WriteLine("7. 入力欄から、調べるのが遅いパスワード欄にフォーカスを移して、調べ終わる前に打つ");
        // Windows が別プロセスからの Activate を認めなくても前面に出るよう、最初の欄は実際にクリックする。
        Expect(Settled(focus, input), "移動の前は入力欄の判定がある");
        var blocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // UI スレッドを止めても UI Automation が答えることがあるため、調査側の先行処理を止めて未確認の状態を作る。
        focus.Enqueue(() =>
        {
            blocked.SetResult();
            resume.Task.Wait(TimeSpan.FromSeconds(5));
        });
        try
        {
            if (!blocked.Task.Wait(TimeSpan.FromSeconds(3)))
            {
                Expect(false, "フォーカスの調査が待機に入った");
                return failures;
            }
            if (!slowPassword.Invoke(() => slowPassword.Focus()))
            {
                Expect(false, "パスワード欄にフォーカスが移った");
                return failures;
            }
            // フォーカスの通知が来たものとして、調査が終わる前に判定する。
            focus.Invalidate();
            var captured = focus.CanCaptureWaiting(out var current);
            Expect(!focus.Resolved, "フォーカスの確認がまだ終わっていない");
            Expect(!captured && current is null, "確認が終わる前は前の入力欄の判定を使わない");
        }
        finally
        {
            resume.SetResult();
        }
        Expect(SpinWait.SpinUntil(() => focus.Resolved, TimeSpan.FromSeconds(3)) && !focus.CanCapture && focus.Current.IsPassword,
            "落ち着いた後、パスワード欄として確認できる");
        return failures;
    }

    /// <summary>
    /// マウスのフックがボタンを押したのを受け取り (NoteClick・Invalidate)、アプリがクリックを処理し、
    /// keyDelayMs 後にキーを押した (CanCaptureWaiting → RecheckAfterClick)。
    /// </summary>
    private static Result KeyAfterClick(FocusInspector focus, Control target, int keyDelayMs)
    {
        var point = (Point)target.Invoke(() => target.PointToScreen(new Point(target.Width / 2, target.Height / 2)));
        Cursor.Position = point;
        focus.NoteClick();
        focus.Invalidate();
        Click();
        if (keyDelayMs > 0) Thread.Sleep(keyDelayMs);
        var sw = Stopwatch.StartNew();
        var before = focus.CanCaptureWaiting();
        var waited = -1L;
        var byRecheck = !before && focus.RecheckAfterClick(out waited);
        if (before) focus.RecheckAfterClick(out _); // 使わなかったクリックを消しておく (次の回に残さない)
        return new Result(before || byRecheck, before, byRecheck, waited, sw.ElapsedMilliseconds, keyDelayMs, focus.Current.Description);
    }

    private static void Report(List<Result> results)
    {
        Console.WriteLine($"     変換ボックスに入れた {results.Count(r => r.Captured)}/{results.Count} 回" +
            $" (直す前の判定だけなら {results.Count(r => r.CapturedBeforeFix)} 回、クリック直後の調べ直しで {results.Count(r => r.ByRecheck)} 回)、" +
            $"調べ直した {results.Count(r => r.Waited >= 0)} 回 (待った時間 最大 {results.Select(r => r.Waited).DefaultIfEmpty(0).Max()} ms)、" +
            $"フックで止まった時間 平均 {results.Average(r => r.TotalMs):0.0} ms・最大 {results.Max(r => r.TotalMs)} ms");
        foreach (var r in results.Where(r => !r.Captured && r.Waited >= 0).Take(10))
            Console.WriteLine($"       入れなかった: {r.DelayMs} ms 後のキー、待った {r.Waited} ms、判定 {r.Focus}");
    }

    /// <summary>target をクリックして、フォーカスを調べ終わるまで待つ。</summary>
    private static void Settle(FocusInspector focus, Control target) => Settled(focus, target);

    private static bool Settled(FocusInspector focus, Control target)
    {
        var point = (Point)target.Invoke(() => target.PointToScreen(new Point(target.Width / 2, target.Height / 2)));
        Cursor.Position = point;
        Click();
        Thread.Sleep(400);
        focus.Invalidate();
        Thread.Sleep(300);
        return focus.CanCapture;
    }

    private static void Click()
    {
        const uint LeftDown = 0x0002, LeftUp = 0x0004;
        var inputs = new[]
        {
            new Native.INPUT { type = 0, u = new Native.InputUnion { mi = new Native.MOUSEINPUT { dwFlags = LeftDown } } },
            new Native.INPUT { type = 0, u = new Native.InputUnion { mi = new Native.MOUSEINPUT { dwFlags = LeftUp } } },
        };
        Native.SendAll(inputs, "クリック");
    }
}
