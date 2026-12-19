// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Config;
using Meltype.Conversion;
using Meltype.Conversion.Engines;

namespace Meltype.Tests;

/// <summary>Zenzai を同梱して既定 ON にしたこと (issue #1120・#1130)。</summary>
public static class ZenzaiDefaultTests
{
    [Fact]
    public static void ZenzaiDefault_NewSettingsUseZenzai()
    {
        Assert.True(new Settings().UseZenzai, "新しい設定では Zenzai を使う");
        Assert.Equal("", new Settings().ZenzaiServerPath, "場所は空 (同梱のものを使う)");
    }

    [Fact]
    public static void ZenzaiDefault_MigratesOnlyUntouchedOff()
    {
        foreach (var (json, expected, why) in new[]
        {
            ("{ \"SettingsVersion\": 8, \"UseZenzai\": false }", true, "前の既定 (OFF・場所が空) は ON にする"),
            ("{ \"SettingsVersion\": 8, \"UseZenzai\": false, \"ZenzaiModelPath\": \"C:\\\\m.gguf\" }", false, "自分で場所を書いて OFF にした人はそのまま"),
            ("{ \"SettingsVersion\": 8, \"UseZenzai\": true, \"ZenzaiServerPath\": \"C:\\\\s.exe\" }", true, "ON はそのまま"),
            ($"{{ \"SettingsVersion\": {Settings.CurrentVersion}, \"UseZenzai\": false }}", false, "移行の後に OFF にしたものは戻さない"),
        })
        {
            using var directory = new TempDirectory();
            Assert.Equal(expected, Settings.Load(directory.Write("config.json", json)).UseZenzai, why);
        }
    }

    [Fact]
    public static void ZenzaiBundle_EmptyPathUsesBundledFiles()
    {
        using var directory = new TempDirectory();
        var root = directory.Path;
        Directory.CreateDirectory(Path.Combine(root, "zenzai"));
        Assert.Equal(Path.Combine(root, "zenzai", ZenzaiBundle.ServerFileName), ZenzaiBundle.ServerPath("  ", root), "空白だけなら同梱の llama-server");
        Assert.True(!File.Exists(ZenzaiBundle.ModelPath("", root)), "同梱のモデルが無ければ、無い場所 (見つからないと答える)");
        var model = directory.Write(Path.Combine("zenzai", "zenz-test.gguf"), "");
        Assert.Equal(model, ZenzaiBundle.ModelPath("", root), "名前によらず、同梱の .gguf を使う");
        Assert.Equal("D:\\my.gguf", ZenzaiBundle.ModelPath(" D:\\my.gguf ", root), "書いた場所を優先する");
    }
}
