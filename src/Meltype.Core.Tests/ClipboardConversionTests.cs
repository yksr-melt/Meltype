// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Composition.Utility;
using Meltype.Input;
using Meltype.Learning;
using static Meltype.DevTools.TypingHarness;

namespace Meltype.Tests;

public static class ClipboardConversionTests
{
    private sealed class StubFormatter(Func<string, IEnumerable<string>> format) : IClipboardFormatter
    {
        public IEnumerable<string> Format(string clipboard) => format(clipboard);
    }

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

        // 関数記法 (clip() / paste()) は第 1 候補に即出しし、確定しても学習しない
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

        // 設定 OFF 時は関数記法も含め通常入力に干渉しない
        var off = new Keyboard { ClipboardCandidates = false };
        off.Host.ClipboardText = "コピーした文字列";
        off.Type("clip() ");
        Assert.Null(off.Host.View);
        Assert.Equal("clip() ", off.Host.Document);
    }

    [Fact]
    public static void FormatterExtensionPoint_AppendsValidatedUniqueCandidates()
    {
        var conversion = new ClipboardConversion(
        [
            new StubFormatter(text =>
            [
                text,                                  // 元の候補との重複は省かれる
                text.Replace("\n", "", StringComparison.Ordinal),
                "bad\nmultiline",                      // 改行を含む不正な候補は省かれる
                new string('あ', 257),                 // 256 文字超は省かれる
                "   ",                                 // 空白のみは省かれる
                "整形済み候補",
            ]),
        ]);

        // 1 行テキストでは無改変の元テキストが先頭、その後に有効な整形候補が並ぶ
        Assert.Equal(["元の文字列", "整形済み候補"], conversion.BuildCandidates("  元の文字列  "));

        // 複数行テキストでも、フォーマッターが有効な 1 行を返せば候補として採用される
        Assert.Equal(["1行目2行目", "整形済み候補"], conversion.BuildCandidates("1行目\n2行目"));
    }
}
