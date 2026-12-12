// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Composition;
using Meltype.Config;
using Meltype.Detection;
using Meltype.Dictionary;
using Meltype.Conversion;
using Meltype.Conversion.Engines;
using Meltype.Ime;
using Meltype.Input;
using Meltype.Learning;

namespace Meltype.Tests;

public static class LanguageLearningTests
{
    [Fact]
    public static void CommonJapanese_NeedsTwoTimesToBecomeEnglish()
    {
        // 一度 kyouha を英字で確定しただけで、ずっと kyouha朝から… になっていた。
        var lexicon = JapaneseLexicon.Load(Detection.CompositionDetector.CreateDefault().Romaji);
        Assert.True(lexicon.IsCommonJapanese("kyouha") && lexicon.IsCommonJapanese("sushi"), "よく使う日本語の読み");
        Assert.True(!lexicon.IsCommonJapanese("api") && !lexicon.IsCommonJapanese("github") && !lexicon.IsCommonJapanese("tao"), "日本語の語にならない");
        var memory = new LanguageMemory(null) { IsCommonJapanese = lexicon.IsCommonJapanese };
        memory.Remember("kyouha", english: true);
        Assert.True(memory.Get("kyouha") is null, "1 回では英語にしない");
        memory.Remember("kyouha", english: true);
        Assert.Equal(true, memory.Get("kyouha") ?? false, "2 回で英語");
        memory.Remember("api", english: true);
        Assert.Equal(true, memory.Get("api") ?? false, "ふつうの語は 1 回で英語");
    }

    [Fact]
    public static void F10_TeachesEnglish_ThenUsedInContext()
    {
        var memory = new LanguageMemory(null);
        var k = new TypingHarness.Keyboard(languages: memory);
        k.Type("tao");
        Assert.Equal("たお", k.Showing, "最初は日本語");
        k.Press(VirtualKeys.F10);
        k.Type("\n");
        Assert.Equal("tao", k.Host.Document);
        Assert.Equal(true, memory.Get("tao"), "F10 で英字にして確定したので覚える");

        var next = new TypingHarness.Keyboard(languages: memory);
        next.Type("taonoerror\n");
        Assert.Equal("taoのerror", next.Host.Document, "次からは文の中でも英字");
    }



    [Fact]
    public static void Issue1015_LearnedEnglishWord_ConvertKeyOffersKanji()
    {
        var memory = new LanguageMemory(null);
        // きょう はよく使う日本語の語なので、2 回直して覚える
        memory.Remember("kyou", english: true, explicitChoice: true);
        memory.Remember("kyou", english: true, explicitChoice: true);
        var k = new TypingHarness.Keyboard(languages: memory);
        k.Type("kyou");
        Assert.Equal("kyou", k.Showing, "入力中は覚えた英字");
        k.Press(VirtualKeys.Convert);
        var candidates = k.Host.View!.Candidates;
        Assert.Equal("今日", candidates[0], $"変換キーの第一候補は変換エンジンの漢字: {string.Join(" ", candidates)}");
    }

    [Fact]
    public static void ShortLearnedWord_DoesNotSplitJapanese()
    {
        // 一度 go を英字で確定したら、日本語 (nihongo) が にほんgo になっていた。
        var memory = new LanguageMemory(null);
        memory.Remember("go", english: true, explicitChoice: true);
        var k = new TypingHarness.Keyboard(languages: memory);
        k.Type("nihongo\n");
        Assert.Equal("にほんご", k.Host.Document, "日本語のすぐ後ろでは、覚えた短い英単語を使わない");
        k = new TypingHarness.Keyboard(languages: memory);
        k.Type("go\n");
        Assert.Equal("go", k.Host.Document, "単独なら覚えたとおり英字");
    }

    [Fact]
    public static void LearnedEnglishWord_ConvertShowsEngineCandidates()
    {
        // #1137: go を英字で確定したあと、go + 変換キーの候補が ご ゴ ｺﾞ go Go GO だけで、語 碁 後 が出ない。
        var memory = new LanguageMemory(null);
        // go は英単語として見えるので、F10 は大文字・小文字を変える。英字にして確定した学習を直接入れる
        memory.Remember("go", english: true, explicitChoice: true);
        var k = new TypingHarness.Keyboard(languages: memory, moreCandidates: reading => reading == "ご" ? ["語", "碁", "後"] : []);
        k.Type("go");
        Assert.Equal("go", k.Showing, "覚えたとおり英字");
        k.Press(VirtualKeys.Convert);
        var candidates = k.Host.View!.Candidates.ToList();
        Assert.True(candidates.Contains("碁") && candidates.Contains("後"), string.Join(",", candidates));
        Assert.True(candidates.IndexOf("碁") < candidates.IndexOf("ゴ"), "変換エンジンの候補はかなより前: " + string.Join(",", candidates));
        Assert.True(candidates.IndexOf("ゴ") < candidates.IndexOf("go"), "英字の候補は日本語の候補の後ろのまま: " + string.Join(",", candidates));
    }




