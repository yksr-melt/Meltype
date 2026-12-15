// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Meltype.Dictionary;
using Meltype.Conversion;
using Meltype.Conversion.Engines;

namespace Meltype.DevTools;

/// <summary>
/// 変換エンジンの性能の計測 (#279)。Meltype キーボードで決まった例文を打ち、1 キーごとの遅延・Space で変換する遅延・
/// 段階ごとの時間・候補の数・控えの使い回し・メモリを JSON に書く。機能を足す前と後で 2 回動かし、--perf-compare で比べる。
///   dotnet run -c Release --project src/Meltype.Core.DevTools -- --perf 出力ファイル [例文のファイル] [回数]
///   dotnet run -c Release --project src/Meltype.Core.DevTools -- --perf-compare 前.json 後.json
/// アプリと同じく Mozc (<see cref="MozcServerPath"/>) で変換する (--judge-only なら判定だけ)。
/// アプリ本体には計測を組み込まない (ふだんの入力では何も測らず、何も残さない)。例文はファイルのものだけを使い、結果にもそれだけが入る。
/// </summary>
internal static class Performance
{
    private const string DefaultCases = "src/Meltype.Core.DevTools/data/perf-cases.txt";
    public const int DefaultSamples = 5;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private sealed record Case(string Typed);

    /// <summary>1 回打った結果。時間はミリ秒。</summary>
    private sealed record Run(List<double> Keys, double Conversion, double Total, double Converter, int ConverterCalls,
        double Candidates, long Allocated, int CandidateCount, string Output);

    public static void Measure(Henkan henkan, string output, string? casesFile, int samples)
    {
        Console.OutputEncoding = new System.Text.UTF8Encoding(false);
        var cases = Load(casesFile ?? DefaultCases);
        if (cases.Count == 0) throw new InvalidOperationException("例文がありません");

        var mozc = henkan.Engine;
        var converter = mozc is null ? null : new TimedConverter(mozc);
        var more = mozc is null ? null : new TimedCandidates(reading => mozc.Candidates(reading, Deadline.Unbounded));
        TypingHarness.Keyboard Keyboard() => new(live: true, converter: converter, moreCandidates: more is null ? null : more.Lookup,
            userDictionary: new UserDictionary(null), translations: henkan.TranslationDictionary);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var heapStart = GC.GetTotalMemory(forceFullCollection: true);
        var workingSetStart = Environment.WorkingSet;

        Run Type(Case c)
        {
            converter?.Reset();
            more?.Reset();
            var k = Keyboard();
            var keys = new List<double>(c.Typed.Length);
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            var started = Stopwatch.GetTimestamp();
            foreach (var ch in c.Typed)
            {
                var t = Stopwatch.GetTimestamp();
                k.Type(ch.ToString());
                keys.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds);
            }
            var space = Stopwatch.GetTimestamp();
            k.Type(" ");
            var conversion = Stopwatch.GetElapsedTime(space).TotalMilliseconds;
            var total = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            var view = k.Host.View;
            var text = view is { Converting: true } ? string.Concat(view.Clauses ?? [view.Text]) : k.Host.Document.TrimEnd();
            return new Run(keys, conversion, total, converter?.Milliseconds ?? 0, converter?.Calls ?? 0, more?.Milliseconds ?? 0,
                allocated, view is { Converting: true } ? view.Candidates.Count : 0, text);
        }

        // 1 回目は JIT と mozc_server の起動を済ませるためだけに打つ (数えない)
        foreach (var c in cases)
        {
            mozc?.ClearCache();
            Type(c);
        }

        // 控えを捨ててから打つ (cold) と、同じ例文をもう一度打つ (warm) を交互に。warm は控えの使い回しの効果を見る
        var cold = new List<(Case Case, Run Run)>();
        var warm = new List<(Case Case, Run Run)>();
        var before = mozc?.Statistics();
        for (var sample = 0; sample < samples; sample++)
        {
            foreach (var c in cases)
            {
                mozc?.ClearCache();
                cold.Add((c, Type(c)));
                warm.Add((c, Type(c)));
            }
            Console.Error.WriteLine($"計測 {sample + 1}/{samples}");
        }
        var after = mozc?.Statistics();
        var peakWorkingSet = Process.GetCurrentProcess().PeakWorkingSet64;
        var heapEnd = GC.GetTotalMemory(forceFullCollection: true);

