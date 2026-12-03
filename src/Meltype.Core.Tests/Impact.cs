// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text;
using Meltype.Composition;
using Meltype.Detection;

namespace Meltype.Tests;

/// <summary>
/// 変更の影響を見るための、よく使う語の判定 (issue #1196。--accuracy の word の例)。
/// よく使う語の読み (readings.txt) をローマ字にしたものと、よく使う英単語 (english-words.txt) と、日本語の文の中に英単語を入れた入力を 1 つずつ打って確定した見え方。
/// 変わった語は必ずしも間違いではない (直したい語が変わるのは当然) ので、期待は持たず、意図しない変化に気づくための参考にする。
/// </summary>
internal static class Impact
{
    /// <summary>判定する語・文 (英字だけで 2 文字以上)。extra は相手の版の一覧の語 (空行・コメントの行などは除く)。</summary>
    public static List<string> Words(CompositionDetector detector, IEnumerable<string> extra) =>
        Readings().Select(ToRomaji).OfType<string>().Concat(EnglishWords()).Concat(MixedSentences(detector.Romaji)).Concat(extra)
            .Where(w => w.Length >= 2 && w.All(char.IsAsciiLetter)).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>
    /// --judge-corpus 出力ファイル [ほかの一覧 …]: 「語[Tab]見え方」の一覧を書き出す (Pull Request のチェックで main と比べる。bots/github/pr-checks.ts impact)。
    /// ほかの一覧を渡すと、その語も判定する (main と Pull Request の両方で、互いの一覧の語も判定して同じ語を比べる)。
    /// </summary>
    public static void JudgeCorpus(string output, IEnumerable<string> extraLists)
    {
        var detector = CompositionDetector.CreateDefault();
        // 渡した一覧を読めなければ、その語を比べられないので止める (File.ReadAllLines が例外を出す)
        var extra = extraLists.SelectMany(File.ReadAllLines).Select(line => line.Split('\t')[0].Trim());
        var words = Words(detector, extra);
        File.WriteAllText(output, string.Concat(words.Select(w => $"{w}\t{Judge(detector, w)}\n")), new UTF8Encoding(false));
        Console.WriteLine($"判定した語: {words.Count} 語");
    }

    /// <summary>
    /// 1 つ打って確定したときの見え方 (漢字にはせず、英字 / かなのまま。前後の文脈は無いものとする)。
    /// detector は学習を付けないもの (版による自動の判定の違いを見るため)。
    /// </summary>
    public static string Judge(CompositionDetector detector, string word)
    {
        var text = new CompositionTextState();
        var env = TestSupport.Env(detector);
        foreach (var c in word) text = CompositionText.Append(text, c);
        return CompositionText.Display(CompositionText.Read(text, env), env, final: true);
    }

    private static IEnumerable<string> Readings() => Lines("readings.txt").Select(line => line.Split('\t')[0]);

    private static IEnumerable<string> EnglishWords() => Lines("english-words.txt").Where(w => w.All(char.IsAsciiLetterLower));

    /// <summary>
    /// 日本語の文の中に英単語を入れた入力 (sorede + alcoholic + wotsukau)。1 語ずつ打つだけでは、前後の日本語との区切りの変化に気づけない。
    /// 英単語は、ローマ字としては読めない 4〜10 文字の語から 97 語おきに選ぶ。前後の日本語は、英単語とくっつきやすい形 (te・ni で終わる、母音で始まる助詞など) を混ぜてある。
    /// </summary>
    private static IEnumerable<string> MixedSentences(RomajiDetector romaji)
    {
        string[] prefixes = ["sorede", "kinouha", "chotto", "atode", "kyoumo", "sugoku", "mottekita", "tsukatte", "watashino", "minnani", "zenbu", "korekara"];
        string[] suffixes = ["wotsukau", "gasuki", "dekensaku", "nitsuite", "toiu", "mademiru", "kamo", "nanode", "ha", "wo", "ga", "ni", "de"];
        var words = EnglishWords().Where(w => w.Length is >= 4 and <= 10 && !romaji.Analyze(w).IsValid).Where((_, index) => index % 97 == 0).ToList();
        for (var i = 0; i < words.Count; i++)
        {
            for (var frame = 0; frame < 2; frame++)
            {
                yield return prefixes[(i * 2 + frame) % prefixes.Length] + words[i] + suffixes[(i * 3 + frame * 5) % suffixes.Length];
            }
        }
    }

