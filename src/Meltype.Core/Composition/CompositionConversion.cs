// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Meltype.Composition.Utility;
using Meltype.Detection;
using Meltype.Dictionary;
using Meltype.Engine;
using Meltype.Libraries.Chars;
using Meltype.Notation;
using Meltype.Rewriting;
using static Meltype.Libraries.Chars.TextChars;

namespace Meltype.Composition;

/// <summary>読みからの文節と候補の組み立て、候補の追加、文節の区切りの変更。キーや表示の処理は呼ばない。</summary>
internal static class CompositionConversion
{
    /// <summary>候補の一覧の 1 ページの数 (変換ボックス・Linux の候補の一覧と合わせる)。数字キー 1〜9 でこのページの中から選ぶ。</summary>
    internal const int CandidatePageSize = 9;

    /// <summary>
    /// ライブ変換は 2 拍以上のかなだけ。2〜3 拍の語 (きた → 来た, りかい → 理解) もライブ変換する。
    /// 1 拍は漢字を推測できず、ひらがな 1 字のまま打つことも多いので、かなのまま見せる。拍の数え方は CountsAsLive。
    /// </summary>
    private const int LiveConversionMinLength = 2;

    internal static bool HasRegisteredReading(CompositionTextState text, CompositionEnv env) =>
        !text.KanaInput && text.Mode == DisplayMode.Auto && CompositionText.Raw(CompositionText.Read(text, env)) is { Length: >= 2 } raw && raw.All(char.IsAsciiLetter) &&
        (env.Services.UserDictionary?.Lookup(raw.ToLowerInvariant()) is { Count: > 0 } ||
         env.Settings.ConsonantAbbreviations && env.Services.Candidates?.Lookup(raw.ToLowerInvariant()) is { Count: > 0 });

    /// <summary>ローマ字のまま入った文か (英字を含み、半角の英数字・記号・空白だけ)。</summary>
    internal static bool IsRomajiText(string text) =>
        text.Any(char.IsAsciiLetter) && text.All(c => c is >= ' ' and <= '~') && text.Trim().Length > 0;

    /// <summary>
    /// ローマ字のまま入った文を選んで変換キーを押したとき (Meltype が止まっていた・ターミナルで打った: issue #288)。
    /// Meltype の判定で日本語の所だけを日本語にした文を候補として見せ、Enter で選んだ文字と置き換える。
    /// 候補は 日本語にした文 → 選んだままの文。日本語にする所が無ければ何もしない。
    /// </summary>
    internal static void StartRomajiReconversion(CompositionState state, CompositionEnv env, ReconversionSelection selection)
    {
        var converted = ConvertRomajiText(env, selection.Text);
        if (converted == selection.Text)
        {
            Diagnostics.Log.Info("再変換: 選んだ文字に、日本語にする所がありませんでした。");
            return;
        }
        var begun = CompositionLifecycle.Begin(state, env, reconversion: selection);
        var input = CompositionLifecycle.UpdateInput(state, begun, begun with { Text = CompositionText.AppendReading(begun.Text, converted) with { Mode = DisplayMode.Hiragana } }).Input;
        CompositionLifecycle.Convert(state, input, new Conversion([new Clause.Japanese(converted, [converted, selection.Text])], ConversionTrigger.Other, preferJapanese: false));
    }

    /// <summary>
    /// ローマ字の文を、打ったときと同じ判定で日本語にする。空白で区切った語ごとに英語 / 日本語を判定し (前の語が英語かも手がかりにする)、
    /// 続く日本語の語はつなげて 1 つの文として変換する (asita no → 明日の)。英語の語は前後に空白を残す
    /// (asita no meeting de review shimasu → 明日の meeting で review します)。
    /// </summary>
    internal static string ConvertRomajiText(CompositionEnv env, string text)
    {
        var output = new StringBuilder();
        var kana = new StringBuilder();
        var englishWords = 0;
        foreach (var word in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            // 前の語が日本語でも「日本語の続き」とはしない (空白で区切って打った語なので、語の途中ではない)。
            // 英語の語が 2 語以上続いた後は、打つときと同じく英文の続き (this is + a)
            var context = TextContext.None with { PrecedingEnglish = englishWords > 0 ? true : null, PrecedingEnglishSentence = englishWords >= 2 };
            var typedEnv = CompositionText.FragmentEnv(env) with { Context = () => context };
            var segments = CompositionText.Segments(CompositionText.Typed(CompositionText.OfLetters(word), typedEnv), typedEnv);
            var shown = CompositionText.TypedSpans(segments, env);
            for (var i = 0; i < segments.Count; i++)
            {
                var segment = segments[i];
                if (!segment.IsEnglish)
                {
                    kana.Append(segment.Kana);
                    continue;
                }
                // 英語の語: 前の日本語をまとめて変換してから、空白で区切って足す
                if (kana.Length > 0) output.Append(Convert(env, kana.ToString(), SegmentBefore(env, output.ToString()), zenzai: true));
                kana.Clear();
                if (output.Length > 0 && output[^1] != ' ') output.Append(' ');
                output.Append(shown[i].Text).Append(' ');
            }
            englishWords = segments.Count > 0 && segments[^1].IsEnglish ? (segments.Count == 1 ? englishWords + 1 : 1) : 0;
        }
        if (kana.Length > 0) output.Append(Convert(env, kana.ToString(), SegmentBefore(env, output.ToString()), zenzai: true));
        return output.ToString().TrimEnd();
    }

    /// <summary>
    /// 区切りを文節にして変換する (<see cref="BuildClauses"/>)。英日の区切りの別案があれば、文全体を 1 つの文節にして、案ごとの文を候補にする。
    /// F6〜F8 でかなにして見せているときは、打った英字をすべてローマ字として読んで変換する。
    /// </summary>
    internal static CompositionScene.Converting? StartConversion(CompositionState state, CompositionInput input, CompositionEnv env, ConversionTrigger trigger = ConversionTrigger.Other, bool preferJapanese = false)
        => CompositionLifecycle.Convert(state, input, BuildConversion(input, env, trigger, preferJapanese));

    /// <summary>今開いている変換を変えずに、新しい文節と候補を組み立てる。背景の結果は、採用を決めてから置き換える。</summary>
    internal static Conversion? BuildConversion(CompositionInput input, CompositionEnv env, ConversionTrigger trigger, bool preferJapanese)
    {
        var asKana = input.Text.Mode is DisplayMode.Hiragana or DisplayMode.Katakana or DisplayMode.HalfWidthKatakana;
        var segments = asKana ? CompositionText.AllJapaneseSegments(CompositionText.Read(input.Text, env), env) : CompositionText.ConversionSegments(CompositionText.Read(input.Text, env), env);
        var utility = Utilities(input, env, segments);
        if (utility is { Placement: UtilityPlacement.Replace })
        {
            var fixedClause = new Clause.Fixed(utility.Reading ?? CompositionText.Raw(CompositionText.Read(input.Text, env)), utility.Reading is null, [.. utility.Candidates])
            {
                Raw = CompositionText.Raw(CompositionText.Read(input.Text, env)),
                FixedNotes = utility.Notes,
                FixedColors = utility.Colors,
                NotLearned = [.. utility.NotLearned],
            };
            var fixedConversion = new Conversion([fixedClause], trigger, preferJapanese);
            // 続けて入力する前の選択だけを復元し、候補の順 (注記と同じ順) は変えない。
            return input.KeptChoices.TryGetValue(fixedClause.Reading, out var kept) && fixedClause.Built.Contains(kept)
                ? fixedConversion.WithEdit(fixedClause, ClauseEdit.None with { Choice = kept })
                : fixedConversion;
        }
        // 打った英字全体がユーザー辞書の読み (helloworld → 登録した語) か子音の略入力の読み (ast → 明日。issue #62) なら、
        // 区間に分けずに 1 つの文節にして、その語を候補の先頭にする。ローマ字として読めれば、その読みの漢字も出す (go → 後・語・碁)
        if (HasRegisteredReading(input.Text, env))
        {
            var typedRaw = CompositionText.Raw(CompositionText.Read(input.Text, env));
            var lower = typedRaw.ToLowerInvariant();
            List<string> registered = [.. env.Services.UserDictionary?.Lookup(lower) ?? [], .. env.Settings.ConsonantAbbreviations ? env.Services.Candidates?.Lookup(lower) ?? [] : []];
            var reading = RomajiReading(env, typedRaw);
            List<string> romaji = reading is null ? [] : JapaneseCandidates(env, reading, null, SegmentBefore(env, ""), zenzai: true);
            var english = EnglishCandidates(env, RewriteRules.Word(typedRaw, env.Rewriting));
            return new Conversion([new Clause.English(typedRaw, preferJapanese
                ? Distinct([.. registered, .. romaji, .. english])
                : Distinct([.. registered, .. english, .. romaji])) { Raw = typedRaw, RomajiKana = reading }], trigger, preferJapanese);
        }
        // 区切りの別案があれば、別案ごとに変換した文を 1 つの文節の候補にする (issue #1737)
        var alternatives = utility is null && !asKana ? CompositionText.ConversionSegmentAlternatives(CompositionText.Read(input.Text, env), env, MaxSegmentationAlternatives) : [segments];
        var clauses = BuildClauses(input, env, alternatives[0], preferJapanese, zenzai: true);
        if (clauses.Count == 0) return null;
        if (alternatives.Count > 1 && WholeSentenceClause(input, env, [clauses, .. OtherAlternatives(input, env, alternatives, preferJapanese)]) is { } whole)
            clauses = [whole];
        if (utility is not null) clauses = [WithUtility(input, env, clauses, utility, segments[0].Kana)];
        // 変換したあとに続けて打っていたら、前に選んでいた候補を同じ読みの文節で使う
        clauses = [.. clauses.Select(c => input.KeptChoices.TryGetValue(c.Reading, out var kept) && c.Built.Contains(kept) ? Prefer(c, kept) : c)];
        // 打ち始めの ・ は、Space で / にする。
        if (CompositionText.IsSlashAtStart(CompositionText.Read(input.Text, env)) && clauses is [var slash]) clauses = [Prefer(slash, "/")];
        return new Conversion(clauses, trigger, preferJapanese, InitialClause(env, clauses));
    }

