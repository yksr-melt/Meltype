// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Composition;
using Meltype.Config;
using Meltype.Conversion.Engines;
using Meltype.Conversion.Utility;
using Meltype.Conversion;
using Meltype.Detection;
using Meltype.Diagnostics;
using Meltype.Dictionary;
using Meltype.Ime;
using Meltype.Input;
using Meltype.Learning;
using Meltype.Libraries.Chars;
using Meltype.Notation;
using static Meltype.DevTools.TypingHarness;

namespace Meltype.Tests;

/// <summary>「#123」を GitHub の Issue・Pull Request のタイトルにする変換。</summary>
public static class GitHubTitleConversionTests
{

    [Fact]
    public static void Issue291_HashNumberOffersGitHubTitle()
    {
        var titles = new GitHubIssueTitles((repository, number) => Task.FromResult<string?>(repository == "meltype/Meltype" && number == 123 ? "変換ボックスが隠れる" : null));
        var k = new Keyboard { GitHubRepository = "meltype/Meltype", GitHubTitles = titles };
        k.Type("#123 ");
        var candidates = k.Host.View!.Candidates;
        Assert.True(candidates.Contains("#123 変換ボックスが隠れる") && candidates.Contains("meltype/Meltype#123"), string.Join(",", candidates));
        Assert.True(GitHubIssueTitles.IsRepository("a-b/c_d.e") && !GitHubIssueTitles.IsRepository("a/b/c") && !GitHubIssueTitles.IsRepository("a b/c"), "リポジトリの形");
        Assert.True(new GitHubIssueTitles((_, _) => throw new InvalidOperationException()).Lookup("a/b", 1) is null, "失敗は null");
        // 調べられなかった番号 (404・レート制限) は、しばらくしたらもう一度調べる。ずっと覚えて二度と調べない、ということはしない
        var calls = 0;
        var time = new FakeTimeProvider();
        var retry = new GitHubIssueTitles((_, _) => Task.FromResult<string?>(++calls == 1 ? null : "直った"), time);
        Assert.True(retry.Lookup("a/b", 7) is null, "1 回目は調べられなかった");
        Assert.True(retry.Lookup("a/b", 7) is null && calls == 1, "すぐには調べ直さない");
        time.Advance(retry.RetryAfter);
        retry.Lookup("a/b", 7); // 期限が切れたので覚えたものを捨てる
        Assert.Equal("直った", retry.Lookup("a/b", 7) ?? "(調べ直さなかった)", "しばらくしたら調べ直す");
        // 調べている途中は、最初の 1 回だけ待つ (打鍵のたびに UI スレッドを止めない)
        var slowTime = new FakeTimeProvider();
        using var asked = new ManualResetEventSlim();
        var answer = new TaskCompletionSource<string?>();
        var never = new TaskCompletionSource<string?>();
        var slow = new GitHubIssueTitles((_, number) =>
        {
            asked.Set();
            return number == 9 ? answer.Task : never.Task;
        }, slowTime);
        var waiting = Task.Run(() => slow.Lookup("a/b", 9));
        Assert.True(asked.Wait(5000), "調べ始める");
        answer.SetResult("遅い");
        Assert.Equal("遅い", waiting.Result ?? "(待たなかった)", "Timeout までに分かれば返す");
        // (時間の上限は、壊れて終わらないときに止めるため)
        var timingOut = Task.Run(() => slow.Lookup("a/b", 10));
        Assert.True(SpinWait.SpinUntil(() => { slowTime.Advance(slow.Timeout); return timingOut.IsCompleted; }, 5000) && timingOut.Result is null, "Timeout が過ぎたら null");
        Assert.True(Task.Run(() => slow.Lookup("a/b", 10)).Wait(5000), "2 回目からは待たない");
    }

