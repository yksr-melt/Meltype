// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Globalization;
using System.Text;

namespace Meltype.DevTools;

/// <summary>
/// 英単語が決め手になる変換の評価セット (data/mixed-context-cases.tsv) を打って、種類ごとの正解率を Markdown の表で出す。
///   dotnet run --project src/Meltype.Core.DevTools -- --mixed-context [例のファイル]
/// 例は 1 行に「打つキー&lt;Tab&gt;期待する確定結果&lt;Tab&gt;種類[&lt;Tab&gt;ほかの正しい表記…]」。種類は例と同じ行に書き、行の対応がずれないようにする。
/// A は Mozc だけ、B は Zenzai も使って打ち、Enter で確定した結果が期待 (かほかの正しい表記) と同じか。
/// C は Mozc で Space を押したとき、文節ごとに期待の表記が候補の 10 番目以内にあるか (候補を並べ替えて届く上限。--jht の rank)。
/// B は MELTYPE_ZENZAI_SERVER・MELTYPE_ZENZAI_MODEL があるときだけ測る。Zenzai が答えなかった例があれば、Mozc の結果を Zenzai の結果として数えないよう例外にする。
/// </summary>
internal static class MixedContext
{
    private const string DefaultCases = "src/Meltype.Core.DevTools/data/mixed-context-cases.tsv";

    // 候補の一覧の 1 ページに収まる数。これより後ろの候補は、選び直す手間が実際の入力では大きい
    private const int CandidateLimit = 10;

    private sealed record Result(string Category, bool Mozc, bool? Zenzai, bool Candidates);

    public static void Measure(Henkan henkan, string? file)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        var zenzai = henkan.ZenzaiKeyboard();
        var results = new List<Result>();
        foreach (var line in File.ReadAllLines(file ?? DefaultCases).Where(l => l.Length > 0))
        {
            if (line.Split('\t') is not [var keys, var expected, var category, .. var others])
                throw new FormatException($"「打つキー<Tab>期待<Tab>種類」の形ではありません: {line}");
            string[] correct = [expected, .. others];
            henkan.Reset();
            var mozc = Jht.Try(keys, expected, henkan.Keyboard);
            bool? withZenzai = null;
            if (zenzai is not null)
            {
                var z = Jht.Try(keys, expected, zenzai);
                if (henkan.ZenzaiFailure is { } failure) throw new InvalidOperationException($"{failure}: {keys}");
                withZenzai = correct.Contains(z.Entered);
            }
            results.Add(new(category, correct.Contains(mozc.Entered), withZenzai, mozc.Rank <= CandidateLimit));
        }

        static string Rate(int ok, int count) => string.Create(CultureInfo.InvariantCulture, $"{100.0 * ok / count:F1}%");
        Console.WriteLine($"| 種類 | 件数 | A: Mozc | B: Zenzai | C: 候補の {CandidateLimit} 番目以内 |");
        Console.WriteLine("|---|---:|---:|---:|---:|");
        foreach (var group in results.GroupBy(r => r.Category))
        {
            var count = group.Count();
            var zenzaiRate = zenzai is null ? "—" : Rate(group.Count(r => r.Zenzai == true), count);
            Console.WriteLine($"| {group.Key} | {count} | {Rate(group.Count(r => r.Mozc), count)} | {zenzaiRate} | {Rate(group.Count(r => r.Candidates), count)} |");
        }
    }
}