    /// <summary>
    /// 入力中に出す、最後の日本語文節の候補の変換。表示したライブ変換の文節 (控えにある答え) をそのまま文節にするので、
    /// タップで確定する文字は表示と同じになり、変換エンジンには何も頼まない。候補は、その文節と一緒に届いた変換エンジンの候補と辞書の語。
    /// 英語や記号だけの文節は飛ばす。最後の日本語文節の答えがまだ無い (入力途中の子音・変換待ち・1 拍) 間は、前の文節に戻らず null。
    /// </summary>
    internal static Conversion? BuildTypingConversion(CompositionInput input, CompositionEnv env)
    {
        // フロントに見せるのは確定するときの形 (SessionResult.ForFront)。入力途中の子音 (k) は確定の形でも残る
        var shown = CompositionPresentation.AutoClauses(input, env, final: true, shownOnly: true);
        if (shown.Any(c => c is TypingClause.Japanese { Pending.Length: > 0 })) return null;
        var clauses = new List<Clause>(shown.Count);
        foreach (var typing in shown)
        {
            Clause? clause = typing switch
            {
                // 変換したときの文節のまま (敬語の候補を覚えない印など) にし、最初の候補を表示の文字にする
                TypingClause.Converted { Clause: { } live } converted => live with { Built = Distinct([converted.Text, .. live.Built]) },
                TypingClause.Converted converted => new Clause.Japanese(converted.Reading, [converted.Text]) { EngineAnswer = converted.Engine },
                TypingClause.Kana kana => new Clause.Japanese(kana.Reading, [kana.Reading]),
                // 後ろに未確定で残すときは、打ったままの英字 (github) で入力に戻す
                TypingClause.Typed typed => new Clause.English(typed.Raw ?? typed.Span.Text, [typed.Span.Text]) { Raw = typed.Raw },
                _ => null,
            };
            // 形を選んだ入力 (F6〜F10)・打ったまま見せる入力には出さない
            if (clause is null) return null;
            clauses.Add(clause);
        }
        // 打った記号の形は、表示と同じく並び全体で決める
        clauses = WithSymbolWidths(input, env, clauses);
        var selected = clauses.FindLastIndex(c => c is Clause.Japanese && c.Reading.Any(ch => ch != 'ー' && char.IsLetterOrDigit(ch)));
        if (selected < 0 || clauses[selected] is not Clause.Japanese { EngineCandidates: { } engine } last) return null;
        clauses[selected] = last with { Built = Distinct([.. last.Built, .. CandidateList(env, last.Reading, last.First, standalone: last.EngineAnswer)]) };
        var conversion = new Conversion(clauses, ConversionTrigger.Other, preferJapanese: false, selected);
        conversion = Expand(env, conversion, conversion.SelectedClause, engine);
        return conversion.SelectedClause.Candidates.Count > 1 ? conversion : null;
    }

    /// <summary>変換を始めたときに選ぶ文節。</summary>
    /// <summary>
    /// 変換を始めたときに選ぶ文節。打った対になる記号だけの文節 ("kyou" の ") と保護区間 ("@user" の @user。打ったままの 1 つしか候補が無い) は飛ばす
    /// (選び直したいのはたいてい中の語)。
    /// </summary>
    internal static int InitialClause(CompositionEnv env, IReadOnlyList<Clause> clauses)
    {
        var words = Enumerable.Range(0, clauses.Count).Where(i => !IsPairedSymbol(clauses[i]) && clauses[i] is not Clause.English { Built: [_] }).ToList();
        if (words.Count == 0) return env.Settings.ConversionStartsAtLastClause ? clauses.Count - 1 : 0;
        return env.Settings.ConversionStartsAtLastClause ? words[^1] : words[0];
    }

    /// <summary>打った対になる記号 1 つだけの文節か。</summary>
    private static bool IsPairedSymbol(Clause clause) => clause is Clause.Japanese && clause.Reading is [var c] && NotationRules.IsPairedSymbol(c);

    /// <summary>
    /// 区切りの 1 案の文節。英語区間はそのまま、日本語区間は文脈を付けて変換エンジンで文節に区切って変換する。
    /// 英語区間も、ローマ字として読めれば日本語の候補 (go → 語 ご ゴ) を後ろに足す。preferJapanese (Shift+Space) なら前に出す。
    /// zenzai は Zenzai にも頼むか (英日の区切りの案の 2 番目以降は頼まない: <see cref="OtherAlternatives"/>)。
    /// </summary>
    private static List<Clause> BuildClauses(CompositionInput input, CompositionEnv env, IReadOnlyList<CompositionSegment> segments, bool preferJapanese, bool zenzai)
    {
        var clauses = new List<Clause>();
        var rewritten = CompositionText.Rewritten(segments, env);
        for (var s = 0; s < segments.Count; s++)
        {
            var segment = segments[s];
            if (segment.IsEnglish)
            {
                if (segment.IsProtected && !preferJapanese)
                {
                    clauses.Add(new Clause.English(segment.Raw, [segment.Raw]));
                    continue;
                }
                var english = Distinct([.. env.Services.UserDictionary?.Lookup(segment.Raw.ToLowerInvariant()) ?? [], .. EnglishCandidates(env, rewritten[s])]);
                // 子音の略入力 (ast → 明日): 英字のまま見える語にも、candidates.txt の英字の読みの候補を足す (issue #62)
                if (env.Settings.ConsonantAbbreviations && segment.Raw.Length >= 2 && segment.Raw.All(char.IsAsciiLetter) && env.Services.Candidates is { } abbreviations)
                {
                    foreach (var word in abbreviations.Lookup(segment.Raw.ToLowerInvariant()))
                    {
                        if (!english.Contains(word)) english.Add(word);
                    }
                }
                // 記号だけの英語区間にも、同梱の記号候補 (... → …) を出す。
                if (segment.Raw.All(c => !char.IsLetterOrDigit(c)))
                    english = Distinct([.. english, .. env.Services.Candidates?.Lookup(segment.Raw) ?? []]);
                var reading = RomajiReading(env, segment.Raw);
                List<string> romaji = reading is null ? [] : JapaneseCandidates(env, reading, null, SegmentBefore(env, string.Concat(clauses.Select(c => c.First))), zenzai);
                // カタカナ表記 (export → エクスポート) は候補の最後。英字・ローマ字として読んだ候補の順は変えず、選んだときだけカタカナにする
                var katakana = (env.Services.Candidates?.KatakanaSpellings(segment.Raw.ToLowerInvariant()) ?? []).Where(k => !romaji.Contains(k)).ToList();
                // カタカナ表記を選んでも、英語の綴りは日本語の読みでないので、その語を日本語として覚えない (覚えると次から export が えxぽrt になる)
                clauses.Add(new Clause.English(segment.Raw, preferJapanese && romaji.Count > 0
                    ? Distinct([.. romaji, .. english, .. katakana])
                    : Distinct([.. english, .. romaji, .. katakana]))
                { RomajiKana = CompositionText.KanaForSegment(CompositionText.Read(input.Text, env), env, segments, s), NotLearned = [.. katakana] });
                continue;
            }
            if (segment.Kana.Length == 0) continue;
            var before = SegmentBefore(env, string.Concat(clauses.Select(c => c.First)));
            var japanese = PostProcessJapaneseClauses(ConvertJapaneseSegment(input, env, segment.Kana, s > 0 && segments[s - 1].IsEnglish, before, zenzai), env, before);
            // 候補の最後に、打ったままの英字 (あぴ → api) と全角の英字も出す (Space を連打して英字に戻せる)。
            var offset = 0;
            foreach (var converted in japanese)
            {
                var clause = converted with { Raw = CompositionText.RawForReading(CompositionText.Read(input.Text, env), env, segments, s, offset, converted.Reading.Length) };
                offset += clause.Reading.Length;
                clauses.Add(WithTypedCandidates(input, env, AddCandidates(env, clause)));
            }
        }
        return WithSymbolWidths(input, env, clauses);
    }

