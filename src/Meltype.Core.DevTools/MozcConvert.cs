// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text.Json;

namespace Meltype.DevTools;

/// <summary>
/// --mozc-convert: 標準入力から 1 行に 1 つ文字列を受け取り、Mozc (<see cref="MozcServerPath"/>) の変換を JSON で返す。
/// --reverse では、逆変換した読みを [[読み]] の形で返す。通常変換では文節ごとに [読み, 候補1, 候補2, …] を返す。
/// Meltype の語句はユーザー辞書に渡さないので、Mozc だけが出せる語が分かる。
/// tools/make-domain-dictionaries.py・tools/make-abbreviations.ts が使う。
/// </summary>
internal static class MozcConvert
{
    private static readonly JsonSerializerOptions Json = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static void Run(bool reverse = false)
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
                if (reverse)
                {
                    var kana = mozc.Reading(reading) ?? "";
                    Console.WriteLine(JsonSerializer.Serialize(new[] { new[] { kana } }, Json));
                    continue;
                }
                var clauses = mozc.Convert("", reading) ?? throw new InvalidOperationException($"Mozc が答えませんでした: {reading}");
                Console.WriteLine(JsonSerializer.Serialize(clauses.Select(c => c.Candidates.Prepend(c.Reading).ToArray()).ToArray(), Json));
            }
        }
        finally
        {
            mozc.Dispose();
            // ワークアラウンド: Windows では、止めた mozc_server が終わりきるまでプロファイルのファイル (session.ipc) を開いていて消せないので、消せるまで待つ
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    Directory.Delete(profile, recursive: true);
                    break;
                }
                catch (IOException) when (attempt < 50)
                {
                    Thread.Sleep(100);
                }
            }
        }
    }
}
