// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text.Json.Serialization;

namespace Meltype.Conversion.Utility;

// Core とプラグインの子プロセス (src/Meltype.Plugins) が 1 行に 1 つずつ送る JSON。
// 両方の形を 1 か所にするため、このファイルは Meltype.Plugins もコンパイルする (Meltype.Plugins.csproj)。Core のほかの型は使わない。
// 子プロセスは、起動してプラグインを読んだら PluginResponse を 1 行返し (Errors は読めなかったプラグイン、Logs は読み込みで書いたログ)、
// そのあと PluginRequest を 1 行受け取るたびに PluginResponse を 1 行返す。

/// <summary>変換を始めたときの入力の読み (入力の全体が日本語の区間 1 つのときだけ問い合わせる。PluginConversion.cs)。</summary>
internal sealed record PluginRequest(string Reading);

/// <summary>すべてのプラグインの候補 (ファイル名の順) と、失敗したプラグイン、プラグインが console に書いたログ。</summary>
internal sealed record PluginResponse(IReadOnlyList<string> Candidates, IReadOnlyList<PluginError> Errors, IReadOnlyList<PluginLog> Logs);

/// <summary>
/// 失敗したプラグイン (ファイル名)。Reason は子プロセスが書いた理由 (時間を超えた・文法の誤りなど)。
/// Message はプラグインが投げた例外の文で、打った文字が入っていることがあるので、ログには設定「ログに入力した文字を残す」に従って書く。
/// </summary>
internal sealed record PluginError(string Plugin, string Reason, string? Message);

/// <summary>プラグイン (ファイル名) が console に書いた 1 行。読みが入っていることがあるので、ログには設定「ログに入力した文字を残す」に従って書く。</summary>
internal sealed record PluginLog(string Plugin, string Message);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(PluginRequest))]
[JsonSerializable(typeof(PluginResponse))]
internal sealed partial class PluginJsonContext : JsonSerializerContext;