    // 変換の候補に出す英日の区切りの案の数 (いちばん良い案を含む)
    private const int MaxSegmentationAlternatives = 4;

    /// <summary>英日の区切りの案のうち 2 番目以降の文節。空になった案は除く。Zenzai には頼まない (<see cref="ConversionRequest.Zenzai"/>)。</summary>
    private static List<List<Clause>> OtherAlternatives(CompositionInput input, CompositionEnv env, IReadOnlyList<IReadOnlyList<CompositionSegment>> alternatives, bool preferJapanese) =>
        [.. alternatives.Skip(1).Select(a => BuildClauses(input, env, a, preferJapanese, zenzai: false)).Where(c => c.Count > 0)];

    /// <summary>
    /// 区切りの案ごとの文節 (先頭がいちばん良い案) を、文全体の 1 つの文節にする。候補は案ごとの文 (botto → botと、ボット) の後ろに、
    /// 文節が 1 つの案のその文節の候補 (sushi → 寿司 の 鮨・すし)。案の文がすべて同じなら null。
    /// </summary>
    private static Clause? WholeSentenceClause(CompositionInput input, CompositionEnv env, List<List<Clause>> alternatives)
    {
        var texts = new Dictionary<string, IReadOnlyList<Clause>>(StringComparer.Ordinal);
        foreach (var clauses in alternatives) texts.TryAdd(string.Concat(clauses.Select(c => c.First)), clauses);
        if (texts.Count < 2) return null;
        var whole = new Clause.Whole(CompositionText.AllKana(CompositionText.Read(input.Text, env), env, final: true), [.. texts.Keys], texts) { Raw = CompositionText.Raw(CompositionText.Read(input.Text, env)) };
        return whole with { Built = WithSingleClauseCandidates(whole, whole.Built, null) };
    }

    /// <summary>
    /// 文全体の文節の候補 candidates の後ろに、文節が 1 つの案のその文節の候補を足した並び。
    /// expansions は変換の変換エンジンの一覧 (案の中の文節の一覧を開いていれば、その一覧の候補を足す)。
    /// </summary>
    private static List<string> WithSingleClauseCandidates(Clause.Whole whole, IReadOnlyList<string> candidates, ImmutableDictionary<Clause, IReadOnlyList<string>>? expansions) =>
        Distinct([.. candidates, .. whole.Alternatives.Values.Where(c => c is [_]).SelectMany(c => new ChosenClause(c[0], ClauseEdit.None, expansions).Listed)]);

    /// <summary>
    /// 文脈の手がかり (ContextRules) を探すキャレットの前: 近くの 20 文字だけ。手がかりは同じ話題の近くの語 (気温 → 暑い) で、
    /// 入力欄の前のほうにある語まで見ると、別の話題の語でも当たる。
    /// </summary>
    private static string CueBefore(CompositionEnv env) => env.Context().PrecedingText is { } before ? before[^Math.Min(20, before.Length)..] : "";

    /// <summary>
    /// 文全体の文節 (<see cref="Clause.Whole"/>) を、選んでいる案の文節に分ける。文節ごとに候補を選び直す・区切りを動かす・確定する前に呼ぶ。
    /// 文節が 1 つの案の候補を選んでいれば、その文節でその候補を選ぶ。
    /// 文全体の文節でなければ何もしない。どの案にも無い文 (打ち始めの ・ を Space で / にした文) を選んでいれば、分けずに学習しない文節にする。
    /// 分けたら、後から届いた変換エンジンの答えで文全体の文節に戻さない (<see cref="ConversionEdits.Resized"/>)。
    /// </summary>
    internal static Conversion SplitWholeSentence(Conversion conversion)
    {
        if (conversion.Clauses is not [Clause.Whole { Alternatives: var alternatives } wholeClause]) return conversion;
        var whole = conversion.Chosen(0);
        if (SelectedAlternative(wholeClause, whole) is not { } clauses)
            return conversion.Replace(whole.Clause, whole.Clause with { NotLearned = whole.Clause.NotLearned.Add(whole.Text) });
        var edits = conversion.Edits with { Selected = 0, Resized = true };
        if (!alternatives.ContainsKey(whole.Text) && clauses is [var single])
            edits = edits with { Clauses = edits.Clauses.SetItem(single, edits.Of(single) with { Choice = whole.Text, Changed = whole.Changed }) };
        return conversion with { Clauses = clauses, Edits = edits };
    }

    /// <summary>
    /// 文全体の文節で選んでいる案の文節。文節が 1 つの案の候補を選んでいれば、その文節。どの案にも無い文なら null。
    /// </summary>
    private static IReadOnlyList<Clause>? SelectedAlternative(Clause.Whole clause, ChosenClause whole) =>
        clause.Alternatives.TryGetValue(whole.Text, out var clauses) ? clauses
        : clause.Alternatives.Values.FirstOrDefault(c => c is [var only] && new ChosenClause(only, ClauseEdit.None, whole.Expansions).Listed.Contains(whole.Text));

    /// <summary>文節の読み (英語の文節は打った英字)。文全体の文節は、選んでいる案の読み。</summary>
    internal static string Reading(ChosenClause clause) =>
        clause.Clause is Clause.Whole whole && SelectedAlternative(whole, clause) is { } selected ? string.Concat(selected.Select(c => c.Reading)) : clause.Reading;

    /// <summary>入力の全体に一致したユーティリティ変換の候補。一致しなければ null。</summary>
    private static UtilityCandidates? Utilities(CompositionInput input, CompositionEnv env, IReadOnlyList<CompositionSegment> segments)
    {
        var reading = segments is [{ IsEnglish: false, Kana.Length: > 0 } only] ? only.Kana : null;
        var context = new UtilityContext(env.Settings, env.Services.Now(), env.Clipboard, env.NowPlaying, env.Services.GitHubTitles(), env.OtherTipVersion, env.Context().PrecedingText);
        return UtilityConversions.Convert(new UtilityInput(CompositionText.Read(input.Text, env), reading, input.Direct, context));
    }

    /// <summary>
    /// 読み全体を 1 つの文節にして、普通の変換の候補のかなの後ろ (絵文字・打ったままの英字より前) に、ユーティリティ変換の候補を足す
    /// (Prepend なら普通の変換の候補の前に足して、最初の候補にする)。
    /// 変換エンジンが文節を分けたら (じこうの|あいさつ)、読み全体をその文節だけで変換し直す。
    /// </summary>
    private static Clause WithUtility(CompositionInput input, CompositionEnv env, List<Clause> clauses, UtilityCandidates utility, string reading)
    {
        var clause = clauses is [var only] && only.Reading == reading ? only : WholeClause(input, env, clauses, reading);
        var built = clause.Built.ToList();
        var rankingKeys = clause.UtilityRankingKeys;
        var leading = clause.Leading;
        var katakana = CompositionText.ToKatakana(reading);
        var at = utility.Placement == UtilityPlacement.Prepend ? 0
            : new[] { reading, katakana, CompositionText.ToHalfWidthKatakana(katakana) }.Max(built.IndexOf) + 1;
        if (at == 0 && utility.Placement != UtilityPlacement.Prepend) at = built.Count;
        foreach (var text in utility.Candidates)
        {
            if (built.Contains(text)) continue;
            built.Insert(at++, text);
            if (utility.RankingKeys.TryGetValue(text, out var key)) rankingKeys = rankingKeys.Add((text, key));
        }
        // 2 回以上選んだ書式のうち、いちばん多く選んだ書式の候補を 2 番目に上げる
        if (env.Services.UtilityFormats is { } formats && rankingKeys
                .SelectMany(pair => pair.Formats.Select(format => (pair.Text, Count: formats.Get(format.Id).FirstOrDefault(c => c.Word == format.Format).Count)))
                .DefaultIfEmpty().MaxBy(c => c.Count) is { Count: >= 2, Text: var ranked })
        {
            built.Remove(ranked);
            built.Insert(1, ranked);
            leading = 2;
        }
        if (utility.Placement == UtilityPlacement.Prepend) leading = at;
        return clause with { Built = built, UtilityRankingKeys = rankingKeys, Leading = leading, NotLearned = clause.NotLearned.Union(utility.NotLearned) };
    }

    private static Clause WholeClause(CompositionInput input, CompositionEnv env, List<Clause> clauses, string reading)
    {
        Clause clause = new Clause.Japanese(reading, JapaneseCandidates(env, reading, string.Concat(clauses.Select(c => c.First)), null, zenzai: true)) { Raw = CompositionText.Raw(CompositionText.Read(input.Text, env)) };
        // 文の中の文節と同じく、文脈の手がかりか、前に選び直した語を最初の候補にする (ConvertWithEngine)
        var surrounding = CueBefore(env) + EnglishInComposition(input, env) + (env.Context().FollowingText ?? "");
        if ((env.Services.ContextRules?.Choose(reading, surrounding, clause.First, text => Standalone(env, text)) ?? env.Learning.LearnedConversion(reading)) is { } preferred)
            clause = Prefer(clause, preferred);
        return WithTypedCandidates(input, env, KeepTypedSymbols(input, clause, reading));
    }