    [Fact]
    public static void SymbolCandidates_ShowHalfOrFullWidth()
    {
        // 変換の候補で、記号が半角か全角か分からなかった (@ と ＠)。両方あるときは右に「半角」「全角」と出す。
        var k = new TypingHarness.Keyboard { SigilWords = false };
        k.Type("@ ");
        var view = k.Host.View!;
        Assert.True(view.Converting, "変換中");
        var notes = view.Notes ?? [];
        Assert.Equal(CandidateNote.HalfWidth, notes.ElementAtOrDefault(view.Candidates.ToList().IndexOf("@")), string.Join(" ", view.Candidates));
        Assert.Equal(CandidateNote.FullWidth, notes.ElementAtOrDefault(view.Candidates.ToList().IndexOf("＠")), string.Join(" ", view.Candidates));
    }

    [Fact]
    public static void Brand_TeamsFromChiimusu()
    {
        // ちーむす でも Teams を出す (issue #47。ちーむず だけだった)
        var candidates = CandidateDictionary.Load(null);
        Assert.True(candidates.Lookup("ちーむす").Contains("Teams"), string.Join(" ", candidates.Lookup("ちーむす")));
        Assert.True(candidates.Lookup("ちーむず").Contains("Teams"), "ちーむず も今までどおり");
    }

    [Fact]
    public static void TesterNames_AreCandidates()
    {
        // 協力してくださった方々の名前を変換しやすくする (issue #156)
        var candidates = CandidateDictionary.Load(null);
        foreach (var (reading, name) in new[] { ("くらいど", "くらいど！"), ("ことね", "琴音"), ("ことねりんく", "琴音Link"), ("れい", "Ray") })
            Assert.True(candidates.Lookup(reading).Contains(name), reading + ": " + string.Join(" ", candidates.Lookup(reading)));
    }

    [Fact]
    public static void Issue1512_LearnedNoteDoesNotSplitJapaneseWord()
    {
        var memory = new LanguageMemory(null);
        // 環境によって未学習の note 自体が英語と判定されるため、学習時は日本語に見える状態から F10 で直す。
        var teach = new TypingHarness.Keyboard(languages: memory) { Manual = true };
        teach.Type("note");
        teach.Press(VirtualKeys.F10);
        teach.Press(VirtualKeys.Return);
        Assert.Equal("note", teach.Host.Document, "F10 で英字にして確定する");
        Assert.True(memory.Get("note") == true, "英語の学習が有効");
        foreach (var live in new[] { false, true })
        {
            foreach (var (typed, expected) in new[]
            {
                ("konotennmo", "このてんも"), ("konotenmo", "このてんも"),
                ("sonotennmo", "そのてんも"), ("konotennki", "このてんき"),
                ("donotenpo", "どのてんぽ"), ("anotensai", "あのてんさい"),
                ("sonotesuto", "そのてすと"), ("konotesuto", "このてすと"),
            })
            {
                var keyboard = new TypingHarness.Keyboard(live: live, languages: memory);
                keyboard.Type(typed + "\n");
                Assert.Equal(expected, keyboard.Host.Document, typed + " は日本語のまま");
            }
        }
        var english = new TypingHarness.Keyboard(languages: memory);
        english.Type("note\n");
        Assert.Equal("note", english.Host.Document, "単独の note は学習どおり英語");
        var mixed = new TypingHarness.Keyboard(languages: memory);
        mixed.Type("notewomiru\n");
        Assert.True(mixed.Host.Document.StartsWith("noteを", StringComparison.Ordinal), "助詞を伴う note も英語: " + mixed.Host.Document);
        var settings = new Settings { LiveConversion = true, UseZenzai = false };
        var session = new TestSession(() => settings, services: new CompositionServices { Languages = memory });
        foreach (var c in "konotennmo") session.HandleKey(char.ToUpperInvariant(c), c, false, false, false, false);
        var enter = session.HandleKey(VirtualKeys.Return, null, false, false, false, false);
        Assert.Equal("このてんも", enter.Commits.Single().Text, "IME の入力セッションでも日本語のまま");
    }

    [Fact]
    public static void Issue959_VersionCandidate_CanBeSelectedAndCommitted()
    {
        foreach (var live in new[] { false, true })
        {
            foreach (var typed in new[] { "ba-jon", "ba-jonn", "ba-zyonn" })
            {
                var k = new TypingHarness.Keyboard(live: live,
                    moreCandidates: reading => reading == "ばーじょん" ? ["バージョン", "Mozc-test"] : []);
                var expected = k.VersionCandidate;
                k.Type(typed + " ");
                var view = k.Host.View!;
                Assert.True(view.Converting, typed + ": 変換中");
                Assert.True(view.Candidates.Contains(expected), typed + ": " + string.Join(" ", view.Candidates));
                Assert.Equal(1, view.Candidates.Count(c => c == expected), "版の候補を重複させない");
                Assert.True(view.Candidates.Contains("バージョン"), "普通のカタカナの候補も残す");
                Assert.True(view.Candidates.Contains("Mozc-test"), "変換エンジンの版の候補も残す");
                k.SelectCandidate(view.Candidates.ToList().IndexOf(expected));
                k.Press(VirtualKeys.Return);
                Assert.Equal(expected, k.Host.Document, typed);
            }
        }
    }

