// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Conversion.Utility;
using Meltype.Input;
using Meltype.Learning;
using static Meltype.DevTools.TypingHarness;

namespace Meltype.Tests;

public static class VersionConversionTests
{
    [Theory]
    [InlineData("ver", true)]
    [InlineData("Ver", true)]
    [InlineData("VER", true)]
    [InlineData("ba-jonn", true)]
    [InlineData("very", false)]
    [InlineData("ve", false)]
    [InlineData("version", false)]
    [InlineData("ba-ji", false)]
    [InlineData("ba-jonnappu", false)]
    public static void Prediction_PutsVersionFirstOnlyForVerAndFullReading(string typed, bool shown)
    {
        var k = new Keyboard(predictor: new Predictor(null, null, null));
        k.Type(typed);
        var predictions = k.Host.View!.Predictions?.ToList() ?? [];
        Assert.Equal(shown ? 0 : -1, predictions.IndexOf(k.VersionCandidate), $"{typed} → {string.Join(" | ", predictions)}");
    }

    [Fact]
    public static void Ver_KeepsEnglishPredictionsAfterVersion()
    {
        var k = new Keyboard(predictor: new Predictor(null, null, null));
        k.Type("ver");
        Assert.True(k.Host.View!.Predictions!.Skip(1).Contains("very"), string.Join(" | ", k.Host.View.Predictions!));
    }

    [Theory]
    [InlineData("ver")]
    [InlineData("ba-jonn")]
    public static void TabThenEnter_CommitsVersionWithoutLearning(string typed)
    {
        var phrases = new PhraseHistory(null);
        var k = new Keyboard(predictor: new Predictor(phrases, null, null));
        k.Type(typed);
        k.Press(VirtualKeys.Tab);
        k.Press(VirtualKeys.Return);
        Assert.Equal(k.VersionCandidate, k.Host.Document);
        Assert.Equal("", string.Join(",", phrases.StartingWith("")), "版番号は予測変換に覚えない");
    }

    [Fact]
    public static void Ver_ConvertKeyShowsVersionAndSpaceTypesSpace()
    {
        var convert = new Keyboard();
        convert.Type("ver");
        convert.Press(VirtualKeys.Convert);
        Assert.True(convert.Host.View!.Candidates.Contains(convert.VersionCandidate), string.Join(" | ", convert.Host.View.Candidates));

        var space = new Keyboard();
        space.Type("ver ");
        Assert.Equal("ver ", space.Host.Document, "Space は英字のまま空白を打つ");
    }

    // #1868
    [Fact]
    public static void VersionShowsCommitFrontAndZenzai()
    {
        // リリースは版だけ、タグの無い自己ビルドはコミット ID も付ける。どれも OS とフロント・Zenzai の設定を付ける
        Assert.Equal("Meltype-1.5.1 (Windows / Meltype IME、Zenzai: ON)", VersionConversion.Text("1.5.1", "Windows / Meltype IME", zenzai: true, otherTipVersion: null));
        Assert.Equal("Meltype-1.5.1+abc1234 (Linux / fcitx5、Zenzai: OFF)", VersionConversion.Text("1.5.1+abc1234", "Linux / fcitx5", zenzai: false, otherTipVersion: null));
        Assert.True(Predictor.IsVersionText(VersionConversion.Text("1.5.1+abc1234", "Linux", zenzai: true, otherTipVersion: null)), "学習・予測には使わない");
        var k = new Keyboard();
        k.Settings.UseZenzai = false;
        k.Type("ba-jonn ");
        Assert.True(k.Host.View!.Candidates.Contains(k.VersionCandidate), string.Join(" ", k.Host.View.Candidates));
        Assert.True(k.VersionCandidate.StartsWith($"Meltype-{Meltype.Config.ProjectInfo.WithCommit(Meltype.Config.ProjectInfo.CoreVersion)} (", StringComparison.Ordinal) &&
            k.VersionCandidate.EndsWith("、Zenzai: OFF)", StringComparison.Ordinal), k.VersionCandidate);
    }

    // #1868
    [Fact]
    public static void VersionShowsOtherTipVersionOnlyWhenItDiffers()
    {
        // 登録済みの Meltype IME が別のビルドのときだけ、そのことと、その Meltype IME を同梱した Meltype の版を付ける
        Assert.Equal("Meltype-1.6.0 (Windows / Meltype キーボード、Zenzai: ON、Meltype IME は別の版: 1.5.1)",
            VersionConversion.Text("1.6.0", "Windows / Meltype キーボード", zenzai: true, otherTipVersion: "1.5.1"));
        var stale = new Keyboard { OtherTipVersion = "1.5.1+abc1234" };
        stale.Type("ba-jonn ");
        Assert.True(stale.Host.View!.Candidates.Any(c => c.EndsWith("、Meltype IME は別の版: 1.5.1+abc1234)", StringComparison.Ordinal)), string.Join(" ", stale.Host.View.Candidates));
        var same = new Keyboard();
        same.Type("ba-jonn ");
        Assert.True(!same.Host.View!.Candidates.Any(c => c.Contains("別の版", StringComparison.Ordinal)), "同じビルドなら付けない");
    }

    // #1868
    [Fact]
    public static void LinuxFrontFromCommandLine()
    {
        // Linux のフロントは、Core を読み込んだプロセスのコマンドラインで分かる
        Assert.Equal("fcitx5", VersionConversion.LinuxFrontOf(["/usr/bin/fcitx5", "-d"]));
        Assert.Equal("IBus", VersionConversion.LinuxFrontOf(["python3", "/opt/meltype/ibus-engine-meltype", "--ibus"]));
        Assert.Equal("端末", VersionConversion.LinuxFrontOf(["/usr/bin/python3", "/home/u/Meltype-tty/meltype-tty"]));
        Assert.Null(VersionConversion.LinuxFrontOf(["python3", "src/Meltype.Core.CApi/tests/test-native-boundaries.py", "libMeltypeNative.so"]));
    }
}