        var results = cold.Take(cases.Count).Select(r => new
        {
            typed = r.Case.Typed,
            output = r.Run.Output,
            candidates = r.Run.CandidateCount,
            keyP95Ms = Summary(cold.Where(x => x.Case == r.Case).SelectMany(x => x.Run.Keys)).P95,
            conversionColdMs = Summary(cold.Where(x => x.Case == r.Case).Select(x => x.Run.Conversion)).P50,
            conversionWarmMs = Summary(warm.Where(x => x.Case == r.Case).Select(x => x.Run.Conversion)).P50,
        }).ToList();

        var report = new
        {
            format = 1,
            meta = new
            {
                commit = Git("rev-parse", "HEAD"),
                branch = Git("rev-parse", "--abbrev-ref", "HEAD"),
                engine = henkan.EngineName,
                os = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
                arch = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(),
                dotnet = Environment.Version.ToString(),
#if DEBUG
                configuration = "Debug",
#else
                configuration = "Release",
#endif
                processors = Environment.ProcessorCount,
                cases = Path.GetFileName(casesFile ?? DefaultCases),
                caseCount = cases.Count,
                samples,
                date = DateTime.UtcNow.ToString("O"),
            },
            latency = new
            {
                keyCold = Summary(cold.SelectMany(r => r.Run.Keys)),
                keyWarm = Summary(warm.SelectMany(r => r.Run.Keys)),
                conversionCold = Summary(cold.Select(r => r.Run.Conversion)),
                conversionWarm = Summary(warm.Select(r => r.Run.Conversion)),
            },
            stages = new { cold = Stages(cold.Select(r => r.Run)), warm = Stages(warm.Select(r => r.Run)) },
            cache = Cache(before, after),
            candidates = Summary(cold.Select(r => (double)r.Run.CandidateCount)),
            memory = new
            {
                managedHeapStartBytes = heapStart,
                managedHeapEndBytes = heapEnd,
                workingSetStartBytes = workingSetStart,
                peakWorkingSetBytes = peakWorkingSet,
                helperWorkingSetBytes = after?.HelperWorkingSet ?? 0,
                allocatedBytesPerKey = Summary(cold.Concat(warm).Select(r => (double)r.Run.Allocated / (r.Case.Typed.Length + 1))),
            },
            results,
        };
        File.WriteAllText(output, JsonSerializer.Serialize(report, Json));

