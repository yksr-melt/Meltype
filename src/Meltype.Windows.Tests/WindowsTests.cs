// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Diagnostics;
using Meltype.Composition;
using Meltype.Config;
using Meltype.Engine;
using Meltype.Input;
using Meltype.WindowsIme;

namespace Meltype.Tests;

/// <summary>Windows 版だけのテスト。</summary>
public static class WindowsTests
{
    private sealed class RecordingKeyInjector : IKeyInjector
    {
        public List<KeyEvent> Events { get; } = [];
        public bool Inject(IReadOnlyList<KeyEvent> events)
        {
            Events.AddRange(events);
            return true;
        }
    }

    [StaFact]
    public static void Native_CharBuffersAreUnicode()
    {
        // CharSet の既定は ANSI で、char[8] が 8 バイトのバッファとして渡される。ワイド文字の API が書くと溢れてヒープが壊れる (#1559)
        var methods = typeof(Native).GetMethods(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
            .Where(m => m.GetParameters().Any(p => p.ParameterType == typeof(char[]) || p.ParameterType == typeof(System.Text.StringBuilder)))
            .ToList();
        Assert.True(methods.Count > 0, "文字のバッファを渡す関数がある");
        foreach (var method in methods)
        {
            var import = System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Runtime.InteropServices.DllImportAttribute>(method);
            Assert.Equal(System.Runtime.InteropServices.CharSet.Unicode, import?.CharSet, method.Name);
        }
    }

    [StaFact]
    public static void PopupWindows_ShowingPreservesInputFocusAndTopmost()
    {
        // 入力先にフォーカスした状態で、打ち始めやモードの表示を繰り返す。
        // 窓の表示直後に一瞬だけフォーカスを奪い、すぐ戻す場合も検出する。
        using var target = new Form();
        using var input = new TextBox();
        target.Controls.Add(input);
        target.Show();
        target.Activate();
        Assert.True(input.Focus(), "入力欄にフォーカスできる");
        Assert.True(input.Focused, "表示前の入力先");

        using var composition = new CompositionWindow();
        using var indicator = new ModeIndicatorWindow();
        var popupFocused = false;
        composition.GotFocus += (_, _) => popupFocused = true;
        indicator.GotFocus += (_, _) => popupFocused = true;
        var view = new CompositionView("あ", [], -1, false, "");
        for (var i = 0; i < 2; i++)
        {
            composition.ShowView(view, new Point(20, 20));
            Assert.True(composition.Visible && input.Focused, "変換ボックスを表示しても入力欄を維持する");
            composition.Hide();
            indicator.Flash(true, new Point(40, 40), 1200);
            Assert.True(indicator.Visible && input.Focused, "入力モード表示でも入力欄を維持する");
            indicator.Hide();
        }
        Assert.True(!popupFocused, "表示中にポップアップへフォーカスを移さない");
        const int exStyle = -20, topmost = 0x00000008;
        foreach (var popup in new Form[] { composition, indicator })
            Assert.True((Native.GetWindowLongPtr(popup.Handle, exStyle).ToInt64() & topmost) != 0, "フォーカスを奪わず最前面に出す");
    }

    [StaFact]
    public static void PopupWindows_RejectMouseActivationWithoutDiscardingMouseInput()
    {
        // Windows のマウス追跡は WS_EX_NOACTIVATE を無視して WM_MOUSEACTIVATE を送る。
        // 移動とクリックのどちらでも、変換ボックスやモード表示はフォーカスを奪わず、マウス入力は残す。
        const int mouseActivate = 0x0021, mouseMove = 0x0200, leftButtonDown = 0x0201, hitClient = 1;
        const int noActivate = 3; // MA_NOACTIVATE (MA_NOACTIVATEANDEAT ではない)
        using Form composition = new CompositionWindow();
        using Form indicator = new ModeIndicatorWindow();
        foreach (var popup in new[] { composition, indicator })
        {
            foreach (var mouseMessage in new[] { mouseMove, leftButtonDown })
            {
                var result = Native.SendMessage(popup.Handle, mouseActivate, IntPtr.Zero, (IntPtr)((mouseMessage << 16) | hitClient));
                Assert.Equal((IntPtr)noActivate, result, $"{popup.GetType().Name}: マウス入力を捨てずアクティブ化を断る");
            }
        }
    }

    [StaFact]
    public static void Main_RunsOnStaThread()
    {
        // クリップボード・UI は STA でないと動かない。Main の前にメソッドを足して、[STAThread] がそちらに付いていた (v1.2.0 の自己診断で失敗)
        var main = typeof(global::Meltype.Program).GetMethod("Main", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        Assert.True(main.IsDefined(typeof(STAThreadAttribute), false), "Main に [STAThread]");
    }

    [StaFact]
    public static void JavaGames_AreDetectedFromWindowClass()
    {
        Assert.True(ForegroundTracker.IsJava("javaw.exe") && ForegroundTracker.IsJava("java.exe"), "Java");
        Assert.True(!ForegroundTracker.IsJava("javaws.exe"), "ほかのアプリ");
        Assert.True(ForegroundTracker.IsJavaGameWindowClass("GLFW30"), "LWJGL 3 (Minecraft 1.13 から)");
        Assert.True(ForegroundTracker.IsJavaGameWindowClass("LWJGL"), "LWJGL 2 (Minecraft 1.12.2 まで)");
        Assert.True(!ForegroundTracker.IsJavaGameWindowClass("SunAwtFrame"), "ふつうの Java のアプリ (Swing)");
        Assert.True(!ForegroundTracker.IsJavaGameWindowClass("GLFW3 Helper"), "GLFW の見えないウィンドウ");
    }

    [StaFact]
    public static void Games_AreDetectedFromInstallFolder()
    {
        Assert.True(ForegroundTracker.LooksLikeGame(@"D:\SteamLibrary\steamapps\common\Apex Legends\r5apex.exe"), "Steam のゲーム");
        Assert.True(ForegroundTracker.LooksLikeGame(@"C:\Program Files\Epic Games\Fortnite\FortniteGame\Binaries\Win64\FortniteClient-Win64-Shipping.exe"), "Epic のゲーム");
        Assert.True(ForegroundTracker.LooksLikeGame(@"C:\Program Files (x86)\Ubisoft\Ubisoft Game Launcher\games\Rainbow Six Siege\RainbowSix.exe"), "Ubisoft のゲーム");
        Assert.True(ForegroundTracker.LooksLikeGame(@"C:\Program Files (x86)\SEGA\PHANTASYSTARONLINE2_JP\pso2_bin\pso2.exe"), "PSO2 NGS (専用のランチャー)");
        Assert.True(!ForegroundTracker.LooksLikeGame(@"C:\Users\a\AppData\Roaming\.minecraft\runtime\java-runtime-delta\windows-x64\java-runtime-delta\bin\javaw.exe"), "Minecraft (Java 版) はフォルダーではなくウィンドウのクラスで見分ける");
        Assert.True(!ForegroundTracker.LooksLikeGame(@"C:\Program Files\Java\jdk-21\bin\javaw.exe"), "ふつうの Java のアプリ");
        Assert.True(!ForegroundTracker.LooksLikeGame(@"C:\Program Files (x86)\Steam\steam.exe"), "Steam のクライアントは除く");
        Assert.True(!ForegroundTracker.LooksLikeGame(@"C:\Program Files\Epic Games\Launcher\Portal\Binaries\Win64\EpicGamesLauncher.exe"), "ランチャーは除く");
        Assert.True(!ForegroundTracker.LooksLikeGame(@"C:\Program Files\Microsoft VS Code\Code.exe"), "ふつうのアプリ");

        var settings = new Settings();
        Assert.True(settings.IsGame("r5apex.exe", looksLikeGame: true), "ゲームのフォルダーなら止める");
        settings.StopInGames = false;
        Assert.True(!settings.IsGame("r5apex.exe", looksLikeGame: true), "設定で OFF にしたら止めない");
        settings.AppRules.Add(new AppRule { Process = "minecraft.exe", Enabled = true, Profile = AppProfile.Game });
        Assert.True(settings.IsGame("minecraft.exe", looksLikeGame: false), "アプリ別設定で「ゲーム」にしたら止める");
    }


    [StaFact]
    public static void AllowTyping_FollowsRecreatedHandles()
    {
        // ハンドルを作り直したら (ShowInTaskbar などを変えたとき) 新しいハンドルに替え、閉じたら外す。外すときに新しいハンドルを作らない。表示はしない
        var before = (ForegroundTracker.TypingAllowedWindows.Count, ForegroundTracker.DirectInputControls.Count);
        var form = new RecreatableForm();
        var name = new RecreatableTextBox();
        form.Controls.Add(name);
        ForegroundTracker.AllowTyping(form, name);
        var (oldForm, oldName) = (form.Handle, name.Handle);
        Assert.True(ForegroundTracker.TypingAllowedWindows.ContainsKey(oldForm), "窓を登録");
        Assert.True(ForegroundTracker.DirectInputControls.ContainsKey(oldName), "欄を登録");
        form.Recreate();
        name.Recreate();
        Assert.True(form.Handle != oldForm && name.Handle != oldName, "作り直すとハンドルが変わる");
        Assert.True(!ForegroundTracker.TypingAllowedWindows.ContainsKey(oldForm) && ForegroundTracker.TypingAllowedWindows.ContainsKey(form.Handle), "窓は新しいハンドルだけ");
        Assert.True(!ForegroundTracker.DirectInputControls.ContainsKey(oldName) && ForegroundTracker.DirectInputControls.ContainsKey(name.Handle), "欄は新しいハンドルだけ");
        form.Dispose();
        Assert.True((ForegroundTracker.TypingAllowedWindows.Count, ForegroundTracker.DirectInputControls.Count) == before, "閉じたら何も残らない");
    }

    private sealed class RecreatableForm : Form
    {
        public void Recreate() => RecreateHandle();
    }

    private sealed class RecreatableTextBox : TextBox
    {
        public void Recreate() => RecreateHandle();
    }

    [StaFact]
    public static void Mozc_DoesNotRestartAfterDispose()
    {
        // 確定のあと裏で覚えさせる処理・起動直後の WarmUp が、終了 (Dispose) のあとで動くことがある。ヘルパーを起動し直さない
        var helper = Environment.GetEnvironmentVariable("MELTYPE_MOZC") is { Length: > 0 } path ? path
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "native", "mozc", "bin", "meltype_mozc_helper.exe"));
        if (!File.Exists(helper)) return; // Mozc の変換ヘルパーが無い環境
        var profile = Path.Combine(Path.GetTempPath(), $"meltype-mozc-dispose-{Environment.ProcessId}");
        static int Helpers() => System.Diagnostics.Process.GetProcessesByName("meltype_mozc_helper").Length;
        var mozc = new MozcConverter(new MozcHelperProcess(helper, profile));
        try
        {
            if (mozc.Convert(new ConversionRequest("てすと", null)) is null) return; // 起動できない環境
            mozc.Dispose();
            var before = Helpers();
            Assert.Equal(before, Helpers(), "Dispose のあとで覚えさせても、ヘルパーを起動しない");
            Assert.True(mozc.Convert(new ConversionRequest("てすと", null)) is null, "Dispose のあとは変換しない");
            Assert.Equal(before, Helpers(), "Dispose のあとで変換しても、ヘルパーを起動しない");
        }
        finally
        {
            mozc.Dispose();
            try { Directory.Delete(profile, recursive: true); } catch { }
        }
    }