    [Fact]
    public static void Issue959_VersionCandidate_LiveConversionCommitsKatakana()
    {
        // ライブ変換では、カタカナの「バージョン」を版の候補より前に出し、そのまま確定しても版にしない (Meltype の版を打ちたいことはまれ)
        foreach (var typed in new[] { "ba-jon", "ba-jonn", "ba-zyonn" })
        {
            var k = new TypingHarness.Keyboard(live: true,
                moreCandidates: reading => reading == "ばーじょん" ? ["バージョン", "Mozc-test"] : []);
            var version = k.VersionCandidate;
            k.Type(typed + " ");
            var candidates = k.Host.View!.Candidates.ToList();
            Assert.True(candidates.IndexOf("バージョン") is >= 0 and var katakana && katakana < candidates.IndexOf(version), typed + ": " + string.Join(" ", candidates));
            k.Press(VirtualKeys.Return);
            Assert.True(k.Host.Document != version, typed + ": " + k.Host.Document);
        }
    }

    [Fact]
    public static void Issue959_VersionCandidate_DoesNotChangeOtherInput()
    {
        foreach (var typed in new[] { "version", "ba-jonappu", "ba-" })
        {
            var k = new TypingHarness.Keyboard();
            var expected = k.VersionCandidate;
            k.Type(typed + " ");
            Assert.True(k.Host.View?.Candidates.Contains(expected) != true, typed + ": ほかの読みには版を出さない");
        }
        var english = new TypingHarness.Keyboard();
        english.Type("version\n");
        Assert.Equal("version", english.Host.Document);
    }

    /// <summary>Mozc のように「ばーじょん」を「バージョン」にする変換エンジン (版番号は学習しない)。</summary>
    private sealed class VersionConverter : TestConverter
    {
        public override string? Convert(string reading, string? before) => reading switch
        {
            "ばーじょん" => "バージョン",
            "むかしの" => "昔の",
            "むかしのばーじょん" => "昔のバージョン",
            _ => null,
        };
        public override IReadOnlyList<ConversionClause>? ConvertClauses(string reading, string? before) => reading switch
        {
            "むかしのばーじょん" => [new("むかしの", "昔の"), new("ばーじょん", "バージョン")],
            "ばーじょん" => [new(reading, "バージョン")],
            _ => null,
        };
    }

    [Fact]
    public static void Issue1488_OldVersionInHistoryDoesNotOverrideNormalConversion()
    {
        // 前の版で Meltype や Mozc の版を選んだ履歴が残っていても (conversions.json)、通常の「バージョン」にする
        using var directory = new TempDirectory();
        foreach (var old in new[] { "Meltype-1.4.1-pre.2", "Mozc-3.34.6239.102+24.11.oss" })
        {
            var path = directory.Write("conversions.json", $"{{\"ばーじょん\":{{\"Text\":\"{old}\",\"Used\":\"2026-11-01T00:00:00Z\"}}}}");
            var history = new ConversionHistory(path);
            File.Delete(path);
            foreach (var live in new[] { false, true })
            {
                var keyboard = new TypingHarness.Keyboard(live: live, history: history, converter: new VersionConverter());
                keyboard.Type("mukasinoba-jonn ");
                Assert.Equal("昔のバージョン", keyboard.Host.View!.Text, old);
                keyboard.Press(VirtualKeys.Return);
                Assert.Equal("昔のバージョン", keyboard.Host.Document, old);
            }
            var standalone = new TypingHarness.Keyboard(history: history, converter: new VersionConverter());
            standalone.Type("ba-jonn ");
            Assert.Equal("バージョン", standalone.Host.View!.Text, old);
            Assert.True(standalone.Host.View.Candidates.Contains(standalone.VersionCandidate), "現在の版は引き続き選べる");
        }
    }

    [Fact]
    public static void Issue1488_SelectingVersionIsNotRemembered()
    {
        var history = new ConversionHistory(null);
        var phrases = new PhraseHistory(null);
        var keyboard = new TypingHarness.Keyboard(history: history, converter: new VersionConverter(), predictor: new Predictor(phrases, null, history));
        keyboard.Type("ba-jonn ");
        var version = keyboard.VersionCandidate;
        var index = keyboard.Host.View!.Candidates.ToList().IndexOf(version);
        Assert.True(index > 0, "現在の版は通常の候補より後ろにある");
        keyboard.SelectCandidate(index);
        keyboard.Press(VirtualKeys.Return);
        Assert.Equal(version, keyboard.Host.Document, "明示的に選んだ版は確定できる");
        Assert.True(history.Get("ばーじょん") is null, "変換履歴には覚えない");

        // 版は入力の全体が ばーじょん のときだけ出す。普通の「昔のバージョン」は覚える
        keyboard.Type("mukasinoba-jonn ");
        keyboard.Press(VirtualKeys.Right);
        Assert.True(!keyboard.Host.View!.Candidates.Contains(version), "文の途中の ばーじょん には版を出さない");
        keyboard.Press(VirtualKeys.Return);
        Assert.True(phrases.StartingWith("むかしの").Contains("昔のバージョン"), "通常の語句は覚える");
    }

