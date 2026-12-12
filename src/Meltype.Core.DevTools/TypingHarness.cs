// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Composition;
using Meltype.Conversion.Utility;
using Meltype.Config;
using Meltype.Detection;
using Meltype.Diagnostics;
using Meltype.Dictionary;
using Meltype.Conversion;
using Meltype.Conversion.Engines;
using Meltype.Ime;
using Meltype.Input;
using Meltype.Learning;
using Meltype.Libraries.Chars;
using Meltype.Notation;

namespace Meltype.DevTools;

/// <summary>変換ボックスを打鍵でテストする補助 (ImeHost を通すキーボード・変換エンジンの代わり・確定した文字の比べ方)。</summary>
internal static class TypingHarness
{
    internal static readonly CompositionDetector Detector = CompositionDetector.CreateDefault();
    internal sealed class FakeConverter : TestConverter
    {
        public override string? Convert(string hiragana, string? before) => hiragana switch
        {
            "きょう" => "今日",
            "にほんご" => "日本語",
            "こんにちは" => "今日は",
            "きょうは" => "今日は",
            "でけんさく" => "で検索",
            "たんい" => "単位",
            "な～～～" => "名～～～",
            "かんたん" => "簡単",
            "かん" => "感",
            "みぢか" => "身近",
            _ => null,
        };

        /// <summary>直近の ConvertClauses に渡された文脈 (文脈なしの呼び出しは数えない)。</summary>
        public string? LastContext { get; private set; }

        public override IReadOnlyList<ConversionClause>? ConvertClauses(string hiragana, string? before)
        {
            if (before is not null) LastContext = before;
            return hiragana switch
            {
                "たんいをとる" => [new("たんいを", "単位を"), new("とる", "取る")],
                // 英日の区切りの別案が無い 2 文節 (tanniwotoru は tan|niwotoru の別案があり、Space で文全体の 1 文節になる)
                "にほんごをかく" => [new("にほんごを", "日本語を"), new("かく", "書く")],
                // 英語として見せている語 (Make) も、読み (まけ) にして区切る
                "きょうはまけ" => [new("きょうは", "今日は"), new("まけ", "負け")],
                // 本物の Mozc は、名詞の後ろの疑問の か を 化 にする
                "ひるか" => [new("ひる", "昼"), new("か", "化")],
                "いぬか" => [new("いぬ", "犬"), new("か", "化")],
                "きごうとう" => [new("きごう", "記号"), new("とう", "等")],
                "あつい" => [new("あつい", "熱い")],
                "かわ" => [new("かわ", "川")],
                "すぱいだーまっ" => [new("すぱいだーま", "スパイダーマ"), new("っ", "っ")],
                "はしを" => [new("はしを", "橋を")],
                "かくにん" => [new("かくにん", "確認")],
                "かくてい" => [new("かくてい", "確定")],
                "かくにんしたら" => [new("かくにんしたら", "確認したら")],
                "かくていして" => [new("かくていして", "確定して")],
                // 本物の変換エンジン (Mozc) の苦手なもの: え、 → 得、、がちで → 勝ちで
                "え、しらん" => [new("え", "得"), new("、", "、"), new("しらん", "知らん")],
                "えかく" => [new("え", "絵"), new("かく", "描く")],
                "がちでやばい" => [new("がちで", "勝ちで"), new("やばい", "ヤバい")],
                // 付属語・する の活用だけを変換すると、本物の Mozc も なら → 奈良、した → 下、したい → 死体 にする
                "なら" => [new("なら", "奈良")],
                "した" => [new("した", "下")],
                "したい" => [new("したい", "死体")],
                // 本物の Mozc は、読みの英単語の後ろの付属語を英単語と 1 つの文節にする (pythonなら・ｐｕｓｈした。英字は全角にする)
                _ when System.Text.RegularExpressions.Regex.IsMatch(hiragana, "[A-Za-z]+(なら|したい|した)") => [.. System.Text.RegularExpressions.Regex.Matches(hiragana, "[A-Za-z]+(?:なら|したい|した)?|[^A-Za-z]+")
                    .Select(m => new ConversionClause(m.Value, m.Value.Any(char.IsAsciiLetter) ? Libraries.Chars.TextChars.ToFullWidth(m.Value) : Convert(m.Value, before) ?? m.Value))],
                // 1 拍の拗音: 本物の変換エンジンは きょ を 虚 にする
                "きょ" => [new("きょ", "虚")],
                _ => null,
            };
        }
    }
    /// <summary>
    /// 入力欄のアプリ。確定した文字・アプリに通したキーを入力欄の文字 (Document) に入れ、出来事を Events に記録する
    /// (text:確定した文字、bs:確定し直しで消した数、down:本体が受け取ってからアプリに通したキー、passed:本体を通らずにアプリに届いたキー、
    /// replace:選択していた文字:置き換えた文字)。
    /// </summary>
    internal sealed class FakeHost
    {
        public List<string> Output { get; } = [];
        public List<string> Events { get; } = [];