    /// <summary>
    /// 日本語の文節の候補の後ろに、打った英字と読みから決まる候補 (ゐ・ゑ の古いかな・英訳・打ったままの英字と全角の英字・英語を含む区切り) を足し、絵文字を最後に回す。
    /// 文節を作るとき (<see cref="BuildClauses"/>・<see cref="WholeClause"/>) と、区切りを動かして読み直した文節 (<see cref="RestoreRaw"/>) の両方がこれを通す。
    /// </summary>
    private static Clause WithTypedCandidates(CompositionInput input, CompositionEnv env, Clause clause) =>
        MoveEmojiLast(env, AddRawCandidates(input, env, AddTranslations(env, AddOldKana(clause))));

    /// <summary>
    /// 英訳の候補 (複雑な → complex, complicated …) を、日本語の候補の後ろに足す。
    /// 選んだことのある英訳は前に出す: 1 回なら英訳の中の先頭、2 回以上なら 2 番目 (変換エンジンの 1 番目の候補は動かさない)。
    /// </summary>
    private static Clause AddTranslations(CompositionEnv env, Clause clause)
    {
        if (clause.IsEnglish || env.Services.Translations is not { } dictionary) return clause;
        var words = dictionary.Lookup(clause.First, clause.Reading).Where(w => !clause.Built.Contains(w)).ToList();
        if (words.Count == 0) return clause;
        var learned = env.Services.TranslationHistory?.Get(clause.Reading) ?? [];
        // 選んだ回数の多い順に前へ
        words = learned.Select(l => l.Word).Where(words.Contains).Concat(words.Where(w => !learned.Any(l => l.Word == w))).ToList();
        var translations = clause.Translations.Union(words);
        var built = clause.Built.ToList();
        var often = learned.FirstOrDefault(l => l.Count >= 2 && words.Contains(l.Word)).Word;
        if (often is not null)
        {
            built.Insert(Math.Min(1, built.Count), often);
            words.Remove(often);
        }
        built.AddRange(words);
        return clause with { Built = built, Translations = translations };
    }

    /// <summary>打った英字を英語寄りに区切り直して、英語と日本語が混ざる形 (midiか) になれば返す。</summary>
    private static string? EnglishSplit(CompositionEnv env, string raw)
    {
        var typedEnv = CompositionText.FragmentEnv(env);
        var typed = CompositionText.Typed(CompositionText.OfLetters(raw), typedEnv);
        if (CompositionText.Pending(typed).Length > 0) return null;
        var segments = env.Detector.SegmentLeaningEnglish(CompositionText.LearnedLanguages(env), TypedMarks.Read(typed, typedEnv), env.Settings.JapanesePunctuationAfterEnglish);
        if (!segments.Any(s => s.IsEnglish) || segments.All(s => s.IsEnglish)) return null;
        return string.Concat(segments.Select(s => s.IsEnglish ? s.Raw : s.Kana));
    }

    private static Clause AddRawCandidates(CompositionInput input, CompositionEnv env, Clause clause)
    {
        var built = clause.Built.ToList();
        // 子音の略入力 (ast → 明日): 打った英字を読みとする候補 (candidates.txt の英字の読み) を足す (issue #62)
        if (env.Settings.ConsonantAbbreviations && clause.Raw is { Length: >= 2 } abbreviation && abbreviation.All(char.IsAsciiLetter) && env.Services.Candidates is { } abbreviations)
        {
            foreach (var word in abbreviations.Lookup(abbreviation.ToLowerInvariant()))
            {
                if (!built.Contains(word)) built.Add(word);
            }
        }
        // 入力中の表示が半角の記号 (* が 2 個以上・---) のときは、最初の候補も同じ半角にする。
        if (input.Text.Mode == DisplayMode.Auto && built.Count > 0 &&
            CompositionText.AsDisplayedHalfWidth(CompositionText.Read(input.Text, env), built[0], clause.Raw) is var shown && shown != built[0])
        {
            built.Remove(shown);
            built.Insert(0, shown);
        }
        // 全角にした記号 (＃ （ ％) は、半角に戻した候補も出す (Space を続けて押すと半角の # ( %)。
        if (built.Count > 0 && CompositionText.SymbolsToHalfWidth(built[0]) is var half && half != built[0] && !built.Contains(half))
        {
            built.Add(half);
        }
        if (clause.Raw is { } raw && raw.Any(c => c is >= '!' and <= '~'))
        {
            // 英語を含む区切り (midika → 身近 の候補に midiか)
            if (raw.All(char.IsAsciiLetter) && EnglishSplit(env, raw) is { } split && !built.Contains(split)) built.Add(split);
            foreach (var candidate in new[] { raw, CompositionText.ToFullWidth(raw) })
            {
                if (!built.Contains(candidate)) built.Add(candidate);
            }
        }
        return clause with { Built = built };
    }

    /// <summary>
    /// wi / we で打った うぃ / うぇ は、ゐ / ゑ (ヰ / ヱ) にした候補も出す (うぃすきー → ゐすきー、ヰスキー)。
    /// 候補の中の うぃ ウィ うぇ ウェ を置き換えた形を、打ったままの英字の候補より前に足す。
    /// </summary>
    private static Clause AddOldKana(Clause clause)
    {
        if (clause.IsEnglish || clause.Raw is not { } raw) return clause;
        var lower = raw.ToLowerInvariant();
        if (!lower.Contains("wi") && !lower.Contains("we")) return clause;
        if (!clause.Reading.Contains("うぃ") && !clause.Reading.Contains("うぇ")) return clause;
        static string Old(string text) => text.Replace("うぃ", "ゐ").Replace("うぇ", "ゑ").Replace("ウィ", "ヰ").Replace("ウェ", "ヱ");
        var added = new List<string>();
        foreach (var candidate in clause.Built.Concat([clause.Reading, CompositionText.ToKatakana(clause.Reading)]))
        {
            var old = Old(candidate);
            if (old != candidate && !clause.Built.Contains(old) && !added.Contains(old)) added.Add(old);
        }
        return clause with { Built = [.. clause.Built, .. added] };
    }

    /// <summary>
    /// 日本語変換の文節列に対する後処理 (文節の列 → 文節の列の純粋関数)。
    /// </summary>
    internal static List<Clause> PostProcessJapaneseClauses(IReadOnlyList<Clause> clauses, CompositionEnv env, string? before) =>
        env.Settings.KeigoMode ? KeigoConverter.Convert(clauses, before) : [.. clauses];

    /// <summary>
    /// 英日の区間分けの日本語の区間を変換エンジンで変換する。英字・記号の部分はそのままの文節にする。Space の変換もライブ変換も、区間ごとにこれを通す。
    /// afterEnglish は、区間が英語の区間のすぐ後ろか (英単語の後ろの付属語の直し)。
    /// </summary>
    internal static List<Clause> ConvertJapaneseSegment(CompositionInput input, CompositionEnv env, string kana, bool afterEnglish, string before, bool zenzai)
    {
        // ローマ字として読めずに残った英字 (こほぃc の c) と半角の記号 (... @) は、変換エンジンに渡すと別の記号 (© ．．． ＠) にされるので、
        // そのままの文節にする。数字は、記号・英字とつながっていればそのまま (3.0 の 3 を 1 文字だけ渡すと ❸ にされる)、
        // それ以外は変換エンジンに渡す (2026ねん → 2026年)。
        var keep = new bool[kana.Length];
        for (var i = 0; i < kana.Length; i++) keep[i] = kana[i] is >= '!' and <= '~' && !char.IsAsciiDigit(kana[i]);
        for (var i = 0; i < kana.Length; i++)
        {
            if (!char.IsAsciiDigit(kana[i])) continue;
            var end = i;
            while (end < kana.Length && char.IsAsciiDigit(kana[end])) end++;
            var touches = (i > 0 && keep[i - 1]) || (end < kana.Length && keep[end]);
            for (var k = i; k < end; k++) keep[k] = touches;
            i = end - 1;
        }
        if (keep.Any(k => k))
        {
            var result = new List<Clause>();
            var start = 0;
            for (var i = 1; i <= kana.Length; i++)
            {
                // 打った対になる記号は、1 つずつの文節にする (変換で記号の幅を選び直すとき、対の相手を同じ幅にする: Choose)
                if (i < kana.Length && keep[i] == keep[start] && !(keep[i] && (NotationRules.IsPairedSymbol(kana[i]) || NotationRules.IsPairedSymbol(kana[i - 1])))) continue;
                var run = kana[start..i];
                // ユーザー辞書に英字のまま登録した読み (zh → ←) はここでも引く
                if (keep[start]) result.Add(new Clause.Japanese(run, Distinct([.. env.Services.UserDictionary?.Lookup(run) ?? [], run, .. env.Services.Candidates?.Lookup(run) ?? [], CompositionText.ToFullWidth(run)])));
                else result.AddRange(ConvertJapaneseSegment(input, env, run, afterEnglish && start == 0, before + string.Concat(result.Select(c => c.First)), zenzai));
                start = i;
            }
            return result;
        }
        return ConvertWithEngine(input, env, kana, afterEnglish, before, zenzai);
    }