    [Fact]
    public static void Issue1488_OldVersionIsNotPredicted()
    {
        // 前の版で覚えた版番号は、予測の候補に出さない (更新後は古い版になる)
        var history = new ConversionHistory(null);
        history.Remember("ばーじょん", "Meltype-1.4.1-pre.2");
        history.Remember("ばーじょんあっぷ", "バージョンアップ");
        var phrases = new PhraseHistory(null);
        phrases.Remember("むかしのばーじょん", "昔のMeltype-1.4.1-pre.5");
        phrases.Remember("むかしのばーじょんあっぷ", "昔のバージョンアップ");
        var predictor = new Predictor(phrases, null, history);
        Assert.Equal("バージョンアップ", string.Join(",", predictor.PredictJapanese("ばーじょ")));
        Assert.Equal("昔のバージョンアップ", string.Join(",", predictor.PredictJapanese("むかしのばー")));
    }

    [Fact]
    public static void CompositionSize_LargerChoicesAreSaved()
    {
        // 変換ボックスの文字をもっと大きくしたい (issue #164): 特大・最大 を選べて、保存しても残る
        using var directory = new TempDirectory();
        var path = directory.File("config.json");
        foreach (var size in new[] { CompositionSize.ExtraLarge, CompositionSize.Huge })
        {
            new Settings { CompositionSize = size }.Save(path);
            Assert.Equal(size, Settings.Load(path).CompositionSize);
        }
    }

    [Fact]
    public static void CompositionFont_IsSaved()
    {
        // 変換ボックスのフォントを変えたい (issue #165): 既定は空 (Yu Gothic UI)、選んだフォントは保存しても残る
        Assert.Equal("", new Settings().CompositionFont);
        using var directory = new TempDirectory();
        var path = directory.File("config.json");
        new Settings { CompositionFont = "Meiryo UI" }.Save(path);
        Assert.Equal("Meiryo UI", Settings.Load(path).CompositionFont);
    }

    [Fact]
    public static void CompositionAppearance_IsSavedByName()
    {
        // 変換ボックスの色 (ライト / Windows に合わせる)・不透明度・カーソルの上に出す (issue #39): 既定は今までどおりで、選んだ値は名前で保存して残る
        var defaults = new Settings();
        Assert.Equal(CompositionTheme.Dark, defaults.CompositionTheme);
        Assert.Equal(CompositionOpacity.Opaque, defaults.CompositionOpacity);
        Assert.Equal(1.0, defaults.CompositionOpacityValue);
        using var directory = new TempDirectory();
        var path = directory.File("config.json");
        new Settings { CompositionTheme = CompositionTheme.System, CompositionOpacity = CompositionOpacity.Percent80, CompositionPlacement = CompositionPlacement.AboveCaret }.Save(path);
        var json = File.ReadAllText(path);
        Assert.True(json.Contains("\"CompositionTheme\": \"System\"") && json.Contains("\"CompositionOpacity\": \"Percent80\"") && json.Contains("\"AboveCaret\""), json);
        var loaded = Settings.Load(path);
        Assert.Equal(CompositionTheme.System, loaded.CompositionTheme);
        Assert.Equal(CompositionOpacity.Percent80, loaded.CompositionOpacity);
        Assert.Equal(0.8, loaded.CompositionOpacityValue);
        Assert.Equal(CompositionPlacement.AboveCaret, loaded.CompositionPlacement);
        foreach (var (theme, opacity) in new[] { (CompositionTheme.Light, CompositionOpacity.Percent90), (CompositionTheme.Dark, CompositionOpacity.Percent70) })
        {
            new Settings { CompositionTheme = theme, CompositionOpacity = opacity }.Save(path);
            Assert.Equal(theme, Settings.Load(path).CompositionTheme);
            Assert.Equal(opacity, Settings.Load(path).CompositionOpacity);
        }
    }

    [Fact]
    public static void CompositionTheme_FollowsWindowsOnlyWhenAsked()
    {
        // 「Windows の設定に合わせる」は Windows のアプリ モードどおり (読めなければダーク)。ライト / ダークは Windows の設定によらない
        Assert.True(!new Settings().CompositionIsLight(true), "既定はダーク");
        Assert.True(new Settings { CompositionTheme = CompositionTheme.Light }.CompositionIsLight(false), "ライト");
        var system = new Settings { CompositionTheme = CompositionTheme.System };
        Assert.True(system.CompositionIsLight(true), "Windows がライト");
        Assert.True(!system.CompositionIsLight(false), "Windows がダーク");
        Assert.True(!system.CompositionIsLight(null), "読めなければダーク");
    }

    [Fact]
    public static void DoubledUnitAfterNumber_ShowsLettersWhileTyping()
    {
        // 50cc を打っている途中に 50っc と出ていた (issue #130)。確定した結果は直っていたが、途中の表示も 50cc にする
        var k = new TypingHarness.Keyboard();
        k.Type("50cc");
        Assert.Equal("50cc", k.Showing);
        k.Type("genntuki\n");
        Assert.Equal("50ccげんつき", k.Host.Document);
        // mm は mmol の打ちかけかもしれないので、今までどおり続きを待つ
        k = new TypingHarness.Keyboard();
        k.Type("2mmol\n");
        Assert.Equal("2mmol", k.Host.Document);
        // mm の後ろに日本語が続けば、確定した結果は単位の mm
        k = new TypingHarness.Keyboard();
        k.Type("10mmdesu");
        Assert.Equal("10mmです", k.Showing);
        // c 1 つは単位の打ちかけとして英字のまま
        k = new TypingHarness.Keyboard();
        k.Type("5c");
        Assert.Equal("5c", k.Showing);
    }

