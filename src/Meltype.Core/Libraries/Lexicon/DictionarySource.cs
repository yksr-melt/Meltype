// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Libraries.Lexicon;

/// <summary>
/// 組み込み辞書とユーザー辞書を読む。組み込み辞書は、語の辞書 (dictionaries/words/*.txt。<see cref="WordDictionary"/> の形式。どのファイルも同じに扱う)、
/// ファイルごとに形式の違う表 (dictionaries/tables/*.txt)、ファイルごとに使い道の違う辞書 (dictionaries/special/*.txt。使う側がファイルの名前で読む) を、フォルダーごとに埋め込んである。
/// </summary>
internal static class DictionarySource
{
    /// <summary>語の辞書 (dictionaries/words/) の埋め込みリソースの名前の頭。</summary>
    public const string Words = "Meltype.dictionaries.words.";

    /// <summary>表 (dictionaries/tables/) の埋め込みリソースの名前の頭。</summary>
    public const string Tables = "Meltype.dictionaries.tables.";

    /// <summary>ファイルごとに使い道の違う辞書 (dictionaries/special/) の埋め込みリソースの名前の頭。</summary>
    public const string Special = "Meltype.dictionaries.special.";

    // 英単語の判定と予測は同じ一覧を引くため、本文と索引は一度だけ用意する。english-words.txt に、語の辞書の英字の綴り (kubernetes) を足す
    private static readonly Lazy<PackedWordSet> EnglishWordList = new(() => PackedWordSet.FromLines(ReadEmbedded("english-words.txt") + WordDictionary.JudgingTexts.Spellings));

    internal static PackedWordSet EnglishWords => EnglishWordList.Value;

    /// <summary>空白区切りの辞書で欄を分ける空白文字 (半角空白・タブ・\r・全角空白)。</summary>
    public static bool IsSpaceSeparator(char c) => c is ' ' or '\t' or '\r' or '　';

    /// <summary>組み込み辞書 name の本文。folder は <see cref="Tables"/> か <see cref="Words"/>。</summary>
    public static string ReadEmbedded(string name, string folder = Tables)
    {
        var assembly = typeof(DictionarySource).Assembly;
        using var stream = assembly.GetManifestResourceStream(folder + name)
            ?? throw new InvalidOperationException($"組み込み辞書 {folder}{name} が見つかりません。");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>folder (<see cref="Tables"/> か <see cref="Words"/>) の組み込み辞書の名前。名前の順。</summary>
    public static IEnumerable<string> EmbeddedNames(string folder) =>
        typeof(DictionarySource).Assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(folder, StringComparison.Ordinal))
            .Select(n => n[folder.Length..])
            .Order(StringComparer.Ordinal);

    /// <summary>辞書の本文を行に分ける。行末の \r を除き、空行と # で始まるコメント行は飛ばす。</summary>
    public static IEnumerable<string> DataLines(string text)
    {
        for (var at = 0; TryReadDataLine(text, ref at, out var start, out var length);)
        {
            yield return text.Substring(start, length);
        }
    }

    /// <summary><see cref="DataLines"/> と同じ規則で、行ごとの文字列を作らずに走査する。</summary>
    public static LineScanner ScanDataLines(string text) => new(text, inlineComments: false);

    /// <summary>辞書の本文を行に分け、# から行末までのコメントを除いた行を返す (行末の \r や空行はそのまま)。</summary>
    public static IEnumerable<string> LinesWithoutComments(string text)
    {
        for (var at = 0; TryReadUncommentedLine(text, ref at, out var start, out var length);)
        {
            yield return text.Substring(start, length);
        }
    }

    /// <summary><see cref="LinesWithoutComments"/> と同じ規則で、行ごとの文字列を作らずに走査する。</summary>
    public static LineScanner ScanLinesWithoutComments(string text) => new(text, inlineComments: true);