    /// <summary>日本語のかなを変換エンジンで文節に区切って変換し、変換エンジンの答えを直す (<see cref="AnswerFixes.Fix"/>)。</summary>
    private static List<Clause> ConvertWithEngine(CompositionInput input, CompositionEnv env, string kana, bool afterEnglish, string before, bool zenzai)
    {
        var result = Engine(env, kana, before, zenzai);
        IReadOnlyList<ConversionClause> parts = result ?? [.. SplitAtMarks(new ConversionClause(kana, kana))];
        var context = new AnswerContext(CueBefore(env) + EnglishInComposition(input, env), env.Context().FollowingText ?? "", env.Context().PrecedingText ?? "", afterEnglish, TypedLetterOrDigit(input),
            ContextRule: (reading, surrounding, text) => env.Services.ContextRules?.Choose(reading, surrounding, text, t => Standalone(env, t)),
            Learned: env.Learning.LearnedConversion,
            UserWords: reading => env.Services.UserDictionary?.Lookup(reading) ?? [],
            IsListedReading: reading => env.Services.Candidates?.Contains(reading) == true,
            Convert: (reading, text) => Convert(env, reading, text, zenzai),
            StartsWithSuruForm: reading => WordJudge.SuruForms.Any(reading.StartsWith));
        return [.. AnswerFixes.Fix(parts, kana, before, context).Select(a => (Clause)new Clause.Japanese(a.Reading, [.. a.Candidates])
        {
            EngineAnswer = a.Engine, Zenzai = a.Zenzai,
            EngineCandidates = result is not null ? a.EngineCandidates ?? [] : null,
        })];
    }

    /// <summary>打ったものに英数字があるか (打った記号を戻すか決める <see cref="AnswerFixes"/>・<see cref="KeepTypedSymbols"/> が見る。ライブ変換の控えの key にも入れる)。</summary>
    private static bool TypedLetterOrDigit(CompositionInput input) => input.Text.TypedRaw.Any(char.IsLetterOrDigit);

    /// <summary>1 つの文節の最初の候補を決める所 (Reconvert・WholeClause) の最後に呼ぶ。打った記号を最初の候補に戻す (<see cref="AnswerFixes.KeepTypedSymbols"/>)。</summary>
    private static Clause KeepTypedSymbols(CompositionInput input, Clause clause, string reading)
    {
        if (!TypedLetterOrDigit(input)) return clause;
        var answer = new FixedAnswer(reading, clause.Engine ?? clause.First, clause.Built, clause.ZenzaiText);
        if (AnswerFixes.KeepTypedSymbols([answer], reading) is not [var kept] || ReferenceEquals(kept, answer)) return clause;
        return clause is Clause.Japanese japanese ? japanese with { Built = [.. kept.Candidates], Zenzai = kept.Zenzai } : clause with { Built = [.. kept.Candidates] };
    }

    /// <summary>
    /// 確定し直しで英語に戻さない、する活用のローマ字。
    /// sure は make sure で英文に直す必要があるので入れない (すれ と読めても除外)。
    /// </summary>
    private static readonly HashSet<string> SuruRomajiKeepJapanese =
        ["site", "sita", "suru", "shite", "shita", "shimasu", "shinai", "shiyou", "shiro", "sezu"];

    internal static bool IsSuruRomajiKeepJapanese(CompositionEnv env, string raw)
    {
        var lower = raw.ToLowerInvariant();
        if (!SuruRomajiKeepJapanese.Contains(lower)) return false;
        var reading = env.Detector.Romaji.ConvertLenient(lower, final: true);
        return WordJudge.IsSuruForm(reading);
    }

    /// <summary>
    /// 打った記号の文節 (対になる記号・句読点・全角にした記号) の最初の候補を、打っている間の表示と同じ形にする
    /// (英語を囲む記号の間の句読点と記号は、打った半角のまま: "google."・(Go!))。
    /// 形は文の並び全体で決まる (<see cref="NotationRules.Show"/>。"google" の " は半角、「きょう」の [ は「) ので、文節の並びの文字をつないで決める。
    /// chosen は、ユーザーが選び直した文節の文字 (選び直した記号の形に、対の相手を合わせる)。
    /// </summary>
    private static List<Clause> WithSymbolWidths(CompositionInput input, CompositionEnv env, IReadOnlyList<Clause> clauses, Func<Clause, string?>? chosen = null)
    {
        bool Decides(Clause c) => chosen?.Invoke(c) is null && c is Clause.Japanese && (IsPairedSymbol(c) || IsTypedSymbols(c));
        if (!clauses.Any(Decides)) return [.. clauses];
        var state = CompositionText.Read(input.Text, env);
        var parts = clauses.Select(c => !Decides(c) ? CompositionPresentation.Candidate(c, chosen?.Invoke(c) ?? c.First)
            : IsPairedSymbol(c) ? ComposedText.Reading(c.Reading) : ComposedText.Converted(c.Reading, c.Reading)).ToList();
        var shown = NotationRules.Show(ComposedText.Concat(parts), CompositionText.TypedForNotation(state), CompositionText.Symbols(state)).Text;
        // 文節ごとに切り分けるので、表記の規則は文字の数を変えない
        if (shown.Length != parts.Sum(p => p.Length)) throw new InvalidOperationException($"記号の形を決めたら文字の数が変わった: {string.Concat(parts.Select(p => p.Text))} → {shown}");
        var result = new List<Clause>();
        var offset = 0;
        for (var i = 0; i < clauses.Count; i++)
        {
            var text = shown.Substring(offset, parts[i].Length);
            offset += parts[i].Length;
            result.Add(Decides(clauses[i]) && text != clauses[i].First ? Prefer(clauses[i], text) : clauses[i]);
        }
        return result;
    }

    /// <summary>
    /// 句読点か、日本語の中で全角にした記号 (！ ？) だけの文節で、最初の候補が読みのままか、打っている間の表示と同じ半角に決めたものか。
    /// 変換エンジン・学習で選んだ別の記号は変えない。
    /// </summary>
    private static bool IsTypedSymbols(Clause clause) =>
        clause.Reading.Length > 0 && clause.Reading.All(c => ComposedText.IsMark(c) || c is >= '！' and <= '～' && !char.IsLetterOrDigit(c)) &&
        (clause.First == clause.Reading || clause.First == CompositionText.SymbolsToHalfWidth(clause.Reading).Replace('、', ',').Replace('。', '.'));

    private static Clause Prefer(Clause clause, string text) => clause with { Built = [text, .. clause.Built.Where(c => c != text)] };

    /// <summary>
    /// 日本語の文節に候補を足す (Space で変換を始めたとき。ライブ変換の表示は最初の候補だけを使うので足さない)。
    /// 候補は <see cref="JapaneseCandidates"/> の順で、文節を作るときに選び直した候補 (文脈の手がかり・学習など) は先頭のまま。
    /// </summary>
    private static Clause AddCandidates(CompositionEnv env, Clause clause)
    {
        if (clause.Engine is not { } engine) return clause;
        var chosen = clause.Built;
        return clause with { Built = [.. chosen, .. JapaneseCandidates(env, clause.Reading, engine, null, zenzai: false).Where(c => !chosen.Contains(c))] };
    }

    /// <summary>
    /// 文節の候補: 文の中での変換結果 → その文節だけでの変換結果 → 補助辞書の同音異義語 → ひらがな → 全角カタカナ → 半角カタカナ
    /// → 分野の辞書の語 → 絵文字・顔文字 (逆順)。
    /// 分野の辞書の語 (病名・駅名など) は、使わない人には要らない候補なので、ふだんの候補 (変換エンジンの候補・ひらがな・カタカナ) を
    /// 1 つも後ろに押さないよう、その後ろに並べる。こうすれば誰にとっても困らないので、分野ごとに外す設定は作らない (#1650)。
    /// 絵文字・顔文字は最後に逆順で並べるので、変換してすぐ ↑ を押すと、いちばんよく使う絵文字 (えがお → 😊) になる (issue #133)。
    /// </summary>
    /// <param name="before">文の中での変換結果 (inContext) が無いときに、その読みだけの変換に渡す文脈 (<see cref="SegmentBefore"/>)。inContext があれば null。</param>
    private static List<string> JapaneseCandidates(CompositionEnv env, string reading, string? inContext, string? before, bool zenzai)
    {
        // 文の中での変換結果が無いとき (文節の区切りを変えた・英語の文節をローマ字として読んだ) は、その読みだけの変換が最初の候補になるので、Zenzai も使う (Convert)
        var standalone = inContext is null ? Convert(env, reading, before, zenzai) : Standalone(env, reading);
        return CandidateList(env, reading, inContext, standalone);
    }