    [StaFact]
    public static void KeyboardFront_CtrlAloneKeepsCompositionAndCtrlUConvertsIt()
    {
        // 保留された Ctrl の解放・再押下のあとも Ctrl+U を本体で処理し、未確定文字を確定したりアプリへ通したりしない (#2386)。
        Application.EnableVisualStyles();
        var settings = new Config.Settings { Mode = Config.InputMode.Keyboard, AutoDetection = false };
        using var form = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(80, 80), Size = new Size(300, 100) };
        using var app = new TextBox { Dock = DockStyle.Fill };
        form.Controls.Add(app);
        form.Show();
        form.Activate();
        app.Focus();
        Application.DoEvents();

        using var invoker = new Control();
        invoker.CreateControl();
        using var runtime = TestRuntime.Create(settings);
        using var composition = new Composition.CompositionService(invoker, runtime, () => settings);
        var injector = new RecordingKeyInjector();
        typeof(Composition.CompositionService).GetField("_injector", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .SetValue(composition, injector);
        using var front = new Keyboard.KeyboardFront(invoker, composition, environment => composition.CreateHost(environment, () => settings), () => null);
        front.OnForegroundChanged(form.Handle);
        front.OnTextInputEntered();
        Application.DoEvents();
        var frontType = typeof(Keyboard.KeyboardFront);

        // Focus inspection is asynchronous and unrelated here. Seed a real ImeHost composition, then
        // feed the keys under regression through the normal OnKey/Pump path using that focus snapshot.
        var host = (Ime.ImeHost)frontType.GetField("_host", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(front)!;
        var field = new Ime.ImeField { Before = "", After = "", App = "test.exe", CanRemove = true };
        frontType.GetField("_fieldAtComposition", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(front, field);
        void Seed(Ime.ImeEvent e)
        {
            var output = host.Handle(e with { Instance = "keyboard", Field = field });
            frontType.GetField("_state", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(front, output.State);
            var composing = output.Result.View is not null;
            frontType.GetField("_composing", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(front, composing);
            if (output.Result.View is { } view) composition.Show(view);
        }
        foreach (var (vk, ch) in new[] { (0x41, 'a'), (0x49, 'i'), (0x55, 'u'), (0x45, 'e'), (0x4F, 'o') })
            Seed(new Ime.ImeEvent.KeyPressed(new Ime.ImeKey { Vk = vk, Ch = ch }));

        void QueueKey(int vk, bool up = false)
        {
            var scan = vk switch { VirtualKeys.LControl => 0x1D, 0x49 => 0x17, 0x55 => 0x16, 0x45 => 0x12, 0x4F => 0x18, 0x41 => 0x1E, _ => 0 };
            var key = new KeyEvent(vk, scan,
                Extended: false, IsUp: up, Injected: false, TimeMs: Environment.TickCount64);
            Assert.True(front.OnKey(key), $"変換中のキーをキューに入れる: 0x{vk:X2} {(up ? "解放" : "押下")}");
        }
        void Pump() => Application.DoEvents();

        var window = (Composition.CompositionWindow)typeof(Composition.CompositionService)
            .GetField("_window", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(composition)!;
        CompositionView? View() => (CompositionView?)typeof(Composition.CompositionWindow)
            .GetField("_view", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window);
        string? Showing() => window.Visible ? View()?.Text : null;

        try
        {
            form.Activate();
            app.Focus();
            Application.DoEvents();
            Assert.Equal("あいうえお", Showing(), "実際の Pump 後に未確定のひらがなが表示される");
            QueueKey(VirtualKeys.LControl);
            QueueKey(VirtualKeys.LControl, up: true);
            Pump();
            Assert.Equal("あいうえお", Showing(), "Ctrl 単独では未確定文字を確定しない");
            Assert.True(injector.Events.Any(e => e.Vk == VirtualKeys.LControl), "Ctrl 単独はアプリへ送り直す");

            QueueKey(VirtualKeys.LControl);
            QueueKey(0x49);
            QueueKey(0x49, up: true);
            QueueKey(VirtualKeys.LControl, up: true);
            Pump();
            Assert.Equal("アイウエオ", Showing(), "Ctrl+I は同じ未確定文字をカタカナにする");

            QueueKey(VirtualKeys.LControl);
            QueueKey(VirtualKeys.LControl, up: true);
            Pump();
            Assert.Equal("アイウエオ", Showing(), "Ctrl 単独ではカタカナも確定しない");
            QueueKey(VirtualKeys.LControl);
            QueueKey(VirtualKeys.LControl, up: true);
            QueueKey(VirtualKeys.LControl);
            QueueKey(0x55);
            QueueKey(0x55, up: true);
            QueueKey(VirtualKeys.LControl, up: true);
            Pump();
            Assert.Equal("あいうえお", Showing(), "Ctrl の解放・再押下後の Ctrl+U が未確定文字をひらがなに戻す");
            Assert.True(!injector.Events.Any(e => e.Vk == 0x55), "Ctrl+U をアプリへ送り直さない");
            Assert.Equal("", app.Text, "変換中の文字をアプリへ確定入力しない");
        }
        finally
        {
            // Stop() は未確定文字を確定するため、入力先が失われたときの破棄経路を通してから Dispose する。
            front.OnForegroundChanged(IntPtr.Zero);
            Application.DoEvents();
            Assert.Equal("", app.Text, "未確定文字を破棄しても前面アプリへ入力しない");
        }
    }

    [StaFact]
    public static void Line_RechecksStaleFocusOnKey()
    {
        // 起動直後の LINE は、入力欄の通知が来ず「入力欄ではない」のままキーが素通しになる。打った時点で調べ直す。
        Assert.True(Keyboard.KeyboardFront.RechecksStaleFocus("LINE.exe"), "LINE は打鍵時に入力欄を調べ直す");
        Assert.True(Keyboard.KeyboardFront.RechecksStaleFocus("line.EXE"), "大小文字は無視");
        Assert.True(Keyboard.KeyboardFront.RechecksStaleFocus("firefox.exe"), "ブラウザーは今までどおり");
        Assert.True(!Keyboard.KeyboardFront.RechecksStaleFocus("notepad.exe"), "関係ないアプリは調べ直さない");
        Assert.True(!Keyboard.KeyboardFront.RechecksStaleFocus(null), "プロセス名が無いときは調べ直さない");
    }

    [StaFact]
    public static void SettingsChange_ActivatesTsfOnlyWhenSwitchingToIt()
    {
        // トレイでも設定アプリでも、動作モードを Meltype IME に変えたら入力方式も Meltype IME にする。
        Assert.True(MeltypeEngine.SwitchesToTsf(InputMode.Keyboard, InputMode.Tsf), "Meltype キーボードから");
        Assert.True(!MeltypeEngine.SwitchesToTsf(InputMode.Tsf, InputMode.Tsf), "ほかの設定だけ変えたときは切り替えない");
        Assert.True(!MeltypeEngine.SwitchesToTsf(InputMode.Keyboard, InputMode.Keyboard), "Meltype IME を使えずに元のモードに戻したときは切り替えない");
        Assert.True(!MeltypeEngine.SwitchesToTsf(InputMode.Tsf, InputMode.Keyboard), "Meltype IME から外したときは切り替えない");
    }

    [StaFact]
    public static void ModifierState_UsesTheLatestPendingTransitionForThatSide()
    {
        var left = new KeyEvent(VirtualKeys.LShift, 0x2A, false, false, false, 0);
        var right = new KeyEvent(VirtualKeys.RShift, 0x36, false, false, false, 0);
        var leftUp = left with { IsUp = true };
        Assert.True(!Keyboard.KeyboardFront.ModifierAfterPendingKeys(left.Vk, true, [leftUp]), "OS が押下中でも、保留した解放を優先する");
        Assert.True(Keyboard.KeyboardFront.ModifierAfterPendingKeys(left.Vk, false, [left]), "OS に見えない保留中の押下も使う");
        Assert.True(Keyboard.KeyboardFront.ModifierAfterPendingKeys(right.Vk, true, [left, leftUp]), "左を離しても押したままの右を保持する");
        Assert.True(Keyboard.KeyboardFront.ModifierAfterPendingKeys(left.Vk, true, [leftUp, right, left]), "再押下が解放より後なら押下中");

        var genericRightUp = right with { Vk = VirtualKeys.Shift, IsUp = true };
        Assert.True(!Keyboard.KeyboardFront.ModifierAfterPendingKeys(right.Vk, true, [genericRightUp]), "汎用 Shift の解放もスキャンコードで右に反映する");
        Assert.True(Keyboard.KeyboardFront.ModifierAfterPendingKeys(left.Vk, true, [genericRightUp]), "右の汎用 Shift を離しても左は押下中");
        var genericLeftDown = left with { Vk = VirtualKeys.Shift, Scan = 0 };
        Assert.True(Keyboard.KeyboardFront.ModifierAfterPendingKeys(left.Vk, false, [genericLeftDown]), "スキャンコードのない汎用 Shift は左として扱う");

        var ctrl = new KeyEvent(VirtualKeys.Control, 0x1D, true, false, true, 0);
        var alt = new KeyEvent(VirtualKeys.Menu, 0x38, false, false, true, 0);
        Assert.True(Keyboard.KeyboardFront.ModifierAfterPendingKeys(VirtualKeys.RControl, false, [ctrl]), "拡張フラグのある汎用 Ctrl は右");
        Assert.True(Keyboard.KeyboardFront.ModifierAfterPendingKeys(VirtualKeys.LMenu, false, [alt]), "拡張フラグのない汎用 Alt は左");
    }

    [StaFact]
    public static void SettingsChange_ReportsTsfUnavailableOnlyWhenChosen()
    {
        // 設定アプリで動作モードを Meltype IME にしても、使えなければ Running は Meltype キーボードになる。
        // Running で比べていたので、登録を聞けなかった
        // 動作モードの既定は Meltype IME なので、Meltype キーボードから選び直す
        using var engine = new MeltypeEngine(TestRuntime.Create(new Settings { Mode = InputMode.Keyboard }));
        var reported = 0;
        engine.TsfUnavailable += () => reported++;
        engine.EditSettings(settings => settings.Mode = InputMode.Tsf);
        var expected = Tip.TipServer.IsUsable ? 0 : 1;
        Assert.Equal(expected, reported, "Meltype IME を選んだ");
        engine.EditSettings(settings => settings.AutoDetection = !settings.AutoDetection);
        Assert.Equal(expected, reported, "ほかの設定を変えただけでは知らせ直さない");
    }

    [StaFact]
    public static void Engine_SavesKeyboardWhenTsfIsKnownUnusable()
    {
        // 使えない Meltype IME を config.json に残すと、設定アプリに「Meltype IME」と出て、選び直しても登録を聞かれない (#2547)
        using var engine = new MeltypeEngine(TestRuntime.Create(new Settings { Mode = InputMode.Tsf }));
        var expected = Tip.TipServer.IsKnownUnusable ? InputMode.Keyboard : InputMode.Tsf;
        Assert.Equal(expected, engine.Settings.Mode, "config.json の動作モード");
    }

    [StaFact]
    public static void Hook_PassesThroughKeysFromLowerIntegrityLevel()
    {
        // 整合性レベルの低いプロセスが送ったキーを Meltype が送り直すと、UIPI を越える。設定や遠隔操作の接続にかかわらず通す
        static Native.KBDLLHOOKSTRUCT Key(uint flags, UIntPtr extra = default) => new() { vkCode = 0x41, flags = flags, dwExtraInfo = extra };
        Assert.True(Input.KeyboardMonitor.PassesThrough(Key(Native.LLKHF_INJECTED | Native.LLKHF_LOWER_IL_INJECTED)), "低い整合性レベルから送られたキー");
        Assert.True(Input.KeyboardMonitor.PassesThrough(Key(Native.LLKHF_INJECTED | Native.LLKHF_LOWER_IL_INJECTED | Native.LLKHF_UP)), "低い整合性レベルから送られたキーの解放");
        Assert.True(Input.KeyboardMonitor.PassesThrough(Key(Native.LLKHF_INJECTED, Input.KeyboardMonitor.InjectedMarker)), "Meltype 自身が送り直したキー");
        Assert.True(!Input.KeyboardMonitor.PassesThrough(Key(Native.LLKHF_INJECTED)), "同じ整合性レベルのソフト (遠隔操作など) が送ったキーは判定する");
        Assert.True(!Input.KeyboardMonitor.PassesThrough(Key(0)), "手で打ったキー");
    }

    [StaFact]
    public static void AltTap_ReleaseIsSentAfterMaskKey()
    {
        // 右 Alt (拡張キー) の単独押しの解放: 0xE8 の押下・解放のあとに、解放をそのまま送り直す (先に解放が届くとメニューバーに移る)
        var release = new KeyEvent(VirtualKeys.RMenu, 0x38, Extended: true, IsUp: true, Injected: false, TimeMs: 0);
        var events = Keyboard.KeyboardFront.MaskedAltRelease(release);
        Assert.Equal(3, events.Length);
        Assert.True(events[0] is { Vk: 0xE8, IsUp: false } && events[1] is { Vk: 0xE8, IsUp: true }, "先に 0xE8 を押して離す");
        Assert.True(events[2] is { Vk: VirtualKeys.RMenu, Scan: 0x38, Extended: true, IsUp: true }, "解放は右 Alt の拡張キーのまま");
    }

    [StaFact]
    public static void Commit_ModifierReleaseMasksCtrlTapAndPreservesPhysicalKeys()
    {
        var held = new KeyEvent[]
        {
            new(0xA3, 0, true, false, false, 0),
            new(0xA0, 0, false, false, false, 0),
        };
        var release = Keyboard.KeyboardFront.ModifierRelease(held);
        Assert.Equal(4, release.Count);
        Assert.Equal(0xE8, release[0].Vk);
        Assert.True(release[0].IsDown && release[1].IsUp, "修飾キーの解放前にマスクキーを送る");
        Assert.Equal(held[0] with { IsUp = true }, release[2]);
        Assert.Equal(held[1] with { IsUp = true }, release[3]);
        Assert.Empty(Keyboard.KeyboardFront.ModifierRelease([]));
    }

    [StaFact]
    public static void FocusLog_TrimmingDoesNotSplitSurrogatePairs()
    {
        const string supplementary = "\U0001F9E0";
        var fits = new string('a', 28) + supplementary;
        var crossesBoundary = new string('a', 29);

        Assert.Equal(fits, FocusInspector.TrimElementName(fits), "上限内の補助平面文字はそのまま残す");
        Assert.Equal(fits + "…", FocusInspector.TrimElementName(fits + "入力欄"), "切り詰めても上限内のサロゲートペアは残す");
        Assert.Equal(crossesBoundary + "…", FocusInspector.TrimElementName(crossesBoundary + supplementary + "入力欄"), "上限をまたぐペアは途中で切らない");
    }

    [StaFact]
    public static void FirefoxText_KeepsTheLineBreakBeforeTheCurrentParagraph()
    {
        // #2154: Firefox が返した、キャレットの前の文字と、今の段落のキャレットまでの文字
        const string url = "https://example.com/abc";
        Assert.Equal(url + "\n", UiAutomation.Element.WithLineBreak(url, ""), "URL の次の、まだ打っていない行");
        Assert.Equal(url + "\nxy", UiAutomation.Element.WithLineBreak(url + "xy", "xy"), "URL の次の行で打った文字の後ろ");
        Assert.Equal(url + "\n", UiAutomation.Element.WithLineBreak(url + "\n", ""), "改行があれば足さない");
        Assert.Equal(url, UiAutomation.Element.WithLineBreak(url, url), "URL と同じ行");
        Assert.Equal("", UiAutomation.Element.WithLineBreak("", ""), "空の欄");
    }

    [StaFact]
    public static void FirstLetter_AfterClickAndAutofill()
    {
        // クリックの直後 (1 秒以内) の打ち始めだけ、フォーカスを調べ直す
        Assert.True(Composition.FocusInspector.IsRightAfterClick(1500, 1000), "クリックの 0.5 秒後");
        Assert.True(!Composition.FocusInspector.IsRightAfterClick(2500, 1000), "クリックの 1.5 秒後は調べ直さない");
        Assert.True(!Composition.FocusInspector.IsRightAfterClick(1500, 0), "クリックしていない (1 回使った後) は調べ直さない");

        // Chrome・Edge・Vivaldi のフォームの自動入力の候補の行は、入力欄として扱う
        Assert.True(Composition.FocusInspector.IsSuggestionRow("PopupRowContentView"), "自動入力の候補");
        Assert.True(Composition.FocusInspector.IsSuggestionRow("OmniLinkItem"), "Vivaldi のアドレスバーの候補");
        Assert.True(!Composition.FocusInspector.IsSuggestionRow("PopupView"), "候補の行ではない");

        // 候補を閉じた直後の、種類も名前も無い要素: 同じウィンドウで直前 (2 秒以内) が候補の行なら、入力欄として扱う
        var row = new Composition.FocusInfo(true, false, null, "候補", "35000", "PopupRowContentView");
        Assert.True(Composition.FocusInspector.KeepsPreviousTextInput(0, "", "", row, sameForeground: true, sincePreviousMs: 660), "候補の行の 0.7 秒後");
        Assert.True(!Composition.FocusInspector.KeepsPreviousTextInput(0, "", "", row, sameForeground: true, sincePreviousMs: 2500), "候補の行から 2 秒より後");
        Assert.True(!Composition.FocusInspector.KeepsPreviousTextInput(0, "", "", row, sameForeground: false, sincePreviousMs: 100), "別のウィンドウ");
        Assert.True(!Composition.FocusInspector.KeepsPreviousTextInput(0, "", "", new Composition.FocusInfo(true, false, null, "Edit", "", "Edit"), sameForeground: true, sincePreviousMs: 100), "直前がふつうの入力欄 (候補を閉じた直後ではない)");
        Assert.True(!Composition.FocusInspector.KeepsPreviousTextInput(0, "", "", new Composition.FocusInfo(true, false, null, "直前の入力欄のまま"), sameForeground: true, sincePreviousMs: 100), "直前がこの判定で入力欄にした要素 (引き継ぎは続かない)");
        Assert.True(!Composition.FocusInspector.KeepsPreviousTextInput(0, "", "", new Composition.FocusInfo(true, true, null, "候補", "", "PopupRowContentView"), sameForeground: true, sincePreviousMs: 100), "直前がパスワード");
        Assert.True(!Composition.FocusInspector.KeepsPreviousTextInput(50000, "", "", row, sameForeground: true, sincePreviousMs: 100), "ボタン (種類のある要素)");
        Assert.True(!Composition.FocusInspector.KeepsPreviousTextInput(0, "メニュー", "", row, sameForeground: true, sincePreviousMs: 100), "名前のある要素");
        Assert.True(!Composition.FocusInspector.KeepsPreviousTextInput(0, "", "Chrome_WidgetWin_1", row, sameForeground: true, sincePreviousMs: 100), "クラス名のある要素");
    }

    [StaFact]
    public static void RecheckStale_CooldownIsPerForegroundWindow()
    {
        // ブラウザーで再確認した直後に LINE へ移っても、共有クールダウンで抑止されない
        var browser = new IntPtr(0x100);
        var line = new IntPtr(0x200);
        Assert.True(Composition.FocusInspector.RecheckCooldownActive(browser, browser, 500, 0, 1000), "同じウィンドウは 1 秒以内なら抑止");
        Assert.True(!Composition.FocusInspector.RecheckCooldownActive(line, browser, 500, 0, 1000), "別ウィンドウへ移ったらすぐ再確認してよい");
        Assert.True(!Composition.FocusInspector.RecheckCooldownActive(browser, browser, 1500, 0, 1000), "同じウィンドウでも 1 秒過ぎれば再確認してよい");
        Assert.True(!Composition.FocusInspector.RecheckCooldownActive(IntPtr.Zero, browser, 500, 0, 1000), "前面ウィンドウが無いときは抑止しない");
    }

    [StaFact]
    public static void WebInputClassNames_AreTextInputs()
    {
        // #70: Chatwork の検索欄は Group で、クラス名 (sc-kzAZJu ijnNh inputLong) でしか入力欄と分からない
        foreach (var name in new[] { "sc-kzAZJu ijnNh inputLong", "input", "searchInput", "search-input", "chat_input", "input-field" })
            Assert.True(Composition.FocusInspector.LooksLikeInputClass(name), name);
        foreach (var name in new[] { "", "inputs", "input-group", "inputWrapper", "searchInputButton", "sc-kzAZJu ijnNh", "inputtable" })
            Assert.True(!Composition.FocusInspector.LooksLikeInputClass(name), name);
    }

    [StaFact]
    public static void StartupTask_IsLogonTriggerWithoutDelayAndAdmin()
    {
        // #283: サインインしたらすぐ起動するタスク。& などを含むユーザー名・パスでも XML として読める
        var xml = Startup.TaskXml(@"PC\R&D <user>", @"C:\Users\R&D\AppData\Local\Programs\Meltype\Meltype.exe");
        var document = System.Xml.Linq.XDocument.Parse(xml);
        System.Xml.Linq.XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        Assert.Equal(@"PC\R&D <user>", document.Descendants(ns + "LogonTrigger").Single().Element(ns + "UserId")!.Value);
        Assert.Equal("LeastPrivilege", document.Descendants(ns + "RunLevel").Single().Value, "管理者権限なし");
        Assert.True(!document.Descendants(ns + "Delay").Any(), "遅らせない");
        Assert.Equal(@"C:\Users\R&D\AppData\Local\Programs\Meltype\Meltype.exe", document.Descendants(ns + "Command").Single().Value);
        Assert.Equal(@"C:\Users\R&D\AppData\Local\Programs\Meltype", document.Descendants(ns + "WorkingDirectory").Single().Value);
    }

    [StaFact]
    public static void Portable_UsesDataFolderBesideExecutable()
    {
        Assert.Equal(Path.Combine(@"C:\Apps\Meltype", "data"), AppPaths.ResolveDataDirectory(true, null, @"C:\Apps\Meltype", @"C:\Users\User\AppData\Local"));
        Assert.Equal(@"D:\MeltypeData", AppPaths.ResolveDataDirectory(true, @"D:\MeltypeData", @"C:\Apps\Meltype", @"C:\Users\User\AppData\Local"), "開発用の上書き先は portable より優先");
    }

    [StaFact]
    public static void AffinityCandidate_RejectsOtherProductsAndMenus()
    {
        Assert.True(FocusInspector.IsAffinityCanvasCandidate("AFFINITY.EXE", UiAutomation.ControlTypePane, "Static"), "大小文字と Pane");
        Assert.True(!FocusInspector.IsAffinityCanvasCandidate("Photo.exe", UiAutomation.ControlTypeText, "Static"), "旧製品は対象外");
        Assert.True(!FocusInspector.IsAffinityCanvasCandidate("Affinity.exe", 50009, "Static"), "メニューは対象外");
    }
    [StaFact]
    public static void AffinityIme_UsesOneDeadlineAndStopsAfterFailure()
    {
        double now = 0; var budgets = new List<uint>();
        var active = Imm32ImeController.HasInputContext(20, (_, remaining) => { budgets.Add(remaining); now += 9.75; return (true, 0); }, () => TimeSpan.FromMilliseconds(now));
        Assert.True(!active, "ゼロの応答は入力可能としない");
        Assert.True(string.Join(',', budgets) == "20,10", "残り 10.25ms は 10ms に切り捨て、0.5ms では問い合わせない");
        foreach (var success in new[] { false, true })
        {
            now = 0; var calls = 0;
            active = Imm32ImeController.HasInputContext(20, (_, _) => { calls++; now = success ? 21 : 0; return (success, 0x19); }, () => TimeSpan.FromMilliseconds(now));
            Assert.True(!active && calls == 1, "失敗や期限後の肯定結果を採用せず、追加の問い合わせをしない");
        }
    }

    [StaFact]
    public static void CopyClipboard_KeepsContentAfterClipboardChanges()
    {
        // ほかのアプリ (クリップボードの履歴など) が同時にクリップボードを開いたり読んだりすると、入れられなかったり、
        // テストで入れた Stream を先に読み進められて中身が 0 になったりするので、何回か試す
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                CheckCopyClipboard();
                return;
            }
            catch (Exception) when (attempt < 5)
            {
                Thread.Sleep(500);
            }
        }
    }

    private static void CheckCopyClipboard()
    {
        // 貼り付けで確定したあと、元のクリップボードに戻す。GetDataObject() のまま戻すと、そのときの中身 (貼った文字) を読んで元の中身が消えていた
        var before = CompositionService.CopyClipboard();
        try
        {
            var text = new DataObject();
            text.SetText("コピーしていた文字");
            text.SetText("<b>コピーしていた文字</b>", TextDataFormat.Html);
            text.SetData("Meltype.Test", autoConvert: false, new MemoryStream([1, 2, 3]));
            Clipboard.SetDataObject(text, copy: true);
            RestoreAfterPaste();
            Assert.Equal("コピーしていた文字", Read(() => Clipboard.GetText()), "文字");
            Assert.True(Read(() => Clipboard.GetText(TextDataFormat.Html)).Contains("<b>コピーしていた文字</b>"), "HTML");
            Assert.Equal("1,2,3", Read(() => Clipboard.GetDataObject()?.GetData("Meltype.Test") is MemoryStream stream ? string.Join(",", stream.ToArray()) : ""), "アプリ独自の形式");

            using (var bitmap = new System.Drawing.Bitmap(3, 2))
            {
                bitmap.SetPixel(1, 1, System.Drawing.Color.Red);
                Clipboard.SetImage(bitmap);
            }
            RestoreAfterPaste();
            Assert.Equal("3x2 FFFF0000", Read(() => Clipboard.GetImage() is System.Drawing.Bitmap image ? $"{image.Width}x{image.Height} {image.GetPixel(1, 1).ToArgb():X}" : ""), "画像");

            Clipboard.SetFileDropList([Environment.ProcessPath!]);
            RestoreAfterPaste();
            Assert.Equal(Environment.ProcessPath, Read(() => string.Join(";", Clipboard.GetFileDropList().Cast<string>())), "ファイル");
        }
        finally
        {
            if (before is not null) Clipboard.SetDataObject(before, copy: true);
            else Clipboard.Clear();
        }

        static void RestoreAfterPaste()
        {
            // 入れた直後は、ほかのアプリ (クリップボードの履歴など) が開いていて読めないことがある
            Thread.Sleep(200);
            var saved = CompositionService.CopyClipboard();
            Assert.True(saved is not null, "中身を写せた");
            Clipboard.SetDataObject(new DataObject(DataFormats.UnicodeText, "貼り付けた文字"), copy: true);
            Clipboard.SetDataObject(saved!, copy: true);
        }

        static string Read(Func<string> read)
        {
            for (var i = 0; i < 20; i++)
            {
                if (read() is { Length: > 0 } value) return value;
                Thread.Sleep(50);
            }
            return "";
        }
    }

    [StaFact]
    public static void ClipboardSequence_ChangesOnlyWhenContentChanges()
    {
        // 貼り付けのあとに番号が変わっていたら戻さない。Ctrl+V を受けたアプリやクリップボードの履歴が読んだだけで変わると、戻らなくなる
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                CheckClipboardSequence();
                return;
            }
            catch (Exception) when (attempt < 5)
            {
                Thread.Sleep(500);
            }
        }
    }

    private static void CheckClipboardSequence()
    {
        var before = CompositionService.CopyClipboard();
        try
        {
            Clipboard.SetDataObject(CompositionService.PasteData("貼り付けた文字"), copy: true);
            var pasted = Native.GetClipboardSequenceNumber();
            Assert.True(pasted != 0, "番号を読めた");
            Assert.Equal("貼り付けた文字", Clipboard.GetText(), "文字");
            Clipboard.GetText(TextDataFormat.Text); // ANSI の文字 (Windows が作る形式)
            Clipboard.GetDataObject()?.GetData("CanIncludeInClipboardHistory");
            CompositionService.CopyClipboard();
            Assert.Equal(pasted, Native.GetClipboardSequenceNumber(), "読むだけでは変わらない");

            Clipboard.SetDataObject(new DataObject(DataFormats.UnicodeText, "ユーザーがコピーした文字"), copy: true);
            Assert.True(Native.GetClipboardSequenceNumber() != pasted, "ほかの中身を入れたら変わる");
        }
        finally
        {
            if (before is not null) Clipboard.SetDataObject(before, copy: true);
            else Clipboard.Clear();
        }
    }

    [StaFact]
    public static void TipConnection_GivesClipboardOnlyToTheFocusedProcess()
    {
        uint focused = 100;
        var reads = 0;
        const string text = "コピーした語";
        string Read()
        {
            reads++;
            return text;
        }

        string? ClipboardFor(uint process) => Tip.TipServer.TipConnection.ReadFocusedClipboard(process, () => focused, Read);
        Assert.Equal<string?>(null, ClipboardFor(104), "前面でないプロセスには渡さない");
        Assert.Equal<string?>(null, ClipboardFor(0), "つないできたプロセスが分からなければ渡さない");
        focused = 0;
        Assert.Equal<string?>(null, ClipboardFor(100), "フォーカスのあるプロセスが分からなければ渡さない");
        Assert.Equal(0, reads, "渡せないときはクリップボードを読まない");

        focused = 100;
        Assert.Equal(text, ClipboardFor(100), "フォーカスのあるプロセスには渡す");
        Assert.Equal(1, reads, "クリップボードは一度だけ読む");
        var afterFocusChange = Tip.TipServer.TipConnection.ReadFocusedClipboard(100, () => focused, () =>
        {
            focused = 104;
            return Read();
        });
        Assert.Equal<string?>(null, afterFocusChange, "読んでいる間にフォーカスが移ったら渡さない");
    }

    private static IEnumerable<Control> Descendants(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }
    [StaFact]
    public static void Updater_StopsScriptThatDoesNotFinish()
    {
        static Process Start(string command)
        {
            var start = new ProcessStartInfo(Updater.PowerShell) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            foreach (var arg in new[] { "-NoProfile", "-Command", command }) start.ArgumentList.Add(arg);
            return Process.Start(start)!;
        }
        using (var process = Start("Write-Output 'ready 9.9.9'"))
            Assert.Equal("ready 9.9.9", Updater.ReadOutput(process, 30_000)?.Trim(), "終わったら出力を返す");

        // 出力の途中で止まった PowerShell を、ReadToEnd で待ち続けずに時間で終了させる
        using (var process = Start("Write-Output 'start'; Start-Sleep 30; Write-Output 'none'"))
        {
            var watch = Stopwatch.StartNew();
            Assert.Equal(null, Updater.ReadOutput(process, 2_000), "時間切れなら null");
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), $"時間で区切る: {watch.Elapsed}");
            Assert.True(process.WaitForExit(5_000), "PowerShell を終了させる");
        }
    }

    [StaFact]
    public static void UpdateReadyMessage_FollowsAutoUpdateSetting()
    {
        // 自動更新が OFF だと次のサインインでは更新しない (Updater.ApplyStagedAtStartup) ので、そう案内しない
        Assert.True(UI.TrayApplicationContext.UpdateReadyMessage("1.2.3", autoUpdate: true).Contains("次に Windows にサインインしたときに更新します"), "ON はサインイン時に更新する");
        var off = UI.TrayApplicationContext.UpdateReadyMessage("1.2.3", autoUpdate: false);
        Assert.True(!off.Contains("サインイン"), "OFF はサインイン時に更新しない");
        Assert.True(off.Contains("「Meltype 1.2.3 に更新して再起動」"), "OFF はトレイのメニューの項目名で案内する");
    }

    [StaFact]
    public static void ColorSwatch_IsDrawnForColorCandidates()
    {
        using var window = new CompositionWindow();
        var view = new CompositionView("#3b82f6", [], -1, false, "Tab 予測の候補を選ぶ",
            Predictions: ["rgb(59, 130, 246)", "hsl(217, 91%, 60%)"],
            Colors: ["#3b82f6ff", "#3c83f6ff"]);
        window.ShowView(view, new Point(-5000, -5000));
        using var bmp = new Bitmap(window.Width, window.Height);
        window.DrawToBitmap(bmp, new Rectangle(0, 0, window.Width, window.Height));
        Assert.True(ContainsColor(bmp, 59, 130, 246), $"色見本 (59, 130, 246) が描画されている ({bmp.Width}x{bmp.Height})");

        // Core から Colors が渡されていない候補には、文字が #3b82f6 でも色見本を描かない
        var plainView = new CompositionView("#3b82f6", ["#3b82f6", "＃３ｂ８２ｆ６"], 0, true, "");
        window.ShowView(plainView, new Point(-5000, -5000));
        using var plainBmp = new Bitmap(window.Width, window.Height);
        window.DrawToBitmap(plainBmp, new Rectangle(0, 0, window.Width, window.Height));
        Assert.True(!ContainsColor(plainBmp, 59, 130, 246), "Colors が null なら色見本を描画しない");

        static bool ContainsColor(Bitmap image, byte r, byte g, byte b)
        {
            for (var x = 0; x < image.Width; x++)
                for (var y = 0; y < image.Height; y++)
                {
                    var p = image.GetPixel(x, y);
                    if (p.R == r && p.G == g && p.B == b) return true;
                }
            return false;
        }
    }
}
