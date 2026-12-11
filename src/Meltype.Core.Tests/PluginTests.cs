// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Meltype.Composition;
using Meltype.Config;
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

    /// <summary>設定アプリでプラグイン name に許可 input を出し、設定の値を values にする。</summary>
    private void Allow(string name, Dictionary<string, string>? values = null) =>
        PluginConfig.Write(_directory, new()
        {
            [name] = new PluginConfig
            {
                Allowed = [PluginManifest.Input],
                Values = (values ?? []).ToDictionary(p => p.Key, p => JsonElement.Parse(p.Value)),
            },
        });

    /// <summary>
    /// answered が true になるまで待つ。子プロセスはテストでは JIT で動くので、プラグインを読み終えるまでと、最初の呼び出し (Jint のコンパイル) が
    /// <see cref="PluginHost.WaitMs"/> に間に合わない。キーの処理で呼ぶ前に、同じ関数を直接呼んで、間に合うようになるまで待つ。
    /// </summary>
    private static void Until(Func<bool> answered)
    {
        var watch = Stopwatch.StartNew();
        while (!answered())
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), "プラグインが答えない");
            Thread.Sleep(50);
        }
    }

    private static PluginKey Key(string key, bool ctrl = false) => new(key, Shift: false, ctrl, Alt: false, Meta: false, Composing: "");

    /// <summary>
    /// 変換を始めたときの、読みへのプラグインの候補 (プラグインを 1 回動かす)。子プロセスはテストでは JIT で動くので、答えが <see cref="PluginHost.WaitMs"/> に
    /// 間に合わないことがある。そのときは入力欄と同じく、答えが届くまで、プラグインを動かさずに変換し直す (deadline を過ぎた問い合わせ)。
    /// 前の答えと区別するため、同じ読みの再実行のテストでは別に答えが変わることを待つ。
    /// </summary>
    private IReadOnlyList<string> Candidates(string reading)
    {
        var candidates = _host.Candidates(reading, long.MaxValue);
        var watch = Stopwatch.StartNew();
        while (candidates.Count == 0 && watch.Elapsed < TimeSpan.FromSeconds(30))
        {
            Thread.Sleep(50);
            candidates = _host.Candidates(reading, 0);
        }
        return candidates;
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
    public void SameReading_RunsThePluginAgain()
    {
        Write("count.js", """
            let calls = 0;
            function convert(input) { return [String(++calls)]; }
            """);
        _host.Refresh();
        Assert.Equal(["1"], Candidates("おなじ"));
        _host.Candidates("おなじ", long.MaxValue);
        Assert.True(SpinWait.SpinUntil(() => _host.Candidates("おなじ", 0).SequenceEqual(["2"]), TimeSpan.FromSeconds(10)));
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
        // 間に合わなかったときは同じ読みの前の答えを出すので、答えが届くのを待って変換し直す
        mixed.Press(VirtualKeys.Escape);
        Thread.Sleep(1000);
        mixed.Press(VirtualKeys.Convert);
        Assert.DoesNotContain("ぷらぐいん", mixed.Host.View!.Candidates);
        mixed.Press(VirtualKeys.Return);
        Assert.Equal("今日はgoogle", mixed.Host.Document);
    }

    [Fact]
    public void LateAnswer_IsAddedToTheCandidates_WhenItArrives()
    {
        Write("slow.js", """
            function convert(input) {
              const until = Date.now() + 300;
              while (Date.now() < until) {}
              return ["おそい"];
            }
            """);
        _host.Refresh();
        using var answered = new ManualResetEventSlim();
        _host.Answered += answered.Set;
        var session = new TestSession(() => new Settings(), services: new CompositionServices { Plugins = () => _host }, lateResults: true);
        var converted = SessionFacadeTests.Type(session, "matsu ")[^1];
        Assert.DoesNotContain("おそい", converted.View!.Candidates);
        Assert.True(answered.Wait(TimeSpan.FromSeconds(30)), "答えが届いたら知らせる");
        Assert.Contains("おそい", session.RefreshConversion()?.View?.Candidates ?? []);
    }

    [Fact]
    public void Plugin_CannotRunProgramsOrUseDotNet()
    {
        Write("outside.js", """
            function convert(input) {
              return [typeof require, typeof process, typeof System, typeof importNamespace].map(String);
            }
            """);
        _host.Refresh();
        Assert.All(Candidates("そと"), type => Assert.Equal("undefined", type));
    }

    [Fact]
    public void Plugin_RemembersEarlierInput_AndKeepsLocalStorageWhenReadAgain()
    {
        const string Memory = """
            var typed = [];
            function convert(input) {
              typed.push(input.reading);
              localStorage.setItem("count", String(Number(localStorage.getItem("count") ?? 0) + 1));
              return [typed.join(",") + "/" + localStorage.getItem("count")];
            }
            """;
        Write("memory.js", Memory);
        _host.Refresh();
        Assert.Equal(["いち/1"], Candidates("いち"));
        Assert.Equal(["いち,に/2"], Candidates("に"));
        // 書き換えたプラグインは読み直すので、グローバルの値は消え、localStorage は残る
        Write("memory.js", Memory + "// 2");
        _host.Refresh();
        Assert.Equal(["さん/3"], Candidates("さん"));
    }

    [Fact]
    public void Plugin_CanAskTheNetwork()
    {
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var serving = Task.Run(() =>
        {
            using var client = server.AcceptTcpClient();
            using var stream = client.GetStream();
            var request = new StringBuilder();
            var buffer = new byte[4096];
            while (!request.ToString().Contains("\r\n\r\n", StringComparison.Ordinal) && stream.Read(buffer) is > 0 and var read)
                request.Append(Encoding.ASCII.GetString(buffer, 0, read));
            var body = Encoding.UTF8.GetBytes("""{"word":"天気"}""");
            stream.Write(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"));
            stream.Write(body);
            return request.ToString();
        });
        Write("net.js", $$"""
            async function convert(input) {
              const response = await fetch("http://127.0.0.1:{{((IPEndPoint)server.LocalEndpoint).Port}}/word?q=" + encodeURIComponent(input.reading));
              return [(await response.json()).word];
            }
            """);
        _host.Refresh();
        Assert.Equal(["天気"], Candidates("てんき"));
        Assert.StartsWith("GET /word?q=%E3%81%A6%E3%82%93%E3%81%8D ", serving.Result, StringComparison.Ordinal);
    }

    [Fact]
    public void Plugin_CannotAskTheLocalNetwork()
    {
        // ルーター・クラウドのメタデータ (169.254.169.254)・IPv6 の LAN。つながる前に断るので、LAN が無い PC でも待たない
        Write("lan.js", """
            async function convert(input) {
              const answers = [];
              for (const url of ["http://192.168.0.1/", "http://10.0.0.1/", "http://172.16.0.1/", "http://169.254.169.254/", "http://[fd00::1]/"]) {
                try { await fetch(url); answers.push("つながった " + url); } catch (e) { answers.push(e.message.includes("LAN") ? "LAN" : e.message); }
              }
              return answers;
            }
            """);
        _host.Refresh();
        Assert.Equal(["LAN", "LAN", "LAN", "LAN", "LAN"], Candidates("らん"));
    }

    [Fact]
    public void Plugin_ThatCrashes_DoesNotStopTheOthers()
    {
        // Jint の制限に数えられない再帰。子プロセスが落ちるか、1 回の呼び出しの限度を超えて終わる
        Write("a-crash.js", """
            function convert(input) {
              if (input.reading !== "おちる") return null;
              function* deep() { yield* deep(); }
              return [...deep()];
            }
            """);
        Write("b-echo.js", """
            function convert(input) { return ["「" + input.reading + "」"]; }
            """);
        _host.Refresh();
        Assert.Equal(["「まえ」"], Candidates("まえ"));
        var watch = Stopwatch.StartNew();
        Assert.Empty(_host.Candidates("おちる", long.MaxValue));
        Assert.True(watch.ElapsedMilliseconds < 1000, $"落ちるプラグインを {watch.ElapsedMilliseconds}ms 待った");
        // 次の問い合わせで起動し直す
        Assert.Equal(["「あと」"], Candidates("あと"));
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

    private const string Keys = """
        /* meltype {
          "name": "キーを変える",
          "permissions": ["input"],
          "keys": ["Ctrl+G"]
        } */
        function convert(input) { return input.reading === "じゅんび" ? ["できた"] : null; }
        function onKey(input) {
          if (input.key === "x") return { keys: "nya" };
          if (input.key === "q") return false;
          if (input.ctrl && input.key === "g") return { insert: "★" };
          return null;
        }
        """;

    [Fact]
    public void KeyHook_IsNotCalled_UntilAllowedInTheSettingsApp()
    {
        Write("keys.js", Keys);
        _host.Refresh();
        Assert.Equal(["できた"], Candidates("じゅんび"));
        Assert.False(_host.HooksKeys);
        var k = new Keyboard { Plugins = _host };
        k.Type("kax\n");
        Assert.Equal("かx", k.Host.Document);
    }

    [Fact]
    public void KeyHook_TypesOtherKeys_IgnoresKeys_AndInserts()
    {
        Write("keys.js", Keys);
        Allow("keys.js");
        _host.Refresh();
        Until(() => _host.Key(Key("x")) is not null && _host.Key(Key("g", ctrl: true)) is not null);
        var k = new Keyboard { Plugins = _host };
        k.Type("kaqx\n");
        Assert.Equal("かにゃ", k.Host.Document);
        // 説明の keys は、変換していないときも受け取る
        k.Key(VirtualKeys.LControl);
        k.Press('G');
        k.Key(VirtualKeys.LControl, up: true);
        Assert.Equal("かにゃ★", k.Host.Document);
    }

    [Fact]
    public void CommitHook_RewritesTheCommittedText_WithTheSettingsValue()
    {
        Write("suffix.js", """
            /* meltype {
              "permissions": ["input"],
              "settings": [{ "key": "suffix", "label": "語尾", "type": "text", "default": "にゃ" }]
            } */
            function onCommit(input) { return input.text + meltype.settings.suffix; }
            """);
        Allow("suffix.js", new() { ["suffix"] = "\"わん\"" });
        _host.Refresh();
        Until(() => _host.Commit("じゅんび") is not null);
        var k = new Keyboard { Plugins = _host };
        k.Type("neko\n");
        Assert.Equal("ねこわん", k.Host.Document);
    }

    [Fact]
    public void Hint_IsShownAtTheStartOfTheGuide()
    {
        Write("score.js", """
            /* meltype { "permissions": ["input"] } */
            let score = 0;
            meltype.hint = "スコア 0";
            function onKey(input) {
              if (input.key.length === 1) meltype.hint = "スコア " + ++score;
              return null;
            }
            """);
        Allow("score.js");
        _host.Refresh();
        Until(() => _host.Hint == "スコア 0");
        // 1 回目は Jint のコンパイルで間に合わないことがあるので、変換していないキーで済ませる
        Until(() => _host.Key(Key("Escape")) is null && _host.HooksKeys);
        var k = new Keyboard { Plugins = _host };
        k.Type("ka");
        Assert.StartsWith("スコア ", k.Host.View!.Hint, StringComparison.Ordinal);
    }

    [Fact]
    public void Hooks_AreNotCalled_InFieldsThatForbidLearning()
    {
        Write("keys.js", Keys);
        Allow("keys.js");
        _host.Refresh();
        Until(() => _host.Key(Key("x")) is not null);
        var k = new Keyboard { Plugins = _host, Private = true };
        k.Type("kax\n");
        Assert.Equal("かx", k.Host.Document);
    }
}