    [Fact]
    public static void ShortHeadThenCapital_IsName()
    {
        // #266: McAfeeto が McA|feeto で切れて McAふぇえと になっていた。Mc・Le の後ろの大文字で終わる頭 (McA・LeB) は略語ではなく名前の途中
        TypingHarness.AssertCommitted(
            ("McAfeeto", "McAfeeと"), ("McAfeewo", "McAfeeを"), ("McAfeede", "McAfeeで"), ("LeBronde", "LeBronで"),
            // 英単語 + 大文字 1 文字・大文字が続く略語は今までどおり区切る
            ("PlanBdeiku", "PlanBでいく"), ("TypeAnohou", "TypeAのほう"), ("OrpCde", "OrpCで"), ("oRPCde", "oRPCで"), ("ORPCde", "ORPCで"),
            ("OCRwoshi", "OCRをし"), ("DeNAde", "DeNAで"), ("OpenAIno", "OpenAIの"), ("Anisiyouka", "Aにしようか"), ("MrXde", "MrXで"),
            ("McAfee", "McAfee"), ("McKinseyde", "McKinseyで"), ("McDonaldsde", "McDonaldsで"));

        var typing = new TypingHarness.Keyboard();
        typing.Type("McAfeeto");
        Assert.Equal("McAfeeと", typing.Showing);
    }

    [Fact]
    public static void AllowInjectedInput_IsSharedAndOffByDefault()
    {
        // 遠隔操作 (AnyDesk・VNC) のキーも処理する設定 (issue #110)。既定は OFF、保存して残り、全プロファイル共通
        using var directory = new TempDirectory();
        var path = directory.Write("config.json", "{}");
        Assert.True(!Settings.Load(path).AllowInjectedInput, "既存の設定ファイルでは OFF");
        var settings = new Settings { AllowInjectedInput = true };
        settings.Clone().Normalize().Save(path);
        Assert.True(Settings.Load(path).AllowInjectedInput, "保存・複製・読み込みで設定が残る");
        var profile = settings.Normalize().AddProfile("仕事用")!;
        profile.AllowInjectedInput = false;
        Assert.True(!profile.SwitchProfile(Settings.DefaultProfileName).AllowInjectedInput, "全プロファイル共通の設定");
    }

    [Fact]
    public static void JsonFiles_ReadWithGeneratedMetadata()
    {
        // Mac・Linux (NativeAOT) で config.json・languages.json・conversions.json が読めず、上書きで消えていた (issue #151)。
        // 読み書きをビルド時に作った型の情報 (ソース生成) に変えたので、今までの形式のファイルがそのまま読めることを確かめる
        using var directory = new TempDirectory();
        var config = directory.Write("config.json", "{\n  // コメント\n  \"FileLog\": true,\n  \"Mode\": \"Keyboard\",\n  \"Punctuation\": \"FullWidthCommaPeriod\",\n  \"AppRules\": [{ \"Process\": \"code.exe\", \"Profile\": \"Code\" }],\n}");
        var settings = Settings.Load(config);
        Assert.True(settings.FileLog, "FileLog");
        Assert.Equal(PunctuationStyle.FullWidthCommaPeriod, settings.Punctuation);
        Assert.Equal(AppProfile.Code, settings.ProfileFor("code.exe"));
        Assert.True(!File.Exists(config + ".broken"), "壊れたとみなさない");
        settings.Save(config);
        Assert.True(File.ReadAllText(config).Contains("\"Punctuation\": \"FullWidthCommaPeriod\""), "列挙型は名前で保存する");

        var languages = directory.Write("languages.json", "{\"emoji\":{\"English\":true,\"Used\":\"2026-10-01T00:00:00Z\",\"Count\":3,\"Explicit\":true}}");
        Assert.Equal(true, new LanguageMemory(languages).Get("emoji"));

        var conversions = directory.Write("conversions.json", "{\"ごかん\":{\"Text\":\"互換\",\"Used\":\"2026-10-01T00:00:00Z\"}}");
        var history = new ConversionHistory(conversions);
        Assert.Equal("互換", history.Get("ごかん"));
        history.Remember("きごう", "記号");
        Assert.Equal("互換", new ConversionHistory(conversions).Get("ごかん"), "保存しても前の学習が残る");
    }