    private static bool TryReadDataLine(string text, ref int at, out int start, out int length)
    {
        while (at < text.Length)
        {
            var end = text.IndexOf('\n', at);
            if (end < 0) end = text.Length;
            var lineStart = at;
            at = end + 1;
            var line = text.AsSpan(lineStart, end - lineStart).TrimEnd('\r');
            if (line.TrimStart() is { IsEmpty: true } or ['#', ..]) continue;
            start = lineStart;
            length = line.Length;
            return true;
        }
        (start, length) = (0, 0);
        return false;
    }

    private static bool TryReadUncommentedLine(string text, ref int at, out int start, out int length)
    {
        if (at >= text.Length)
        {
            (start, length) = (0, 0);
            return false;
        }
        var end = text.IndexOf('\n', at);
        if (end < 0) end = text.Length;
        var lineStart = at;
        at = end + 1;
        var line = text.AsSpan(lineStart, end - lineStart);
        var hash = line.IndexOf('#');
        if (hash >= 0) line = line[..hash];
        start = lineStart;
        length = line.Length;
        return true;
    }

    /// <summary>本文の中の 1 行 (本文での開始位置と文字列)。</summary>
    internal readonly ref struct LineSlice(int start, ReadOnlySpan<char> text)
    {
        public int Start { get; } = start;
        public ReadOnlySpan<char> Text { get; } = text;
        public void Deconstruct(out int start, out ReadOnlySpan<char> text)
        {
            start = Start;
            text = Text;
        }
    }

    /// <summary>行ごとの文字列を作らない辞書の行走査。</summary>
    internal readonly ref struct LineScanner(string text, bool inlineComments)
    {
        public Enumerator GetEnumerator() => new(text, inlineComments);

        internal ref struct Enumerator(string text, bool inlineComments)
        {
            private int _at;

            public LineSlice Current { get; private set; }

            public bool MoveNext()
            {
                var ok = inlineComments
                    ? TryReadUncommentedLine(text, ref _at, out var start, out var length)
                    : TryReadDataLine(text, ref _at, out start, out length);
                if (!ok) return false;
                Current = new(start, text.AsSpan(start, length));
                return true;
            }
        }
    }

    /// <summary>
    /// 知っている英単語 (英小文字)。english.txt・english-technical.txt・math-functions.txt と、語の辞書の VARIANT の英字の表記 (sushi) の綴り。
    /// userDirectory のユーザーの english.txt の語も足す。
    /// </summary>
    public static IEnumerable<string> LoadEnglish(string? userDirectory) =>
        ParseWords(ReadEmbedded("english-technical.txt"))
            .Concat(ParseWords(ReadEmbedded("math-functions.txt")))
            .Concat(WordDictionary.SpelledWords.Where(word => word.Variant).Select(word => word.Spelling))
            .Concat(Load("english.txt", userDirectory));

    public static IEnumerable<string> Load(string name, string? userDirectory) =>
        ParseWords(ReadEmbedded(name)).Concat(LoadUser(name, userDirectory));

    /// <summary>ユーザーの辞書フォルダーに置いた name の語だけ。</summary>
    public static IEnumerable<string> LoadUser(string name, string? userDirectory)
    {
        if (userDirectory is null) yield break;
        var userFile = Path.Combine(userDirectory, name);
        string text;
        try
        {
            if (!File.Exists(userFile)) yield break;
            text = File.ReadAllText(userFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 読めないユーザーの一覧は無いものとして、同梱の一覧だけを使う
            yield break;
        }
        foreach (var word in ParseWords(text)) yield return word;
    }

    /// <summary>空白・改行区切り。# 以降はコメント。英小文字以外を含む語は無視する。</summary>
    public static IEnumerable<string> ParseWords(string text)
    {
        foreach (var line in DictionarySource.LinesWithoutComments(text))
        {
            foreach (var token in line.Split([' ', '\t', '\r', ','], StringSplitOptions.RemoveEmptyEntries))
            {
                var word = token.Trim().ToLowerInvariant();
                if (word.Length > 0 && word.All(c => c is >= 'a' and <= 'z')) yield return word;
            }
        }
    }
}