    [Fact]
    public static void GitHubTitleWithControlCharactersIsNotOffered()
    {
        // タイトルは誰でも決められる。改行・ESC の入ったタイトルは、確定すると入力欄や端末に届くので出さない (#123 だけ出す)
        foreach (var bad in (string[])["行\n2 行目", "題\u001b]0;x\u0007", "題\u009b2J"])
        {
            var titles = new GitHubIssueTitles((_, _) => Task.FromResult<string?>(bad));
            var k = new Keyboard { GitHubRepository = "a/b", GitHubTitles = titles };
            k.Type("#5 ");
            var candidates = k.Host.View!.Candidates;
            Assert.True(candidates.Contains("#5") && !candidates.Any(c => c.Contains('行') || c.Contains('題')), string.Join(",", candidates));
        }
        // 絵文字 (ZWJ を含む) のタイトルはそのまま出す
        var emoji = new Keyboard { GitHubRepository = "a/b", GitHubTitles = new GitHubIssueTitles((_, _) => Task.FromResult<string?>("👩‍💻 修正")) };
        emoji.Type("#6 ");
        Assert.True(emoji.Host.View!.Candidates.Contains("#6 👩‍💻 修正"), string.Join(",", emoji.Host.View.Candidates));
    }

    [Fact]
    public static void Issue865_HashNumberIsOneClause()
    {
        // #123 は # と 123 を別々の文節に変換しない (タイトルが無い・リポジトリが空でも)
        var k = new Keyboard();
        k.Type("#123 ");
        Assert.True(k.Host.View is { } view && view.Candidates.Contains("#123") && view.Candidates.Contains("＃１２３"), string.Join(",", k.Host.View?.Candidates ?? []));
        var none = new Keyboard { GitHubRepository = "a/b", GitHubTitles = new GitHubIssueTitles((_, _) => Task.FromResult<string?>(null)) };
        none.Type("#45 ");
        Assert.True(none.Host.View is { } v && v.Candidates.Contains("#45"), string.Join(",", none.Host.View?.Candidates ?? []));
    }

    [Fact]
    public static void Issue1934_GitHubTitlesNeedOnlyTheRepository()
    {
        // リポジトリが書いてあれば出す。空なら問い合わせない (ON/OFF の項目は消した)
        var asked = 0;
        var titles = new GitHubIssueTitles((_, _) => { asked++; return Task.FromResult<string?>("タイトル"); });
        var empty = new Keyboard { GitHubTitles = titles };
        empty.Type("#12 ");
        Assert.True(asked == 0 && empty.Host.View is { } view && !view.Candidates.Any(c => c.Contains("タイトル", StringComparison.Ordinal)), string.Join(",", empty.Host.View?.Candidates ?? []));
        var set = new Keyboard { GitHubRepository = "a/b", GitHubTitles = titles };
        set.Type("#12 ");
        Assert.True(set.Host.View is { } shown && shown.Candidates.Contains("#12 タイトル"), string.Join(",", set.Host.View?.Candidates ?? []));
    }

    [Fact]
    public static void Issue866_GitHubRepositorySettingIsNormalized()
    {
        // 設定のリポジトリは、空白・URL・.git が付いていても「所有者/名前」として問い合わせる
        foreach (var setting in (string[])[" meltype/Meltype ", "https://github.com/meltype/Meltype", "github.com/meltype/Meltype.git", "https://github.com/meltype/Meltype/issues/1"])
        {
            Assert.Equal("meltype/Meltype", GitHubIssueTitles.Normalize(setting), setting);
            var titles = new GitHubIssueTitles((repository, number) => Task.FromResult<string?>(repository == "meltype/Meltype" && number == 866 ? "候補に出ない" : null));
            var k = new Keyboard { GitHubRepository = setting, GitHubTitles = titles };
            k.Type("#866 ");
            var candidates = k.Host.View?.Candidates ?? [];
            Assert.True(candidates.Contains("#866 候補に出ない") && candidates.Contains("meltype/Meltype#866"), setting + ": " + string.Join(",", candidates));
        }
    }
}
