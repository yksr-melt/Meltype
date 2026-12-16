// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text.Json;
using System.Text.Json.Nodes;

namespace Meltype.DevTools;

/// <summary>
/// 報告された「打ったもの」を Meltype キーボードで打ってみる (GitHub の bot が誤判定の報告を再現するのに使う)。
/// アプリと同じく Mozc (<see cref="MozcServerPath"/>) で漢字に変換する。--judge-only なら日本語 / 英語の判定だけ (漢字にしない)。
/// Mozc に加えて MELTYPE_ZENZAI_SERVER・MELTYPE_ZENZAI_MODEL があれば、Zenzai も使って打った結果を zenzai に出す。
///   --repro 26niti space --learn "niti → （日）" --context "今月の"
/// --context は、打つ入力欄のキャレットの前にある文 (変換エンジンに文脈として渡る)。
/// --learn の手順は、先に別の入力欄で打って確定し、Meltype に学習させる (学習した後で起きる誤変換を再現する。Mozc には覚えさせない: henkan.Keyboard)。
/// </summary>
internal static class Repro
{
    // bot (meltype-bot.mjs) は、Mozc だけの結果を一番上の committed・converted などで、Zenzai の結果を zenzai の下の同じ名前で読む
    private static readonly JsonSerializerOptions Json = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    /// <summary>打つ文字の上限 (bot に長い文を渡されても時間がかからないように)。</summary>
    private const int MaxKeys = 300;
    /// <summary>学習させる手順の上限 (bot に長い手順を渡されても時間がかからないように)。</summary>
    private const int MaxLessons = 5;
    /// <summary>前の文の文字数の上限 (bot の /context と同じ数)。</summary>
    private const int MaxContext = 200;

    /// <param name="Showing">最後のキーの前に変換ボックスに出ていたもの。</param>
    /// <param name="Committed">最後のキーを押した後に、入力欄に入ったもの。</param>
    /// <param name="Composing">最後のキーを押した後に、まだ変換ボックスにあるもの。</param>
    /// <param name="Converted">Space で変換した結果 (漢字対応の確認用。変換エンジンが無ければ null)。</param>
    internal sealed record Result(string? Showing, string Committed, string? Composing, string? Converted, IReadOnlyList<string>? Clauses, IReadOnlyList<string>? Candidates);

    /// <summary>学習させる手順。Keys を打ち、Text があれば Space で変換して候補から Text を選び、Enter で確定する。</summary>
    internal sealed record Lesson(string Keys, string? Text)
    {
        /// <summary>「打ったキー」か「打ったキー → 確定した語」。</summary>
        public static Lesson Parse(string text)
        {
            var parts = text.Split('→', 2);
            var word = parts.ElementAtOrDefault(1)?.Trim();
            return new(Repro.Keys(parts[0]), string.IsNullOrEmpty(word) ? null : word);
        }
    }

    /// <summary>--repro の後ろの引数を読んだもの。</summary>
    internal sealed record Request(string Keys, string Last, IReadOnlyList<Lesson> Lessons, string Context)
    {
        /// <summary>
        /// 打ったキー [space|enter|none] [--learn 手順]… [--context 前の文]。
        /// オプションは値と組で先頭から読む (前の文・手順に --learn などと書かれても、オプションとして読まない)。
        /// </summary>
        public static Request Parse(IReadOnlyList<string> args)
        {
            var keys = args.ElementAtOrDefault(0) ?? "";
            var hasLast = args.ElementAtOrDefault(1) is { } last && !last.StartsWith("--", StringComparison.Ordinal);
            var lessons = new List<Lesson>();
            var context = "";
            for (var i = hasLast ? 2 : 1; i < args.Count; i += 2)
            {
                var value = i + 1 < args.Count ? args[i + 1] : throw new ArgumentException($"{args[i]} の値がありません");
                switch (args[i])
                {
                    case "--learn": if (lessons.Count < MaxLessons) lessons.Add(Lesson.Parse(value)); break;
                    case "--context": context = new string(value.Take(MaxContext).ToArray()); break;
                    default: throw new ArgumentException($"--repro のオプションではありません: {args[i]}");
                }
            }
            return new(keys, hasLast ? args[1] : "enter", lessons, context);
        }
    }

