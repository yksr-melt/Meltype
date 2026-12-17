// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Immutable;
using System.Text;
using Meltype.Libraries.Chars;
using Meltype.Libraries.Lexicon;

namespace Meltype.Dictionary;

/// <summary>
/// ユーザー辞書の 1 語。品詞 (Pos) は変換エンジン (Mozc) に渡し、活用 (動詞・形容詞) とコストに使う。品詞の名前は、Mozc の品詞名か、
/// 取り込んだ辞書 (Microsoft IME・Google 日本語入力・ATOK) の品詞名のまま持ち、Mozc が自分の品詞に読み替える。
/// 分類 (Category) は登録した人が語を分けて管理するための名前で、変換には使わない (空なら分類なし)。
/// </summary>
public sealed record UserWord(string Reading, string Word, string Pos = UserWord.Noun, string Category = "")
{
    /// <summary>品詞を書いていない語の品詞。</summary>
    public const string Noun = "名詞";
}

/// <summary>
/// ユーザー辞書 (%LOCALAPPDATA%\Meltype\userdict.txt、1 行に「読み[Tab]単語」か「読み[Tab]単語[Tab]品詞」か「読み[Tab]単語[Tab]品詞[Tab]分類」。品詞が無ければ名詞)。
/// 登録した語は変換エンジン (Mozc) のユーザー辞書に渡し (<see cref="EngineWords"/>)、ほかの語との取り合いと文節の区切りを Mozc のコストで決める。
/// 同梱の Mozc・Zenzai の誤変換を直す語句 (dictionaries/words/mozc.txt・cheap-zenzai-clone.txt・zenzai.txt) も一緒に Mozc に渡す。この語句は Mozc にだけ渡し、<see cref="Lookup"/> には出さない。
/// 設定アプリの「ユーザー辞書」から登録・削除する。
/// importDirectory (Mac / Linux は データフォルダ/dictionaries) に置いた .plist (macOS の「ユーザ辞書」を書き出したもの) の語も使う (#40)。
/// .plist の語は userdict.txt には書かず、置いたファイルをそのまま読む。
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "日本語入力の辞書を表す既存の公開名。コレクション型を表すものではない。")]
public sealed class UserDictionary
{
    /// <summary>登録・取り込みできる読みの最小の長さ。</summary>
    public const int MinRegisteredReadingLength = 1;

    /// <summary>
    /// 語をすべて Mozc に渡す組み込みの辞書。mozc.txt の活用しない語は Mozc のデータ (native/mozc/make-meltype-dictionary.py)、
    /// ほかの語は Mozc のユーザー辞書 (_engineFixes) に渡す。
    /// </summary>
    internal static readonly ImmutableArray<string> EngineFixNames = ["mozc.txt", "cheap-zenzai-clone.txt", "zenzai.txt"];

    private readonly string? _path;
    private readonly List<UserWord> _words = [];
    // dictionaries/*.plist から読んだ語。userdict.txt の登録の後。保存も表示もしない。
    private readonly List<UserWord> _imported = [];
    // 同梱の Mozc・Zenzai の誤変換を直す語句。Mozc にだけ渡す。保存も表示もしない。
    private readonly List<UserWord> _engineFixes = [];
    // すべての語 (Lookup)
    private Dictionary<string, List<string>> _byReading = new(StringComparer.Ordinal);
    private readonly string? _importDirectory;
    // 最後に読んだ (読もうとした)・保存したときの userdict.txt の更新時刻と、読めたか。同じ更新時刻のまま読めなければ、読み直さない (警告を繰り返さない)
    private DateTime? _fileTime;
    private bool _read;
    // 読んだときの .plist の一覧 (更新時刻つき)
    private string _plists = "";