    private static List<string> Lines(string name)
    {
        using var stream = typeof(CompositionDetector).Assembly.GetManifestResourceStream("Meltype.dictionaries." + name)
            ?? throw new InvalidOperationException($"辞書 {name} がありません");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var lines = new List<string>();
        while (reader.ReadLine() is { } line)
        {
            line = line.Trim();
            if (line.Length > 0 && !line.StartsWith('#')) lines.Add(line);
        }
        return lines;
    }

    private static readonly Dictionary<string, string> Kana = Build();

    private static Dictionary<string, string> Build()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        void Row(string kana, string romaji)
        {
            var spellings = romaji.Split(' ');
            for (var i = 0; i < kana.Length; i++) map[kana[i].ToString()] = spellings[i];
        }
        Row("あいうえお", "a i u e o"); Row("かきくけこ", "ka ki ku ke ko"); Row("さしすせそ", "sa shi su se so");
        Row("たちつてと", "ta chi tsu te to"); Row("なにぬねの", "na ni nu ne no"); Row("はひふへほ", "ha hi fu he ho");
        Row("まみむめも", "ma mi mu me mo"); Row("やゆよ", "ya yu yo"); Row("らりるれろ", "ra ri ru re ro"); Row("わを", "wa wo");
        Row("がぎぐげご", "ga gi gu ge go"); Row("ざじずぜぞ", "za ji zu ze zo"); Row("だぢづでど", "da di du de do");
        Row("ばびぶべぼ", "ba bi bu be bo"); Row("ぱぴぷぺぽ", "pa pi pu pe po");
        // 拗音 (き + ゃ → kya)
        foreach (var (kana, head) in new[] { ("き", "ky"), ("に", "ny"), ("ひ", "hy"), ("み", "my"), ("り", "ry"), ("ぎ", "gy"), ("び", "by"), ("ぴ", "py"),
                     ("し", "sh"), ("ち", "ch"), ("じ", "j") })
        {
            map[kana + "ゃ"] = head + "a";
            map[kana + "ゅ"] = head + "u";
            map[kana + "ょ"] = head + "o";
        }
        return map;
    }

    /// <summary>
    /// ひらがなの読みを、IME でよく打つローマ字 (ヘボン式) にする。ん は次が母音・や行・な行・末尾なら nn、っ は次の子音を重ねる。
    /// 打ち方が決めにくい読み (ー・小書きの ぁ・ゔ など) は null (一覧に入れない)。
    /// </summary>
    internal static string? ToRomaji(string reading)
    {
        var parts = new List<string>();
        for (var i = 0; i < reading.Length;)
        {
            if (i + 1 < reading.Length && Kana.TryGetValue(reading.Substring(i, 2), out var youon)) { parts.Add(youon); i += 2; }
            else if (Kana.TryGetValue(reading[i].ToString(), out var single)) { parts.Add(single); i++; }
            else if (reading[i] is 'ん' or 'っ') { parts.Add(reading[i].ToString()); i++; }
            else return null;
        }
        var romaji = new StringBuilder();
        for (var i = 0; i < parts.Count; i++)
        {
            var next = i + 1 < parts.Count ? parts[i + 1] : null;
            if (parts[i] == "ん") romaji.Append(next is null || next[0] is 'a' or 'i' or 'u' or 'e' or 'o' or 'y' or 'n' ? "nn" : "n");
            else if (parts[i] == "っ")
            {
                if (next is null || next[0] is 'a' or 'i' or 'u' or 'e' or 'o' or 'ん' or 'っ') return null;
                romaji.Append(next[0]);
            }
            else romaji.Append(parts[i]);
        }
        return romaji.ToString();
    }
}