    public static void Type(Henkan henkan, IReadOnlyList<string> args)
    {
        var request = Request.Parse(args);
        Type(henkan, request.Keys, request.Last, request.Lessons, request.Context);
    }

    // 英字・数字・記号と空白だけ (それ以外の文字はキーとして打てない)
    private static string Keys(string text) => new string(text.Where(c => c is >= ' ' and <= '~').Take(MaxKeys).ToArray()).Trim();

    private static void Type(Henkan henkan, string keys, string last, IReadOnlyList<Lesson> lessons, string context)
    {
        // bot が結果を読むので、ほかの環境の文字コードにせず UTF-8 で出す
        Console.OutputEncoding = new System.Text.UTF8Encoding(false);
        var typed = Keys(keys);

        var hasMozc = henkan.Engine is not null;
        // 学習データは、手順で覚えたものをどの入力欄でも読む
        var history = new Meltype.Learning.ConversionHistory(null);
        var languages = new Meltype.Detection.LanguageMemory(null);
        // Mozc があればライブ変換付きキーボード、--judge-only なら判定だけの偽物。手順のほかは覚えない (henkan.Keyboard と同じ)
        TypingHarness.Keyboard Create(bool zenzai) => hasMozc ? henkan.Keyboard(zenzai, history, languages)
            : new(history: history, languages: languages) { Private = true };
        var learned = Learn(() => Create(zenzai: false), lessons);
        var mozc = Run(() => Create(zenzai: false), typed, last, hasMozc, context);
        // Zenzai が起動しない・途中で答えなくなったときは、Mozc に任せた結果を Zenzai の結果として出さず、理由を出す
        object? zenzai = null;
        if (hasMozc && henkan.HasZenzai)
        {
            if (henkan.StartZenzai() is { } notStarted) zenzai = new { error = notStarted };
            else
            {
                var result = Run(() => Create(zenzai: true), typed, last, convert: true, context);
                zenzai = henkan.ZenzaiFailure is { } failure ? new { error = failure } : result;
            }
        }

        Console.WriteLine(JsonSerializer.Serialize(new
        {
            typed,
            last,
            // bot は、/context を渡したのに context が無い結果を、前の文に対応する前の版の結果として見分ける
            context,
            engine = henkan.EngineName,
            learned,
            mozc.Showing,
            mozc.Committed,
            mozc.Composing,
            mozc.Converted,
            mozc.Clauses,
            mozc.Candidates,
            zenzai,
        }, Json));

        if (hasMozc) henkan.Shutdown();
    }

    /// <summary>context の後ろで typed を打つ。Committed・Converted には context を含めない。</summary>
    internal static Result Run(Func<TypingHarness.Keyboard> create, string typed, string last, bool convert, string context = "")
    {
        TypingHarness.Keyboard Start()
        {
            var keyboard = create();
            keyboard.Host.Document = context;
            return keyboard;
        }
        string Typed(TypingHarness.FakeHost host) => host.Document.StartsWith(context, StringComparison.Ordinal) ? host.Document[context.Length..]
            : throw new InvalidOperationException($"確定し直しで前の文 ({context}) まで消しました: {host.Document}");
        var k = Start();
        k.Type(typed);
        var showing = k.Showing;
        switch (last)
        {
            case "space": k.Type(" "); break;
            case "enter": k.Type("\n"); break;
        }
        if (!convert) return new(showing, Typed(k.Host), k.Showing, null, null, null);
        // last が space なら、打った結果がそのまま Space で変換した結果
        var host = k.Host;
        if (last != "space")
        {
            var s = Start();
            s.Type(typed + " ");
            host = s.Host;
        }
        var view = host.View;
        return new(showing, Typed(k.Host), k.Showing,
            view is { Converting: true } ? string.Concat(view.Clauses ?? [view.Text]) : Typed(host),
            view is { Converting: true, Clauses: { } c } ? c : null,
            view is { Converting: true } ? view.Candidates.Take(9).ToList() : null);
    }