    [Fact]
    public static void TesterReports_20261003()
    {
        // テスターの報告 (2026-10-03): これあれか、開きの記号の全角、Ah!、swingin'、a / u / r
        foreach (var (typed, expected) in new[]
        {
            ("koreareka", "これあれか"), ("koreade", "koreaで"),
            ("\"uchiagebanashihaGo Through!\"", "\"うちあげばなしはGo Through!\""), ("(Ooh Let's Think wow...) ", "(Ooh Let's Think wow...) "),
            ("(chuui)", "(ちゅうい)"), ("\"kyouhaGo!\"tteitta", "\"きょうはGo!\"っていった"),
            ("1. Ah! Ah!", "1. Ah! Ah!"), ("ahoka", "あほか"),
            ("Swingin'", "Swingin'"), ("rockin' and rollin'", "rockin' and rollin'"),
            ("A fool a fool a, for u", "A fool a fool a, for u"), ("how r u", "how r u"), ("kyouhau", "きょうはう"),
            ("atarashiiPCwokatta", "あたらしいPCをかった"), ("iPhonewokatta", "iPhoneをかった"),
            ("toshiteOCRwoshi,amerikagonaruEnglishwohappyni", "としてOCRをし、あめりかごなるEnglishをhappyに"), ("Tokyonisumu", "Tokyoにすむ"),
            ("motometeSNSde", "もとめてSNSで"), ("shilyowhugaltsucowhu", "しょうがっこう"), ("dochiramouserga", "どちらもuserが"), ("macOSnoupdate", "macOSのupdate"),
            ("tabetemitaidesupart1026beta", "たべてみたいですpart1026beta"), ("kaibunsyorta2026kotosimo", "かいぶんしょrta2026ことしも"), ("PS5wokaitai", "PS5をかいたい"),
            ("cyiisai", "ちぃいさい"), ("yiu", "いう"), ("wu", "う"), ("ceito", "せいと"),
            ("translatebot[Thinking is thinking]", "translatebot「Thinking is thinking」"), ("fuwafuwanacornyorifuwafuwanachocolatenohougayum", "ふわふわなcornよりふわふわなchocolateのほうがyum"),
            ("hey yo say!", "hey yo say!"), ("korosuzobot", "ころすぞbot"),
            ("appuruulottitukereba", "あっぷるうぉっちつければ"), ("JapanesetoEnglishwohodohodonimazetahougagoodkamoshirenai", "JapaneseとEnglishをほどほどにまぜたほうがgoodかもしれない"), ("JavaScriptwokaku", "JavaScriptをかく"), ("iPaddeiisonnnadekakunakute", "iPadでいいそんなでかくなくて"), ("atohahelppe-jitoka", "あとはhelpぺーじとか"), ("HHireta", "HHいれた"), ("grokga", "grokが"), ("cwdde", "cwdで"), ("pwdde", "pwdで"), ("cwdga", "cwdが"), ("grokniyoruto", "grokによると"), ("guri-nnshanottara51kmijoukukan", "ぐりーんしゃのったら51kmいじょうくかん"), ("shitaraavgadete", "したらavがでて"), ("jimotogeoguessershitetara", "じもとgeoguesserしてたら"), ("jiketsurtashite", "じけつrtaして"),
            // Issue #375: 知らない英字の語の最後の文字と助詞の頭が同じ (cwd + de) でも区切る (語の頭から読めないので っ の綴りではない)
            // summary.json (2026-10-05): 音の途中から始まる英単語 (kara|na|l の anal、da|me|x の amex) で小書き文字が崩れていた
            ("yakaranala", "やからなぁ"), ("damexe", "だめぇ"), ("hotelya", "hotelや"),
            // Issue #104: 英単語 (moral) の最後の l + tu が っ にならなかった。英単語 + つ (hotel|tukau) は今までどおり
            ("moraltute", "もらって"), ("hoteltukau", "hotelつかう"), ("hoteltsukau", "hotelつかう"), ("mailtukau", "mailつかう"), ("realtukau", "realつかう"), ("tooltukau", "toolつかう"),
            // Issue #218: 英単語 (hotel・total) の後ろでわざわざ打った ltu が、l の重なり (te|ll = tell) で英字になっていた
            ("hotelltu", "hotelっ"), ("hotelltsu", "hotelっ"), ("totalltute", "totalって"), ("welltuned", "welltuned"),
            // Issue #220: 表示では tabで なのに、確定すると打ち間違いとして たべ に直されていた
            ("tabde", "tabで"), ("tabga", "tabが"), ("kyouhatabdeyaru", "きょうはtabでやる"), ("tabete", "たべて"),
            // 伸ばす音の う + について (そう|u|ni|t の unit) で、t と s が つ にならず英単語 unit になっていた。英単語 + する (commit|する) は今までどおり
            ("sounitsuite", "そうについて"), ("hontounitsukareta", "ほんとうにつかれた"), ("kaijounitsukuto", "かいじょうにつくと"), ("kyouhacommitsuru", "きょうはcommitする"), ("editsuru", "editする"),
            // 笑いの w (文末の w が消えていた、ww が っw になっていた)。英単語の最後の w はそのまま
            ("kiyagattaw", "きやがったw"), ("daneww", "だねww"), ("toottawwwww", "とおったwwwww"), ("wwww", "wwww"), ("kitaww!", "きたww！"), ("new", "new"), ("aww", "aww"),
            // 読めない略語の最後の c + は・や (vrc|ya が vr|ちゃ になっていた)。読める語 (まち) と大文字の略語の後ろ (EDちゃう) は分けない
            ("vrcyaranai", "vrcやらない"), ("vchairu", "vcはいる"), ("pcha", "pcは"), ("machi", "まち"), ("ochaire", "おちゃいれ"), ("EDchau", "EDちゃう"),
            ("everyonenohatsugen", "everyoneのはつげん"),
            // 英語の歌詞: 行の始めの I'll の後ろ (I'll ご になっていた)、riverside, (river しで、 になっていた)
            ("I'll go to see you again tomorrow", "I'll go to see you again tomorrow"), ("by the riverside, I'm sitting", "by the riverside, I'm sitting"),
            ("shirigaru teenage girl", "しりがるteenage girl"), ("bakudannnihanarenai oh no!", "ばくだんにはなれないoh no!"),
            // 英文の中の短い語 + 記号 (let's go! の go が ご になっていた)。日本語の後ろの記号は今までどおり全角
            ("let's go!", "let's go!"), ("I said no?", "I said no?"), ("sorena!", "それな！"), ("nande?", "なんで？"),
            // 記号の前・確定時の笑いの w (きたw！ の w が確定で消えていた)
            ("kitaw!", "きたw！"), ("hontow?w", "ほんとw？w"),
            // readings.txt に手で足した読み (dictionaries/tables/readings-extra.txt)
            ("ryokai", "りょかい"), ("hontonisugoi", "ほんとにすごい"),
            // Issue #1216: not|とっている になっていた。Issue #1193: えんv になっていた
            ("nottotteiru", "のっとっている"), ("env", "env"),
            // 略語 + 日本語 + 記号は今までどおり (BE|かな？ が BEkana？ になっていた)
            ("tougouhandakaraBEkana?", "とうごうはんだからBEかな？"), ("fubusangaXshisuginadakenanda!!", "ふぶさんがXしすぎなだけなんだ！！"), ("tsubemyunorevancedtsukatteru", "つべみゅのReVancedつかってる"),
            // テスターの報告 (2026-10-05): 英語のユーザー名が打てない。@ の後ろ (メンション)・_ の入った語は英字のまま
            ("@kuraido", "@kuraido"), ("@una08142009 arigatou", "@una08142009 ありがとう"), ("upah_setu", "upah_setu"), ("cafely_latte", "cafely_latte"),
            // メールアドレスは @ の前も英字のまま (issue #59。前は たろ@... だった。例には example.com を使う)
            ("taro@example.com", "taro@example.com"), ("@akisamesan", "@akisamesan"),
            // Issue #12: ローマ字として読めてしまう英単語 (feature → ふぇあつれ)。日本語の中でも英字
            ("feature", "feature"), ("future", "future"), ("nature", "nature"), ("remote", "remote"), ("online", "online"),
            ("atarashiifeaturewotsuika", "あたらしいfeatureをついか"), ("kyouharemotedesu", "きょうはremoteです"),
        })
        {
            // 先頭の @ の語 (#193) はそのままアプリへ渡すので、ここは変換ボックスに入れたときの扱いを確かめる。
            var k = new TypingHarness.Keyboard { SigilWords = false };
            k.Type(typed + "\n");
            // 変換ボックスが空のときの Enter は、改行としてアプリに届く
            Assert.Equal(expected, k.Host.Document.TrimEnd('\n'), typed);
        }
    }

