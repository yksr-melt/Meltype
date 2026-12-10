// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text.Json;

namespace Meltype.DevTools;

/// <summary>
/// --mozc-convert: 標準入力から 1 行に 1 つ読みを受け取り、Mozc (<see cref="MozcServerPath"/>) の変換を 1 行の JSON で返す
/// (文節ごとに [読み, 候補1, 候補2, …] の配列)。Meltype の語句はユーザー辞書に渡さないので、Mozc だけが出せる語が分かる。
/// tools/make-domain-dictionaries.py が使う。
/// </summary>
internal static class MozcConvert
{
    private static readonly JsonSerializerOptions Json = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static void Run()
    {
        var server = MozcServerPath.Find();
        var profile = Path.Combine(Path.GetTempPath(), $"meltype-mozc-convert-{Environment.ProcessId}");
        var mozc = new Conversion.Engines.MozcServer(server, profile);
        try
        {
            if (!mozc.Start()) throw new InvalidOperationException("mozc_server が起動しませんでした");
            Console.OutputEncoding = new System.Text.UTF8Encoding(false);
            Console.InputEncoding = new System.Text.UTF8Encoding(false);
            while (Console.ReadLine() is { } reading)
            {
                var clauses = mozc.Convert("", reading) ?? throw new InvalidOperationException($"Mozc が答えませんでした: {reading}");
                Console.WriteLine(JsonSerializer.Serialize(clauses.Select(c => c.Candidates.Prepend(c.Reading).ToArray()).ToArray(), Json));
            }
        }
        finally
        {
            mozc.Dispose();
            Directory.Delete(profile, recursive: true);
        }
    }
}
