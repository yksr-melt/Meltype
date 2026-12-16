// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Diagnostics;
using System.Globalization;
using Meltype.Conversion.Engines;

namespace Meltype.DevTools;

/// <summary>
/// Zenzai (ZenzaiConverter + llama-server) が長い読みを 1 回で変換する時間。
///   dotnet run -c Release --project src/Meltype.Core.DevTools -- --zenzai-perf [読みのファイル] [回数]
/// MELTYPE_ZENZAI_SERVER・MELTYPE_ZENZAI_MODEL の llama-server と、答えを確かめる MELTYPE_MOZC を使う (アプリと同じ構成)。
/// 毎回 ZenzaiConverter の控えを捨てて頼むので、時間はワーカーが打鍵の区切りを待つ時間 (CPU では 60 ms)・HTTP・推論・答えの確かめを含む。
/// llama-server のプロンプトの控え (cache_prompt) は残るが、読みを 1 つずつ順に頼むので、共通の先頭 (文脈の「。」) 以外は使い回さない。
/// </summary>
internal static class ZenzaiPerformance
{
    private const string DefaultCases = "src/Meltype.Core.DevTools/data/zenzai-perf-cases.txt";
    public const int DefaultSamples = 5;

    public static void Measure(Henkan henkan, string? casesFile, int samples)
    {
        Console.OutputEncoding = new System.Text.UTF8Encoding(false);
        var readings = File.ReadAllLines(casesFile ?? DefaultCases).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')).ToList();
        if (readings.Count == 0) throw new InvalidOperationException("読みがありません");
        if (henkan.StartZenzai() is { } error) throw new InvalidOperationException(error);
        var zenzai = henkan.ZenzaiEngine!;

        string Convert(string reading)
        {
            zenzai.ClearCache();
            if (zenzai.Convert(new ConversionRequest(reading, null)) is { } clauses) return string.Join("|", clauses.Select(c => c.Text));
            // 答えたが Mozc の候補で作れなかった答えも、推論した時間は測る。答えなかった (時間切れ・失敗) なら、速く見えないよう止める
            return henkan.ZenzaiFailure is { } failure ? throw new InvalidOperationException($"Zenzai が答えませんでした ({failure}): {reading}") : "(Mozc の候補で作れない答え)";
        }

        // 1 周目は JIT と llama-server のモデルの読み込みを済ませるためだけに頼み、数えない
        var answers = readings.Select(Convert).ToList();
        var times = readings.Select(_ => new List<double>(samples)).ToList();
        for (var s = 0; s < samples; s++)
            for (var i = 0; i < readings.Count; i++)
            {
                var started = Stopwatch.GetTimestamp();
                Convert(readings[i]);
                times[i].Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            }

        Console.WriteLine($"Zenzai {samples} 回");
        Console.WriteLine();
        Console.WriteLine("| 読みの文字数 | p50 (ms) | p95 (ms) | p50 の 1 文字あたり (ms) | 答え |");
        Console.WriteLine("|---:|---:|---:|---:|---|");
        for (var i = 0; i < readings.Count; i++)
        {
            var d = Performance.Summary(times[i]);
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"| {readings[i].Length} | {d.P50:F1} | {d.P95:F1} | {d.P50 / readings[i].Length:F2} | {answers[i]} |"));
        }
        var all = Performance.Summary(times.SelectMany(t => t));
        Console.WriteLine();
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"全体: p50 {all.P50:F1} / p95 {all.P95:F1} / p99 {all.P99:F1} / max {all.Max:F1} ms"));
    }
}
