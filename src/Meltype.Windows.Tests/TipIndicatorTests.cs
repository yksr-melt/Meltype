// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Meltype.Composition;
using Meltype.Config;

namespace Meltype.Tests;

public static class TipIndicatorTests
{
    [StaFact]
    public static void Indicator_TsfPositionSupportsNegativeCoordinates()
    {
        static string Request(string position) => $"{{\"thread\":1{position},\"event\":{{\"version\":{Ime.ImeHost.Version},\"type\":\"ModeToggleRequested\"}}}}";
        Assert.Equal<Point?>(new Point(-900, -120), Tip.TipRequest.Parse(Request(",\"x\":-900,\"y\":-120"))?.Anchor, "左・上のモニターの座標も保持する");
        foreach (var position in new[] { "", ",\"x\":100", ",\"x\":100,\"y\":null", ",\"x\":\"100\",\"y\":20", ",\"x\":2147483648,\"y\":20" })
        {
            var request = Tip.TipRequest.Parse(Request(position));
            Assert.True(request is not null && request.Anchor is null, "位置なし・不正な座標では、常駐側で位置を探す: " + position);
        }
        Assert.True(Tip.TipRequest.Parse("{\"op\":\"indicator\",\"thread\":1}") is null, "古い DLL の要求は読まない");

        // スムーズカーソル用のキャレット矩形 (イベント同送と位置単独通知の両方)
        var withCaret = Tip.TipRequest.Parse(Request(",\"caret\":[-400,120,-399,140]"));
        Assert.Equal<Rectangle?>(new Rectangle(-400, 120, 1, 20), withCaret?.Caret, "TSF のキャレット矩形を保持する");
        var caretOnly = Tip.TipRequest.Parse("{\"impl\":\"abc\",\"thread\":42,\"caret\":[100,200,102,218]}");
        Assert.True(caretOnly is { CaretOnly: true, Thread: 42 } && caretOnly.Caret == new Rectangle(100, 200, 2, 18), "編集後の位置単独通知を読む");
        Assert.True(Tip.TipRequest.Parse("{\"impl\":\"abc\",\"thread\":42,\"caret\":[100,200,102,200]}") is null, "高さ 0 の不正な矩形は読まない");

        Assert.True(Tip.TipRequest.Parse("{\"impl\":\"abc\",\"openSettings\":true}") is { OpenSettings: true }, "入力モードの表示の右クリックを読む");
        Assert.True(Tip.TipRequest.Parse("{\"impl\":\"abc\",\"openSettings\":1}") is null, "true でない値は読まない");
        Assert.True(Tip.TipRequest.Parse("{\"impl\":\"abc\",\"panic\":\"panicked at src/tip/ime/key.rs:1:1\"}") is { Panic: "panicked at src/tip/ime/key.rs:1:1" }, "DLL の panic を読む");
    }