    /// <summary>
    /// 手順を 1 つずつ、覚える入力欄で打って確定する。手順ごとに確定したものを返す (手順が無ければ null)。
    /// 確定したものが次に打つものの前の文にならないように、手順ごとに入力欄を分ける。
    /// </summary>
    internal static IReadOnlyList<string>? Learn(Func<TypingHarness.Keyboard> create, IReadOnlyList<Lesson> lessons)
    {
        if (lessons.Count == 0) return null;
        return lessons.Select(lesson =>
        {
            var k = create();
            k.Private = false;
            k.Type(lesson.Keys);
            if (lesson.Text is { } text && k.Showing != text)
            {
                // Space で変換して、候補の Text まで Space で進める (候補に無ければ最初の候補で確定する)
                k.Type(" ");
                var index = k.Host.View?.Candidates.ToList().IndexOf(text) ?? -1;
                for (var i = 0; i < index; i++) k.Type(" ");
            }
            k.Type("\n");
            return k.Host.Document;
        }).ToList();
    }
}

/// <summary>Pull Request のチェック (.github/workflows/core.yml・pr-expectations.yml) で使う結果の出力。</summary>
internal static class Checks
{
    private static readonly JsonSerializerOptions Json = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, WriteIndented = true };
    private const string ReportCases = "src/Meltype.Core.DevTools/data/issue-cases.tsv";

    /// <summary>
    /// 精度の例ごとの結果を JSON で出す (チェック「精度の比較」が main と Pull Request の結果を比べる)。kind は例の種類で、種類ごとに打ち方が決まっている。
    ///   quality … 品質テストの例。actual は結果の説明
    ///   report  … 報告の例 (issue-cases.tsv)。「報告の再現」と同じく変換エンジンを使って確かめる
    ///   word    … よく使う語と、日本語の文の中に英単語を入れた入力。期待は無く (ok は null)、判定だけで確定した見え方を出す (5 万語を Mozc で打つと時間がかかるため)
    /// others は相手の版の結果。その report・word の例もこの版で確かめる (相手の版で足した・消した例も比べられるように)。
    /// </summary>
    public static void Accuracy(Henkan henkan, string output, IEnumerable<string> others)
    {
        var other = others.SelectMany(file => JsonNode.Parse(File.ReadAllText(file))!["cases"]!.AsArray()).Select(n => n!).ToList();
        string Field(JsonNode n, string name) => n[name]!.GetValue<string>();
        var reports = ReadCases(ReportCases)
            .Concat(other.Where(n => Field(n, "kind") == "report").Select(n => (Field(n, "typed"), Field(n, "expected"))))
            .Distinct().ToList();
        var detector = Detection.CompositionDetector.CreateDefault();
        var words = Impact.Words(detector, other.Where(n => Field(n, "kind") == "word").Select(n => Field(n, "typed")));
        var cases = Quality.Run().Cases.Select(c => new { key = c.Key, kind = "quality", typed = (string?)null, expected = (string?)null, actual = c.Detail, ok = (bool?)c.Ok, detail = c.Detail })
            .Concat(Expectations(henkan, reports).Select(e => new { key = $"[報告] {e.Typed} → {e.Expected}", kind = "report", typed = (string?)e.Typed, expected = (string?)e.Expected, actual = e.Actual, ok = (bool?)e.Ok, detail = $"[報告] {e.Typed} → {e.Expected} (結果: {e.Actual})" }))
            .Concat(words.Select(w => (Word: w, Shown: Impact.Judge(detector, w))).Select(w => new { key = $"[語] {w.Word}", kind = "word", typed = (string?)w.Word, expected = (string?)null, actual = w.Shown, ok = (bool?)null, detail = $"{w.Word} → {w.Shown}" }))
            .ToList();
        File.WriteAllText(output, JsonSerializer.Serialize(new { pass = cases.Count(c => c.ok == true), total = cases.Count(c => c.ok is not null), cases }, Json));
        Console.WriteLine($"正解した例: {cases.Count(c => c.ok == true)}/{cases.Count(c => c.ok is not null)}、期待の無い例: {cases.Count(c => c.ok is null)}");
    }

    /// <summary>「入力 → 期待」の一覧を確かめた結果を JSON で出す (チェック「報告の再現」が Pull Request の本文の例に使う)。</summary>
    public static void Expect(Henkan henkan, string input, string output) =>
        File.WriteAllText(output, JsonSerializer.Serialize(Expectations(henkan, ReadCases(input)).Select(e => new { typed = e.Typed, expected = e.Expected, kind = e.Kind, actual = e.Actual, ok = e.Ok }), Json));

    /// <summary>1 行に「入力&lt;Tab&gt;期待」の一覧。</summary>
    private static List<(string Typed, string Expected)> ReadCases(string file) => File.ReadAllLines(file).Select(line =>
    {
        var parts = line.Split('\t');
        if (parts.Length != 2) throw new FormatException($"Expected exactly two tab-separated columns in {file}: {line}");
        return (parts[0].Trim(), parts[1].Trim());
    }).Where(c => c.Item1.Length > 0 && c.Item2.Length > 0).ToList();

    /// <summary>例の入力。かなだけなら読み、ほかは打つキー。</summary>
    private abstract record Input
    {
        /// <summary>打って Enter で確定した結果か Space で変換した結果が期待と同じか (nihongowohanasu)。キーとして打てる英字・数字・記号と空白だけを打つ。</summary>
        public sealed record Keys(string Text) : Input;

        /// <summary>変換の候補に期待した語が出るか (しゃおみ → Xiaomi)。カタカナはひらがなにする。</summary>
        public sealed record Reading(string Hiragana) : Input;

        public static Input Parse(string typed) => typed.All(c => c is >= 'ぁ' and <= 'ゖ' or 'ー' or >= 'ァ' and <= 'ヺ')
            ? new Reading(new string(typed.Select(c => c is >= 'ァ' and <= 'ヶ' ? (char)(c - 0x60) : c).ToArray()))
            : new Keys(new string(typed.Where(c => c is >= ' ' and <= '~').Take(300).ToArray()));
    }

    private sealed record Expectation(string Typed, string Expected, string Kind, string Actual, bool Ok);

    /// <summary>一覧の例を、アプリと同じ Meltype キーボード (--judge-only でなければ Mozc で変換) で確かめる。</summary>
    private static List<Expectation> Expectations(Henkan henkan, IEnumerable<(string Typed, string Expected)> list)
    {
        var mozc = henkan.Engine;
        var candidates = Dictionary.CandidateDictionary.Load(null);
        var results = new List<Expectation>();
        foreach (var (typed, expected) in list)
        {
            switch (Input.Parse(typed))
            {
                case Input.Reading(var reading):
                    {
                        // 分野の辞書の語 (domain-*.txt) も、変換の候補の一覧の後ろに出るので含める
                        var found = candidates.Lookup(reading).Concat(mozc?.Candidates(reading, Conversion.Engines.Deadline.Unbounded) ?? []).Concat(candidates.LookupDomain(reading)).Distinct().ToList();
                        results.Add(new(typed, expected, "候補", string.Join(" ", found.Take(12)), found.Contains(expected)));
                        break;
                    }
                case Input.Keys(var keys):
                    {
                        var k = henkan.Keyboard();
                        k.Type(keys + "\n");
                        var entered = k.Host.Document;
                        henkan.Reset();
                        var s = henkan.Keyboard();
                        s.Type(keys + " ");
                        var view = s.Host.View;
                        var converted = view is { Converting: true } ? s.Host.Document + string.Concat(view.Clauses ?? [view.Text]) : s.Host.Document.TrimEnd();
                        var actual = entered == converted ? entered : $"Enter: {entered} / Space: {converted}";
                        results.Add(new(typed, expected, "入力", actual, entered == expected || converted == expected));
                        break;
                    }
                default:
                    throw new InvalidOperationException($"入力の種類を確かめていません: {typed}");
            }
            henkan.Reset();
        }
        // MozcConverter は失敗を null や空の候補で返すので、Mozc なしの結果で通っていないことを確かめる
        if (mozc is not null && mozc.ConvertText("にほんご", null) is null) throw new InvalidOperationException("Mozc を起動できないか、Mozc が応答しませんでした");
        return results;
    }
}

