// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Composition;
using Meltype.Composition.Utility;
using Meltype.Config;
using Meltype.Detection;
using Meltype.Diagnostics;
using Meltype.Dictionary;
using Meltype.Conversion;
using Meltype.Conversion.Engines;
using Meltype.Ime;
using Meltype.Input;
using Meltype.Learning;
using Meltype.Libraries.Chars;
using Meltype.Notation;
using static Meltype.DevTools.TypingHarness;

namespace Meltype.Tests;

/// <summary>Ctrl のキーの割り当て。</summary>
public static class ControlShortcutsTests
{
    private static void CtrlPress(Keyboard k, int vk)
    {
        k.Key(VirtualKeys.LControl);
        k.Press(vk);
        k.Key(VirtualKeys.LControl, up: true);
    }
    [Fact]
    public static void CtrlUiop_SwitchesKanaAndLetters()
    {
        // #53: Ctrl+P → 全角英数、Ctrl+O → 半角英数 (続けて押すと大文字)、Ctrl+I → カタカナ、Ctrl+U → ひらがな
        var k = new Keyboard();
        k.Type("aiueo");
        CtrlPress(k, 'P');
        Assert.Equal("ａｉｕｅｏ", k.Showing);
        CtrlPress(k, 'O');
        Assert.Equal("aiueo", k.Showing);
        CtrlPress(k, 'O');
        Assert.Equal("AIUEO", k.Showing);
        CtrlPress(k, 'I');
        Assert.Equal("アイウエオ", k.Showing);
        CtrlPress(k, 'U');
        Assert.Equal("あいうえお", k.Showing);
        Assert.Empty(k.Host.Output);
        Assert.Equal("down:A2|down:A2|down:A2|down:A2|down:A2", string.Join("|", k.Host.Events), "アプリには Ctrl だけを通す");
    }
    [Fact]
    public static void CtrlH_IsBackSpaceWhileComposing()
    {
        // #150: 入力中の Ctrl+H は BackSpace (確定しない)。変換中なら変換をやめてかなに戻す
        var k = new Keyboard();
        k.Type("aiueo");
        CtrlPress(k, 'H');
        Assert.Equal("あいうえ", k.Showing);
        Assert.Empty(k.Host.Output);
        Assert.True(!k.Host.Events.Contains("down:48"), "H を通さない: " + string.Join(" ", k.Host.Events));

        k.Press(VirtualKeys.Space);
        CtrlPress(k, 'H');
        Assert.Equal("あいうえ", k.Showing);
        k.Press(VirtualKeys.Return);
        Assert.Equal("あいうえ", k.Host.Document);

        // 変換ボックスが空なら、Ctrl+H はアプリの操作 (置換など) としてそのまま送る
        k = new Keyboard();
        CtrlPress(k, 'H');
        Assert.True(k.Host.Events.Contains("passed:48"), "Ctrl+H をアプリに通す: " + string.Join(" ", k.Host.Events));
    }
    [Fact]
    public static void CtrlHeld_RepeatsShortcutAndMatchesUps()
    {
        // Ctrl を押したまま O を 2 回 (半角英数 → 大文字)。右 Ctrl でも同じ。O はアプリに通さない
        foreach (var control in new[] { VirtualKeys.LControl, VirtualKeys.RControl })
        {
            var k = new Keyboard();
            k.Type("aiueo");
            k.Key(control);
            k.Press('O');
            k.Press('O');
            k.Key(control, up: true);
            Assert.Equal("AIUEO", k.Showing);
            Assert.True(!k.Host.Events.Contains("down:4F"), "O を通さない: " + string.Join(" ", k.Host.Events));
            k.Press(VirtualKeys.Return);
            Assert.Equal("AIUEO", k.Host.Document);
        }
    }
    [Fact]
    public static void CtrlShiftShortcut_SendsModifiersInOrder()
    {
        // Ctrl+Shift+Z: 確定してから Z をアプリに通す (Ctrl と Shift は押したときにアプリに通し、Z と一緒にも届いている)
        var k = new Keyboard();
        k.Type("kana");
        k.Key(VirtualKeys.LControl);
        k.Key(VirtualKeys.LShift);
        k.Press('Z');
        k.Key(VirtualKeys.LShift, up: true);
        k.Key(VirtualKeys.LControl, up: true);
        Assert.Equal("down:A2|down:A0|text:かな|down:5A", string.Join("|", k.Host.Events));
        Assert.True(!k.Captured, "ショートカットの後は受け取らない");
    }
    [Fact]
    public static void CtrlOtherShortcut_CommitsThenPasses()
    {
        var k = new Keyboard();
        k.Type("aiueo");
        CtrlPress(k, 'C');
        Assert.Equal("あいうえお", k.Host.Document);
        Assert.Equal("down:A2|text:あいうえお|down:43", string.Join("|", k.Host.Events), "Ctrl を通し、確定してから Ctrl+C を通す");
    }
    [Fact]
    public static void AtokConversionKeys_ArrowsResizeAndDownCommitsUpToTheSelectedClause()
    {
        // #2128: ATOK と同じく、Shift + ← で文節を移り、↓ で選んだ文節までを確定する。← は区切りを変える
        var k = new Keyboard();
        k.Settings.AtokConversionKeys = true;
        k.Type("tanniwotoru ");
        var before = string.Join("|", k.Host.View!.Clauses!);
        k.Press(VirtualKeys.Left);
        Assert.True(string.Join("|", k.Host.View!.Clauses!) != before, "← で区切りが変わる: " + before);
        var clauses = k.Host.View!.Clauses!;
        k.Host.PhysicalShift = true;
        k.Key(VirtualKeys.LShift);
        k.Press(VirtualKeys.Left);
        k.Key(VirtualKeys.LShift, up: true);
        k.Host.PhysicalShift = false;
        k.Press(VirtualKeys.Down);
        Assert.Equal(clauses[0], k.Host.Document, "選んでいる文節までを確定");
        Assert.True(k.Showing is { Length: > 0 }, "残りは未確定のまま");
    }
    [Fact]
    public static void BoundControlKey_ConfirmsCompositionWithoutSendingEnter()
    {
        var k = new Keyboard { ControlKeyBindings = "J=Enter" };
        k.Type("nihongo ");
        Assert.True(k.Host.View?.Converting == true, "変換から確定する");
        var candidate = k.Showing;
        k.Key(VirtualKeys.LControl);
        k.Press('J');
        k.Key(VirtualKeys.LControl, up: true);
        Assert.Equal(candidate, k.Host.Document, "選んだ候補だけを入力欄へ渡す");
        Assert.True(!k.Host.Events.Any(e => e is "down:4A" or "down:0D"), "Ctrl+J も Enter もアプリへ渡さない");
        Assert.True(k.Showing is null, "変換を終える");
    }
    [Fact]
    public static void CtrlShortcut_CommitsFirst()
    {
        var k = new Keyboard();
        k.Type("kana");
        k.Key(VirtualKeys.LControl);
        k.Press('C');
        k.Key(VirtualKeys.LControl, up: true);
        // 入力中の Ctrl + キーは、Ctrl+U/I/O/P ならかな・英字の切り替え。ほかのキーなら確定してからそのキーを通す
        Assert.Equal("down:A2|text:かな|down:43", string.Join("|", k.Host.Events), "Ctrl → 確定 → Ctrl+C を通す");
        Assert.True(!k.Captured, "ショートカットの後は受け取らない");
    }
    [Fact]
    public static void AfterShortcut_NextWordStillComposes()
    {
        var k = new Keyboard();
        k.Type("kana");
        k.Key(VirtualKeys.LControl);
        k.Press('S');
        k.Key(VirtualKeys.LControl, up: true);
        k.Type("kyou");
        Assert.Equal("きょう", k.Showing, "ショートカットの後も普通に変換ボックスが使える");
    }
}
