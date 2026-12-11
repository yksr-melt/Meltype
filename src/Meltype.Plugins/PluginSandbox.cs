// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text.Json;
using Meltype.Conversion.Utility;

namespace Meltype.Plugins;

/// <summary>
/// プラグインのフォルダーの *.js を読み、要求ごとにプラグインの関数を呼んで答えをまとめる。
/// プラグインのグローバルの値は、プロセスが終わるまで (ファイルか settings.json を書き換えるまで) 残る。
/// </summary>
/// <param name="send">間に合わなかった onKey・onCommit の答えのログ・失敗・案内を、届いたときに Core へ送る (Id 0)。</param>
internal sealed class PluginSandbox(Action<PluginResponse> send)
{
    private readonly List<Plugin> _plugins = [];
    // 読み込み中のものも含めた、作ったすべてのプラグイン (止まらないプラグインを見つけるため)
    private volatile Plugin[] _started = [];

    /// <summary>今の呼び出しが limit を超えても終わらないプラグインのファイル名。無ければ null。</summary>
    public string? Stuck(TimeSpan limit) => _started.FirstOrDefault(p => p.Elapsed > limit)?.Name;

    /// <summary>
    /// directory の *.js を読み、それぞれのスレッドで上から実行する。localStorage は directory の storage に保存する。フォルダーが無ければ空。
    /// 許可と設定の値は directory の settings.json (設定アプリが書く) から読む。
    /// 返すのは Id 0 の答えで、読めたプラグイン・読めなかったプラグイン (文法の誤りなど)・読み込みで書いたログと案内。
    /// </summary>
    public async Task<PluginResponse> Load(string directory)
    {
        var errors = new List<PluginError>();
        Dictionary<string, PluginConfig> configs = [];
        try
        {
            configs = PluginConfig.Read(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            errors.Add(new PluginError(PluginConfig.FileName, $"読めなかったので、許可も設定もしていないものとして動かします: {ex.Message}", null));
        }
        var plugins = new List<Plugin>();
        IEnumerable<string> paths = Directory.Exists(directory) ? Directory.EnumerateFiles(directory, "*.js").Order(StringComparer.Ordinal) : [];
        foreach (var path in paths)
        {
            var name = Path.GetFileName(path);
            try
            {
                var source = File.ReadAllText(path);
                plugins.Add(new Plugin(name, source, PluginManifest.Read(source), configs.GetValueOrDefault(name),
                    Path.Combine(directory, "storage", Path.GetFileNameWithoutExtension(name) + ".json")));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                errors.Add(new PluginError(name, $"読めませんでした: {ex.Message}", null));
            }
        }
        _started = [.. plugins];
        var outcomes = await Task.WhenAll(plugins.Select(p => p.Load())).ConfigureAwait(false);
        foreach (var (plugin, outcome) in plugins.Zip(outcomes))
        {
            // 読めなかったプラグインは呼ばない
            if (outcome.Failed) plugin.Dispose();
            else _plugins.Add(plugin);
        }
        return Response(0, outcomes) with
        {
            Errors = [.. errors, .. outcomes.SelectMany(o => o.Errors)],
            Plugins = [.. _plugins.Select(p => new PluginInfo(p.Name, p.Calls, p.Keys))],
        };
    }

    /// <summary>
    /// 要求の関数を、その関数を定義した (許可された) プラグインで呼ぶ。失敗したプラグインの答えは使わず、ほかのプラグインは続ける。
    /// convert はすべてのプラグインの答え (ファイル名の順) を待つ。
    /// onKey・onCommit はキーの処理で呼ぶので、<see cref="PluginProtocol.HookBudgetMs"/> までに答えたプラグインだけを使い、ほかの呼び出しを動かしているプラグインは飛ばす。
    /// </summary>
    public async Task<PluginResponse> Handle(PluginRequest request)
    {
        var called = _plugins.Where(p => p.Calls.Contains(request.Call)).ToList();
        switch (request.Call)
        {
            case PluginCall.Convert:
                var outcomes = await Task.WhenAll(called.Select(p => p.Call(request))).ConfigureAwait(false);
                return Response(request.Id, outcomes) with { Candidates = [.. outcomes.SelectMany(o => o.Candidates)] };
            case PluginCall.Key:
                // どのプラグインにもキーを渡す (キーを数えるプラグインなど)。動きは、ファイル名の順で最初に動きを返したプラグインのもの
                var budget = Task.Delay(PluginProtocol.HookBudgetMs);
                var calls = called.Where(p => !p.Busy).Select(p => p.Call(request)).ToList();
                await Task.WhenAny(Task.WhenAll(calls), budget).ConfigureAwait(false);
                var answered = Answered(calls);
                return Response(request.Id, answered) with { Action = answered.Select(o => o.Action).FirstOrDefault(a => a is not null) };
            default:
                return await Commit(request, called).ConfigureAwait(false);
        }
    }

    /// <summary>onCommit をファイル名の順に呼び、前のプラグインが書き換えた文字を次のプラグインに渡す。</summary>
    private async Task<PluginResponse> Commit(PluginRequest request, List<Plugin> called)
    {
        var budget = Task.Delay(PluginProtocol.HookBudgetMs);
        var text = request.Text;
        var outcomes = new List<Outcome>();
        foreach (var plugin in called)
        {
            if (budget.IsCompleted) break;
            if (plugin.Busy) continue;
            var call = plugin.Call(request with { Text = text });
            if (await Task.WhenAny(call, budget).ConfigureAwait(false) != call)
            {
                Answered([call]);
                break;
            }
            outcomes.Add(call.Result);
            text = call.Result.Text ?? text;
        }
        return Response(request.Id, outcomes) with { Text = text == request.Text ? null : text };
    }

    /// <summary>答えた呼び出しの結果。答えていない呼び出しは、答えたときにログ・失敗・案内だけを送る。</summary>
    private List<Outcome> Answered(List<Task<Outcome>> calls)
    {
        foreach (var late in calls.Where(c => !c.IsCompleted))
            late.ContinueWith(c => send(Response(0, [c.Result])), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
        return [.. calls.Where(c => c.IsCompletedSuccessfully).Select(c => c.Result)];
    }

    private static PluginResponse Response(long id, IReadOnlyList<Outcome> outcomes) => new(id)
    {
        Hints = [.. outcomes.Select(o => o.Hint).OfType<PluginHint>()],
        Errors = [.. outcomes.SelectMany(o => o.Errors)],
        Logs = [.. outcomes.SelectMany(o => o.Logs)],
    };
}
