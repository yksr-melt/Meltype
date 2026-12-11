// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Meltype.Conversion.Utility;

// プラグインの説明と、設定アプリで決めた許可・設定の値。Core・プラグインの子プロセス・設定アプリが読むので、
// このファイルは Meltype.Plugins もコンパイルする (Meltype.Plugins.csproj)。Core のほかの型は使わない。

/// <summary>
/// プラグインの説明。プラグインのファイルの先頭のコメントに JSON で書く (<c>/* meltype { ... } */</c>)。
/// Meltype はプラグインを実行せずに読む (設定アプリも、求める許可と設定を出すために読む)。説明の無いプラグインは、許可の要らない convert だけを使える。
/// Keys は、変換していないときも onKey で受け取るキー (設定の切り替えキーと同じ書き方。Ctrl+K など)。
/// </summary>
public sealed record PluginManifest
{
    public string? Name { get; init; }
    public string? Description { get; init; }
    public IReadOnlyList<string> Permissions { get; init; } = [];
    public IReadOnlyList<string> Keys { get; init; } = [];
    public IReadOnlyList<PluginSetting> Settings { get; init; } = [];

    /// <summary>許可: 打った文字をすべて読み、キーと確定する文字を変える (onKey・onCommit を呼ぶ)。</summary>
    public const string Input = "input";

    /// <summary>許可: fetch で LAN (ルーター・NAS など) に問い合わせる。</summary>
    public const string Lan = "lan";

    public static readonly IReadOnlyList<string> KnownPermissions = [Input, Lan];

    private const string Marker = "meltype";

    /// <summary>
    /// プラグインのソースの説明。先頭 (空白の後) が <c>/* meltype</c> で始まるコメントでなければ、空の説明。
    /// 読めない・知らない許可や設定の種類がある説明は、プラグインの誤りなので InvalidDataException (プラグインを動かさない)。
    /// </summary>
    public static PluginManifest Read(string source)
    {
        var text = source.TrimStart('﻿', ' ', '\t', '\r', '\n');
        if (!text.StartsWith("/*", StringComparison.Ordinal)) return new();
        var start = 2;
        while (start < text.Length && char.IsWhiteSpace(text[start])) start++;
        if (string.CompareOrdinal(text, start, Marker, 0, Marker.Length) != 0) return new();
        start += Marker.Length;
        var end = text.IndexOf("*/", start, StringComparison.Ordinal);
        if (end < 0) throw new InvalidDataException("説明のコメントが */ で終わっていません");
        PluginManifest manifest;
        try
        {
            manifest = JsonSerializer.Deserialize(text[start..end], PluginManifestJsonContext.Default.PluginManifest) ?? new();
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"説明の JSON を読めません: {ex.Message}", ex);
        }
        if (manifest.Permissions.FirstOrDefault(p => !KnownPermissions.Contains(p)) is { } unknown)
            throw new InvalidDataException($"説明の permissions に知らない許可 \"{unknown}\" があります ({string.Join("・", KnownPermissions)} を使えます)");
        foreach (var setting in manifest.Settings) setting.Check();
        if (manifest.Settings.GroupBy(s => s.Key).FirstOrDefault(g => g.Count() > 1) is { } duplicated)
            throw new InvalidDataException($"説明の settings に同じ key \"{duplicated.Key}\" が 2 つあります");
        return manifest;
    }

    /// <summary>プラグインに渡す設定の値 (meltype.settings) の JSON。保存した値が無い・種類が違う設定は既定の値。</summary>
    public string SettingsJson(PluginConfig? config)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            foreach (var setting in Settings)
            {
                writer.WritePropertyName(setting.Key);
                setting.ValueOf(config?.Values.GetValueOrDefault(setting.Key)).WriteTo(writer);
            }
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>求める許可のうち、ユーザーが許可したもの。</summary>
    public IReadOnlyList<string> Allowed(PluginConfig? config) => [.. Permissions.Where(p => config?.Allowed.Contains(p) == true)];
}