/// <summary>
/// henkan-test: 打ったキーを Meltype キーボードで打ち、変換ボックスの表示・Enter で確定した結果・Space で変換した結果を JSON で返す。
/// アプリと同じく、Mozc (<see cref="MozcServerPath"/>) で漢字に変換する。--judge-only なら日本語 / 英語の判定だけ (漢字にしない)。
///   dotnet run --project src/Meltype.Core.DevTools -- --henkan kyouhagoogledekensaku
/// </summary>
internal sealed class Henkan
{
    private static readonly JsonSerializerOptions Json = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private const int MaxKeys = 300;

    /// <summary>Mozc のプロファイル。bot が同時にいくつも動かすので、プロセスごとに分ける (mozc_server もプロセスごとに動く。終わったら消す)。</summary>
    private static readonly string ProfileDirectory = Path.Combine(Path.GetTempPath(), $"meltype-henkan-mozc-{Environment.ProcessId}");

    /// <summary>終わるときに、mozc_server を止めて、プロファイルを消す。</summary>
    public void Shutdown()
    {
        if (_mozc.IsValueCreated) _mozc.Value?.Dispose();
        if (_zenzai.IsValueCreated) _zenzai.Value?.Dispose();
        try { if (Directory.Exists(ProfileDirectory)) Directory.Delete(ProfileDirectory, recursive: true); } catch { }
    }

