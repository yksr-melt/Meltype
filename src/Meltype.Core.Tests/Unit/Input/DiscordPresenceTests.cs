// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Meltype.Input;

namespace Meltype.Tests;

/// <summary>Discord のステータス (Rich Presence) に出す内容と、IPC の形。</summary>
public static class DiscordPresenceTests
{
    [Fact]
    public static void Frame_IsOpcodeLengthAndUtf8Json()
    {
        var frame = DiscordPresence.Frame(1, "{\"a\":\"打\"}");
        Assert.Equal(1, BitConverter.ToInt32(frame, 0));
        Assert.Equal(frame.Length - 8, BitConverter.ToInt32(frame, 4));
        Assert.Equal("{\"a\":\"打\"}", Encoding.UTF8.GetString(frame, 8, frame.Length - 8));
    }

    [Fact]
    public static void Activity_ShowsCountsAndStartupTime()
    {
        var startedAt = new DateTimeOffset(2009, 2, 14, 8, 31, 30, 750, TimeSpan.FromHours(9));
        using var doc = JsonDocument.Parse(DiscordPresence.ActivityJson(new(12345, 1234567), 250, startedAt));
        var root = doc.RootElement;
        Assert.Equal("今日 12,345 打", root.GetProperty("details").GetString());
        Assert.Equal("合計 1,234,567 打 · 250 打/分", root.GetProperty("state").GetString());
        var timestamps = root.GetProperty("timestamps");
        Assert.Equal(1_234_567_890L, timestamps.GetProperty("start").GetInt64());
        Assert.True(!timestamps.TryGetProperty("end", out _), "終了時刻は送らず、経過時間を表示する");
        // 表示する欄だけ。入力内容・アプリ名などは入れない
        var names = root.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal("buttons,details,state,timestamps", string.Join(",", names));
    }

    [Fact]
    public static void Activity_OmitsKpmBeforeSecondUpdate()
    {
        using var doc = JsonDocument.Parse(DiscordPresence.ActivityJson(new(0, 0), null, DateTimeOffset.UnixEpoch));
        Assert.Equal("合計 0 打", doc.RootElement.GetProperty("state").GetString());
    }

    [Fact]
    public static void VerifyResponse_RejectsDiscordErrorAndClose()
    {
        AssertIOException(() => DiscordPresence.VerifyResponse(
            1, "{\"cmd\":\"SET_ACTIVITY\",\"evt\":\"ERROR\",\"data\":{\"code\":4000,\"message\":\"Invalid activity\"}}"), "4000");
        AssertIOException(() => DiscordPresence.VerifyResponse(2, "{}"), "接続を閉じました");
        AssertIOException(() => DiscordPresence.VerifyResponse(7, "{}"), "opcode");
    }

    [Fact]
    public static void VerifyResponse_AcceptsNormalReply()
    {
        DiscordPresence.VerifyResponse(0, "{\"evt\":\"READY\"}");
        DiscordPresence.VerifyResponse(1, "{\"cmd\":\"SET_ACTIVITY\",\"data\":{}}");
    }

    [Fact]
    public static async Task Ping_IsAnsweredWithPong_AndTheReplyAfterItIsRead()
    {
        // PING を不明な opcode として扱い、つなぎ直していた
        // PONG を返さない実装では discord 側の読み取りが待ち続けるので、時間を区切って失敗にする
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        var token = timeout.Token;
        var name = $"meltype-test-{Guid.NewGuid():N}";
        await using var discord = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        await using var meltype = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await Task.WhenAll(discord.WaitForConnectionAsync(token), meltype.ConnectAsync(token));

        var reply = DiscordPresence.ReadReplyAsync(meltype, token);
        await discord.WriteAsync(DiscordPresence.Frame(3, "{\"n\":1}"), token);
        var pong = new byte[DiscordPresence.Frame(4, "{\"n\":1}").Length];
        await discord.ReadExactlyAsync(pong, token);
        Assert.Equal(DiscordPresence.Frame(4, "{\"n\":1}"), pong);

        await discord.WriteAsync(DiscordPresence.Frame(1, "{\"cmd\":\"SET_ACTIVITY\"}"), token);
        Assert.Equal((1, "{\"cmd\":\"SET_ACTIVITY\"}"), await reply);
    }

    [Fact]
    public static void SetActivity_NullClearsPresence()
    {
        using var doc = JsonDocument.Parse(DiscordPresence.SetActivityJson(null));
        Assert.Equal("SET_ACTIVITY", doc.RootElement.GetProperty("cmd").GetString());
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("args").GetProperty("activity").ValueKind);
    }

    [Fact]
    public static void KeysPerMinute_ScalesToOneMinuteAndNeverNegative()
    {
        Assert.Equal(120L, DiscordPresence.KeysPerMinute(40, TimeSpan.FromSeconds(20)));
        Assert.Equal(0L, DiscordPresence.KeysPerMinute(-5, TimeSpan.FromSeconds(20))); // リセットした直後
        Assert.Equal(0L, DiscordPresence.KeysPerMinute(10, TimeSpan.Zero));
    }

    private static void AssertIOException(Action action, string message) => Assert.Contains(message, Assert.Throws<IOException>(action).Message, StringComparison.Ordinal);

    [Fact]
    public static void NoDiscord_DoesNotThrowAndDisposesQuickly()
    {
        // Discord が起動していなくても例外を外に出さず、すぐ止まる
        var presence = new DiscordPresence(() => true, () => new(1, 1), "0");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        presence.Dispose();
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), "すぐ止まる");
    }
}