/// <summary>
/// プラグインの設定 1 つ。設定アプリが Type の部品で出し、値を <see cref="PluginConfig"/> に保存する。
/// Type は boolean (ON / OFF)・number (数)・text (文字)・choice (Choices から選ぶ)。Default が無ければ false・0・空・最初の選択肢。
/// </summary>
public sealed record PluginSetting
{
    public string Key { get; init; } = "";
    public string? Label { get; init; }
    public string? Description { get; init; }
    public string Type { get; init; } = "";
    public JsonElement? Default { get; init; }
    public IReadOnlyList<string> Choices { get; init; } = [];

    public const string Boolean = "boolean";
    public const string Number = "number";
    public const string Text = "text";
    public const string Choice = "choice";

    /// <summary>saved がこの設定の種類の値ならそれ、違えば (保存していなければ) 既定の値。</summary>
    public JsonElement ValueOf(JsonElement? saved) => saved is { } value && Fits(value) ? value : DefaultValue;

    public JsonElement DefaultValue => Default ?? Type switch
    {
        Boolean => Element("false"),
        Number => Element("0"),
        Choice => Of(Choices[0]),
        _ => Element("\"\""),
    };

    /// <summary>設定アプリが保存する値。</summary>
    public static JsonElement Of(bool value) => Element(value ? "true" : "false");

    public static JsonElement Of(decimal value) => Element(value.ToString(CultureInfo.InvariantCulture));

    public static JsonElement Of(string value) => Element(JsonSerializer.Serialize(value, PluginManifestJsonContext.Default.String));

    /// <summary>value がこの設定の種類の値か。</summary>
    public bool Fits(JsonElement value) => Type switch
    {
        Boolean => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        Number => value.ValueKind == JsonValueKind.Number,
        Text => value.ValueKind == JsonValueKind.String,
        Choice => value.ValueKind == JsonValueKind.String && Choices.Contains(value.GetString()),
        _ => false,
    };

    internal void Check()
    {
        if (Key.Length == 0) throw new InvalidDataException("説明の settings に key の無い設定があります");
        if (Type is not (Boolean or Number or Text or Choice))
            throw new InvalidDataException($"設定 \"{Key}\" の type \"{Type}\" は使えません ({Boolean}・{Number}・{Text}・{Choice} を使えます)");
        if (Type == Choice && Choices.Count == 0) throw new InvalidDataException($"設定 \"{Key}\" の choices がありません");
        if (Default is { } value && !Fits(value)) throw new InvalidDataException($"設定 \"{Key}\" の default が type \"{Type}\" の値ではありません");
    }

    private static JsonElement Element(string json) => JsonElement.Parse(json);
}

/// <summary>
/// 設定アプリで決めた、プラグイン 1 つの許可 (Allowed) と設定の値 (Values)。プラグインのフォルダーの settings.json に、ファイル名ごとに保存する。
/// プラグインからは書けない (プラグインが書けるのは storage/ の localStorage だけ)。
/// </summary>
public sealed record PluginConfig
{
    public IReadOnlyList<string> Allowed { get; init; } = [];
    public Dictionary<string, JsonElement> Values { get; init; } = [];

    public const string FileName = "settings.json";

    /// <summary>directory (プラグインのフォルダー) の settings.json。無ければ空。読めない・JSON でなければ例外 (IOException・JsonException など)。</summary>
    public static Dictionary<string, PluginConfig> Read(string directory)
    {
        var path = Path.Combine(directory, FileName);
        if (!File.Exists(path)) return [];
        return JsonSerializer.Deserialize(File.ReadAllText(path), PluginManifestJsonContext.Default.DictionaryStringPluginConfig) ?? [];
    }

    /// <summary>directory の settings.json に書く。書いている途中で落ちても前のファイルを残すよう、別の名前に書いてから置き換える。</summary>
    public static void Write(string directory, Dictionary<string, PluginConfig> configs)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, FileName);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(configs, PluginManifestJsonContext.Default.DictionaryStringPluginConfig));
        File.Move(temporary, path, overwrite: true);
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip, WriteIndented = true)]
[JsonSerializable(typeof(PluginManifest))]
[JsonSerializable(typeof(Dictionary<string, PluginConfig>))]
[JsonSerializable(typeof(string))]
internal sealed partial class PluginManifestJsonContext : JsonSerializerContext;
