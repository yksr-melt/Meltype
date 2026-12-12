// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Diagnostics;
using System.Globalization;
using Meltype.Conversion.Engines;

namespace Meltype.DevTools;

/// <summary>
/// Zenzai (ZenzaiConverter + 変換ヘルパー) が長い読みを 1 回で変換する時間。
///   dotnet run -c Release --project src/Meltype.Core.DevTools -- --zenzai-perf [読みのファイル] [回数]
/// MELTYPE_ZENZAI_HELPER・MELTYPE_ZENZAI_MODEL の変換ヘルパーと、下書きを作り答えを確かめる MELTYPE_MOZC を使う (アプリと同じ構成)。
/// 毎回 ZenzaiConverter の控えを捨てて頼むので、前の答えは下書きにならず、Mozc の変換結果が下書きになる。時間は下書きを作る時間・推論・答えの確かめを含む。
/// ヘルパーの KV キャッシュは残るが、読みを 1 つずつ順に頼むので、共通の先頭 (文脈の「。」) 以外は使い回さない。
/// ライブ変換の表は、読みを 1 文字ずつ伸ばして順に頼む (打鍵のたびの変換と同じ。前の打鍵の答えが下書きになる) 時間。
/// </summary>
internal static class ZenzaiPerformance
{
    private const string DefaultCases = "src/Meltype.Core.DevTools/data/zenzai-perf-cases.txt";
    public const int DefaultSamples = 5;

    public static void Measure(string? casesFile, int samples)
    {
        Console.OutputEncoding = new System.Text.UTF8Encoding(false);
        var readings = File.ReadAllLines(casesFile ?? DefaultCases).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')).ToList();
        if (readings.Count == 0) throw new InvalidOperationException("読みがありません");
        if (Henkan.StartZenzai() is { } error) throw new InvalidOperationException(error);
        var zenzai = Henkan.ZenzaiEngine!;

        string Convert(string reading, bool clear = true)
        {
            if (clear) zenzai.ClearCache();
            return zenzai.Convert(new ConversionRequest(reading, null)) is { } clauses
                ? string.Concat(clauses.Select(c => c.Text))
                : throw new InvalidOperationException($"Zenzai が答えませんでした ({Henkan.ZenzaiFailure ?? "読みが長すぎるか、答えが無い"}): {reading}");
        }

        // 1 周目は JIT とヘルパーのモデルの読み込みを済ませるためだけに頼み、数えない
        var answers = readings.Select(r => Convert(r)).ToList();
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

        // ライブ変換: 読みを 1 文字ずつ伸ばして頼む。読みが長くなるほど時間がかかるので、最後の 5 打鍵を別に出す
        var keystrokes = new List<double>();
        var lastKeystrokes = new List<double>();
        for (var s = 0; s < samples; s++)
            foreach (var reading in readings)
            {
                zenzai.ClearCache();
                for (var length = 1; length <= reading.Length; length++)
                {
                    var started = Stopwatch.GetTimestamp();
                    Convert(reading[..length], clear: false);
                    var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                    keystrokes.Add(elapsed);
                    if (length > reading.Length - 5) lastKeystrokes.Add(elapsed);
                }
            }
        var typing = Performance.Summary(keystrokes);
        var last = Performance.Summary(lastKeystrokes);
        Console.WriteLine();
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"ライブ変換 (1 文字ずつ): 打鍵ごと p50 {typing.P50:F1} / p95 {typing.P95:F1} ms、最後の 5 打鍵 p50 {last.P50:F1} / p95 {last.P95:F1} ms"));
    }
}