    public UserDictionary(string? path, bool builtIn = true, string? importDirectory = null)
    {
        _path = path;
        _importDirectory = importDirectory;
        if (builtIn)
        {
            // mozc.txt の活用しない語は、Mozc のデータ (mozc.data。native/mozc/make-meltype-dictionary.py) に入っている。
            // Mozc の辞書の形では活用した形を 1 つずつ書く必要があるので、活用する語だけをユーザー辞書に渡し、Mozc に活用させる
            var words = WordDictionary.ReadEmbedded("mozc.txt").Where(w => Conjugates(w.Class))
                .Concat(EngineFixNames.Where(n => n != "mozc.txt").SelectMany(WordDictionary.ReadEmbedded));
            // RARE・SHORTENED・MISSPELLED の読みは、最初の候補にしないので渡さない (候補辞書が候補の後ろに足す)
            _engineFixes.AddRange(words.SelectMany(w => w.Readings.Where(r => !r.Rare && !r.Shortened && !r.Misspelled).Select(r => new UserWord(r.Text, w.Surface, MozcPos(w.Class)))));
        }
        Load(FileTime(), ReadWords(warn: true));
    }

    /// <summary>
    /// userdict.txt・.plist がこのオブジェクトの外 (Mac の Swift 側の取り込み・.plist を置いた) で変わっていたら、読み直す。
    /// 入力欄はすべてこのオブジェクトを使うので、開いている入力欄にも効く。
    /// userdict.txt の今の中身を持っていると確かめられなければ (更新時刻・中身を読めない)、前の語のまま false を返す。
    /// </summary>
    public bool Refresh()
    {
        if (FileTime() is not { } fileTime) return false;
        if (_read && fileTime == _fileTime && Plists() == _plists) return true;
        // 読めなかったときと同じ更新時刻なら、警告を繰り返さずに読み直す (ほかのソフトが閉じれば読める)
        if (ReadWords(warn: _read || fileTime != _fileTime) is not { } words)
        {
            _fileTime = fileTime;
            _read = false;
            return false;
        }
        Load(fileTime, words);
        Version++;
        WordsChanged?.Invoke();
        Diagnostics.Log.Info("ユーザー辞書が変わったので読み直しました。");
        return true;
    }

    // 登録・削除の前に Refresh が false なら: 保存すると読めなかった語が消えるので変えない
    private const string Unreadable = "ユーザー辞書 (userdict.txt) を読めないので、変えられません。ファイルを開いているほかのソフトを閉じてから、やり直してください。";

    // words が null (userdict.txt を読めなかった) なら、前に読んだ語のまま
    private void Load(DateTime? fileTime, List<UserWord>? words)
    {
        _fileTime = fileTime;
        _read = fileTime is not null && words is not null;
        if (words is not null)
        {
            _words.Clear();
            _words.AddRange(words);
        }
        _plists = Plists();
        _imported.Clear();
        if (_importDirectory is not null) LoadPlists(_importDirectory);
        Rebuild();
    }

    // 読めなければ null
    private List<UserWord>? ReadWords(bool warn)
    {
        List<UserWord> words = [];
        try
        {
            if (_path is not null) Parse(File.ReadAllLines(_path, Encoding.UTF8), words);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // まだ登録していない
        }
        catch (Exception ex)
        {
            // 利用者が書いた中身から出る例外は型で分けられない (Config.DataFile)
            if (warn) Config.DataFile.ReportUnreadable("ユーザー辞書", ex);
            return null;
        }
        return words;
    }