    [Fact]
    public static void ShortWord_ChosenFromCandidates_IsLearnedOnSecondTime()
    {
        // 変換の候補から go を英字で選んだだけで覚えると、日本語の中まで英字になりやすい (にほんgo)。2 文字の語は 2 回で覚える。
        var memory = new LanguageMemory(null) { IsReadableRomaji = _ => true };
        memory.Remember("go", english: true);
        Assert.Equal(null, memory.Get("go"), "1 回目はまだ覚えない");
        Assert.True(!memory.Entries().Single().Active, "一覧では「2 回目を待っている」");
        memory.Remember("go", english: true);
        Assert.Equal(true, memory.Get("go"), "2 回目で英語として覚える");
        memory.Remember("no", english: true, context: true);
        Assert.Equal(null, memory.Get("no", context: true), "文脈ごとに分けても、1 回目はまだ覚えない");
        Assert.True(!memory.Entries().Single(e => e.Word == "no").Active, "文脈ごとに分けても、一覧では「2 回目を待っている」");
        memory.Remember("to", english: true, explicitChoice: true);
        Assert.Equal(true, memory.Get("to"), "F10 ではっきり直したら 1 回で覚える");
        memory.Remember("api", english: true);
        Assert.Equal(true, memory.Get("api"), "3 文字以上は今までどおり 1 回で覚える");
        memory.Remove(["go"]);
        Assert.Equal(null, memory.Get("go"), "一覧から消したら忘れる");
    }

    [Fact]
    public static void ShiftSpace_ConvertsEnglishWordAsRomaji()
    {
        // 英字と判定された語も変換できるように: Shift+Space でローマ字として読んで変換する。
        var memory = new LanguageMemory(null);
        memory.Remember("go", english: true, explicitChoice: true);
        var k = new TypingHarness.Keyboard(languages: memory);
        k.Type("go");
        k.TypeKeys((VirtualKeys.Space, true));
        k.Type("\n");
        Assert.Equal("ご", k.Host.Document, "Shift+Space で日本語の候補が先頭");
        Assert.Equal(false, memory.Get("go"), "日本語で確定したので、次から日本語");
    }

    [Fact]
    public static void F6_TeachesJapanese()
    {
        var memory = new LanguageMemory(null);
        var k = new TypingHarness.Keyboard(languages: memory);
        k.Type("google");
        k.Press(VirtualKeys.F6);
        k.Type("\n");
        Assert.Equal("ごおgぇ", k.Host.Document);
        Assert.Equal(false, memory.Get("google"), "F6 でかなにして確定したので覚える");
        var next = new TypingHarness.Keyboard(languages: memory);
        next.Type("google");
        // 見せるのは Enter で確定する形
        Assert.Equal("ごおgぇ", next.Showing);
    }

