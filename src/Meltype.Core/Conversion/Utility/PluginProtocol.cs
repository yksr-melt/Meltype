// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text.Json.Serialization;

namespace Meltype.Conversion.Utility;

// Core とプラグインの子プロセス (src/Meltype.Plugins) が 1 行に 1 つずつ送る JSON。
// 両方の形を 1 か所にするため、このファイルは Meltype.Plugins もコンパイルする (Meltype.Plugins.csproj)。Core のほかの型は使わない。
// 子プロセスは、起動してプラグインを読んだら Id 0 の PluginResponse を 1 行返す (Plugins は読めたプラグイン、Errors は読めなかったプラグイン、
// Logs は読み込みで書いたログ)。そのあと PluginRequest を受け取るたびに、同じ Id の PluginResponse を 1 行返す。
// 要求は答えを待たずに続けて送ってよく、答えの順番は要求の順番とは限らない (プラグインごとに別のスレッドで動かすので、
// fetch を待っているプラグインの convert より先に、ほかのプラグインの onKey が答える)。
// 1 つのプラグインが止まらずに子プロセスが終わるときは、Id 0 の PluginResponse で理由を送る。

/// <summary>プラグインの関数。Convert は convert(input)、Key は onKey(input)、Commit は onCommit(input)。</summary>
internal enum PluginCall
{
    Convert,
    Key,
    Commit,
}

/// <summary>
/// プラグインの関数を呼ぶ要求。Reading は Convert の読み (入力の全体が日本語の区間 1 つのときだけ問い合わせる。PluginConversion.cs)、
/// Key は Key のキー、Text は Commit の確定する文字。
/// </summary>
internal sealed record PluginRequest(long Id, PluginCall Call)
{
    public string? Reading { get; init; }
    public PluginKey? Key { get; init; }
    public string? Text { get; init; }
}

/// <summary>
/// 押したキー。Key は入る文字 (Ctrl などと一緒なら、そのキーの小文字) か、文字の無いキーの名前 (Enter・Backspace など。ブラウザーの KeyboardEvent.key と同じ)。
/// Composing は変換中の文字 (変換していなければ空)。
/// </summary>
internal sealed record PluginKey(string Key, bool Shift, bool Ctrl, bool Alt, bool Meta, string Composing);

/// <summary>
/// 要求への答え。Candidates は Convert の候補 (ファイル名の順)、Action は Key で最初に動きを返したプラグインの動き、Text は Commit で書き換えた文字
/// (書き換えたプラグインが無ければ null)。Hints は呼んだプラグインの meltype.hint、Errors は失敗したプラグイン、Logs はプラグインが console に書いたもの。
/// Plugins は Id 0 の答え (起動したとき) だけにある、読めたプラグイン。
/// </summary>
internal sealed record PluginResponse(long Id)
{
    public IReadOnlyList<string> Candidates { get; init; } = [];
    public PluginKeyAction? Action { get; init; }
    public string? Text { get; init; }
    public IReadOnlyList<PluginHint> Hints { get; init; } = [];
    public IReadOnlyList<PluginError> Errors { get; init; } = [];
    public IReadOnlyList<PluginLog> Logs { get; init; } = [];
    public IReadOnlyList<PluginInfo>? Plugins { get; init; }
}

/// <summary>onKey が返した動き: Ignore はキーを捨てる、Keys はキーの代わりにこの文字を打ったことにする、Insert は変換中の文字を確定してからこの文字を入れる。</summary>
internal sealed record PluginKeyAction(bool Ignore = false, string? Keys = null, string? Insert = null);

/// <summary>プラグイン (ファイル名) の meltype.hint。null なら出さない。</summary>
internal sealed record PluginHint(string Plugin, string? Text);

/// <summary>読めたプラグイン (ファイル名) と、呼べる関数 (許可の要る関数は、許可されたものだけ)、変換していないときも受け取るキー (説明の keys)。</summary>
internal sealed record PluginInfo(string Plugin, IReadOnlyList<PluginCall> Calls, IReadOnlyList<string> Keys);

/// <summary>
/// 失敗したプラグイン (ファイル名)。Reason は子プロセスが書いた理由 (時間を超えた・文法の誤りなど)。
/// Message はプラグインが投げた例外の文で、打った文字が入っていることがあるので、ログには設定「ログに入力した文字を残す」に従って書く。
/// </summary>
internal sealed record PluginError(string Plugin, string Reason, string? Message);

/// <summary>プラグイン (ファイル名) が console に書いた 1 行。打った文字が入っていることがあるので、ログには設定「ログに入力した文字を残す」に従って書く。</summary>
internal sealed record PluginLog(string Plugin, string Message);

internal static class PluginProtocol
{
    /// <summary>
    /// 子プロセスが onKey・onCommit の答えを待つ長さ。Core はキーの処理で答えを PluginHost.WaitMs まで待つので、それより短くして、
    /// 間に合ったプラグインの答えだけでも返す (間に合わないプラグインは飛ばす)。
    /// </summary>
    public const int HookBudgetMs = 40;
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(PluginRequest))]
[JsonSerializable(typeof(PluginResponse))]
internal sealed partial class PluginJsonContext : JsonSerializerContext;