    [StaFact]
    public static void Indicator_UsesTsfPositionAndExpiresWithoutTakingFocus()
    {
        using var invoker = new Control();
        invoker.CreateControl();
        using var runtime = TestRuntime.Create();
        using var composition = new Composition.CompositionService(invoker, runtime, () => new Settings());
        var indicator = (ModeIndicatorWindow)typeof(CompositionService).GetField("_indicator", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(composition)!;
        var area = Screen.PrimaryScreen!.WorkingArea;
        var anchor = new Point(area.Left + 40, area.Top + 40);
        var foreground = Native.GetForegroundWindow();
        composition.ShowMode(true, 1200, inputAnchor: anchor);
        Application.DoEvents();
        Assert.True(indicator.Visible, "通知の受付だけでなく表示まで確認する");
        Assert.Equal(new Point(anchor.X + 2, anchor.Y + 2), indicator.Location, "入力欄の左上ではなく TSF の位置を使う");
        Assert.Equal(foreground, Native.GetForegroundWindow(), "入力先のフォーカスを奪わない");

        // ON/OFF の繰り返しでも、既に表示中の同じウィンドウを更新できる。
        composition.ShowMode(false, 1200, inputAnchor: new Point(anchor.X + 30, anchor.Y + 20));
        Application.DoEvents();
        Assert.True(indicator.Visible, "2 回目も表示する");
        Assert.Equal(new Point(anchor.X + 32, anchor.Y + 22), indicator.Location);
        composition.ShowMode(true, 1200, inputAnchor: anchor);
        Application.DoEvents();
        Assert.True(indicator.Visible, "3 回目も表示する");

        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        while (indicator.Visible && elapsed.ElapsedMilliseconds < 1800)
        {
            Application.DoEvents();
            Thread.Sleep(10);
        }
        Assert.True(!indicator.Visible, "約 1.2 秒で消える");
        Assert.True(elapsed.ElapsedMilliseconds >= 1000, "表示がすぐ消えない");
    }

    [StaFact]
    public static void Indicator_IsShownWhenTheCoreSaysSo()
    {
        // 出すかは本体が state.modeIndicatorMs で決める (設定「入力モードをカーソルの近くに表示」)。TipServer は、入力スレッドが分かるときに出すだけ。
        // 表示は、前面のウィンドウが入力スレッドのものなときだけ出るので、前面のスレッドから来た要求にする
        var settings = new Settings { Mode = InputMode.Tsf, ModeIndicator = ModeIndicatorTiming.Never };
        using var invoker = new Control();
        invoker.CreateControl();
        using var runtime = TestRuntime.Create();
        using var composition = new Composition.CompositionService(invoker, runtime, () => new Settings());
        var indicator = (ModeIndicatorWindow)typeof(CompositionService).GetField("_indicator", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(composition)!;
        using var server = new Tip.TipServer(invoker, composition, environment => composition.CreateHost(environment, () => settings));
        var host = server.Connect("harness", 0);
        var foreground = WindowsIme.ImeTarget.FromForeground()?.ThreadId ?? 0;
        Assert.True(foreground != 0, "前面の入力スレッドがある");
        bool Shown(string type, uint? thread = null, string fields = "")
        {
            indicator.Hide();
            var request = Tip.TipRequest.Parse($"{{\"thread\":{thread ?? foreground},\"event\":{{\"version\":{Ime.ImeHost.Version},\"type\":\"{type}\",\"instance\":\"t1\",\"imeOpen\":true{fields}}}}}")!;
            server.Handle(host, request);
            Application.DoEvents();
            return indicator.Visible;
        }

        Assert.True(!Shown("ModeToggleRequested"), "出さない設定");
        settings.ModeIndicator = ModeIndicatorTiming.OnSwitch;
        Assert.True(Shown("ModeToggleRequested") && Shown("ModeToggleRequested"), "明示的な切り替えのたびに出す");
        Assert.True(!Shown("KeyPressed", fields: ",\"key\":{\"vk\":65,\"ch\":97}") && !Shown("StateRequested"), "切り替えでない出来事では出さない");
        Assert.True(!Shown("ModeToggleRequested", thread: 0), "入力スレッドが分からなければ出さない");
        settings.Mode = InputMode.Keyboard;
        Assert.True(!Shown("ModeToggleRequested"), "動作モードが Meltype キーボードなら、Meltype IME の切り替えでは出さない");
    }

    [StaFact]
    public static void Indicator_OnFocusIsShownOnlyAtTheTsfPosition()
    {
        // #2083: 入力欄に入った知らせに DLL が位置を付けられなかったら、表示せず、常駐側でキャレットも探さない。
        // 位置が付いた知らせ (ふつうの入力欄) と、明示的な切り替えは今までどおり出す
        var settings = new Settings { Mode = InputMode.Tsf, ModeIndicator = ModeIndicatorTiming.OnSwitchAndFocus };
        using var invoker = new Control();
        invoker.CreateControl();
        using var runtime = TestRuntime.Create();
        using var composition = new Composition.CompositionService(invoker, runtime, () => new Settings());
        var indicator = (ModeIndicatorWindow)typeof(CompositionService).GetField("_indicator", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(composition)!;
        using var server = new Tip.TipServer(invoker, composition, environment => composition.CreateHost(environment, () => settings));
        var host = server.Connect("harness", 0);
        var foreground = WindowsIme.ImeTarget.FromForeground()?.ThreadId ?? 0;
        Assert.True(foreground != 0, "前面の入力スレッドがある");
        Point? Shown(string type, string position, string fields = "")
        {
            indicator.Hide();
            var request = Tip.TipRequest.Parse($"{{\"thread\":{foreground}{position},\"event\":{{\"version\":{Ime.ImeHost.Version},\"type\":\"{type}\",\"instance\":\"t1\",\"imeOpen\":true{fields}}}}}")!;
            server.Handle(host, request);
            Application.DoEvents();
            return indicator.Visible ? indicator.Location : null;
        }
        const string entered = ",\"caret\":{\"moved\":true,\"passedKey\":0,\"focusEntered\":true}";
        // 表示は作業領域に収めるので、期待する位置も同じく収める
        Point Placed(Point anchor)
        {
            var location = new Point(anchor.X + 2, anchor.Y + 2);
            var area = Screen.FromPoint(location).WorkingArea;
            return new Point(Math.Clamp(location.X, area.Left, area.Right - indicator.Width), Math.Clamp(location.Y, area.Top, area.Bottom - indicator.Height));
        }

        var area = Screen.PrimaryScreen!.WorkingArea;
        var tsf = new Point(area.Left + 40, area.Top + 40);
        var position = $",\"x\":{tsf.X},\"y\":{tsf.Y}";
        Assert.Equal<Point?>(Placed(tsf), Shown("CaretMoved", position, entered), "入力欄に入った知らせに DLL の位置があれば、そこに出す");
        Assert.Equal<Point?>(Placed(tsf), Shown("ModeToggleRequested", position), "明示的な切り替えは今までどおり出す");

        // 知らせは、FocusInspector が新しいフォーカスを知る前に届くことがある (Steam の検索欄からメニューへ移ったとき)。
        // そのときは直前の欄 (入力欄) を調べ終えた結果が残っているが、それでも表示せず、キャレットも探さない
        var inspector = composition.Focus;
        var fields = typeof(FocusInspector);
        var stateType = fields.GetNestedType("FocusState", BindingFlags.NonPublic)!;
        // 調べ終えた結果は、調べた世代を持つ (今の世代と同じなら調べ終えている)
        var sequence = (long)fields.GetField("_focusSequence", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(inspector)!;
        fields.GetField("_state", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(inspector,
            Activator.CreateInstance(stateType, sequence, new FocusInfo(true, false, new Rectangle(area.Left + 40, area.Top + 40, 200, 24), "Edit \"名前で検索\" ()"), IntPtr.Zero));
        Assert.True(inspector is { Resolved: true, Current: { IsTextInput: true, IsPassword: false } }, "直前の欄が入力欄と判定済み");
        Assert.Equal<Point?>(null, Shown("CaretMoved", "", entered), "入力欄に入った知らせに位置が無ければ、表示しない");
        // UI Automation は、フォーカスを一度も調べていないこの FocusInspector では、キャレットを探したときにしか作らない (CaretBounds は最大 60ms 待つ)
        var searched = Stopwatch.StartNew();
        bool Searched() => fields.GetField("_automation", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(inspector) is not null ||
            (bool)fields.GetField("_automationUnavailable", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(inspector)!;
        while (!Searched() && searched.ElapsedMilliseconds < 300) Thread.Sleep(10);
        Assert.True(!Searched(), "キャレットを UI Automation・MSAA で問い合わせない");
    }
}