    [Fact]
    public static void ExplicitEnglish_BeatsLattice()
    {
        var memory = new LanguageMemory(null);
        // すし はよく使う日本語の語なので、F10 で直しても 2 回で覚える
        memory.Remember("sushi", english: true, explicitChoice: true);
        memory.Remember("sushi", english: true, explicitChoice: true);
        var k = new TypingHarness.Keyboard(languages: memory);
        k.Type("sushi");
        Assert.Equal("sushi", k.Showing);
        k.Type("\n");
        Assert.Equal("sushi", k.Host.Document);
    }

    [Fact]
    public static void UserJapaneseTxt_IsJapaneseWord()
    {
        using var directory = new TempDirectory();
        string Segments(CompositionDetector detector)
        {
            var text = new Conversion.CompositionTextState();
            var env = TestSupport.Env(detector);
            foreach (var c in "game") text = CompositionText.Append(text, c);
            return string.Join("|", CompositionText.Segments(CompositionText.Read(text, env), env).Select(s => (s.IsEnglish ? "EN:" : "JA:") + s.Raw));
        }
        Assert.Equal("EN:game", Segments(CompositionDetector.CreateDefault(directory.Path)));
        directory.Write("japanese.txt", "game\n");
        Assert.Equal("JA:game", Segments(CompositionDetector.CreateDefault(directory.Path)), "ユーザーの japanese.txt の語は日本語の語");

        // 読みの途中 (さくらざ・ぱぱっ) が同梱の辞書の語の頭でなくても、登録した語の最後まで探す
        directory.Write("japanese.txt", "sakurazaka\npapatto\n");
        directory.Write("english.txt", "sakurazaka\npapatto\n");
        var registered = CompositionDetector.CreateDefault(directory.Path);
        foreach (var (typed, expected) in new[] { ("sakurazaka", "さくらざか"), ("papatto", "ぱぱっと") })
        {
            var text = new Conversion.CompositionTextState();
            var env = TestSupport.Env(registered);
            foreach (var c in typed) text = CompositionText.Append(text, c);
            Assert.Equal(expected, CompositionText.Display(CompositionText.Read(text, env), env, true), typed);
        }
    }

    [Fact]
    public static void SingleLetterA_IsEnglishOnlyAfterEnglish()
    {
        foreach (var (before, expected) in new[] { ("", "あ"), ("I have ", "a") })
        {
            var k = new TypingHarness.Keyboard();
            k.Host.PrecedingText = before;
            k.Type("a\n");
            Assert.Equal(expected, k.Host.Document, $"「{before}」の後ろの a");
        }
    }

    [Fact]
    public static void EnglishWordSuru_KeepsEnglishWhileTyping()
    {
        foreach (var word in new[] { "test", "commit", "deploy", "merge", "build", "push" })
        {
            var k = new TypingHarness.Keyboard();
            k.Type(word);
            foreach (var (keys, expected) in new[] { ("s", "s"), ("u", "す"), ("r", "すr"), ("u", "する") })
            {
                k.Type(keys);
                Assert.Equal(word + expected, k.Showing, $"{word}{expected} を打っている途中");
            }
        }
        var shite = new TypingHarness.Keyboard();
        shite.Type("testshi");
        foreach (var (keys, expected) in new[] { ("t", "testしt"), ("e", "testして") })
        {
            shite.Type(keys);
            Assert.Equal(expected, shite.Showing, $"{expected} を打っている途中");
        }
    }

    [Fact]
    public static void EnglishWordPrefix_StaysEnglishWhileTyping()
    {
        foreach (var (typed, expected) in new[] { ("insta", "insta"), ("instal", "instal"), ("mits", "みts"), ("mala", "まぁ") })
        {
            var k = new TypingHarness.Keyboard();
            k.Type(typed);
            Assert.Equal(expected, k.Showing, $"{typed} を打っている途中");
        }
    }

    [Fact]
    public static void F6_AfterLatticeSplitsUnit()
    {
        foreach (var (typed, rights, expected) in new[]
        {
            ("mainnipushsuru", 2, "main|に|ぷsh|する"),
            ("soredemedalsha", 1, "それで|めだls|は"), // 単位は sha、ラティスは medals|ha
        })
        {
            var k = new TypingHarness.Keyboard { FunctionKeysAffectSelectedClause = true };
            k.Type(typed + " ");
            while (k.Host.View!.SelectedClause > 0) k.Press(VirtualKeys.Left);
            for (var i = 0; i < rights; i++) k.Press(VirtualKeys.Right);
            k.Press(VirtualKeys.F6);
            Assert.Equal(expected, string.Join("|", k.Host.View!.Clauses!), typed);
        }
    }

    [Fact]
    public static void Backspace_AfterLatticeSplitsUnit()
    {
        foreach (var (typed, shown, afterBackspace) in new[]
        {
            ("pythonno", "pythonの", "python"), // 単位は nn|o、ラティスは python|no
            ("soredemedalsha", "それでmedalsは", "それでmedals"), // 単位は sha、ラティスは medals|ha
        })
        {
            var k = new TypingHarness.Keyboard();
            k.Type(typed);
            Assert.Equal(shown, k.Showing, typed);
            k.Type("\b");
            Assert.Equal(afterBackspace, k.Showing, typed);
        }
    }
}