    /// <summary>
    /// 日本語の文節の候補の並び。inContext は文の中での変換結果、standalone はその読みだけの変換 (どちらも無ければ null)。
    /// ここでは変換エンジンに頼まない (入力中の候補も、この並びに変換エンジンの候補を足して作る: <see cref="BuildTypingConversion"/>)。
    /// </summary>
    private static List<string> CandidateList(CompositionEnv env, string reading, string? inContext, string? standalone)
    {
        var katakana = CompositionText.ToKatakana(reading);
        // ユーザー辞書に登録した単語は、文の中での変換結果の次に出す (文節の区切りを変えて読みが一致したときなど)。
        return DistinctShown(env, reading, english: false, [inContext, .. env.Services.UserDictionary?.Lookup(reading) ?? [], standalone, .. env.Services.Candidates?.LookupWords(reading) ?? [],
            reading, katakana, CompositionText.ToHalfWidthKatakana(katakana), .. env.Services.Candidates?.LookupDomain(reading) ?? [], .. EmojiBlock(env, reading)]);
    }

    /// <summary>
    /// 入力欄に出る文字 (<see cref="NotationRules.Write"/>) が同じ候補は、最初の 1 つだけ残す。「，．」の設定では、打った 、 の候補と、変換エンジンが返す ， の候補が同じ ， になる。
    /// 変換エンジンの候補が入る所 (この関数を呼ぶ所) だけで重複を消す。
    /// </summary>
    private static List<string> DistinctShown(CompositionEnv env, string reading, bool english, IEnumerable<string?> candidates)
    {
        var shown = new HashSet<string>(StringComparer.Ordinal);
        return [.. candidates.OfType<string>().Where(c => c.Length > 0 && shown.Add(NotationRules.Write(english ? ComposedText.English(c) : ComposedText.Converted(reading, c), env.Settings.Punctuation)))];
    }

    /// <summary>絵文字・顔文字の候補を、最後に並べる順 (逆順: いちばんよく使うものが最後) で。</summary>
    private static IEnumerable<string> EmojiBlock(CompositionEnv env, string reading) =>
        (env.Services.Candidates?.LookupEmoji(reading) ?? []).Reverse();

    /// <summary>
    /// 絵文字・顔文字の候補を候補の一覧の最後に移す (英訳・打ったままの英字を足した後に呼ぶ)。
    /// 変換エンジンが最初の候補に絵文字を返したときなど、今選んでいる候補は動かさない。
    /// </summary>
    private static Clause MoveEmojiLast(CompositionEnv env, Clause clause)
    {
        var block = EmojiBlock(env, clause.Reading).Where(e => clause.Built.Skip(1).Contains(e)).ToList();
        if (block.Count == 0) return clause;
        return clause with { Built = [.. clause.Built.Where(c => !block.Contains(c)), .. block] };
    }

    /// <summary>英語の文節の候補: 書き換えた形 (iPhone など自動で大文字小文字を直す固有名詞) → 打ったまま → 固有名詞の正しい形 → 先頭だけ大文字 → すべて大文字 → 全角。</summary>
    private static List<string> EnglishCandidates(CompositionEnv env, Rewritten word)
    {
        var raw = word.Original[0].Text;
        var canonical = env.Detector.ProperNouns.Canonical(raw.ToLowerInvariant());
        var capitalized = raw.Length > 0 ? char.ToUpperInvariant(raw[0]) + raw[1..] : raw;
        return Distinct([.. word.Candidates, canonical, capitalized, raw.ToUpperInvariant(), CompositionText.ToFullWidth(raw)]);
    }

    /// <summary>英語と判定した語を、ローマ字として読んだかな (go → ご)。読み切れなければ null。</summary>
    private static string? RomajiReading(CompositionEnv env, string raw)
    {
        // 大文字だけで打った語 (TEN) は、最後の n を ん と読む (TEN → てん: issue #833)。小文字の英文の中の語 (pen) は日本語にしない
        var finalN = raw.All(char.IsAsciiLetterUpper);
        if (env.Detector.Romaji.AnalyzeFragment(raw.ToLowerInvariant()) is not { IsValid: true } analysis || analysis.Partial != "" && !(finalN && analysis.Partial == "n") ||
            analysis.Kana.Length == 0 && analysis.Partial.Length == 0) return null;
        return analysis.Kana + (analysis.Partial == "n" ? "ん" : "");
    }

    /// <summary>日本語の候補 (かな・漢字) か。英語の文節で選ばれたら、その語を日本語として覚える。</summary>
    internal static List<string> Distinct(params string?[] candidates)
    {
        var list = new List<string>();
        foreach (var candidate in candidates)
        {
            if (!string.IsNullOrEmpty(candidate) && !list.Contains(candidate)) list.Add(candidate);
        }
        return list;
    }

    /// <summary>候補の一覧の次 (前) のページの最初の候補を選ぶ。最後のページの次は最初のページに戻る。</summary>
    internal static Conversion NextCandidatePage(CompositionInput input, Conversion conversion, CompositionEnv env, int step)
    {
        if (!conversion.SelectedClause.IsEnglish) conversion = ExpandSelected(conversion, env);
        var clause = conversion.SelectedClause;
        var candidates = clause.Candidates;
        var pages = (candidates.Count + CandidatePageSize - 1) / CandidatePageSize;
        if (pages <= 1) return conversion;
        var page = (Math.Max(0, clause.Index) / CandidatePageSize + step + pages) % pages;
        return Choose(input, conversion, env, candidates[page * CandidatePageSize]);
    }

    internal static Conversion NextCandidate(CompositionInput input, Conversion conversion, CompositionEnv env, int step)
    {
        conversion = ExpandSelected(conversion, env);
        var clause = conversion.SelectedClause;
        var candidates = clause.Candidates;
        return Choose(input, conversion, env, candidates[(clause.Index + step + candidates.Count) % candidates.Count]);
    }

    /// <summary>
    /// 選んでいる文節で text を選び直す (確定したら学習する)。打った対になる記号の文節なら、選び直していない対の相手を同じ形にする
    /// (" を半角にしたら閉じの ” も "、″ のような組の決まらない形なら相手は初めの形: <see cref="NotationRules.Show"/>)。
    /// </summary>
    internal static Conversion Choose(CompositionInput input, Conversion conversion, CompositionEnv env, string text)
    {
        var clause = conversion.SelectedClause;
        conversion = conversion.WithEdit(clause.Clause, clause.Edit with { Choice = text, Changed = true });
        if (!IsPairedSymbol(clause.Clause)) return conversion;
        var edits = conversion.Edits;
        var clauses = conversion.Clauses;
        var decided = WithSymbolWidths(input, env, clauses, c => edits.Of(c).Choice);
        for (var i = 0; i < clauses.Count; i++)
            if (!ReferenceEquals(decided[i], clauses[i])) conversion = conversion.Replace(clauses[i], decided[i]);
        return conversion;
    }

    /// <summary>
    /// 候補の一覧で、ユーザー辞書・同梱の辞書 (candidates.txt・brands.txt) の語のうち、読み (かな) の候補より前にある最後のものの位置。
    /// 無ければ 0 (最初の候補)。読みより後ろに回した辞書の語 (記号の 、 など) は数えない。
    /// </summary>
    private static int DictionaryWordsEnd(CompositionEnv env, IReadOnlyList<string> candidates, string reading)
    {
        var kana = IndexOf(candidates, reading);
        var limit = kana < 0 ? candidates.Count : kana;
        var words = (env.Services.UserDictionary?.Lookup(reading) ?? []).Concat(env.Services.Candidates?.LookupWords(reading) ?? []);
        return Math.Max(0, words.Select(word => IndexOf(candidates, word)).Where(index => index < limit).DefaultIfEmpty(-1).Max());
    }

    /// <summary>
    /// 変換中に文節を選んだときに、変換エンジンの候補の一覧 (はし → 橋 端 箸 …) を足す。
    /// 日本語の文節は、最初の候補とユーザー辞書・同梱の辞書の語の後ろに足す (DictionaryWordsEnd)。
    /// 英語の文節は、ローマ字として読んだかなで一覧を引き、かなの候補 (go → ご) の後ろに足す。
    /// 打つたびには呼ばない (時間がかかることがあるため。ライブ変換では呼ばない)。今選んでいる候補はそのまま選んだ状態にする。
    /// </summary>
    internal static Conversion ExpandSelected(Conversion conversion, CompositionEnv env)
    {
        var clause = conversion.SelectedClause;
        if (clause.Expansion is not null) return conversion;
        var expanded = Expand(env, conversion, clause);
        // 選んでいた候補が並びから消えたら (入力欄に出る文字が同じ候補をまとめた: DistinctShown)、最初の候補を選ぶ
        return clause.Edit.Choice is { } choice && !expanded.SelectedClause.Candidates.Contains(choice)
            ? expanded.WithEdit(clause.Clause, clause.Edit with { Choice = null })
            : expanded;
    }

    /// <summary>chosen の文節に、変換エンジンの一覧を入れた並びを持たせた変換 (<see cref="Conversion.Expansions"/>)。</summary>
    private static Conversion Expand(CompositionEnv env, Conversion conversion, ChosenClause chosen, IReadOnlyList<string>? engineCandidates = null)
    {
        // 固定の文節 (ユーティリティ変換の Replace) は候補を足さないので、変換エンジンの一覧も頼まない (候補の一覧は Built のまま)
        if (chosen.Clause is Clause.Fixed) return conversion;
        // 文全体の文節は、文節が 1 つの案のその文節の一覧を先に開いて、その候補を足す
        if (chosen.Clause is Clause.Whole { Alternatives: var alternatives })
        {
            foreach (var only in alternatives.Values.Where(c => c.Count == 1).Select(c => c[0]).Where(c => !conversion.Expansions.ContainsKey(c)))
                conversion = Expand(env, conversion, new ChosenClause(only, ClauseEdit.None, conversion.Expansions));
            chosen = chosen with { Expansions = conversion.Expansions };
        }
        return conversion with { Expansions = conversion.Expansions.SetItem(chosen.Clause, [.. Expanded(env, chosen, engineCandidates)]) };
    }