        var summary = report;
        Console.WriteLine($"変換エンジン: {summary.meta.engine} ({summary.meta.configuration})、例文 {cases.Count} × {samples} 回");
        Console.WriteLine($"1 キー (cold)   p50 {summary.latency.keyCold.P50:F3} / p95 {summary.latency.keyCold.P95:F3} / p99 {summary.latency.keyCold.P99:F3} ms");
        Console.WriteLine($"変換 (cold)     p50 {summary.latency.conversionCold.P50:F3} / p95 {summary.latency.conversionCold.P95:F3} / p99 {summary.latency.conversionCold.P99:F3} ms");
        Console.WriteLine($"変換 (warm)     p50 {summary.latency.conversionWarm.P50:F3} / p95 {summary.latency.conversionWarm.P95:F3} / p99 {summary.latency.conversionWarm.P99:F3} ms");
        Console.WriteLine($"→ {output}");
    }

    /// <summary>2 つの結果を比べて表にする (前 → 後、倍率)。</summary>
    public static void Compare(string baseFile, string currentFile)
    {
        Console.OutputEncoding = new System.Text.UTF8Encoding(false);
        var a = JsonNode.Parse(File.ReadAllText(baseFile))!;
        var b = JsonNode.Parse(File.ReadAllText(currentFile))!;
        Console.WriteLine($"前: {a["meta"]?["commit"]} ({a["meta"]?["engine"]})");
        Console.WriteLine($"後: {b["meta"]?["commit"]} ({b["meta"]?["engine"]})");
        if (a["meta"]?["engine"]?.ToString() != b["meta"]?["engine"]?.ToString()) Console.WriteLine("注意: 変換エンジンが違うので、時間は比べられません");
        Console.WriteLine();
        Console.WriteLine("| 項目 | 前 | 後 | 倍率 |");
        Console.WriteLine("|---|--:|--:|--:|");
        foreach (var (name, path) in Rows)
        {
            var x = Number(a, path);
            var y = Number(b, path);
            if (x is null && y is null) continue;
            var ratio = x is > 0 && y is not null ? $"{y / x:F2}x" : "";
            Console.WriteLine($"| {name} | {Format(x)} | {Format(y)} | {ratio} |");
        }
    }

    private static readonly ImmutableArray<(string Name, string Path)> Rows =
    [
        ("1 キー cold p50 (ms)", "latency.keyCold.P50"),
        ("1 キー cold p95 (ms)", "latency.keyCold.P95"),
        ("1 キー cold p99 (ms)", "latency.keyCold.P99"),
        ("1 キー warm p95 (ms)", "latency.keyWarm.P95"),
        ("変換 cold p50 (ms)", "latency.conversionCold.P50"),
        ("変換 cold p95 (ms)", "latency.conversionCold.P95"),
        ("変換 cold p99 (ms)", "latency.conversionCold.P99"),
        ("変換 warm p95 (ms)", "latency.conversionWarm.P95"),
        ("1 文 cold: 判定・組み立て (ms)", "stages.cold.OtherMs"),
        ("1 文 cold: 変換エンジン (ms)", "stages.cold.ConverterMs"),
        ("1 文 cold: 候補の一覧 (ms)", "stages.cold.CandidatesMs"),
        ("1 文 cold: 変換エンジンの呼び出し", "stages.cold.ConverterCalls"),
        ("変換の控えの使い回し率", "cache.ConversionHitRate"),
        ("候補の控えの使い回し率", "cache.CandidateHitRate"),
        ("Mozc 1 回の時間 (ms)", "cache.HelperMsPerCall"),
        ("候補の数 (平均)", "candidates.Mean"),
        ("常駐のヒープ (MB)", "memory.managedHeapEndBytes"),
        ("ワーキングセットの最大 (MB)", "memory.peakWorkingSetBytes"),
        ("mozc_server のメモリ (MB)", "memory.helperWorkingSetBytes"),
        ("1 キーの一時メモリ p50 (KB)", "memory.allocatedBytesPerKey.P50"),
    ];

    private static double? Number(JsonNode root, string path)
    {
        JsonNode? node = root;
        foreach (var part in path.Split('.')) node = node?[part];
        if (node is not JsonValue value || !value.TryGetValue<double>(out var number)) return null;
        // バイトは読みやすい単位にする
        if (path.EndsWith("Bytes", StringComparison.Ordinal)) return number / (1024 * 1024);
        if (path.Contains("allocatedBytes", StringComparison.Ordinal)) return number / 1024;
        return number;
    }

    private static string Format(double? value) => value is { } v ? v.ToString(v != 0 && Math.Abs(v) < 1 ? "F4" : "F2", CultureInfo.InvariantCulture) : "-";

    public sealed record Distribution(int Count, double Mean, double P50, double P95, double P99, double Max);

    internal static Distribution Summary(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        if (sorted.Length == 0) return new(0, 0, 0, 0, 0, 0);
        // nearest-rank 法 (p95 は小さい方から 95% の位置の値)
        double At(double p) => sorted[Math.Clamp((int)Math.Ceiling(p * sorted.Length) - 1, 0, sorted.Length - 1)];
        return new(sorted.Length, sorted.Average(), At(0.50), At(0.95), At(0.99), sorted[^1]);
    }

    public sealed record StageTimes(double TotalMs, double ConverterMs, double CandidatesMs, double OtherMs, double ConverterCalls);

    /// <summary>1 文 (例文を打って Space で変換するまで) あたりの、段階ごとの時間の平均。「判定・組み立て」は全体から変換エンジンと候補の一覧を引いた残り。</summary>
    private static StageTimes Stages(IEnumerable<Run> runs)
    {
        var list = runs.ToList();
        if (list.Count == 0) return new(0, 0, 0, 0, 0);
        var total = list.Average(r => r.Total);
        var converter = list.Average(r => r.Converter);
        var candidates = list.Average(r => r.Candidates);
        return new(total, converter, candidates, total - converter - candidates, list.Average(r => r.ConverterCalls));
    }

    public sealed record CacheRates(long ConversionRequests, long ConversionHits, double ConversionHitRate,
        long CandidateRequests, long CandidateHits, double CandidateHitRate, long HelperCalls, double HelperMs, double HelperMsPerCall);

    private static CacheRates? Cache(MozcStatistics? before, MozcStatistics? after)
    {
        if (before is not { } a || after is not { } b) return null;
        var requests = b.Requests - a.Requests;
        var hits = b.CacheHits - a.CacheHits;
        var candidateRequests = b.CandidateRequests - a.CandidateRequests;
        var candidateHits = b.CandidateCacheHits - a.CandidateCacheHits;
        var calls = b.HelperCalls - a.HelperCalls;
        var helper = (b.HelperTime - a.HelperTime).TotalMilliseconds;
        return new(requests, hits, requests == 0 ? 0 : (double)hits / requests, candidateRequests, candidateHits,
            candidateRequests == 0 ? 0 : (double)candidateHits / candidateRequests, calls, helper, calls == 0 ? 0 : helper / calls);
    }

    // 前の版の perf-cases.tsv (打ったもの<Tab>期待) を渡すと、期待までキーとして打って別の条件で測るのでエラーにする
    private static List<Case> Load(string file) =>
        File.ReadAllLines(file)
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .Select(line => line.Contains('\t')
                ? throw new FormatException($"{file}: 例文は 1 行に 1 つの打ったものだけを書きます (タブを含む行: {line})。前の版の perf-cases.tsv は `cut -f1` で打ったものの列だけにしてください")
                : new Case(line.Trim()))
            .ToList();

    private static string? Git(params string[] args)
    {
        try
        {
            var info = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var arg in args) info.ArgumentList.Add(arg);
            using var process = Process.Start(info);
            if (process is null) return null;
            var text = process.StandardOutput.ReadToEnd().Trim();
            process.WaitForExit();
            return process.ExitCode == 0 ? text : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>変換エンジンを呼んだ回数と時間を数える (覚えさせない: Learn は何もしない)。</summary>
    private sealed class TimedConverter(IKanjiConverter inner) : IKanjiConverter
    {
        private long _ticks;
        public int Calls { get; private set; }
        public double Milliseconds => Stopwatch.GetElapsedTime(0, _ticks).TotalMilliseconds;

        public void Reset()
        {
            _ticks = 0;
            Calls = 0;
        }

        public IReadOnlyList<ConversionClause>? Convert(ConversionRequest request) => Time(() => inner.Convert(request));

        public IReadOnlyList<ConversionClause>? Cached(ConversionRequest request) => Time(() => inner.Cached(request));

        private T Time<T>(Func<T> call)
        {
            var started = Stopwatch.GetTimestamp();
            try
            {
                return call();
            }
            finally
            {
                _ticks += Stopwatch.GetTimestamp() - started;
                Calls++;
            }
        }
    }

    /// <summary>候補の一覧 (ConversionService.Candidates) を引いた時間を数える。</summary>
    private sealed class TimedCandidates(Func<string, IReadOnlyList<string>> inner)
    {
        private long _ticks;
        public double Milliseconds => Stopwatch.GetElapsedTime(0, _ticks).TotalMilliseconds;

        public void Reset() => _ticks = 0;

        public IReadOnlyList<string> Lookup(string reading)
        {
            var started = Stopwatch.GetTimestamp();
            try
            {
                return inner(reading);
            }
            finally
            {
                _ticks += Stopwatch.GetTimestamp() - started;
            }
        }
    }
}
