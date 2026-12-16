// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Detection;
using Meltype.Input;

namespace Meltype.Tests;

public static class RawCandidateTests
{
    [Fact]
    public static void Conversion_OffersTypedLetters_AndLearns()
    {
        var memory = new LanguageMemory(null);
        var k = new TypingHarness.Keyboard(languages: memory);
        k.Type("tao ");
        var candidates = k.Host.View!.Candidates;
        Assert.True(candidates.Contains("tao") && candidates.Contains("ｔａｏ"), $"候補に打ったままの英字と全角の英字: {string.Join(" ", candidates)}");
        // Space を連打して英字まで送る
        for (var i = 0; i < 10 && k.Host.View!.Candidates[k.Host.View.SelectedIndex] != "tao"; i++) k.Press(VirtualKeys.Space);
        k.Type("\n");
        Assert.Equal("tao", k.Host.Document);
        Assert.Equal(true, memory.Get("tao"), "英字を選んで確定したので覚える");
    }

    [Fact]
    public static void EnglishWordEndingInN_BeforeParticle()
    {
        foreach (var (typed, expected) in new[] { ("pythonnobug", "pythonのbug"), ("kotlinnihenkou", "kotlinにへんこう"), ("kannji", "かんじ"), ("konnnichiha", "こんにちは") })
        {
            var k = new TypingHarness.Keyboard();
            k.Type(typed);
            Assert.Equal(expected, k.Showing, typed);
        }
    }
}