    // 読めなければ null (変わったか分からない)
    private DateTime? FileTime()
    {
        try
        {
            return _path is null ? default : File.GetLastWriteTimeUtc(_path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private string Plists()
    {
        try
        {
            if (_importDirectory is null || !Directory.Exists(_importDirectory)) return "";
            var files = Directory.GetFiles(_importDirectory, "*.plist");
            Array.Sort(files, StringComparer.Ordinal);
            return string.Join("\n", files.Select(f => $"{f}\t{File.GetLastWriteTimeUtc(f).Ticks}"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return _plists;
        }
    }

    /// <summary>フォルダの .plist を読む。読めないファイル (バイナリの plist など) は飛ばす。</summary>
    private void LoadPlists(string directory)
    {
        string[] files;
        try
        {
            if (!Directory.Exists(directory)) return;
            files = Directory.GetFiles(directory, "*.plist");
        }
        catch (Exception ex) when (Config.DataFile.IsFileError(ex))
        {
            Diagnostics.Log.Warn($"ユーザー辞書のフォルダを読めませんでした: {ex.Message}");
            return;
        }
        Array.Sort(files, StringComparer.Ordinal);
        foreach (var file in files)
        {
            try
            {
                var result = UserDictionaryFile.ParsePlist(File.ReadAllBytes(file));
                _imported.AddRange(result.Words);
                Diagnostics.Log.Info($"ユーザー辞書 {Path.GetFileName(file)}: {result.Words.Count} 語 (飛ばした項目: {result.Skipped})");
            }
            catch (Exception ex)
            {
                // 利用者が置いた plist の中身から出る例外は型で分けられない (Config.DataFile)
                Config.DataFile.ReportUnreadable($"ユーザー辞書 {Path.GetFileName(file)} ", ex);
            }
        }
    }

    /// <summary>.plist から読んだ語の数 (userdict.txt の語とは別)。</summary>
    public int ImportedCount => _imported.Count;

    /// <summary>活用する語か。活用しない語は SYMBOL を除いて Mozc のデータに渡す (native/mozc/make-meltype-dictionary.py の POS_OF_CLASS)。</summary>
    internal static bool Conjugates(WordClass wordClass) => wordClass switch
    {
        WordClass.Noun or WordClass.ProperNoun or WordClass.SuruNoun or WordClass.Number or WordClass.Interjection or WordClass.Symbol => false,
        WordClass.VerbIchidan or WordClass.VerbGodanK or WordClass.VerbGodanG or WordClass.VerbGodanS or WordClass.VerbGodanT or WordClass.VerbGodanN
            or WordClass.VerbGodanB or WordClass.VerbGodanM or WordClass.VerbGodanR or WordClass.VerbGodanW or WordClass.VerbIku or WordClass.VerbAru
            or WordClass.VerbGozaru or WordClass.VerbTou or WordClass.VerbKuru or WordClass.VerbSuru or WordClass.AdjI => true,
        _ => throw new ArgumentOutOfRangeException(nameof(wordClass), wordClass, null),
    };

    /// <summary>語の辞書の品詞を、Mozc のユーザー辞書の品詞名 (Mozc の src/data/rules/user_pos.def) にする。</summary>
    internal static string MozcPos(WordClass wordClass) => wordClass switch
    {
        WordClass.Noun => UserWord.Noun,
        WordClass.ProperNoun => "固有名詞",
        WordClass.SuruNoun => "名詞サ変",
        WordClass.VerbIchidan => "動詞一段",
        WordClass.VerbGodanK or WordClass.VerbIku => "動詞カ行五段",
        WordClass.VerbGodanG => "動詞ガ行五段",
        WordClass.VerbGodanS => "動詞サ行五段",
        WordClass.VerbGodanT => "動詞タ行五段",
        WordClass.VerbGodanN => "動詞ナ行五段",
        WordClass.VerbGodanB => "動詞バ行五段",
        WordClass.VerbGodanM => "動詞マ行五段",
        WordClass.VerbGodanR or WordClass.VerbAru or WordClass.VerbGozaru => "動詞ラ行五段",
        WordClass.VerbGodanW or WordClass.VerbTou => "動詞ワ行五段",
        WordClass.VerbKuru => "動詞カ変",
        WordClass.VerbSuru => "動詞サ変",
        WordClass.AdjI => "形容詞",
        WordClass.Interjection => "感動詞",
        WordClass.Number => "数",
        WordClass.Symbol => "記号",
        _ => throw new ArgumentOutOfRangeException(nameof(wordClass), wordClass, null),
    };

    private static void Parse(IEnumerable<string> lines, List<UserWord> words)
    {
        foreach (var line in lines)
        {
            if (line.StartsWith('#')) continue;
            var parts = line.TrimEnd('\r').Split('\t');
            // 制御文字 (ESC など) の入った語は、確定するとアプリにキー操作として届くので読まない
            if (parts.Length >= 2 && parts[0].Trim().Length >= MinRegisteredReadingLength && parts[1].Trim().Length > 0 && TextChars.IsOneLine(parts[0]) && TextChars.IsOneLine(parts[1]))
            {
                words.Add(new UserWord(parts[0].Trim(), parts[1].Trim(), parts.Length >= 3 && parts[2].Trim() is { Length: > 0 } pos ? pos : UserWord.Noun,
                    parts.Length >= 4 ? parts[3].Trim() : ""));
            }
        }
    }

    /// <summary>登録内容が変わるたびに増える。</summary>
    public int Version { get; private set; }

    /// <summary>登録した語 (userdict.txt・.plist) が変わった。変えたスレッド (入力・UI のスレッド) で呼ぶので、受け手は待たない。</summary>
    public event Action? WordsChanged;

    /// <summary>
    /// 変換エンジンに渡す語 (userdict.txt・.plist の語と同梱の誤変換を直す語句。読みと語が同じなら先のもの) と、その <see cref="Version"/>。
    /// ユーザーが同じ読みを登録した同梱の語句は渡さない (いちがっき → 壱学期 を登録したら 一学期 と取り合わせない)。
    /// </summary>
    public (int Version, IReadOnlyList<UserWord> Words) EngineWords()
    {
        var user = _words.Concat(_imported).ToList();
        var readings = user.Select(w => w.Reading).ToHashSet(StringComparer.Ordinal);
        return (Version, [.. user.Concat(_engineFixes.Where(w => !readings.Contains(w.Reading))).DistinctBy(w => (w.Reading, w.Word))]);
    }

    public int Count => _words.Count;

    public IReadOnlyList<UserWord> Words => _words;

    /// <summary>登録する。同じ読み・同じ単語が既にあれば何もしない。登録できなければ理由を返す。</summary>
    public string? Add(string reading, string word, string category = "")
    {
        reading = reading.Trim();
        word = word.Trim();
        category = category.Trim();
        if (Invalid(reading, word) is { } error) return error;
        // CR・ESC などは確定するとアプリにキー操作として届く
        if (!TextChars.IsOneLine(category)) return "タブ・改行などの制御文字は使えません。";
        // 外で書き換えた語の上に足す
        if (!Refresh()) return Unreadable;
        if (_words.Any(w => w.Reading == reading && w.Word == word)) return null;
        _words.Add(new UserWord(reading, word, Category: category));
        Changed();
        return null;
    }

    /// <summary>登録した語 <paramref name="target"/> の読みと単語を直す。品詞と並びの位置はそのまま。直せなければ理由を返す。</summary>
    public string? Edit(UserWord target, string reading, string word)
    {
        reading = reading.Trim();
        word = word.Trim();
        if (Invalid(reading, word) is { } error) return error;
        if (!Refresh()) return Unreadable;
        var index = _words.IndexOf(target);
        if (index < 0) return "直す語が見つかりません。ほかの画面で変えられたかもしれません。";
        var edited = target with { Reading = reading, Word = word };
        if (edited == target) return null;
        if (_words.Where((w, i) => i != index).Any(w => w.Reading == reading && w.Word == word)) return "同じ読みと単語は、もう登録しています。";
        _words[index] = edited;
        Changed();
        return null;
    }

    /// <summary>登録・直すときに、読み・単語を使えない理由。使えれば null。</summary>
    private static string? Invalid(string reading, string word)
    {
        if (reading.Length < MinRegisteredReadingLength) return "読みを入力してください。";
        if (word.Length == 0) return "単語を入力してください。";
        // CR・ESC などは確定するとアプリにキー操作として届く
        if (!TextChars.IsOneLine(reading) || !TextChars.IsOneLine(word)) return "タブ・改行などの制御文字は使えません。";
        // # から始まる行は userdict.txt のコメントなので、保存しても次に読むときに消える
        if (reading.StartsWith('#')) return "読みの先頭に # は使えません。";
        return null;
    }

    /// <summary>まとめて登録する (取り込み)。読みと単語が同じものが既にあれば飛ばす。登録した数を返す。userdict.txt を読めなければ IOException。</summary>
    public int AddRange(IEnumerable<UserWord> words)
    {
        if (!Refresh()) throw new IOException(Unreadable);
        var added = 0;
        foreach (var word in words)
        {
            if (Invalid(word.Reading, word.Word) is not null) continue;
            if (_words.Any(w => w.Reading == word.Reading && w.Word == word.Word)) continue;
            _words.Add(word);
            added++;
        }
        if (added > 0) Changed();
        return added;
    }

    /// <summary>語の分類を変える (空なら分類なし)。userdict.txt を読めなければ IOException。</summary>
    public void SetCategory(IEnumerable<UserWord> words, string category)
    {
        category = category.Trim();
        if (!TextChars.IsOneLine(category)) throw new ArgumentException("タブ・改行などの制御文字は使えません。", nameof(category));
        if (!Refresh()) throw new IOException(Unreadable);
        var changed = false;
        foreach (var word in words)
        {
            var index = _words.IndexOf(word);
            if (index < 0 || word.Category == category) continue;
            _words[index] = word with { Category = category };
            changed = true;
        }
        if (changed) Changed();
    }

    /// <summary>使っている分類 (名前の順)。</summary>
    public IReadOnlyList<string> Categories => [.. _words.Select(w => w.Category).Where(c => c.Length > 0).Distinct().Order(StringComparer.CurrentCulture)];

    /// <summary>消す。userdict.txt を読めなければ IOException。</summary>
    public void Remove(UserWord word)
    {
        if (!Refresh()) throw new IOException(Unreadable);
        if (_words.Remove(word)) Changed();
    }

    /// <summary>読みに登録されている単語 (新しく登録したものが先)。</summary>
    public IReadOnlyList<string> Lookup(string reading) =>
        _byReading.TryGetValue(reading, out var words) ? words : [];

    private void Changed()
    {
        Rebuild();
        Version++;
        Save();
        WordsChanged?.Invoke();
    }

    private void Rebuild()
    {
        // 後から登録したものを先にする。.plist の語はユーザーの登録の後。
        _byReading = ByReading(Enumerable.Reverse(_words).Concat(_imported));
    }

    private static Dictionary<string, List<string>> ByReading(IEnumerable<UserWord> words)
    {
        var byReading = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var word in words)
        {
            if (!byReading.TryGetValue(word.Reading, out var list)) byReading[word.Reading] = list = [];
            if (!list.Contains(word.Word)) list.Add(word.Word);
        }
        return byReading;
    }

    private void Save()
    {
        if (_path is null) return;
        try
        {
            var lines = new List<string> { "# Meltype ユーザー辞書: 1 行に「読み<Tab>単語」か「読み<Tab>単語<Tab>品詞」か「読み<Tab>単語<Tab>品詞<Tab>分類」(品詞が無ければ名詞)" };
            // 分類の無い名詞は品詞を書かない (前の版と、macOS の取り込み (MacUserDictionary.swift) が書く 2 列の行と同じ形にする)
            lines.AddRange(_words.Select(w => w.Category.Length > 0 ? $"{w.Reading}\t{w.Word}\t{w.Pos}\t{w.Category}"
                : w.Pos == UserWord.Noun ? $"{w.Reading}\t{w.Word}" : $"{w.Reading}\t{w.Word}\t{w.Pos}"));
            Config.DataFile.Write(_path, temp => File.WriteAllLines(temp, lines, new UTF8Encoding(true)));
            _fileTime = FileTime();
            _read = _fileTime is not null;
        }
        catch (Exception ex) when (Config.DataFile.IsFileError(ex))
        {
            Diagnostics.Log.Warn($"ユーザー辞書を保存できませんでした: {ex.Message}");
        }
    }
}