    /// <summary>続けて試すとき (--jht-batch)、前の文の控えを次の文に持ち越さない (1 文ずつ起動したときと同じ結果にする)。</summary>
    public void Reset()
    {
        if (_mozc.IsValueCreated) _mozc.Value?.ClearCache();
    }

    private readonly Lazy<Conversion.Engines.MozcConverter?> _mozc;
    private readonly Lazy<Conversion.Engines.ZenzaiConverter?> _zenzai;
    private readonly Lazy<Dictionary.TranslationDictionary> _translations = new(Dictionary.TranslationDictionary.Load);

    /// <param name="judgeOnly">変換エンジンを使わず、判定だけで打つ (--judge-only)。</param>
    public Henkan(bool judgeOnly)
    {
        _mozc = new(() => judgeOnly ? null : WithBuiltInPhrases(new Conversion.Engines.MozcConverter(new Conversion.Engines.MozcServer(MozcServerPath.Find(), ProfileDirectory))));
        _zenzai = new(() =>
            Environment.GetEnvironmentVariable("MELTYPE_ZENZAI_SERVER") is { Length: > 0 } server &&
            Environment.GetEnvironmentVariable("MELTYPE_ZENZAI_MODEL") is { Length: > 0 } model
                ? new Conversion.Engines.ZenzaiConverter(server, model, Conversion.Engines.ZenzaiConverter.ServerRecords(Meltype.Config.AppPaths.DataDirectory), ZenzaiTimeoutMs, mozc: _mozc.Value)
                : null);
    }

    /// <summary>アプリ (MeltypeRuntime) と同じく、同梱の語句を Mozc のユーザー辞書に渡す。</summary>
    private static Conversion.Engines.MozcConverter WithBuiltInPhrases(Conversion.Engines.MozcConverter mozc)
    {
        if (!mozc.SetUserDictionary([.. new Meltype.Dictionary.UserDictionary(null).EngineWords().Words.Select(w => (w.Reading, w.Word, w.Pos))]))
            throw new InvalidOperationException("Mozc が同梱の語句を受け取りませんでした");
        return mozc;
    }

    // bot の runner は CPU だけで計算するので、アプリより長く待つ (待ちきれなかった答えを ZenzaiConverter は捨てて、しばらく休む)
    private const int ZenzaiTimeoutMs = 30000;

    /// <summary>MELTYPE_ZENZAI_SERVER・MELTYPE_ZENZAI_MODEL の Zenzai (無ければ null)。</summary>
    public Conversion.Engines.ZenzaiConverter? ZenzaiEngine => _zenzai.Value;

    /// <summary>MELTYPE_ZENZAI_SERVER と MELTYPE_ZENZAI_MODEL があるか (ファイルがあるかは <see cref="StartZenzai"/> で確かめる)。</summary>
    public bool HasZenzai => _zenzai.Value is not null;

    /// <summary>Zenzai の llama-server を起動して、答えられるまで待つ。使えなければその理由、使えれば null。</summary>
    public string? StartZenzai()
    {
        if (_zenzai.Value is not { IsInstalled: true } zenzai) return "llama-server かモデルのファイルがありません";
        zenzai.WarmUp();
        for (var i = 0; i < 200 && !zenzai.IsReady && !zenzai.GaveUp; i++) Thread.Sleep(300);
        return zenzai.IsReady ? null : "llama-server が起動しませんでした";
    }

