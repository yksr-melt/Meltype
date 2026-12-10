// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Jint;
using Jint.Native;
using Jint.Runtime;
using Meltype.Conversion.Utility;

namespace Meltype.Plugins;

/// <summary>
/// プラグインのフォルダーの *.js を読み、変換の入力ごとに 1 つずつ動かして候補を集める。
/// プラグインは JavaScript のインタープリター Jint で動かす。.NET の型を JavaScript に出さない (Jint の AllowClr を使わない) ので、
/// プラグインにはファイル・ネット・プロセスに触れる手段が無く、使えるのは受け取った入力と言語に組み込みのもの (Math・Date・JSON など) だけ。
/// 呼ぶたびにエンジンを作り直すので、前に呼んだときの値は残らない (前に打ったものをプラグインが覚えておけない)。
/// </summary>
internal sealed class PluginSandbox
{
    // Core が答えを待つのは 50ms (PluginHost.WaitMs)。それより長く計算しても候補は間に合わないので止める
    private static readonly TimeSpan TimeLimit = TimeSpan.FromMilliseconds(50);
    // 割り当てたメモリの合計 (捨てたものも数える)。候補を作るのに要る量より十分大きく、割り当て続けるプラグインが PC のメモリを使い込まない量
    private const long MemoryLimit = 32 * 1024 * 1024;
    // 候補を作るのに十分な深さ。Jint は呼び出し 1 段に CLR のスタックを数 KB 使い (sort のコールバックを通ると 4KB を超える)、
    // 256 段なら子プロセスのスタック (Program.cs の StackSize) に十分収まる
    private const int RecursionLimit = 256;
    // 1 つのプラグインが候補の一覧を埋め尽くさない数と、候補の一覧に出して読める長さ
    private const int MaxCandidates = 20;
    private const int MaxLength = 1000;

    // プラグインの返した値は、Jint の制限の中 (Invoke の中) で JSON の文字列にしてから C# で読む。
    // 配列の要素を C# から読むと、要素の getter や Proxy のコードが制限の外 (時間の制限なし) で動くため
    private const string CallSource = "meltype";
    private static readonly Prepared<Acornima.Ast.Script> Call = Engine.PrepareScript("""
        (function (input) {
          if (typeof convert !== "function") throw new TypeError("convert(input) を定義してください");
          const candidates = convert(input);
          return candidates == null ? null : JSON.stringify(candidates);
        })
        """, CallSource);

    private readonly IReadOnlyList<(string Name, Prepared<Acornima.Ast.Script> Script)> _plugins;
    private volatile string? _running;

    private PluginSandbox(IReadOnlyList<(string, Prepared<Acornima.Ast.Script>)> plugins, IReadOnlyList<PluginError> loadErrors)
    {
        _plugins = plugins;
        LoadErrors = loadErrors;
    }

    /// <summary>読めなかったプラグイン (文法の誤りなど)。</summary>
    public IReadOnlyList<PluginError> LoadErrors { get; }

    /// <summary>今動かしているプラグインのファイル名 (<see cref="Run"/> が終わらないとき、どれが止まったかを返すため)。</summary>
    public string? Running => _running;

    /// <summary>directory の *.js をファイル名の順に読む。フォルダーが無ければ空。</summary>
    public static PluginSandbox Load(string directory)
    {
        var plugins = new List<(string, Prepared<Acornima.Ast.Script>)>();
        var errors = new List<PluginError>();
        IEnumerable<string> paths = Directory.Exists(directory) ? Directory.EnumerateFiles(directory, "*.js").Order(StringComparer.Ordinal) : [];
        foreach (var path in paths)
        {
            var name = Path.GetFileName(path);
            try
            {
                plugins.Add((name, Engine.PrepareScript(File.ReadAllText(path), name)));
            }
            catch (Exception ex) when (ex is ScriptPreparationException or IOException or UnauthorizedAccessException)
            {
                errors.Add(new PluginError(name, $"読めませんでした: {ex.Message}", null));
            }
        }
        return new PluginSandbox(plugins, errors);
    }