        /// <summary>変換ボックスの表示 (本体がフロントに渡したもの)。</summary>
        public CompositionView? View { get; private set; }
        public bool PhysicalShift { get; set; }
        public bool CanDeleteBackward { get; set; } = true;

        /// <summary>入力欄で選んでいる文字と、OS が求めたその読み (再変換)。確定した文字で置き換わる。</summary>
        public ReconversionSelection? Selection { get; set; }

        /// <summary>入力欄のキャレットの直前にある (と見なす) 確定済みの文字列。null なら入力欄の文字。</summary>
        public string? PrecedingText { get; set; }

        /// <summary>入力欄のキャレットの後ろにある (と見なす) 文字列。</summary>
        public string? FollowingText { get; set; }

        /// <summary>フロントが渡すキャレットの前の文字。</summary>
        public string Before => PrecedingText ?? Document;

        /// <summary>入力欄の中身 (確定した文字列と、確定し直すときの削除を反映したもの)。打つ前に入れた文字列は、キャレットの前の文になる。</summary>
        public string Document { get; set; } = "";

        public string? ClipboardText { get; set; }
        public (string Title, string Artist)? NowPlaying { get; set; }

        /// <summary>本体が返した結果を入力欄に当てる。キーをアプリに通したなら、そのキーの文字も入れる。</summary>
        public void Apply(SessionResult result, int vk, bool shift, bool control = false, bool captured = true)
        {
            View = result.View;
            foreach (var edit in result.Commits)
            {
                if (edit.DeleteBefore > 0)
                {
                    Events.Add($"bs:{edit.DeleteBefore}");
                    Document = Document[..Math.Max(0, Document.Length - edit.DeleteBefore)];
                }
                if (Selection is { } selection)
                {
                    Events.Add($"replace:{selection.Text}:{edit.Text}");
                    Selection = null;
                    Document = edit.Text;
                }
                else if (edit.Text.Length > 0)
                {
                    Output.Add(edit.Text);
                    Events.Add($"text:{edit.Text}");
                    Document += edit.Text;
                }
                for (var i = 0; i < edit.CaretBack; i++) Events.Add("down:25");
            }
            if (result.Consumed || vk == 0) return;
            Events.Add($"{(captured ? "down" : "passed")}:{vk:X2}");
            // Ctrl と一緒のキーは、アプリの操作 (コピーなど) で文字を入れない
            if (control) return;
            if (vk == VirtualKeys.Back) Document = Document[..Math.Max(0, Document.Length - 1)];
            else if (vk == VirtualKeys.Return) Document += "\n";
            else if (vk == VirtualKeys.Space) Document += " ";
            else if (CharFromKey(vk, shift) is { } c && !char.IsControl(c)) Document += c;
        }