    /// <summary>
    /// Zenzai も使って打つ Meltype キーボード (--jht が Mozc だけの結果と並べて出す)。MELTYPE_ZENZAI_SERVER・MELTYPE_ZENZAI_MODEL が無いか、
    /// --judge-only なら null。Zenzai が起動しなければ例外にする (Mozc だけの結果を Zenzai の結果として数えないように)。
    /// </summary>
    public Func<TypingHarness.Keyboard>? ZenzaiKeyboard()
    {
        if (_mozc.Value is null || !HasZenzai) return null;
        if (StartZenzai() is { } error) throw new InvalidOperationException(error);
        return () => Keyboard(zenzai: true);
    }

    /// <summary>打った後に、Zenzai が途中で答えなくなっていた理由 (答えなかった変換は Mozc の結果になる)。答えていれば null。</summary>
    public string? ZenzaiFailure => _zenzai.Value switch
    {
        { GaveUp: true } => "Zenzai が続けて答えませんでした",
        { IsResting: true } => $"Zenzai の答えが {ZenzaiTimeoutMs / 1000} 秒以内に届きませんでした",
        _ => null,
    };

    /// <summary>Mozc (--judge-only なら null)。</summary>
    public Conversion.Engines.MozcConverter? Engine => _mozc.Value;

    public Dictionary.TranslationDictionary TranslationDictionary => _translations.Value;

    public string EngineName => _mozc.Value is not null ? "Mozc" : "なし (判定だけ)";

    /// <summary>漢字の読み (Mozc の逆変換。--jht が出てほしい文の読みを求める)。--judge-only なら null。</summary>
    public Func<string, string?>? ReadingOf => _mozc.Value is { } mozc ? mozc.Reading : null;

    /// <summary>アプリと同じ設定の Meltype キーボード (ライブ変換 ON、--judge-only でなければ Mozc で変換)。</summary>
    public TypingHarness.Keyboard Keyboard() => Keyboard(zenzai: false);

    /// <summary>
    /// <see cref="Keyboard()"/> の、zenzai なら Zenzai の答えも使うもの。history・languages は学習データ (無ければ新しく作る)。
    /// 確定しても Meltype に覚えさせない (覚えないように求める入力欄で打つ。覚えたものは読む)。覚えさせると、前の打ち方・前の文で確定した
    /// 変換が次の打ち方の結果を変えてしまう (確かめたいのは、まだ何も覚えていない人か、--repro の --learn の手順だけを覚えた人の変換)。
    /// </summary>
    public TypingHarness.Keyboard Keyboard(bool zenzai, Learning.ConversionHistory? history = null, Detection.LanguageMemory? languages = null)
    {
        // アプリと同じく Mozc と Zenzai を合わせた変換エンジンを使う。答えが届くまで待つ (LateResults にしない)
        var converter = _mozc.Value is { } engine ? new Conversion.Engines.HybridConverter(engine, zenzai ? () => _zenzai.Value : null) : null;
        return new(live: true, history: history, converter: converter is null ? null : converter,
            moreCandidates: converter is null ? null : reading => converter.Candidates(reading, Conversion.Engines.Deadline.Unbounded),
            userDictionary: new Meltype.Dictionary.UserDictionary(null), languages: languages, translations: _translations.Value)
        { Private = true };
    }


    public void Run(string keys)
    {
        Console.OutputEncoding = new System.Text.UTF8Encoding(false);
        var typed = new string(keys.Where(c => c is >= ' ' and <= '~').Take(MaxKeys).ToArray()).Trim();
        TypingHarness.Keyboard Create() => Keyboard();

        // そのまま打った表示と、Enter で確定した結果
        var k = Create();
        k.Type(typed);
        var showing = k.Showing ?? "";
        k.Type("\n");
        var entered = k.Host.Document;

        // Space で変換した結果 (英語で終わっていれば確定して空白)
        var s = Create();
        s.Type(typed + " ");
        var view = s.Host.View;
        var converted = view is { Converting: true } ? string.Concat(view.Clauses ?? [view.Text]) : s.Host.Document;
        var clauses = view is { Converting: true, Clauses: { } c } ? c : [];
        var candidates = view is { Converting: true } ? view.Candidates.Take(9).ToList() : [];

        Console.WriteLine(JsonSerializer.Serialize(new
        {
            typed,
            engine = EngineName,
            showing,
            entered,
            converted,
            clauses,
            candidates,
        }, Json));
    }
}
