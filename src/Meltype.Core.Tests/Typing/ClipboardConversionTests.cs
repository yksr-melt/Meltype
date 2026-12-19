// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Input;
using Meltype.Learning;
using static Meltype.DevTools.TypingHarness;
using Meltype.Composition;
using Meltype.Config;
using Meltype.Conversion.Engines;
using Meltype.Conversion.Utility;
using Meltype.Conversion;
using Meltype.Detection;
using Meltype.Diagnostics;
using Meltype.Dictionary;
using Meltype.Ime;
using Meltype.Libraries.Chars;
using Meltype.Notation;

namespace Meltype.Tests;

public static class ClipboardConversionTests
{
    [Fact]
    public static void ShortTriggersAndFunctionNotation_OfferClipboardTextWithoutLearning()
    {
        var history = new ConversionHistory(null);
        var k = new Keyboard(history: history) { ClipboardCandidates = true };
        k.Host.ClipboardText = "コピーした文字列";

        // 短い日本語トリガー (くりっぷ / はりつけ)
        k.Type("kurippu ");
        Assert.Contains("コピーした文字列", k.Host.View!.Candidates);
        k.Press(VirtualKeys.Escape);
        k.Press(VirtualKeys.Escape);

        k.Type("harituke ");
        Assert.Contains("コピーした文字列", k.Host.View!.Candidates);
        k.Press(VirtualKeys.Escape);
        k.Press(VirtualKeys.Escape);

        // 短い英字トリガー (clip / paste) は通常候補を残しつつ後ろへ追加
        k.Type("clip");
        k.Press(VirtualKeys.Convert);
        Assert.Equal("clip", k.Host.View!.Candidates[0]);
        Assert.Contains("コピーした文字列", k.Host.View.Candidates);
        k.Press(VirtualKeys.Escape);
        k.Press(VirtualKeys.Escape);

        k.Type("paste");
        k.Press(VirtualKeys.Convert);
        Assert.Equal("paste", k.Host.View!.Candidates[0]);
        Assert.Contains("コピーした文字列", k.Host.View.Candidates);
        k.Press(VirtualKeys.Escape);
        k.Press(VirtualKeys.Escape);

        // 関数記法 (clip() / paste()) は IFunctionConversion 経由で第 1 候補に即出しし、確定しても学習しない
        k.Type("clip() ");
        Assert.Equal("コピーした文字列", k.Host.View!.Candidates[0]);
        Assert.Equal("clip()", k.Host.View.Candidates[1]);
        k.Press(VirtualKeys.Return);
        Assert.Equal("コピーした文字列", k.Host.Document);
        Assert.Null(history.Get("clip()"));

        var pasteFn = new Keyboard { ClipboardCandidates = true };
        pasteFn.Host.ClipboardText = "貼り付けテスト";
        pasteFn.Type("paste() ");
        Assert.Equal("貼り付けテスト", pasteFn.Host.View!.Candidates[0]);
        Assert.Equal("paste()", pasteFn.Host.View.Candidates[1]);
    }

    [Fact]
    public static void DefaultBehavior_DoesNotModifyClipboardAndRespectsSettingOff()
    {
        // 既定ではクリップボードの情報を改変せず、1 行のみそのまま出す (複数行は出さない)
        var url = new Keyboard { ClipboardCandidates = true };
        url.Host.ClipboardText = "https://example.com/?utm_source=test";
        url.Type("clip() ");
        Assert.Equal(["https://example.com/?utm_source=test", "clip()"], url.Host.View!.Candidates);

        var multiline = new Keyboard { ClipboardCandidates = true };
        multiline.Host.ClipboardText = "1行目\n2行目";
        multiline.Type("kurippu ");
        Assert.DoesNotContain(multiline.Host.View!.Candidates, c => c.Contains("1行目", StringComparison.Ordinal));

        // 複数行や空のクリップボードでは、clip() は打った clip() のまま変換する (候補が 1 つなので一覧は出ない)
        foreach (var clipboard in new[] { "1行目\n2行目", null })
        {
            var unusable = new Keyboard { ClipboardCandidates = true };
            unusable.Host.ClipboardText = clipboard;
            unusable.Type("clip() ");
            Assert.Equal("clip()", unusable.Host.View!.Text);
            Assert.Empty(unusable.Host.View.Candidates);
        }

        // 設定 OFF 時は関数記法も含め通常入力に干渉しない
        var off = new Keyboard { ClipboardCandidates = false };
        off.Host.ClipboardText = "コピーした文字列";
        off.Type("clip() ");
        Assert.Null(off.Host.View);
        Assert.Equal("clip() ", off.Host.Document);
    }

    // #281
    [Fact]
    public static void ClipboardTextIsOfferedOnlyWhenEnabled()
    {
        var k = new Keyboard { ClipboardCandidates = true };
        k.Host.ClipboardText = "  コピーした語  ";
        k.Type("kurippubo-do ");
        Assert.True(k.Host.View!.Candidates.Contains("コピーした語"), "候補に出る: " + string.Join(",", k.Host.View.Candidates));
        var off = new Keyboard();
        off.Host.ClipboardText = "コピーした語";
        off.Type("kurippubo-do ");
        Assert.True(off.Host.View is null || !off.Host.View.Candidates.Contains("コピーした語"), "OFF はクリップボードを読まない");
        Assert.True(TextChars.CandidateLine("a\nb") is null && TextChars.CandidateLine(new string('あ', 257)) is null && TextChars.CandidateLine(" ") is null, "複数行・長い・空は出さない");
    }
}