        public char? CharFromKey(int vk, bool shift)
        {
            if (VirtualKeys.IsLetter(vk)) return shift || PhysicalShift ? (char)vk : char.ToLowerInvariant((char)vk);
            // テンキー (NumLock が ON のときの数字・記号)
            if (vk is >= 0x60 and <= 0x6F && "0123456789*+\0-./"[vk - 0x60] is var pad and not '\0') return pad;
            var shifted = shift || PhysicalShift;
            // JIS の ろ のキー (Shift なしは \。\ は ¥ のキーに割り当てた)
            if (vk == 0xE2 && !shifted) return '\\';
            foreach (var (c, key) in JisKeys)
            {
                if (key.Vk == vk && key.Shift == shifted) return c;
            }
            return null;
        }

        /// <summary>JIS 配列の数字・記号のキー (文字 → 仮想キー, Shift)。</summary>
        public static readonly Dictionary<char, (int Vk, bool Shift)> JisKeys = new()
        {
            ['0'] = (0x30, false), ['1'] = (0x31, false), ['2'] = (0x32, false), ['3'] = (0x33, false), ['4'] = (0x34, false),
            ['5'] = (0x35, false), ['6'] = (0x36, false), ['7'] = (0x37, false), ['8'] = (0x38, false), ['9'] = (0x39, false),
            ['!'] = (0x31, true), ['"'] = (0x32, true), ['#'] = (0x33, true), ['$'] = (0x34, true), ['%'] = (0x35, true),
            ['&'] = (0x36, true), ['\''] = (0x37, true), ['('] = (0x38, true), [')'] = (0x39, true),
            ['-'] = (0xBD, false), ['='] = (0xBD, true), ['^'] = (0xDE, false), ['~'] = (0xDE, true), ['\\'] = (0xDC, false), ['|'] = (0xDC, true),
            ['@'] = (0xC0, false), ['`'] = (0xC0, true), ['['] = (0xDB, false), ['{'] = (0xDB, true),
            [';'] = (0xBB, false), ['+'] = (0xBB, true), [':'] = (0xBA, false), ['*'] = (0xBA, true), [']'] = (0xDD, false), ['}'] = (0xDD, true),
            [','] = (0xBC, false), ['<'] = (0xBC, true), ['.'] = (0xBE, false), ['>'] = (0xBE, true), ['/'] = (0xBF, false), ['?'] = (0xBF, true),
            ['_'] = (0xE2, true),
        };

    }
    /// <summary>
    /// Meltype キーボード (<c>KeyboardFront</c>) と同じに <see cref="ImeHost"/> を呼ぶフロント。本体が受け取るキー (state.capture。入力中はすべて) だけを送り、
    /// 受け取らないキーはアプリ (<see cref="FakeHost"/>) に入れて caret で知らせる。表示はフロントに渡した形 (result.view) を見る。
    /// </summary>
    /// <summary>打って Enter で確定した文字を比べる。外れたケースは 1 つ目で止めずにまとめて出す。</summary>
    internal static void AssertCommitted(params (string Typed, string Committed)[] cases)
    {
        var failures = new List<string>();
        foreach (var (typed, committed) in cases)
        {
            var k = new Keyboard();
            k.Type(typed + "\n");
            if (k.Host.Document != committed) failures.Add($"{typed} → {k.Host.Document} (期待: {committed})");
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }
    internal sealed class Keyboard : IImeEnvironment
    {
        private readonly Microsoft.Extensions.Time.Testing.FakeTimeProvider _time = new();
        private bool _ctrlHeld;
        private readonly ImeHost _ime;
        private ImeState _state = new() { Capture = new ImeCapture() };
        private bool _composing;
        private bool _stale = true;
        // 押しているキー (自動の繰り返しを見分ける) と、離したことも本体に送るキー (ImeKey.ReleaseFollows を付けて押したもの)
        private readonly HashSet<int> _held = [];
        private readonly HashSet<int> _releaseFollows = [];
        public FakeHost Host { get; } = new();

        /// <summary>入力欄のアプリの設定。下の設定のプロパティはこれを読み書きする。</summary>
        public Meltype.Config.Settings Settings { get; }

        /// <summary>ユーザーが判定を直した記録 (設定アプリの「直した誤判定を報告」)。</summary>
        public CorrectionLog Corrections { get; } = new();

        private static readonly Detection.ScoreEngine DirectEngine = TestSupport.CreateEngine();
        private static readonly CandidateDictionary Candidates = CandidateDictionary.Load(null);
        private static readonly ContextRules Rules = ContextRules.Load(null);
        private static readonly MisspellingDictionary Misspellings = MisspellingDictionary.Load(null);
        private static readonly Lazy<JapaneseLexicon> SharedLexicon = new(() => JapaneseLexicon.Load(Detector.Romaji));
        private static JapaneseLexicon Lexicon => SharedLexicon.Value;

        /// <summary>自動判定を使わない (設定 AutoDetection が OFF)。</summary>
        public bool Manual { get => !Settings.AutoDetection; set => Settings.AutoDetection = !value; }

        private bool _shiftHeld;

        /// <summary>かな入力 (JIS) か。</summary>
        public bool Kana { get => Settings.InputStyle == Meltype.Config.InputStyle.Kana; set => Settings.InputStyle = value ? Meltype.Config.InputStyle.Kana : Meltype.Config.InputStyle.Romaji; }
        public KanaLayout KanaLayout { get => Settings.KanaLayout; set => Settings.KanaLayout = value; }
        public RomajiLayout RomajiLayout { get => Settings.RomajiLayout; set => Settings.RomajiLayout = value; }
        public bool ZSymbols { get => Settings.ZSymbols; set => Settings.ZSymbols = value; }
        public bool NumberKeysSelectCandidates { get => Settings.NumberKeysSelectCandidates; set => Settings.NumberKeysSelectCandidates = value; }
        public bool SpaceAroundEnglish { get => Settings.SpaceAroundEnglish; set => Settings.SpaceAroundEnglish = value; }
        public Meltype.Config.SpaceWidth SpaceWidth { get => Settings.SpaceWidth; set => Settings.SpaceWidth = value; }
        public bool AlphanumericKeyStartsAsTyped { get => Settings.AlphanumericKeyStartsAsTyped; set => Settings.AlphanumericKeyStartsAsTyped = value; }
        /// <summary>設定「記号の形」。<c>new Keyboard { Symbols = { ["()"] = "（）" } }</c> のように足す。</summary>
        public Dictionary<string, string> Symbols => Settings.Symbols;
        public bool EscStepsBack { get => Settings.EscStepsBack; set => Settings.EscStepsBack = value; }
        public bool EscRevertsSelectedClause { get => Settings.EscRevertsSelectedClause; set => Settings.EscRevertsSelectedClause = value; }
        public bool FunctionKeysAffectSelectedClause { get => Settings.FunctionKeysAffectSelectedClause; set => Settings.FunctionKeysAffectSelectedClause = value; }
        public Meltype.Config.ControlKeyLayout ControlKeys { get => Settings.ControlKeys; set => Settings.ControlKeys = value; }
        public bool PartialCommit { get => Settings.PartialCommit; set => Settings.PartialCommit = value; }
        public bool ConversionStartsAtLastClause { get => Settings.ConversionStartsAtLastClause; set => Settings.ConversionStartsAtLastClause = value; }
        public bool CursorIntoBrackets { get => Settings.CursorIntoBrackets; set => Settings.CursorIntoBrackets = value; }
        public string ControlKeyBindings { get => Settings.ControlKeyBindings; set => Settings.ControlKeyBindings = value; }
        public bool CalculatorCandidates { get => Settings.CalculatorCandidates; set => Settings.CalculatorCandidates = value; }
        public bool ContextualLearning { get => Settings.ContextualLearning; set => Settings.ContextualLearning = value; }
        public string GitHubRepository { get => Settings.GitHubRepository; set => Settings.GitHubRepository = value; }
        public GitHubIssueTitles? GitHubTitles { get; set; }
        public bool ClipboardCandidates { get => Settings.ClipboardCandidates; set => Settings.ClipboardCandidates = value; }
        public bool NowPlayingCandidates { get => Settings.NowPlayingCandidates; set => Settings.NowPlayingCandidates = value; }
        public bool ContinueAfterConversion { get => Settings.ContinueAfterConversion; set => Settings.ContinueAfterConversion = value; }
        public bool Learning { get => Settings.LearningEnabled; set => Settings.LearningEnabled = value; }

        /// <summary>覚えないように求める入力欄で打っているか (覚えたものは読む)。</summary>
        public bool Private { get; set; }
        public bool SeparateKeyRoles { get => Settings.SeparateKeyRoles; set => Settings.SeparateKeyRoles = value; }
        public bool NonConvertCyclesKana { get => Settings.NonConvertCyclesKana; set => Settings.NonConvertCyclesKana = value; }
        public bool EnglishFirstInput { get => Settings.EnglishFirstInput; set => Settings.EnglishFirstInput = value; }
        public bool ConsonantAbbreviations { get => Settings.ConsonantAbbreviations; set => Settings.ConsonantAbbreviations = value; }
        public bool KeigoMode { get => Settings.KeigoMode; set => Settings.KeigoMode = value; }

        /// <summary>句読点の組み合わせ (設定)。</summary>
        public Meltype.Config.PunctuationStyle Punctuation { get => Settings.Punctuation; set => Settings.Punctuation = value; }

        /// <summary>かな入力で、仮想キーを順に打つ (shift: その打鍵で Shift を押す)。</summary>
        public void TypeKeys(params (int Vk, bool Shift)[] keys)
        {
            foreach (var (vk, shift) in keys)
            {
                if (shift) Key(VirtualKeys.LShift);
                Press(vk);
                if (shift) Key(VirtualKeys.LShift, up: true);
            }
        }

        /// <summary>かな入力で、英字キー (と , . / - の記号キー) を打つ。大文字は Shift を押して打つ。</summary>
        public void TypeKanaKeys(string keys) =>
            TypeKeys(keys.Select(c => (c switch { ',' => 0xBC, '.' => 0xBE, '/' => 0xBF, '-' => 0xBD, '@' => 0xC0, '[' => 0xDB, _ => (int)char.ToUpperInvariant(c) }, char.IsAsciiLetterUpper(c))).ToArray());

        /// <summary>英数 (直接入力) 状態か。変えると、入力メニューで選んだときと同じく変換中の文字を確定する。</summary>
        public bool Direct
        {
            get => !_state.ImeOpen;
            set => Send(value ? new ImeEvent.AlphanumericModeSelected() : new ImeEvent.JapaneseModeSelected());
        }

        /// <summary>先頭か空白の直後の / $ @ で始まる語をそのまま入力するか (設定の SigilWordsDirect)。</summary>
        public bool SigilWords { get => Settings.SigilWordsDirect; set => Settings.SigilWordsDirect = value; }

        /// <summary>先頭か空白の直後の / $ @ で始まる名前を打っている途中か。</summary>
        public bool InSigilWord => SigilWord.InNameAfter(Host.Before, false, Settings.EnglishMentions);

        /// <summary>コードエディター (VS Code) で打っているか。</summary>
        public bool Code { get; set; }

        public long Now => _time.GetTimestamp() / (_time.TimestampFrequency / 1000);

        public FakeConverter Converter { get; } = new();

        public Keyboard(bool live = false, bool direct = false, ConversionHistory? history = null, IKanjiConverter? converter = null,
            Func<string, IReadOnlyList<string>>? moreCandidates = null, UserDictionary? userDictionary = null, LanguageMemory? languages = null,
            TranslationDictionary? translations = null, ChoiceCounts? translationHistory = null, ChoiceCounts? utilityFormats = null, Predictor? predictor = null,
            Func<DateTime>? now = null, Meltype.Config.TypedKeysStyle typedKeys = Meltype.Config.TypedKeysStyle.Off, bool tabConversion = false, bool englishNamePredictions = false,
            CompositionDetector? detector = null, bool directAutoDetect = false)
        {
            detector ??= Detector;
            Settings = new Meltype.Config.Settings
            {
                Mode = Meltype.Config.InputMode.Keyboard,
                DirectModeAutoDetect = directAutoDetect,
                LiveConversion = live,
                TypedKeys = typedKeys,
                TabConversion = tabConversion,
                PredictiveCandidates = predictor is not null,
                EnglishNamePredictions = englishNamePredictions,
                NowPlayingCandidates = false,
            };
            var services = new CompositionServices
            {
                Candidates = Candidates,
                ContextRules = Rules,
                History = history ?? new ConversionHistory(null),
                UserDictionary = userDictionary,
                Misspellings = Misspellings,
                Languages = languages,
                Translations = translations,
                TranslationHistory = translationHistory,
                UtilityFormats = utilityFormats,
                Lexicon = Lexicon,
                GitHubTitles = () => GitHubTitles,
                Predictor = predictor,
                Now = now ?? (() => DateTime.Now),
            };
            MeltypeRuntime.Connect(detector, services);
            _ime = new ImeHost(this, new SessionParts(detector,
                new ConversionService(converter ?? Converter, moreCandidates is null ? null : (reading, _) => moreCandidates(reading)), services)
            {
                ClassifyDirect = (letters, final, settings) => MeltypeRuntime.ClassifyDirect(DirectEngine, letters, final, settings),
                ReadingOf = text => Host.Selection is { } selection && selection.Text == text ? selection.Reading : null,
                NowPlaying = () => Host.NowPlaying,
                Time = _time,
                Corrected = Corrections.Add,
            }, () => Settings);
            if (direct) Direct = true;
        }

        InputMode? IImeEnvironment.InputMethod => InputMode.Keyboard;

        public SnippetStore Snippets { get; } = new(null);

        string? IImeEnvironment.ClipboardText => Host.ClipboardText;

        public string? OtherTipVersion { get; set; }

        /// <summary>今の「ばーじょん」の候補。</summary>
        public string VersionCandidate => Conversion.Utility.VersionConversion.Candidate(Settings, OtherTipVersion);

        /// <summary>出来事を送り、応答を入力欄に当てる。vk は、本体が使わなかったらアプリに入れるキー (0 ならなし)。</summary>
        private SessionResult Send(ImeEvent e, int vk = 0, bool shift = false)
        {
            var output = _ime.Handle(e with
            {
                Instance = "keyboard",
                Field = new ImeField
                {
                    Before = Host.Before,
                    After = Host.FollowingText,
                    Selection = Host.Selection?.Text,
                    Composing = _composing,
                    App = Code ? "Code.exe" : null,
                    Traits = Private ? [ImeTrait.Private] : [],
                    CanRemove = Host.CanDeleteBackward,
                },
            });
            _state = output.State;
            _stale = false;
            if (output.State.HandlesInput) _composing = output.Result.View is not null;
            Host.Apply(output.Result, vk, shift, _ctrlHeld);
            return output.Result;
        }

        /// <summary>本体が受け取るキーか (KeyboardFront.Captures)。入力中はすべて。</summary>
        private bool Captures(int vk, bool shift)
        {
            if (_composing) return true;
            if (VirtualKeys.IsModifier(vk) || !_state.HandlesInput) return false;
            var mods = (shift ? 1 : 0) | (_ctrlHeld ? 2 : 0);
            if (_state.Capture.Shortcuts.Any(key => ToggleShortcut.NormalizeKey(key.Vk) == ToggleShortcut.NormalizeKey(vk) && key.Modifiers == mods)) return true;
            return !_ctrlHeld && vk is not (>= 0x60 and <= 0x6F) && (_state.Capture.KanaKeys.Contains(vk) ||
                Host.CharFromKey(vk, shift) is { } c && c is > ' ' and <= '~' && _state.Capture.PrintableAscii && !_state.Capture.PrintableAsciiExcept.Contains(c));
        }

        /// <summary>キーを押す・離す。本体が受け取った (アプリに通さなかった) なら true。</summary>
        public bool Key(int vk, bool up = false)
        {
            _time.Advance(TimeSpan.FromMilliseconds(30));
            // 打つ前に入力欄にフォーカスが入る
            if (_stale) Send(new ImeEvent.CaretMoved(new ImeCaret { Moved = true, PassedKey = 0, FocusEntered = true }));
            var shift = _shiftHeld || Host.PhysicalShift;
            if (up)
            {
                HoldModifier(vk, false);
                _held.Remove(vk);
                if (_releaseFollows.Remove(vk)) Send(new ImeEvent.KeyReleased(new ImeKeyRelease(vk)));
                return false;
            }
            var repeat = !_held.Add(vk);
            if (!Captures(vk, shift))
            {
                // キーボードフックはアプリが文字を入れる前に、通したキーと印字文字を知らせる。
                if (!VirtualKeys.IsModifier(vk))
                {
                    var passedChar = !_ctrlHeld && Host.CharFromKey(vk, shift) is >= '!' and <= '~' and var printable ? (int)printable : 0;
                    Send(new ImeEvent.CaretMoved(new ImeCaret { Moved = true, PassedKey = vk, Ctrl = _ctrlHeld, PassedChar = passedChar }));
                }
                Host.Apply(new SessionResult(false, [], null), vk, shift, _ctrlHeld, captured: false);
                HoldModifier(vk, true);
                return false;
            }
            var releaseFollows = _state.Capture.KeyReleases && !VirtualKeys.IsModifier(vk);
            if (releaseFollows) _releaseFollows.Add(vk);
            var ch = !_ctrlHeld && Host.CharFromKey(vk, shift) is { } c && !char.IsControl(c) ? c : 0;
            var consumed = Send(new ImeEvent.KeyPressed(new ImeKey { Vk = vk, Ch = ch, Shift = shift, Ctrl = _ctrlHeld, Repeat = repeat, ReleaseFollows = releaseFollows }),
                vk: vk, shift: shift).Consumed;
            if (!consumed) HoldModifier(vk, true);
            return consumed;
        }

        /// <summary>
        /// 押している修飾キー。KeyboardFront は OS のキーの状態 (GetAsyncKeyState) で見るので、アプリに届いた押下だけが押していることになる。
        /// フックが止めた (本体が使った) 押下は OS に届かず、続くキーには Shift・Ctrl が付かない。押下そのものは、まだ押していない状態で送る。
        /// </summary>
        private void HoldModifier(int vk, bool down)
        {
            if (vk is VirtualKeys.LControl or VirtualKeys.RControl) _ctrlHeld = down;
            if (vk is VirtualKeys.LShift or VirtualKeys.RShift) _shiftHeld = down;
        }

        /// <summary>候補の一覧 (フロントに渡した一覧) の index 番目をクリックする。</summary>
        public void SelectCandidate(int index) => Send(new ImeEvent.CandidateClicked(index));

        /// <summary>入力欄をクリックした (キャレットが動いたかもしれない)。</summary>
        public void Click() => Send(new ImeEvent.CaretMoved(new ImeCaret { Moved = true, PassedKey = 0 }));

        /// <summary>変換ボックスに入力中か (本体がキーを受け取るか)。</summary>
        public bool Captured => _composing;

        /// <summary>変換ボックスを出していないときに、英字のキーを本体が受け取るか (英数状態で、打ち始めた語を判定している間)。</summary>
        public bool CapturesLetters => _state.Capture.PrintableAscii && !_state.Capture.PrintableAsciiExcept.Contains('a');

        /// <summary>次の打鍵まで時間を空ける (ミリ秒)。</summary>
        public void Wait(int ms) => _time.Advance(TimeSpan.FromMilliseconds(ms));

        public void Press(int vk)
        {
            Key(vk);
            Key(vk, up: true);
        }

        public void Type(string text)
        {
            foreach (var c in text)
            {
                if (char.IsAsciiLetterUpper(c))
                {
                    Key(VirtualKeys.LShift);
                    Press(c);
                    Key(VirtualKeys.LShift, up: true);
                }
                else if (c == ' ') Press(VirtualKeys.Space);
                else if (c == '\n') Press(VirtualKeys.Return);
                else if (c == '\b') Press(VirtualKeys.Back);
                else if (FakeHost.JisKeys.TryGetValue(c, out var key) && key.Shift)
                {
                    Key(VirtualKeys.LShift);
                    Press(key.Vk);
                    Key(VirtualKeys.LShift, up: true);
                }
                else if (FakeHost.JisKeys.TryGetValue(c, out key)) Press(key.Vk);
                else Press(char.ToUpperInvariant(c));
            }
        }

        public string? Showing => Host.View?.Text;
    }
    /// <summary>決めた文節に区切る変換エンジン。</summary>
    internal sealed class SplitConverter(Dictionary<string, ConversionClause[]> clauses) : TestConverter
    {
        private readonly FakeConverter _inner = new();
        public override string? Convert(string hiragana, string? before) => _inner.Convert(hiragana, before);
        public override IReadOnlyList<ConversionClause>? ConvertClauses(string hiragana, string? before) =>
            clauses.TryGetValue(hiragana, out var result) ? result : _inner.ConvertClauses(hiragana, before);
    }
    internal static void ShiftArrow(Keyboard k, int vk)
    {
        k.Host.PhysicalShift = true;
        k.Key(VirtualKeys.LShift);
        k.Press(vk);
        k.Key(VirtualKeys.LShift, up: true);
        k.Host.PhysicalShift = false;
    }
    /// <summary>文脈の手がかり辞書を、変換エンジンがかなのまま返した文節に使う (残りの前の部分は先頭部分の読みのまま)。</summary>
    internal static string? ChooseKana(ContextRules rules, string reading, string surrounding) =>
        rules.Choose(reading, surrounding, reading, head => head);
    /// <summary>
    /// 読みの記号を別の文字にして返す変換エンジン (？ → ? や 「 → ［ を覚えた Mozc、？ を ? にする Zenzai の代わり)。
    /// split なら記号を 1 つずつの文節に区切り、そうでなければ読み全体を 1 つの文節で返す。
    /// </summary>
    internal sealed class SymbolChangingConverter(bool split) : TestConverter
    {
        public override string? Convert(string hiragana, string? before) => Map(hiragana);

        public override IReadOnlyList<ConversionClause>? ConvertClauses(string hiragana, string? before) =>
            split ? System.Text.RegularExpressions.Regex.Matches(hiragana, @"[\p{L}\p{N}]+|.").Select(m => new ConversionClause(m.Value, Map(m.Value))).ToList() : [new(hiragana, Map(hiragana))];

        private static string Map(string reading) => reading
            .Replace("れいぶん", "例文").Replace("にほんご", "日本語").Replace("おもしろいね", "面白いね").Replace("きょうは", "今日は").Replace("わたしは", "私は")
            .Replace('？', '?').Replace('！', '!').Replace('(', '（').Replace('「', '［').Replace('」', '】').Replace('、', '・');
    }
    /// <summary>覚えさせた文節を記録する変換エンジン (Mozc の代わり)。</summary>
    internal sealed class LearningConverter : TestConverter
    {
        private readonly FakeConverter _inner = new();
        public override string? Convert(string hiragana, string? before) => _inner.Convert(hiragana, before);
        public override IReadOnlyList<ConversionClause>? ConvertClauses(string hiragana, string? before) => _inner.ConvertClauses(hiragana, before);

    }
    /// <summary>今日は を 今日|は に区切る変換エンジン (変換したあとに続けて打つテスト用)。</summary>
    internal sealed class KyouhaConverter : TestConverter
    {
        private readonly FakeConverter _inner = new();
        public override string? Convert(string hiragana, string? before) => _inner.Convert(hiragana, before);
        public override IReadOnlyList<ConversionClause>? ConvertClauses(string hiragana, string? before) => hiragana switch
        {
            "きょう" => [new("きょう", "今日")],
            "きょうは" => [new("きょう", "今日"), new("は", "は")],
            _ => _inner.ConvertClauses(hiragana, before),
        };
    }
}
