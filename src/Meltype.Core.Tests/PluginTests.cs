// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Diagnostics;
using Meltype.Conversion.Utility;
using Meltype.Input;
using static Meltype.DevTools.TypingHarness;

namespace Meltype.Tests;

/// <summary>プラグイン (データフォルダーの plugins/*.js) を、配布物と同じく子プロセス (src/Meltype.Plugins) で動かす。</summary>
public sealed class PluginTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("meltype-plugins-").FullName;
    private readonly PluginHost _host;

    public PluginTests()
    {
        // テストの出力に置かれた子プロセス (Meltype.Core.Tests.csproj の参照)。配布物の名前 (PluginHost.HostPath) とは違う
        var hostPath = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "MeltypePlugins.exe" : "MeltypePlugins");
        _host = new PluginHost(_directory, hostPath, () => false);
    }

    public void Dispose()
    {
        _host.Dispose();
        Directory.Delete(_directory, recursive: true);
    }

    private void Write(string name, string source) => File.WriteAllText(Path.Combine(_directory, name), source);

    /// <summary>
    /// 答えが届くまで、同じ読みを変換し直す。子プロセスはテストでは JIT で動くので、最初の答えが <see cref="PluginHost.WaitMs"/> に間に合わないことがある
    /// (間に合わなかった答えは、同じ読みの次の変換で出る)。
    /// </summary>
    private IReadOnlyList<string> Candidates(string reading)
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            var candidates = _host.Candidates(reading, long.MaxValue);
            if (candidates.Count > 0 || watch.Elapsed > TimeSpan.FromSeconds(20)) return candidates;
            Thread.Sleep(50);
        }
    }

    private const string Omikuji = """
        function convert(input) {
          return input.reading === "おみくじ" ? ["大吉"] : null;
        }
        """;

    [Fact]
    public void Candidates_AreThePluginsAnswerForTheReading()
    {
        Write("omikuji.js", Omikuji);
        _host.Refresh();
        Assert.Equal(["大吉"], Candidates("おみくじ"));
    }

    [Fact]
    public void Candidates_FollowTheUsualOnes_OnlyWhenTheWholeInputIsJapanese()
    {
        Write("every.js", """
            function convert(input) { return ["ぷらぐいん"]; }
            """);
        _host.Refresh();
        Assert.Equal(["ぷらぐいん"], Candidates("おみくじ"));
        var k = new Keyboard { Plugins = _host };
        k.Type("omikuji ");
        Assert.Contains("ぷらぐいん", k.Host.View!.Candidates);
        // 候補を足すと入力の全体を 1 つの文節にするので、英語と日本語が混ざった入力ではプラグインに問い合わせない
        var mixed = new Keyboard { Plugins = _host };
        mixed.Type("kyouhagoogle");
        mixed.Press(VirtualKeys.Convert);
        // 間に合わなかった答えは同じ入力の次の変換で出るので、答えが届くのを待って変換し直す
        mixed.Press(VirtualKeys.Escape);
        Thread.Sleep(1000);
        mixed.Press(VirtualKeys.Convert);
        Assert.DoesNotContain("ぷらぐいん", mixed.Host.View!.Candidates);
        mixed.Press(VirtualKeys.Return);
        Assert.Equal("今日はgoogle", mixed.Host.Document);
    }

    [Fact]
    public void Plugin_CannotReachOutsideOrRememberEarlierInput()
    {
        // ファイル・ネット・プロセス・.NET の型に触れる名前が無い
        Write("outside.js", """
            function convert(input) {
              if (input.reading !== "そと") return null;
              return [typeof require, typeof fetch, typeof XMLHttpRequest, typeof process, typeof setTimeout, typeof System, typeof importNamespace].map(String);
            }
            """);
        // 呼ぶたびに作り直すので、前に打ったものを覚えておけない
        Write("memory.js", """
            var typed = [];
            function convert(input) {
              if (!input.reading.startsWith("めも")) return null;
              typed.push(input.reading);
              return [typed.join(",")];
            }
            """);
        _host.Refresh();
        Assert.All(Candidates("そと"), type => Assert.Equal("undefined", type));
        Assert.Equal(["めもいち"], Candidates("めもいち"));
        Assert.Equal(["めもに"], Candidates("めもに"));
    }

    [Fact]
    public void Plugin_ThatNeverEndsOrCrashes_DoesNotStopTheOthers()
    {
        Write("a-loop.js", """
            function convert(input) { while (true) {} }
            """);
        // Jint の再帰の制限に数えられない再帰。子プロセスが落ちるか、1 回の問い合わせの限度を超えて終わる
        Write("b-crash.js", """
            function convert(input) {
              if (input.reading !== "おちる") return null;
              function* deep() { yield* deep(); }
              return [...deep()];
            }
            """);
        Write("c-omikuji.js", Omikuji);
        _host.Refresh();
        Assert.Equal(["大吉"], Candidates("おみくじ"));
        var watch = Stopwatch.StartNew();
        Assert.Empty(_host.Candidates("おちる", long.MaxValue));
        Assert.True(watch.ElapsedMilliseconds < 1000, $"落ちるプラグインを {watch.ElapsedMilliseconds}ms 待った");
        // 次の問い合わせで起動し直す
        Assert.Equal(["大吉"], Candidates("おみくじ"));
    }

    [Fact]
    public void ChangedPlugin_IsReadAgain()
    {
        Write("omikuji.js", Omikuji);
        _host.Refresh();
        Assert.Equal(["大吉"], Candidates("おみくじ"));
        Write("omikuji.js", Omikuji.Replace("大吉", "末吉"));
        _host.Refresh();
        Assert.Equal(["末吉"], Candidates("おみくじ"));
        File.Delete(Path.Combine(_directory, "omikuji.js"));
        _host.Refresh();
        Assert.Empty(_host.Candidates("おみくじ", long.MaxValue));
    }
}