    /// <summary><see cref="Expand"/> の並び。足す一覧が無ければ今の並び (キーで選んだ一覧に無い形を含む) のまま。</summary>
    private static IReadOnlyList<string> Expanded(CompositionEnv env, ChosenClause chosen, IReadOnlyList<string>? engineCandidates)
    {
        var clause = chosen.Clause;
        var candidates = chosen.Candidates;
        // 文全体の文節は、文節が 1 つの案のその文節の一覧を足す
        if (clause is Clause.Whole whole) return WithSingleClauseCandidates(whole, candidates, chosen.Expansions);
        var more = env.Services.MoreCandidates;
        if (engineCandidates is null && more is null) return candidates;
        var reading = clause.IsEnglish ? RomajiReading(env, clause.Reading) : clause.Reading;
        if (reading is null) return candidates;
        // 変換エンジンの候補は、日本語の文節では、最初の候補とユーザー辞書・同梱の辞書の語の後ろに入れる。
        // 最初の候補のすぐ後ろに入れると、変換エンジンが知っている読みでは、辞書の語が候補の一覧の後ろに押しやられる (saiki → PSYQUI が 58 件中 51 番目: issue #1681)
        var anchor = clause.IsEnglish ? IndexOf(candidates, reading) : Math.Max(DictionaryWordsEnd(env, candidates, reading), clause.Leading - 1);
        if (anchor < 0) return candidates;
        var engine = engineCandidates ?? more!(reading, env.Deadline);
        return DistinctShown(env, clause.Reading, clause.IsEnglish, [.. candidates.Take(anchor + 1), .. engine.Select(c => NormalizeHalfWidth(c, reading)), .. candidates.Skip(anchor + 1)]);
    }

    private static int IndexOf(IReadOnlyList<string> candidates, string text)
    {
        for (var i = 0; i < candidates.Count; i++)
        {
            if (candidates[i] == text) return i;
        }
        return -1;
    }

    /// <summary>
    /// Shift+→ / Shift+←: 選択中の文節を 1 文字伸ばす / 縮める。はみ出した・空いた分は次の文節とやり取りし、
    /// 変わった文節は読みから変換し直す。
    /// 英語の文節との区切りを動かすときは、英語の文節を打ったローマ字のかなで日本語の文節に読み直してからやり取りする
    /// (みー|thin|ぐ の みー を伸ばす → みーて|ぃん|ぐ)。縮めて空いた分は、後ろが英語の文節なら英語の文節はそのままにして間に新しい文節を作る。
    /// </summary>
    internal static Conversion Resize(CompositionInput input, Conversion conversion, CompositionEnv env, int delta)
    {
        conversion = SplitWholeSentence(conversion with { Edits = conversion.Edits with { Resized = true } });
        var clauses = conversion.Clauses.ToList();
        var selected = conversion.Selected;
        var current = clauses[selected];
        // ユーティリティ変換の Replace の文節 (空の括弧のペアなど) は、1 つの単位として選んで確定する。
        if (current is Clause.Fixed) return conversion;
        var next = selected + 1 < clauses.Count ? clauses[selected + 1] : null;
        // 区切りを動かせないときは、英語の文節を読み直さずにそのままにする
        if (current.IsEnglish && !CanReadAsJapanese(current)) return conversion;
        // 打った句読点と対になる記号は、いつもそれだけの文節 (SplitAtMarks・ConvertJapaneseSegment) のままにする
        if (IsMarks(current) || IsPairedSymbol(current) || delta > 0 && next is not null && (IsMarks(next) || IsPairedSymbol(next))) return conversion;
        if (delta > 0 && (next is null || next.IsEnglish && !CanReadAsJapanese(next))) return conversion;
        if (delta < 0 && (current.IsEnglish ? current.Kana! : current.Reading).Length <= 1) return conversion;

        if (current.IsEnglish)
        {
            ReadAsJapanese(input, clauses, conversion, env, selected);
            current = clauses[selected];
        }
        if (delta < 0 && next is not null && (IsMarks(next) || IsPairedSymbol(next))) next = null;
        if (next is { IsEnglish: true })
        {
            if (delta < 0) next = null;
            else
            {
                ReadAsJapanese(input, clauses, conversion, env, selected + 1);
                next = clauses[selected + 1];
            }
        }

        if (delta > 0)
        {
            var rest = next!.Reading[1..];
            Reconvert(input, clauses, conversion, env, selected, current.Reading + next.Reading[0]);
            if (rest.Length == 0) clauses.RemoveAt(selected + 1);
            else Reconvert(input, clauses, conversion, env, selected + 1, rest);
        }
        else
        {
            var moved = current.Reading[^1];
            var nextReading = moved + (next?.Reading ?? "");
            if (next is null) clauses.Insert(selected + 1, new Clause.Japanese(nextReading, []));
            Reconvert(input, clauses, conversion, env, selected, current.Reading[..^1]);
            Reconvert(input, clauses, conversion, env, selected + 1, nextReading);
        }
        // 読み直した文節の打った記号の幅も、文節を作るときと同じく並び全体で決める
        var decided = WithSymbolWidths(input, env, clauses);
        for (var i = 0; i < clauses.Count; i++)
            if (!conversion.Clauses.Contains(clauses[i])) clauses[i] = decided[i];
        var reconverted = clauses.Where(c => !conversion.Clauses.Contains(c)).ToHashSet();
        return RestoreRaw(input, conversion with { Clauses = clauses }, env, reconverted);
    }

    /// <summary>
    /// 文節の区切りを動かすと Reconvert が Raw を消すので、文節ごとの打った英字を取り直す (F9 / F10 が選んだ文節だけに効くのに要る)。
    /// 英語の文節は Kana (打った英字をローマ字として読んだかな) の長さ分、日本語の文節は Reading の長さ分を、文全体のかなの上で数える。
    /// 英語の文節に Kana が無い (保護区間など) ときは位置が決まらないので、取り直さない。
    /// 読み直した文節 reconverted には、打った英字が決まってから、文節を作るときと同じ候補 (<see cref="WithTypedCandidates"/>) を足す。
    /// </summary>
    private static Conversion RestoreRaw(CompositionInput input, Conversion conversion, CompositionEnv env, HashSet<Clause> reconverted)
    {
        var clauses = conversion.Clauses;
        var raws = clauses.Any(c => c.IsEnglish && c.Kana is null) ? null
            : CompositionText.RawForKanas(CompositionText.Read(input.Text, env), env, [.. clauses.Select(c => c.IsEnglish ? c.Kana! : c.Reading)]);
        for (var i = 0; i < clauses.Count; i++)
        {
            var clause = raws is not null && !clauses[i].IsEnglish ? clauses[i] with { Raw = raws[i] } : clauses[i];
            if (reconverted.Contains(clauses[i])) clause = WithTypedCandidates(input, env, clause);
            if (clause.Raw != clauses[i].Raw || !clause.Built.SequenceEqual(clauses[i].Built) || !clause.Translations.SetEquals(clauses[i].Translations))
                conversion = conversion.Replace(clauses[i], clause);
        }
        return conversion;
    }

    /// <summary>英語の文節を、打ったローマ字のかなを読みにした日本語の文節に置き換える。かなに読めない英字だけ (xyz) なら置き換えずに false。</summary>
    private static bool ReadAsJapanese(CompositionInput input, List<Clause> clauses, Conversion conversion, CompositionEnv env, int index)
    {
        if (!CanReadAsJapanese(clauses[index])) return false;
        clauses[index] = new Clause.Japanese(clauses[index].Kana!, []);
        Reconvert(input, clauses, conversion, env, index, clauses[index].Reading);
        return true;
    }

    private static bool IsMarks(Clause clause) => !clause.IsEnglish && clause.Reading.All(ComposedText.IsMark);

    private static bool CanReadAsJapanese(Clause clause) => clause is { IsEnglish: true, Kana: { } kana } && kana.Any(KanaChars.IsKana);

