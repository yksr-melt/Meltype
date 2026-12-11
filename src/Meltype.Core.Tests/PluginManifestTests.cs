// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text.Json.Nodes;
using Meltype.Conversion.Utility;

namespace Meltype.Tests;

/// <summary>プラグインの先頭のコメントの説明と、設定アプリで決めた許可・設定の値 (plugins/settings.json)。</summary>
public sealed class PluginManifestTests
{
    private const string Game = """
        /* meltype {
          "name": "タイピングゲーム",
          "description": "打った文字を数える",
          "permissions": ["input", "lan"],
          "keys": ["Ctrl+G"],
          "settings": [
            { "key": "sound", "label": "音を出す", "type": "boolean" },
            { "key": "goal", "type": "number", "default": 100 },
            { "key": "level", "type": "choice", "choices": ["かんたん", "むずかしい"] },
          ]
        } */
        function onKey(input) { return null; }
        """;

    [Fact]
    public void Read_TheLeadingComment()
    {
        var manifest = PluginManifest.Read(Game);
        Assert.Equal("タイピングゲーム", manifest.Name);
        Assert.Equal(["input", "lan"], manifest.Permissions);
        Assert.Equal(["Ctrl+G"], manifest.Keys);
        Assert.Equal(["sound", "goal", "level"], manifest.Settings.Select(s => s.Key));
    }

    [Theory]
    [InlineData("function convert(input) { return null; }")]
    [InlineData("/* ふつうのコメント */\nfunction convert(input) { return null; }")]
    public void PluginWithoutTheComment_HasAnEmptyManifest(string source)
    {
        var manifest = PluginManifest.Read(source);
        Assert.Null(manifest.Name);
        Assert.Empty(manifest.Permissions);
    }

    [Theory]
    [InlineData("""/* meltype { "permissions": ["files"] } */""", "知らない許可")]
    [InlineData("""/* meltype { "settings": [{ "key": "a", "type": "color" }] } */""", "使えません")]
    [InlineData("""/* meltype { "settings": [{ "key": "a", "type": "choice" }] } */""", "choices")]
    [InlineData("""/* meltype { "settings": [{ "key": "a", "type": "number", "default": "1" }] } */""", "default")]
    [InlineData("""/* meltype { "settings": [{ "key": "a", "type": "text" }, { "key": "a", "type": "text" }] } */""", "同じ key")]
    [InlineData("""/* meltype { "name": """, "*/")]
    [InlineData("""/* meltype { "name": } */""", "JSON")]
    public void WrongManifest_IsAnError(string source, string reason)
    {
        var error = Assert.Throws<InvalidDataException>(() => PluginManifest.Read(source));
        Assert.Contains(reason, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Settings_AreTheSavedValues_OrTheDefaults()
    {
        var manifest = PluginManifest.Read(Game);
        AssertJson("""{"sound":false,"goal":100,"level":"かんたん"}""", manifest.SettingsJson(null));
        // 種類の違う値 (プラグインが設定の種類を変えた) は既定の値にする
        var config = new PluginConfig { Values = { ["sound"] = PluginSetting.Of(true), ["goal"] = PluginSetting.Of("たくさん"), ["level"] = PluginSetting.Of("むずかしい") } };
        AssertJson("""{"sound":true,"goal":100,"level":"むずかしい"}""", manifest.SettingsJson(config));
    }

    [Fact]
    public void Allowed_AreTheRequestedPermissionsTheUserAllowed()
    {
        var manifest = PluginManifest.Read("""/* meltype { "permissions": ["input"] } */""");
        Assert.Empty(manifest.Allowed(null));
        // 求めていない許可は、設定アプリで許可していても使えない (プラグインが後から求めたら、もう一度許可する)
        Assert.Equal(["input"], manifest.Allowed(new PluginConfig { Allowed = ["input", "lan"] }));
    }

    [Fact]
    public void Config_IsWrittenAndReadAgain()
    {
        var directory = Directory.CreateTempSubdirectory("meltype-plugins-").FullName;
        try
        {
            Assert.Empty(PluginConfig.Read(directory));
            PluginConfig.Write(directory, new() { ["game.js"] = new PluginConfig { Allowed = ["input"], Values = { ["goal"] = PluginSetting.Of(3m) } } });
            var read = PluginConfig.Read(directory)["game.js"];
            Assert.Equal(["input"], read.Allowed);
            Assert.Equal(3, read.Values["goal"].GetInt32());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static void AssertJson(string expected, string actual) =>
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), JsonNode.Parse(actual)), actual);
}