    /// <summary>すべてのプラグインを動かす。失敗したプラグインの候補は出さず、ほかのプラグインは続ける。</summary>
    public PluginResponse Run(PluginRequest request)
    {
        var candidates = new List<string>();
        var errors = new List<PluginError>();
        foreach (var (name, script) in _plugins)
        {
            _running = name;
            try
            {
                candidates.AddRange(Candidates(script, request));
            }
            // プラグインのコードから出る例外は型で分けられない (JavaScript の例外・Jint の制限のほか、Jint の中の ArgumentOutOfRangeException なども来る)。
            // どれもそのプラグインの失敗として Core に返し、Core がログに書く
            catch (Exception ex)
            {
                errors.Add(Error(name, ex));
            }
        }
        _running = null;
        return new PluginResponse(candidates, errors);
    }

    private static List<string> Candidates(Prepared<Acornima.Ast.Script> script, PluginRequest request)
    {
        var engine = new Engine(Limit);
        engine.Execute(script);
        var input = new JsObject(engine);
        input.Set("reading", request.Reading);
        var json = engine.Invoke(engine.Evaluate(Call), input);
        if (!json.IsString()) return [];
        string?[] values;
        try
        {
            values = JsonSerializer.Deserialize(json.AsString(), SandboxJsonContext.Default.StringArray) ?? [];
        }
        catch (JsonException)
        {
            throw new InvalidDataException("convert(input) は文字列の配列か null を返してください");
        }
        if (values.Length > MaxCandidates) throw new InvalidDataException($"候補は {MaxCandidates} 個までにしてください");
        if (values.Any(v => v is not { Length: > 0 and <= MaxLength } || v.Any(char.IsControl)))
            throw new InvalidDataException($"候補は 1〜{MaxLength} 文字で、改行などの制御文字を含まない文字列にしてください");
        return [.. values.OfType<string>()];
    }

    private static void Limit(Options options)
    {
        options.TimeoutInterval(TimeLimit);
        options.LimitMemory(MemoryLimit);
        options.LimitRecursion(RecursionLimit);
        // 正規表現には TimeoutInterval が効かない (Jint の既定は 10 秒) ので、同じ長さにする
        options.Constraints.RegexTimeout = TimeLimit;
        options.Constraint(new StackGuard());
    }

    /// <summary>失敗の理由。プラグインが投げた例外の文は、打った文字が入っていることがあるので Message に分ける。</summary>
    private static PluginError Error(string name, Exception ex) => ex switch
    {
        // Call (ソース名 meltype) が投げた例外の文は、ここで書いたものか JSON.stringify のもので、打った文字は入らない
        JavaScriptException { Location.SourceFile: CallSource } js => new(name, js.Message, null),
        JavaScriptException js => new(name, $"例外 ({js.Location.Start.Line} 行目)", js.Message),
        // RegexMatchTimeoutException は TimeoutException を継ぐので先に分ける
        RegexMatchTimeoutException => new(name, $"正規表現が {TimeLimit.TotalMilliseconds}ms を超えたので止めました", null),
        TimeoutException => new(name, $"{TimeLimit.TotalMilliseconds}ms を超えたので止めました", null),
        MemoryLimitExceededException => new(name, $"メモリを {MemoryLimit / 1024 / 1024}MB より多く使ったので止めました", null),
        RecursionDepthOverflowException or InsufficientExecutionStackException => new(name, "再帰が深すぎるので止めました", null),
        InvalidDataException => new(name, ex.Message, null),
        _ => new(name, $"失敗しました ({ex.GetType().Name})", ex.Message),
    };

    /// <summary>
    /// スタックの残りが少なくなったら止める。Jint の再帰の制限 (LimitRecursion) は関数の呼び出しだけを数え、valueOf・getter・Proxy・yield* を通る再帰は数えないので、
    /// スタックを使い切ってプロセスごと落ちる (.NET の StackOverflow は捕まえられない)。Jint が制限を確かめるたびに、スタックの残りも確かめる。
    /// </summary>
    private sealed class StackGuard : Constraint
    {
        public override void Check()
        {
            if (!RuntimeHelpers.TryEnsureSufficientExecutionStack()) throw new InsufficientExecutionStackException();
        }

        public override void Reset()
        {
        }
    }
}

[JsonSerializable(typeof(string?[]))]
internal sealed partial class SandboxJsonContext : JsonSerializerContext;