    /// <summary>
    /// index の文節を、読み reading だけで変換し直した新しい文節にする (選んでいた候補は引き継がない)。文脈は、変換ボックスの中でその文節より前に見えている文字まで。
    /// 候補の一覧と打った英字は前の読みのものなので持たない (一覧は文節を選んだときに新しい読みで取り直し、英字は RestoreRaw が取り直す)。
    /// </summary>
    private static void Reconvert(CompositionInput input, List<Clause> clauses, Conversion conversion, CompositionEnv env, int index, string reading)
    {
        var old = clauses[index];
        var before = string.Concat(clauses.Take(index).Select(c => conversion.Chosen(c).Text));
        // 文節の種類と、変換エンジンの答え・注記・学習しない候補などは引き継ぎ、前の読みで決めたもの (打った英字・最初に並ぶ候補・書式・英訳) は持たない
        var clause = old with
        {
            Reading = reading,
            Built = JapaneseCandidates(env, reading, null, SegmentBefore(env, before), zenzai: true),
            Raw = null,
            Leading = 0,
            UtilityRankingKeys = [],
            Translations = [],
        };
        if (env.Learning.LearnedConversion(clause.Reading) is { } learned) clause = Prefer(clause, learned);
        clauses[index] = KeepTypedSymbols(input, clause, clause.Reading);
    }

    /// <summary>変換エンジンで文節に区切って変換する (待つのは env.Deadline まで)。zenzai は Zenzai にも頼むか (<see cref="ConversionRequest.Zenzai"/>)。</summary>
    private static List<ConversionClause>? Engine(CompositionEnv env, string kana, string? before, bool zenzai)
    {
        var request = new ConversionRequest(kana, string.IsNullOrEmpty(before) ? null : before) { Zenzai = zenzai, Deadline = env.Deadline };
        var result = env.Converter.Convert(request);
        return result?.SelectMany(SplitAtMarks).ToList();
    }

    /// <summary>
    /// 変換エンジンの文節を、打った句読点 (読みの 、。) だけの文節とほかの文節に分ける。Mozc は自分で分けるので、分けるのは読み全体で 1 つの文節の Zenzai の答えなど。
    /// 読みと文字の句読点が合わない文節・ユーザー辞書の語 (読みに 、。 を入れて登録した語) は分けない。
    /// </summary>
    internal static IEnumerable<ConversionClause> SplitAtMarks(ConversionClause clause)
    {
        if (clause.UserWord || !clause.Reading.Any(ComposedText.IsMark)) return [clause];
        var (readings, texts) = (Runs(clause.Reading), Runs(clause.Text));
        return readings.Count > 1 && readings.Where(Marks).SequenceEqual(texts.Where(Marks)) && readings.Select(Marks).SequenceEqual(texts.Select(Marks))
            ? readings.Zip(texts, (reading, text) => clause with { Reading = reading, Text = text, Candidates = null })
            : [clause];

        static List<string> Runs(string text) => [.. System.Text.RegularExpressions.Regex.Matches(text, "[、。]+|[^、。]+").Select(m => m.Value)];
        static bool Marks(string run) => ComposedText.IsMark(run[0]);
    }

    /// <summary>読み全体を変換した文字列。変換できなければかなのまま。</summary>
    private static string Convert(CompositionEnv env, string kana, string? before, bool zenzai) =>
        NormalizeHalfWidth(Engine(env, kana, before, zenzai) is { Count: > 0 } clauses ? string.Concat(clauses.Select(c => c.Text)) : kana, kana);

    /// <summary>
    /// 文の中での変換結果がある文節の候補に足す「その読みだけの変換」(前の文脈なし)。Zenzai には頼まない (<see cref="ConversionRequest.Zenzai"/>)。
    /// 最初の候補は文の中での変換結果なので変わらない。
    /// </summary>
    private static string Standalone(CompositionEnv env, string kana) => Convert(env, kana, null, zenzai: false);

    /// <summary>
    /// 同じ変換ボックスの英字の区間 (ph|しけんし の ph)。日本語の区間は区間ごとに変換するので、文脈の手がかりに足す (issue #1276)。
    /// 続いた英字の区間 (gra|ph) は 1 語のままにし、日本語の区間を空白にする (英字の手がかりは英単語の境界で当てるため)。
    /// </summary>
    private static string EnglishInComposition(CompositionInput input, CompositionEnv env) =>
        string.Concat(CompositionText.ConversionSegments(CompositionText.Read(input.Text, env), env).Select(s => s.IsEnglish ? s.Raw : " "));

    /// <summary>
    /// ライブ変換: Space を押したときと同じく、文脈・手がかり辞書・学習を使って、変換していない入力の日本語の区間を文節ごとに変換する。
    /// wait なら変換エンジンの答えを env.Deadline まで待つ (答えを後から受け取れるフロントの確定)。待たないときは、打つたびに呼ばれるので、1 回の入力の間だけ控えを使う。
    /// shownOnly なら変換エンジンに頼まず、控えにある (見せた) 答えだけを使う。控えに無ければかなのまま。
    /// 控えには表示と予測の答えしか入れない前提 (表示しない用途で控えに書くと、見せていない答えから覚えるようになる)。
    /// </summary>
    internal static IReadOnlyList<TypingClause.Japanese> LiveAnswer(CompositionInput input, CompositionEnv env, string kana, bool afterEnglish, string before, bool wait, bool shownOnly = false)
    {
        // 記号 (～ ! ? …) は数えない。かなが短いうちに記号を足しただけで、的外れな漢字にしない (な～～～ が 名～～～ になっていた: issue #505)
        if (!CountsAsLive(kana)) return [new TypingClause.Kana(kana)];
        if (shownOnly) return env.LiveCache.TryGetValue(LiveKey(input, env, kana, afterEnglish, before), out var shown) ? shown : [new TypingClause.Kana(kana)];
        return wait ? Converted(PostProcessJapaneseClauses(ConvertJapaneseSegment(input, env, kana, afterEnglish, before, zenzai: true), env, before)) : LiveClauses(input, env, kana, afterEnglish, before);
    }

    private static List<TypingClause.Converted> Converted(IEnumerable<Clause> clauses) =>
        [.. clauses.Select(c => new TypingClause.Converted(c.Reading, c.Engine, c.First) { Clause = c as Clause.Japanese })];

    /// <summary>
    /// ライブ変換するだけの拍があるか。小書きの母音・拗音は直前のかなと合わせて 1 拍 (きょ・ふゅ・しぃ は 1 拍)、っ・ん・ー は 1 拍と数える。
    /// 1 拍の拗音・外来音を、打っている途中に変換しない (きょ が 虚、ふゅ が フュ になっていた)。
    /// </summary>
    internal static bool CountsAsLive(string kana) =>
        kana.Where((c, i) => KanaChars.IsKana(c) && !(i > 0 && KanaChars.IsSmallKana(c) && KanaChars.IsKana(kana[i - 1]))).Count() >= LiveConversionMinLength;

    // 辞書・学習・変換エンジンは入力の間は変わらない (控えは入力を始めるときに空にする)。打ったものに英数字があるか (KeepTypedSymbols) は入力の途中で変わる
    private static string LiveKey(CompositionInput input, CompositionEnv env, string kana, bool afterEnglish, string before) =>
        string.Join("\u0001", kana, afterEnglish, before, EnglishInComposition(input, env), env.Context().FollowingText, TypedLetterOrDigit(input), env.Settings.KeigoMode ? "1" : "0");

    /// <summary>
    /// ライブ変換の文節 (読み・変換エンジンの答え・学習などで選び直した後の文字)。予測変換で最後の文節を探すときも、同じ打鍵で変換した結果を使う。
    /// 1 キーの表示・確定の文字・予測が同じ読みを何度も頼むので控える。Mozc・Zenzai は最後に頼まれた 1 件だけを処理する (LatestRequestWorker) ので、
    /// 控えずに頼み直すと、変換エンジンへの要求が増えて答えの届く順が変わる。
    /// </summary>
    private static List<TypingClause.Converted> LiveClauses(CompositionInput input, CompositionEnv env, string kana, bool afterEnglish, string before)
    {
        var key = LiveKey(input, env, kana, afterEnglish, before);
        if (env.LiveCache.TryGetValue(key, out var cached)) return cached;
        var clauses = Converted(PostProcessJapaneseClauses(ConvertJapaneseSegment(input, env.WithoutWaiting(), kana, afterEnglish, before, zenzai: true), env, before));
        if (env.LiveCache.Count > 256) env.LiveCache.Clear();
        env.LiveCache[key] = clauses;
        return clauses;
    }

    /// <summary>
    /// 変換ボックスの日本語の区間を変換するときの、キャレットの前の文字列: 入力欄のキャレットの前に、変換ボックスの中でその区間より前に出ている文字
    /// (英語の区間は英字のまま) を足したもの (github + にpushした の に は、github の後ろとして変換する)。
    /// </summary>
    internal static string SegmentBefore(CompositionEnv env, string inComposition) => (env.Context().PrecedingText ?? "") + inComposition;

    /// <summary>
    /// 選択中の確定済みの文字と、その読み。ローマ字のまま入った文 (kyouhaiitenki) は、読みにせずにそのまま渡す (Meltype の判定で日本語にする: issue #288)。
    /// 読みの句読点は 、。 にする。
    /// </summary>
    internal static ReconversionSelection? ReconversionSelectionNow(CompositionEnv env)
    {
        if (env.Selection is not { Length: > 0 } text) return null;
        var reading = IsRomajiText(text) ? text : env.ReadingOf(text) is { } read ? NotationRules.Read(read, env.Settings.Punctuation) : null;
        return reading is { Length: > 0 } ? new ReconversionSelection(text, reading) : null;
    }
}
