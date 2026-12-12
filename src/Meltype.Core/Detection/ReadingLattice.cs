// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Buffers;
using System.Numerics;
using Meltype.Libraries.Chars;

namespace Meltype.Detection;

/// <summary>
/// 日英の区切り。日本語の語・英単語・未知語をノードにしたラティスを作り、Viterbi で最小コスト経路を選ぶ。
/// 日本語の語の生起コストは JapaneseLexicon.WordCost と共有する。
///
/// コストで比べない決まり:
/// - 大文字を含む区間は日本語のノードにしない。
/// - 綴りを名指しする条件は持たない。
/// - 知っている英単語は、英単語の書き方の大文字・小文字 (its・Its・ITS・GitHub) のときだけノードにする (iTs は its にしない)。
/// - 1 文字の英単語 (a・i・u・r) は、前後を英字以外で区切ったときだけノードにする。
/// - 自動判定を使わないなら、Shift を押して打った大文字で始まる語だけを英語のノードにする。
/// - 記号・数字の決まり (ドメイン・拡張子・ユーザー名・\ + 英字・- の入った語・数字や記号を含む固有名詞・英文の中の記号) は、コストで比べずにその区間を英語にする。
/// - 技術用語の綴りのすぐ後ろが する の活用 (share|して・make|します) なら、その綴りを日本語の語 (しゃれ・まけ) として読まない (しゃれする・まけします は日本語でない)。ただし一段動詞の使役形 (make|させた) は日本語のまま。
/// - ローマ字入力では 1 文字ずつを区切りの位置にする (単位の途中で区切れる: get|Element、medal|s|ha)。かな入力では打った単位の境目だけ。
/// </summary>
internal sealed class ReadingLattice(WordJudge words, LinkWeights weights)
{
    // ---- 日本語のノードの生起コスト ----
    // 1 文字の語 1.5・付属語 0.8 は JapaneseLexicon.WordCost
    // 日本語の語 (readings.txt・readings-extra.txt と活用した形)・同梱の語句の読み (phrases.txt の どしたの)・
    // ユーザーがかなに直して覚えた語・english.txt の日本語由来の語 (sushi) をローマ字で読んだかな
    private const double JapaneseWordCost = 1;
    // katakana.txt の語 (ほすてぃんぐ) と brands.txt の読み (ぎっとはぶ)。katakana.txt は英単語をカタカナにした語 (アマゾン) が多いので、同じ綴りの英単語 (amazon) に譲る
    private const double KatakanaWordCost = 1.1;
    // readings-rare.txt の語 (JMdict のよく使う語でない語の 3 文字以上の読み: ろんぱ・かんれんづけ・くるまどめ)。
    // 英単語への切り替え (関連|duke = 1 + 1 + 1) より軽く、よく使う語どうしの区切りを割らない重みにする。
    // 1.5 では きょうはい|まげ が きょうは|image より軽くなり、3 では 関連づけ が 関連|duke と同じ重みになる
    private const double RareWordCost = 2.5;
    // readings-rare.txt の 4 文字以下の読み (活用形も含む) は、英単語の一部に重なりやすい (ぜん|ぶち|めにする)。
    // 日本語の前後に打った英単語 (ぜんぶ|time|にする) より軽くせず、未知音 + 英語 (うち|dome = 3) よりは軽くする。
    private const double ShortRareWordCost = 2.9;
    // 語にならないかな 1 音、日本語の中に残る読めない英字 1 文字
    internal const double UnknownKanaCost = 3;
    // 語にならない っ・ー、x で打った小書きの母音が語の 1 音目 (だめ|ぇ)
    internal const double LightKanaCost = 0.5;
    // 辞書に無いカタカナ語の 1 音 (小書きのかなは前のかなと 1 音)。最低でも語にならないかな 1 音の重みにして、
    // 知っている英単語 (deli = 1・日本語の中の deli = 1 + 切り替え) を譲らない
    private const double LoanwordMoraCost = 1;
    // 内閣告示「外来語の表記」の第 1 表・第 2 表で、外来語を書くためだけに使う音。
    // ゔ の行は除く: v は英単語の綴りに多く、ローマ字として読むと ゔ になる (revanced・onvif)
    private static readonly string[] LoanwordSounds =
    [
        "しぇ", "ちぇ", "つぁ", "つぇ", "つぉ", "てぃ", "ふぁ", "ふぃ", "ふぇ", "ふぉ", "じぇ", "でぃ", "でゅ",
        "いぇ", "うぃ", "うぇ", "うぉ", "くぁ", "くぃ", "くぇ", "くぉ", "つぃ", "とぅ", "ぐぁ", "どぅ", "てゅ", "ふゅ",
    ];

    // ---- 英語のノードの生起コスト ----
    // 知っている英単語 (english.txt・固有名詞・english-words.txt)
    private const double KnownEnglishCost = 1;
    // english-readable.txt の語 (open・feature): ローマ字としても読めるが、英語で打つことの多い語
    private const double ReadableEnglishCost = 0.7;
    // ユーザーが英字に直して覚えた語。同じ読みの日本語の語 (sushi = すし、重み 1) より軽くする
    private const double LearnedEnglishCost = 0.7;
    // 小文字の 2 文字以下の知っている英単語 (be・pa・on) に足す。ローマ字の 1 音と同じ綴りなので、辞書にない日本語の語 (すべ・ろんぱ) が
    // 語にならないかな + 短い英単語 + 語にならないかな (す|be|を・ろん|pa) に割れていた。
    // 大文字を含む語 (AI・Go) は日本語のノードと取り合わないので足さない。覚えた語にも足さない
    private const double ShortEnglishCost = 1;
    // 知らない英字 (ローマ字として読めない所: pwd) 1 文字
    private const double UnknownLetterCost = 1.5;
    // 入力の最後の、知っている英単語の頭 (insta)。英単語 + 日本語 1 音 (ins + た) より軽く、日本語の語より重い
    private const double EnglishPrefixCost = 2.5;
    // ローマ字として読める知らない語 + . + ドメイン・拡張子 (hoge.io・llama.cpp) をまとめた区間は、知っている英単語の重み + 最後の . より前の英字 1 文字ごとにこの重み
    // (前が長いほど、句点の後ろの日本語 junbigadekita.|deha と読む方が自然になる)。
    // . でつないだ名前 (tokyo.guide.jp) の途中の語にも掛ける。最初の . の前だけに掛けると、句点で区切った文 (majinyuuryoku.oyayubisifuto.kanany) を
    // 打ちかけの最後の語 1 つで区間ごと英語にしていた (#1923)
    private const double ReadableDomainLetterCost = 0.25;
    // 知らない語の大文字 1 文字
    private const double UnknownUpperCost = 1;
    // 大文字で始まり 2 文字目が小文字の 3 文字以上の知らない語 (Tanaka・McKinsey) の小文字 1 文字
    private const double NameLetterCost = 0.5;
    // かな入力の 4 文字以上の知っている英単語に足す: 英字のキーで打ったかな (さっき + かく|ちか = that) が日本語の語に読める分を打ち消す。
    // 3 文字以下 (eh・at・id) は日本語の文の一部が英単語になりやすいので付けない
    private const double KanaInputEnglishBias = -1;
    // 変換の候補に出す英語寄りの区切りを作るとき英語のノードごとに足す: 英単語 + 切り替え + 付属語 (midi + か = 2.8) が日本語の語 1 つ (みぢか = 1) より軽くなる
    internal const double LeaningEnglishBias = -2;

    // ---- 連接コスト (重みは LinkWeights) ----
    // 日本語の中の c 行の綴り (ca・ci・cu・ce・co。ch は除く) 1 つ: 日本語を打つときは k を使う
    private const double CRowCost = 0.5;
    // 同じコストなら日本語にする
    private const double EnglishTieBreak = 1e-6;
    // 1 つの候補として見る長さの上限 (ローマ字の文字数)
    private const int MaxSpan = 48;

    // ---- 変換の候補に出す区切りの別案 ----
    // 最も軽い案からこれより重い案は出さない
    private const double AlternativeMargin = 1;
    // (位置, 状態) ごとに残す道の数。日本語の語の区切りだけが違う道 (ぼ|っと・ぼっと) が同じ案になるので、出す案の数より多く残す
    private const int PathsPerState = 8;

    private enum Side : byte { None, Japanese, English, Sentence }

    /// <summary>区切りの 1 つの候補。Kana は日本語の候補の読み。Letters は英字を含む日本語の候補か。Neutral は記号・数字・空白 (言語を切り替えない)。</summary>
    private readonly record struct LatticeEdge(int Start, int End, bool English, string Kana, bool Letters, bool Particle, bool Neutral = false, bool Name = false);

    private sealed record LatticeNode(double Cost, LatticeNode? Previous, LatticeEdge Edge);

    /// <summary>
    /// 状態: 直前の言語 (Side)・直前の日本語の候補が名詞に付く付属語か・ここまで英字の日本語が無いか・直前の候補が英語か・直前の候補が っ で終わるか・
    /// 前の英語の文脈 (hello ) からの切り替えをまだ数えていないか。記号・数字の候補は直前の言語を変えない。
    /// </summary>
    private readonly record struct LatticeState(Side Side, bool Particle, bool AllEnglish, bool PreviousEnglish, bool Sokuon = false, bool ContextSwitch = false)
    {
        public const int Count = 128;
        public int Key => (int)Side | (Particle ? 4 : 0) | (AllEnglish ? 8 : 0) | (PreviousEnglish ? 16 : 0) | (Sokuon ? 32 : 0) | (ContextSwitch ? 64 : 0);
        public static LatticeState FromKey(int key) => new((Side)(key & 3), (key & 4) != 0, (key & 8) != 0, (key & 16) != 0, (key & 32) != 0, (key & 64) != 0);
        public bool IsEnglish => Side is Side.English or Side.Sentence;
    }

    /// <summary>コストで比べずに、その区間を英語にする記号・数字の決まり (このクラスの説明の「コストで比べない決まり」)。</summary>
    private enum LexemeRule { None, Dotfile, UserName, Escape, HyphenatedWord, ProperNounWithSymbols, VersionSuffix, MathFunction }

    /// <summary>
    /// 1 つの位置から始まる字句。Rule が None でなければ、End (打った文字の位置) までを英語にする。
    /// DomainEnd はローマ字として読める語 + ドメイン・拡張子の終わり (重みで比べる)、Technical は技術用語の綴り + する の活用の頭。
    /// </summary>
    private readonly record struct Lexeme(LexemeRule Rule, int End, int DomainEnd, bool Technical);

    /// <summary>辺をつなぐときに数える特徴の、1 回ごとの重み。</summary>
    internal LinkWeights Weights { get; } = weights;
    private WordJudge Words => words;
    private double LinkCost(ReadOnlySpan<int> counts)
    {
        var cost = 0.0;
        for (var i = 0; i < counts.Length; i++)
        {
            if (counts[i] != 0) cost += counts[i] * Weights[(LinkFeature)i];
        }
        return cost;
    }

    /// <summary>調べる用 (--segments): 区間分けのたびに、最後の状態ごとの一番軽い道と、候補ごとの重み (+) を 1 行ずつ渡す。* が選んだ道。</summary>
    internal Action<string>? LatticeTrace { get; set; }

    /// <summary>
    /// 区切りの上位 count 案を、軽い順に返す。区間の並びが同じ道 (日本語の語の区切りだけが違う道) は 1 案にまとめる。
    /// count が 2 以上なら、(位置, 状態) ごとに軽い道を <see cref="PathsPerState"/> 個ずつ残す (k-best Viterbi)。最も軽い案から <see cref="AlternativeMargin"/> より重い案は返さない。
    /// </summary>
    /// <param name="reasons">渡したら、選んだ道と、言語の割り当てが違う一番軽い道 (次点) を書く関数を足す (確定のログ用。issue #1644)。
    /// キーを打つたびに呼ばれるので、次点を探して文字列にするのは、ログに書くときだけにする。</param>
    internal List<List<CompositionSegment>> FindSpanAlternatives(Prepared prepared, LanguageLearning learning, IReadOnlyList<CompositionUnit> units, string pending, bool? precedingEnglish, bool? followingEnglish,
        bool manual, bool englishSentence, bool kanaInput, bool punctuateAfterEnglish, bool englishMentions, double englishBias, int count, List<Func<bool, string>>? reasons = null)
    {
        if (prepared.Raw.Length + pending.Length == 0) return [[new CompositionSegment(false, "", "")]];
        using var search = new SpanSearch(this, prepared, learning, units, pending, new SpanConditions(precedingEnglish, manual, englishSentence, kanaInput, punctuateAfterEnglish, englishMentions, englishBias),
            count > 1 ? PathsPerState : 1);
        search.Run();
        return search.Alternatives(followingEnglish, count, reasons);
    }

    /// <summary><see cref="FindSpanAlternatives"/> の引数のうち、道の探し方の条件。</summary>
    private readonly record struct SpanConditions(bool? PrecedingEnglish, bool Manual, bool EnglishSentence, bool KanaInput, bool PunctuateAfterEnglish, bool EnglishMentions, double EnglishBias);

    /// <summary><see cref="FindSpanAlternatives"/> の 1 回分の Viterbi。打った文字の位置ごとの表と、(位置, 状態) ごとの軽い道を持つ。</summary>
    private sealed class SpanSearch : IDisposable
    {
        private readonly ReadingLattice lattice;
        private readonly Prepared prepared;
        private readonly LanguageLearning learning;
        private readonly IReadOnlyList<CompositionUnit> units;
        private readonly string pending;
        private readonly SpanConditions conditions;
        private readonly bool englishLevel;
        private readonly int keep;
        private readonly string text;
        private readonly string lowerText;
        private readonly int length;
        private readonly int unitsEnd;
        // 文字の位置 → その位置から始まる単位 (単位の境目でなければ -1)
        private readonly int[] unitAt;
        // 文字の位置 → その文字を含む単位
        private readonly int[] unitOf;
        // 知らない英字として英語にできる文字 (ローマ字として読めない英字・大文字・打ち終わって読めない入力途中の子音) の数の累積
        private readonly int[] unknown;
        // (位置 * LatticeState.Count + 状態) * keep + 軽い順。ArrayPool から借りて LOH/毎打鍵の確保を避ける
        private readonly LatticeNode?[] best;
        private readonly int bestLength;
        // 位置ごとに到達した状態 (0..63 と 64..127) のビットマスク
        private readonly ulong[] activeLo;
        private readonly ulong[] activeHi;
        private readonly Lexeme[] lexemes;
        private readonly List<(LatticeEdge, double)> japaneseEdgeBuffer = [];
        private readonly List<(LatticeEdge, double)> englishEdgeBuffer = [];

        public SpanSearch(ReadingLattice lattice, Prepared prepared, LanguageLearning learning, IReadOnlyList<CompositionUnit> units, string pending, SpanConditions conditions, int keep)
        {
            this.lattice = lattice;
            this.prepared = prepared;
            this.learning = learning;
            this.units = units;
            this.pending = pending;
            this.conditions = conditions;
            this.keep = keep;
            englishLevel = !conditions.Manual;
            text = prepared.Raw + pending;
            lowerText = text.ToLowerInvariant();
            length = text.Length;
            unitsEnd = prepared.Raw.Length;
            unitAt = new int[length + 1];
            Array.Fill(unitAt, -1);
            for (var k = 0; k < units.Count; k++) unitAt[prepared.RawOffsets[k]] = k;
            unitAt[unitsEnd] = units.Count;
            unitOf = new int[unitsEnd];
            for (var k = 0; k < units.Count; k++)
                for (var p = prepared.RawOffsets[k]; p < prepared.RawOffsets[k + 1]; p++) unitOf[p] = k;
            unknown = CountUnknown();

            bestLength = (length + 1) * LatticeState.Count * keep;
            best = ArrayPool<LatticeNode?>.Shared.Rent(bestLength);
            Array.Clear(best, 0, bestLength);
            activeLo = new ulong[length + 1];
            activeHi = new ulong[length + 1];
            var preceding = conditions.PrecedingEnglish;
            var start = new LatticeState(preceding switch { true => conditions.EnglishSentence ? Side.Sentence : Side.English, false => Side.Japanese, null => Side.None },
                false, true, preceding == true, ContextSwitch: preceding == true);
            best[BestBase(0, start.Key)] = new LatticeNode(0, null, default);
            MarkActive(0, start.Key);

            lexemes = new Lexeme[length];
            for (var p = 0; p < length; p++)
                if (IsBoundary(p)) lexemes[p] = Lex(p);
        }

        public void Dispose()
        {
            Array.Clear(best, 0, bestLength);
            ArrayPool<LatticeNode?>.Shared.Return(best);
        }

        private int BestBase(int position, int key) => (position * LatticeState.Count + key) * keep;

        private void MarkActive(int position, int key)
        {
            if (key < 64) activeLo[position] |= 1UL << key;
            else activeHi[position] |= 1UL << (key - 64);
        }

        private bool IsBoundary(int position) => !conditions.KanaInput || unitAt[position] >= 0 || position == length;

        private int[] CountUnknown()
        {
            var counts = new int[length + 1];
            // 入力途中の子音は、入力中も Enter のときと同じ読みで重みを付ける (表示と確定の区切りを揃える)
            var finalPending = lattice.Words.Romaji.ConvertLenient(pending.ToLowerInvariant(), final: true);
            for (var p = 0; p < length; p++)
            {
                var c = text[p];
                var unreadable = char.IsAsciiLetterUpper(c) ||
                    (p < unitsEnd ? unitAt[p] is var k and >= 0 && prepared.Unreadable[k + 1] > prepared.Unreadable[k] : finalPending.Any(char.IsAsciiLetter));
                counts[p + 1] = counts[p] + (char.IsAsciiLetter(c) && unreadable ? 1 : 0);
            }
            return counts;
        }

        private void Offer(int position, LatticeState state, double cost, LatticeNode from, LatticeEdge edge)
        {
            var key = state.Key;
            var baseIndex = BestBase(position, key);
            var at = keep;
            while (at > 0 && (best[baseIndex + at - 1] is not { } worse || cost < worse.Cost)) at--;
            if (at == keep) return;
            for (var k = keep - 1; k > at; k--) best[baseIndex + k] = best[baseIndex + k - 1];
            best[baseIndex + at] = new LatticeNode(cost, from, edge);
            MarkActive(position, key);
        }

        // [start, end) の中の、ltu・xtu・ltsu・xtsu で打った っ のうち、後ろに入力が続くものの数
        private int SpelledSokuons(int start, int end)
        {
            var count = 0;
            for (var i = start; i + 3 <= end; i++)
            {
                if (lowerText[i] is not ('l' or 'x') || lowerText[i + 1] != 't') continue;
                var tail = lowerText[i + 2] == 's' ? i + 4 : i + 3;
                if (tail <= end && lowerText[tail - 1] == 'u' && tail < length) count++;
            }
            return count;
        }

        // position の英字が、次の文字と同じ子音を重ねたもの (tt の t = っ)
        private bool DoubledAt(int position) => position + 1 < length && char.IsAsciiLetter(text[position]) && lowerText[position + 1] == lowerText[position];

        // 辺をつなぐときに当てはまる特徴を数える。重みは LinkWeight の表だけが持つ (ここでは値を足さない)
        private void CountLinks(LatticeNode from, LatticeState state, LatticeEdge edge, Span<int> counts)
        {
            var japanese = !edge.English && !edge.Neutral;
            if (japanese) CountJapaneseLinks(from, state, edge, counts);
            else if (state.Sokuon) counts[(int)LinkFeature.DanglingSokuon]++;

            if (edge.English) CountEnglishLinks(from, state, edge, counts);
            else if (japanese) CountSwitchesToJapanese(from, state, edge, counts);
        }

        private void CountJapaneseLinks(LatticeNode from, LatticeState state, LatticeEdge edge, Span<int> counts)
        {
            // 子音を重ねて打った っ は、前後をかなに挟まれているときだけ軽い (excelとっpt・cwっで にしない。ltu・xtu で打った っ と、Goって の って は除く)
            if (state.PreviousEnglish && edge.Start > 0 && char.IsAsciiLetterLower(text[edge.Start - 1]) && edge.Kana is [var head, ..] &&
                ("ぁぃぅぇぉ".Contains(head) || "あいうえお".Contains(head) && !"aeiou".Contains(text[edge.Start - 1]))) counts[(int)LinkFeature.VowelAfterEnglish]++;
            if (!edge.Particle && from.Edge.Name && from.Edge.End == edge.Start && edge.Start < length && char.IsAsciiLetterLower(text[edge.Start])) counts[(int)LinkFeature.NameSplit]++;
            counts[(int)LinkFeature.SpelledSokuon] += SpelledSokuons(edge.Start, edge.End);
            if (edge.Kana == "っ" && DoubledAt(edge.Start) && state.Side != Side.Japanese) counts[(int)LinkFeature.DanglingSokuon]++;
            // 語の終わりの っ (ぶっ・まっ) の後ろに、和語では っ の後ろに来ない音 (濁音・な行・あ行など) で始まる付属語が続く (ぶっ|が):
            // 英単語の最後の子音を重ねて読んだ切り間違い (bug|が)。付属語でない語 (せっ|ど・ぶっ|ぢずむ) は、読みが辞書に無い外来語の
            // 途中のことがあるので数えない。付属語の だ が続く外来語 (ぶっだ) は、読みを辞書に入れて 1 語にする
            if (edge.Particle && from.Edge is { English: false, Neutral: false, Kana: [_, .., 'っ'] } && from.Edge.End == edge.Start && edge.Kana is [var after, ..] &&
                NoSokuonBefore.Contains(after)) counts[(int)LinkFeature.DanglingSokuon]++;
        }

        private void CountEnglishLinks(LatticeNode from, LatticeState state, LatticeEdge edge, Span<int> counts)
        {
            var betweenLetters = edge.Start > 0 && char.IsAsciiLetter(text[edge.Start - 1]) && char.IsAsciiLetter(text[edge.Start]);
            if (state.Side == Side.Japanese && betweenLetters && IsSandwiched(from, edge.Start)) counts[(int)LinkFeature.Sandwich]++;
            if (state.Side == Side.Japanese && (!state.Particle || ParticleSplitsEnglish(from.Edge, edge))) counts[(int)LinkFeature.Switch]++;
            if (state.IsEnglish && betweenLetters) counts[(int)LinkFeature.AdjacentEnglish]++;
        }

        private void CountSwitchesToJapanese(LatticeNode from, LatticeState state, LatticeEdge edge, Span<int> counts)
        {
            if (state.Side == Side.Sentence) counts[(int)LinkFeature.SentenceSwitch]++;
            // 3 文字以上の英単語の後ろの、助詞と同じかなで始まる語 (java|のこ・java|でかく) も、助詞からの切り替えと同じ重みにする
            // (日本語の道だけが の|こ を のこ にまとめられて、英語が負ける。so|ですか・ma|のなか のような 2 文字の語は除く)
            // 2 文字以下の小文字の英単語 (pa・be) の後ろの付属語も切り替えと同じ重みにする。ローマ字の 1 音と同じ綴りなので、
            // 辞書にないかなの語の頭 (ぱさちき) が 短い英単語 + 付属語 (pa|さ|ちき) に割れていた (#2552)
            else if (state.IsEnglish && (!edge.Particle || IsShortReadableEnglish(from.Edge)) &&
                     !(edge.Kana.Length > 1 && NounParticles.Contains(edge.Kana[..1]) && from.Edge.English && from.Edge.End - from.Edge.Start >= 3)) counts[(int)LinkFeature.Switch]++;
            // 前の英語の文脈からの切り替えは、英語の語から始めた道も最初の日本語で数える (hello + sushi|が を すしが と同じ重さの差で比べる)
            if (state.ContextSwitch && edge.Start > 0) counts[(int)(conditions.EnglishSentence ? LinkFeature.SentenceSwitch : LinkFeature.Switch)]++;
        }

        // 付属語の綴りと後ろの英単語を合わせると 1 つの英単語になる (de|bug = debug・de|ploy = deploy)。付属語からの切り替えを数えないと、
        // 名詞 + 付属語 + 英単語の切れ端 (あした|で|bug) が 名詞 + 切り替え + 英単語 (あした|debug) より軽くなる。
        // 合わせた綴りは english.txt の語だけを見る。english-words.txt の語 (devote) まで見ると、付属語 + 英単語 (GitHub|で|vote) が割れなくなる
        private bool ParticleSplitsEnglish(LatticeEdge particle, LatticeEdge english)
        {
            if (particle is not { English: false, Neutral: false, Particle: true } || particle.End != english.Start) return false;
            var joined = lowerText.AsSpan(particle.Start, english.End - particle.Start);
            for (var i = 0; i < joined.Length; i++)
                if (!char.IsAsciiLetterLower(joined[i])) return false;
            return lattice.Words.IsDictionaryWord(joined);
        }

        // ローマ字として読める綴りだけにする (pc|は は英単語のまま)
        private bool IsShortReadableEnglish(LatticeEdge edge) =>
            edge.English && edge.End - edge.Start <= 2 && text[edge.Start..edge.End] is var span && span.All(char.IsAsciiLetterLower) &&
            lattice.Words.Romaji.AnalyzeFragment(span) is { IsValid: true, Partial: "" };

        // 英字 → 日本語 → 英字 と、英字のあいだで区切りなしに戻る (procras|ち|cle)。あいだが付属語を含むとき (excel|と|ppt) は除く。
        // ただし左の英語が接頭辞 (Kilo|へ|arts) か、日本語まで含めて接頭辞になる (Om|に|sphere) なら、付属語でも数える。
        // 接頭辞は後ろの語と 1 語になり、付属語が付かない (#2037)
        private bool IsSandwiched(LatticeNode from, int englishStart)
        {
            var run = from;
            var particle = run.Edge.Particle;
            while (run.Previous is { } previous && !run.Edge.English && !run.Edge.Neutral)
            {
                if (previous.Edge.English || previous.Edge.Neutral) break;
                run = previous;
                particle |= run.Edge.Particle;
            }
            return run.Previous is { Edge.English: true } before && before.Edge.End == run.Edge.Start && run.Edge.Start > 0 && char.IsAsciiLetter(text[run.Edge.Start - 1]) &&
                (!particle || WordJudge.IsEnglishBoundPrefix(lowerText.AsSpan(before.Edge.Start..run.Edge.Start)) || WordJudge.IsEnglishBoundPrefix(lowerText.AsSpan(before.Edge.Start..englishStart)));
        }

        // 辺を通った後の状態 (重みにはかかわらない)。記号・数字の辺は直前の言語を変えない
        private LatticeState Next(LatticeState state, LatticeEdge edge)
        {
            var japanese = !edge.English && !edge.Neutral;
            var next = edge.English
                // 英文の続きの強さは、最初の英語の語までで使い終わる (英文の中の記号では使い終わらない)
                ? new LatticeState(state.Side == Side.Sentence && !char.IsAsciiLetter(text[edge.Start]) ? Side.Sentence : Side.English, false, state.AllEnglish, true, ContextSwitch: state.ContextSwitch)
                : edge.Neutral ? state with { PreviousEnglish = false }
                : new LatticeState(Side.Japanese, edge.Particle && !NeedsInflection(edge.Kana), state.AllEnglish && !edge.Letters, false);
            return next with { Sokuon = japanese && edge.Kana.EndsWith('っ') && DoubledAt(edge.End - 1) };
        }

        private void OfferEdge(LatticeNode from, LatticeState state, LatticeEdge edge, double cost)
        {
            // 活用した形の後ろにしか付かない付属語 (う・た・ん・てる) は、英単語と活用しない語の後ろ (main|ん・まい|ん・のち|てる) と、入力の頭で後ろに続きがあるときは、
            // 語にならないかなとして読む。付属語の軽い重み (0.8) のままだと、ローマ字の途中で英単語を切り出した残り (get|う・hit|う・れ|pro) が語にならないかな 2 音 (げ|つ) より軽くなり、
            // 打った英単語をかなに割った道 (まい|ん|たべた) も英単語 + 切り替え (main|たべた) より軽くなる。
            // 付属語だけを打った入力 (re) は、前に確定した語の続きなので付属語のまま。
            // 接続助詞の し も、未然形の後ろ (あたら|し・うれ|し) では語にならないかなとして読む。助詞の重みのままだと、形容詞の終わりの い を英単語に取った道 (あたら|し|iOS) が形容詞 + 切り替え (あたらしい|OS) より軽くなる。
            // 既知の制限: 未然形の綴りが英単語でもある語 (ため = tame) では、英単語 + し の道が語 + 切り替えより軽くなり、tameshiiOS が tame|し|iOS になる
            if (!edge.English && !edge.Neutral &&
                (JapaneseLexicon.IsInflectionAuxiliary(edge.Kana) &&
                 (state.IsEnglish || state.Side == Side.None && edge.End < length ||
                  from.Previous is not null && from.Edge is { English: false, Neutral: false } && !JapaneseLexicon.CanFollow(from.Edge.Kana, edge.Kana)) ||
                 edge is { Kana: "し", Particle: true } && from.Edge is { English: false, Neutral: false } && JapaneseLexicon.IsIrrealisForm(from.Edge.Kana)))
                cost = UnknownKana(edge.Kana);
            if (edge.English) cost += EnglishTieBreak + conditions.EnglishBias;
            Span<int> counts = stackalloc int[LinkWeights.Count];
            CountLinks(from, state, edge, counts);
            Offer(edge.End, Next(state, edge), from.Cost + cost + lattice.LinkCost(counts), from, edge);
        }

        // 字句の段階: 記号・数字の決まりのうち状態によらないもの (どの道から来ても同じ) を、Viterbi の前に位置ごとに 1 回だけ決める
        private Lexeme Lex(int p)
        {
            var kanaInput = conditions.KanaInput;
            var unit = p < unitsEnd ? unitAt[p] : -1;
            // 技術用語の綴り + する の活用 (share|して・make|します): 日本語の語 (しゃれ・まけ) には する を付けられないので、日本語の候補を出さない
            var technical = !kanaInput && englishLevel && lattice.IsTechnicalWordBeforeSuru(text, p);
            // ローマ字として読める語 + . + ドメイン・拡張子 (llama.cpp・hoge.io): 句点の後ろの日本語 (ryoukaidesu.|deha) と重みで比べる
            var domain = unit >= 0 && !kanaInput && englishLevel ? lattice.ReadableStemDotSuffixEnd(prepared, learning, units, unit, pending) : -1;
            if (unit < 0 || kanaInput) return new(LexemeRule.None, -1, domain, technical);
            var (rule, end) = LexRule(p, unit);
            return new(rule, end, domain, technical);
        }

        // 上から順に、先に当てはまった決まりを使う
        private (LexemeRule Rule, int End) LexRule(int p, int unit)
        {
            if (lattice.LeadingDotfileEnd(prepared, learning, units, unit, pending, conditions.Manual) is >= 0 and var dotfile) return (LexemeRule.Dotfile, dotfile);
            if (UserNameEnd(prepared, units, unit, pending, conditions.EnglishMentions) is >= 0 and var user) return (LexemeRule.UserName, RawEnd(user));
            if (!englishLevel) return (LexemeRule.None, -1);
            if (lattice.EscapeEnd(learning, text, p) is >= 0 and var escape) return (LexemeRule.Escape, escape);
            if (lattice.HyphenatedWordEnd(prepared, learning, units, unit, pending) is >= 0 and var hyphenated) return (LexemeRule.HyphenatedWord, RawEnd(hyphenated));
            if (lattice.ProperNounWithSymbolsEnd(lowerText, p) is >= 0 and var proper) return (LexemeRule.ProperNounWithSymbols, proper);
            if (WordJudge.MathFunctionNameEnd(learning, lowerText, p) is >= 0 and var function) return (LexemeRule.MathFunction, function);
            if (VersionSuffixEnd(units, unit, pending) is >= 0 and var version) return (LexemeRule.VersionSuffix, RawEnd(version));
            return (LexemeRule.None, -1);
        }

        // 単位の番号 end までの、打った文字の位置 (最後の単位までなら、入力途中の子音も含める)
        private int RawEnd(int end) => end == units.Count ? length : prepared.RawOffsets[end];

        public void Run()
        {
            for (var p = 0; p < length; p++)
                if (IsBoundary(p)) Step(p);
        }

        private void Step(int p)
        {
            var lo = activeLo[p];
            var hi = activeHi[p];
            if ((lo | hi) == 0) return;

            japaneseEdgeBuffer.Clear();
            var japanese = lattice.JapaneseEdges(prepared, units, text, p, unitOf, unitsEnd, pending, conditions.KanaInput, japaneseEdgeBuffer);
            englishEdgeBuffer.Clear();
            var english = lattice.EnglishEdges(prepared, learning, text, lowerText, p, unknown, conditions.KanaInput, conditions.Manual, IsBoundary, conditions.PrecedingEnglish == true, englishEdgeBuffer);
            var unit = p < unitsEnd ? unitAt[p] : -1;
            // 記号・数字・空白・z の記号 (zh = ←) の単位: 言語を切り替えない
            LatticeEdge? neutral = unit >= 0 && !IsKanaUnit(units[unit]) && !IsLetterUnit(units[unit])
                ? new LatticeEdge(p, prepared.RawOffsets[unit + 1], false, units[unit].Kana, false, false, true)
                : null;

            ExtendMask(p, unit, lo, 0, japanese, english, neutral);
            ExtendMask(p, unit, hi, 64, japanese, english, neutral);
        }

        private void ExtendMask(int p, int unit, ulong mask, int keyOffset, List<(LatticeEdge, double)> japanese, List<(LatticeEdge, double)> english, LatticeEdge? neutral)
        {
            while (mask != 0)
            {
                var bit = BitOperations.TrailingZeroCount(mask);
                mask &= mask - 1;
                var key = keyOffset + bit;
                var state = LatticeState.FromKey(key);
                var baseIndex = BestBase(p, key);
                for (var s = 0; s < keep; s++)
                {
                    if (best[baseIndex + s] is not { } node) break;
                    Extend(p, unit, node, state, japanese, english, neutral);
                }
            }
        }

        private void Extend(int p, int unit, LatticeNode node, LatticeState state, List<(LatticeEdge, double)> japanese, List<(LatticeEdge, double)> english, LatticeEdge? neutral)
        {
            var (_, forced, domain, technical) = lexemes[p];
            var to = forced;
            // ドメイン・拡張子の . の後ろ (tetr.io、MeltypeTip.dll)
            if (to < 0 && FollowsDomainDot(unit, state) && lattice.DotSuffixEnd(prepared, learning, units, unit, pending) is var suffix && suffix > p) to = suffix;
            if (to > p)
            {
                OfferEdge(node, state, new LatticeEdge(p, to, true, "", false, false), KnownEnglishCost);
                return;
            }
            if (technical)
            {
                // 日本語の候補だけを出さない。英語の候補はそのまま使う (open は english-readable.txt の重み 0.7 のまま)
                foreach (var (edge, cost) in english) OfferEdge(node, state, edge, cost);
                return;
            }
            if (domain > p)
                OfferEdge(node, state, new LatticeEdge(p, domain, true, "", false, false),
                    KnownEnglishCost + ReadableDomainLetterCost * text[p..text.LastIndexOf('.', domain - 1)].Count(char.IsAsciiLetter));
            if (KeepsHalfWidthSymbol(unit, state))
            {
                OfferEdge(node, state, new LatticeEdge(p, p + 1, true, "", false, false), 0);
                return;
            }
            if (neutral is { } symbol) OfferEdge(node, state, symbol, 0);
            // 単位の途中から始まる日本語 (bacon|n + i の ni) は、英語の後ろにだけ続ける。日本語の後ろで単位を分けると、
            // 打った nn (ん) を ん|な と読み直した道が表示どおりの道と同じ重みになり、先に入った ん|な の道が残る (kaizen|nann = かいぜんなん: issue #2526)
            if (!(p < unitsEnd && unitAt[p] < 0 && !node.Edge.English))
                foreach (var (edge, cost) in japanese) OfferEdge(node, state, edge, cost);
            foreach (var (edge, cost) in english) OfferEdge(node, state, edge, cost);
        }

        private bool FollowsDomainDot(int unit, LatticeState state) =>
            unit > 0 && englishLevel && !conditions.KanaInput && units[unit - 1].Raw == "." && state.PreviousEnglish;

        // 英文の中の記号 (, . ! ? -) は半角のまま
        // 日本語の後ろの英単語でも、拡張子・ドメインの前の . (今のAGENTS.md) は半角のまま (#2581)
        private bool KeepsHalfWidthSymbol(int unit, LatticeState state) =>
            unit >= 0 && !conditions.KanaInput && IsAsciiSymbol(units[unit]) && state.PreviousEnglish &&
            (state.AllEnglish || units[unit].Raw == "." && lattice.DotSuffixEnd(prepared, learning, units, unit + 1, pending) > unit + 1) &&
            KeepsPunctuationAfterEnglish(units, unit, pending, conditions.PunctuateAfterEnglish);

        public List<List<CompositionSegment>> Alternatives(bool? followingEnglish, int count, List<Func<bool, string>>? reasons)
        {
            var finals = Finals(followingEnglish);
            LatticeNode? chosen = null;
            var chosenCost = double.MaxValue;
            foreach (var (cost, _, node) in finals)
            {
                if (cost < chosenCost)
                {
                    chosen = node;
                    chosenCost = cost;
                }
            }
            if (lattice.LatticeTrace is { } trace) Trace(trace, followingEnglish, finals, chosen);
            if (reasons is not null && chosen is not null) reasons.Add(recordText => Explain(chosen, chosenCost, finals, text, recordText));
            var alternatives = new List<List<CompositionSegment>> { Path(chosen) };
            foreach (var (cost, _, node) in finals.OrderBy(f => f.Cost))
            {
                if (alternatives.Count >= count || cost > chosenCost + AlternativeMargin) break;
                var segments = Path(node);
                if (!alternatives.Any(a => a.SequenceEqual(segments))) alternatives.Add(segments);
            }
            return alternatives;
        }

        // 最後の状態ごとの道と、入力の後ろの文脈 (followingEnglish) への切り替えを足した重み
        private List<(double Cost, LatticeState State, LatticeNode Node)> Finals(bool? followingEnglish)
        {
            var weights = lattice.Weights;
            var finals = new List<(double Cost, LatticeState State, LatticeNode Node)>();
            CollectFinals(activeLo[length], 0, followingEnglish, weights, finals);
            CollectFinals(activeHi[length], 64, followingEnglish, weights, finals);
            return finals;
        }

        private void CollectFinals(ulong mask, int keyOffset, bool? followingEnglish, LinkWeights weights, List<(double Cost, LatticeState State, LatticeNode Node)> finals)
        {
            while (mask != 0)
            {
                var bit = BitOperations.TrailingZeroCount(mask);
                mask &= mask - 1;
                var key = keyOffset + bit;
                var state = LatticeState.FromKey(key);
                var baseIndex = BestBase(length, key);
                for (var s = 0; s < keep; s++)
                {
                    if (best[baseIndex + s] is not { } node) break;
                    var cost = node.Cost;
                    if (state.Sokuon) cost += weights[LinkFeature.DanglingSokuon];
                    if (followingEnglish == true && state.Side == Side.Japanese && !state.Particle) cost += weights[LinkFeature.Switch];
                    if (followingEnglish == false && state.IsEnglish && node.Edge.English) cost += weights[LinkFeature.Switch];
                    finals.Add((cost, state, node));
                }
            }
        }

        private void Trace(Action<string> trace, bool? followingEnglish, List<(double Cost, LatticeState State, LatticeNode Node)> finals, LatticeNode? chosen)
        {
            trace($"lattice {text} (manual {conditions.Manual}, preceding {conditions.PrecedingEnglish?.ToString() ?? "-"}, following {followingEnglish?.ToString() ?? "-"}, bias {conditions.EnglishBias})");
            for (var p = 0; p < length; p++)
                if (lexemes[p].Rule != LexemeRule.None) trace($"  字句 {p}: {lexemes[p].Rule} ({lexemes[p].End} 文字目まで英語)");
            foreach (var (cost, state, node) in finals.OrderBy(f => f.Cost))
                trace($"  {(node == chosen ? "*" : " ")} {cost:0.00} {state.Side}{(state.Particle ? " particle" : "")}{(state.Sokuon ? " sokuon" : "")}: {DescribePath(node, text, true)}");
        }

        private List<CompositionSegment> Path(LatticeNode? last)
        {
            var edges = new List<LatticeEdge>();
            for (var node = last; node?.Previous is not null; node = node.Previous) edges.Add(node.Edge);
            edges.Reverse();
            return lattice.ToSegments(prepared, text, unitAt, unitsEnd, edges);
        }
    }

    /// <summary>選んだ道と次点の道。次点は、文字ごとの言語 (英語 / 日本語) が選んだ道と違う道のうち一番軽いもの (同じ区切りで状態だけ違う道は比べても意味がない)。</summary>
    private static string Explain(LatticeNode chosen, double chosenCost, List<(double Cost, LatticeState State, LatticeNode Node)> finals, string text, bool recordText)
    {
        var languages = Languages(chosen, text.Length);
        var (runnerCost, _, runner) = finals.Where(f => Languages(f.Node, text.Length) != languages).DefaultIfEmpty().MinBy(f => f.Node is null ? double.MaxValue : f.Cost);
        return $"区切り {DescribePath(chosen, text, recordText)} 計 {chosenCost:0.00}" +
            (runner is null ? "、ほかの区切りなし" : $"、次点 {DescribePath(runner, text, recordText)} 計 {runnerCost:0.00} (差 {runnerCost - chosenCost:0.00})");
    }

    /// <summary>
    /// 道の候補ごとに 言語:打った文字=読み+重み を並べる (EN:google+1 JA:kyouha=きょうは+2)。
    /// 打った文字を出さないなら、文字の代わりに文字数を出す (JA(6)+2)。
    /// </summary>
    private static string DescribePath(LatticeNode node, string text, bool withText)
    {
        var path = new List<string>();
        for (var at = node; at.Previous is { } previous; at = previous)
        {
            var raw = text[at.Edge.Start..at.Edge.End];
            var label = at.Edge.English ? "EN" : at.Edge.Neutral ? "--" : "JA";
            var shown = withText ? $"{label}:{raw}{(at.Edge.Kana.Length > 0 && at.Edge.Kana != raw ? "=" + at.Edge.Kana : "")}" : $"{label}({raw.Length})";
            path.Add($"{shown}+{at.Cost - previous.Cost:0.##}");
        }
        path.Reverse();
        return string.Join(" ", path);
    }

    /// <summary>道が文字ごとに英語 (E) か日本語 (J) か。記号・数字 (-) は言語を変えないので比べない。</summary>
    private static string Languages(LatticeNode node, int length)
    {
        var languages = new char[length];
        for (var at = node; at.Previous is not null; at = at.Previous)
            Array.Fill(languages, at.Edge.English ? 'E' : at.Edge.Neutral ? '-' : 'J', at.Edge.Start, at.Edge.End - at.Edge.Start);
        return new string(languages);
    }

    /// <summary>名詞に付く付属語か (が・を・に・で・する …)。英単語との切り替えの重みを 0 にする。</summary>
    private static bool IsNounParticle(string kana) => NounParticles.Contains(kana) || WordJudge.IsSuruForm(kana) || kana is "し" or "さ" or "せ";

    /// <summary>
    /// 名詞に付く付属語のうち、後ろに活用の続き (る・た・て) が要る形か (させ・られ・してい)。名詞の後ろには付くが、
    /// 後ろに英単語は来ないので、英語への切り替えを軽くしない (させ|taken・してい|run)。
    /// </summary>
    private static bool NeedsInflection(string kana) => kana.Length >= 2 && (kana.EndsWith("させ", StringComparison.Ordinal) || kana.EndsWith("られ", StringComparison.Ordinal) ||
        kana.EndsWith("てい", StringComparison.Ordinal) || kana.EndsWith("でい", StringComparison.Ordinal));

    /// <summary>和語で っ の後ろに来ない音 (濁音・な行・あ行など)。</summary>
    private const string NoSokuonBefore = "あいうえおがぎぐげござじずぜぞだぢづでどなにぬねのばびぶべぼまみむめもやゆよらりるれろわをん";

    private static readonly HashSet<string> NounParticles = ["が", "を", "に", "で", "と", "の", "は", "も", "へ", "や", "から", "まで", "より", "って", "だ", "です", "では"];

    /// <summary>
    /// start から始まる技術用語の綴り (share・make) のすぐ後ろが する の活用 (して・します) か。
    /// その綴りに付属語でない日本語の読み (しゃれ・まけ) があり、日本語由来の語 (ninja) でなければ、
    /// その区間を日本語の語として読まない (issue #1899)。「しゃれする」「まけします」は日本語として成り立たないため。
    /// ただし させ は一段動詞の使役形 (負けさせた・褒めさせて) とも読めるので、読みが一段動詞の語幹なら日本語のまま。
    /// </summary>
    private bool IsTechnicalWordBeforeSuru(string text, int start)
    {
        var runEnd = start;
        while (runEnd < text.Length && char.IsAsciiLetter(text[runEnd])) runEnd++;
        for (var end = start + 1; end < runEnd && end - start <= MaxSpan; end++)
        {
            var word = text.AsSpan(start, end - start);
            // 日本語由来の語 (ninja) は、日本語の読み (にんじゃ) のまま使うことがある
            if (!IsAllAsciiLower(word) || !WordJudge.IsTechnicalEnglishWord(word) || WordJudge.IsJapaneseOriginWord(word)) continue;
            // 日本語の読みがある語だけ (github のように読めない語は、日本語の道がもともと重い)
            if (words.Romaji.ConvertLenient(word.ToString(), final: true) is not { Length: > 0 } reading || !reading.All(KanaChars.IsHiraganaOrLongMark) ||
                JapaneseLexicon.IsFunctionWord(reading)) continue;
            // すぐ後ろが する の活用か (して・します・した …)。し だけは日本語の語の終わり (恩師・分子・如し) と紛れるので除く
            if (words.Romaji.ConvertLenient(text[end..runEnd].ToLowerInvariant(), final: true) is var next && next.All(KanaChars.IsHiraganaOrLongMark) &&
                WordJudge.IsSuruForm(next))
            {
                // 一段動詞の使役形 (負けさせた・褒めさせて) は する の使役形と同じかな。日本語の候補を残す
                if (next.StartsWith("させ", StringComparison.Ordinal) && CommonReadings.IchidanStems.Contains(reading)) continue;
                return true;
            }
        }
        return false;
    }

    /// <summary>かなを、語にならないかなとして読むときの重み (1 音 3、っ・ー は 0.5。小書きのかな ゃ・ぃ は前のかなと 1 音)。</summary>
    private static double UnknownKana(string kana)
    {
        var sum = 0.0;
        for (var i = 0; i < kana.Length; i++)
        {
            var c = kana[i];
            sum += c is 'っ' or 'ー' ? LightKanaCost : i > 0 && KanaChars.IsSmallKana(c) ? 0 : UnknownKanaCost;
        }
        return sum;
    }

    /// <summary>単位の読みがかな (ひらがな・ー) か。</summary>
    private static bool IsKanaUnit(CompositionUnit unit) => unit.Kana.Length > 0 && unit.Kana.All(KanaChars.IsHiraganaOrLongMark);

    /// <summary>ローマ字として読めなかった英字の単位か (zoom の m)。</summary>
    private static bool IsLetterUnit(CompositionUnit unit) => unit.Kana == unit.Raw && unit.Raw.Length > 0 && unit.Raw.All(char.IsAsciiLetter);

    /// <summary>[start, end) の中の、c 行の綴り (ca・ci・cu・ce・co。ch は除く) の数。</summary>
    private static int CRowSpellings(string text, int start, int end)
    {
        var count = 0;
        for (var i = start; i < end; i++)
            if (text[i] == 'c' && (i + 1 >= text.Length || text[i + 1] != 'h')) count++;
        return count;
    }

    private (LatticeEdge Edge, double Cost) JapaneseEdge(int start, int end, string kana)
    {
        var particle = IsNounParticle(kana);
        if (JapaneseLexicon.CommonWordCost(kana) is { } cost) return (new LatticeEdge(start, end, false, kana, true, particle), cost);
        if (CommonReadings.Phrases.Contains(kana) || words.UserJapanese.Contains(kana)) return (new LatticeEdge(start, end, false, kana, true, false), JapaneseWordCost);
        if (CommonReadings.Katakana.Contains(kana) || CommonReadings.Brands.Contains(kana)) return (new LatticeEdge(start, end, false, kana, true, false), KatakanaWordCost);
        // readings-rare.txt の読みは katakana.txt とも重なる (おねしゃす) ので、ほかの一覧の軽い重みを先に使う
        if (JapaneseLexicon.IsRareWord(kana)) return (new LatticeEdge(start, end, false, kana, true, false), kana.Length < 5 ? ShortRareWordCost : RareWordCost);
        return (new LatticeEdge(start, end, false, kana, true, false), double.NaN);
    }

    /// <summary>
    /// start から始まる日本語の候補 (語・語にならないかな 1 音・読めない英字 1 文字)。読みは単位の読み (変換ボックスの表示と同じ) を使う。
    /// ローマ字入力では、英語の候補が単位の途中で終わった所 (medal|s|ha の ha) は、単位の残りをローマ字として読み直す。
    /// 日本語の語は、後ろに英語が続くときは単位の途中で終わってもよい (単位の頭をローマ字として読み直す)。大文字を含む単位は日本語にしない (かな入力を除く)。
    /// </summary>
    private List<(LatticeEdge, double)> JapaneseEdges(Prepared prepared, IReadOnlyList<CompositionUnit> units, string text, int start, int[] unitOf, int unitsEnd, string pending,
        bool kanaInput, List<(LatticeEdge, double)> edges)
    {
        var list = new JapaneseEdgeList(this, text, start, edges);
        // 入力途中の子音 (pending) から始まる
        if (start >= unitsEnd)
        {
            // Shift を押して打った子音 (W) は日本語にしない
            if (text[start..].Any(char.IsAsciiLetterUpper)) return list.Edges;
            if (words.Romaji.ConvertLenient(text[start..].ToLowerInvariant(), final: true) is var tail && tail.All(KanaChars.IsHiraganaOrLongMark)) list.Add(text.Length, tail);
            else list.AddLetter();
            return list.Edges;
        }
        var u = unitOf[start];
        var kana = "";
        if (start == prepared.RawOffsets[u])
        {
            if (IsLetterUnit(units[u]))
            {
                // 読めない英字 (zoom の m・grok の g) は、英字のまま日本語に残せる
                list.AddLetter();
                return list.Edges;
            }
        }
        else
        {
            if (ReadUnitRest(prepared, units, text, start, u, kanaInput) is not { } rest)
            {
                list.AddLetter();
                return list.Edges;
            }
            kana = rest.Kana;
            list.Add(prepared.RawOffsets[rest.Next], kana);
            if (rest.Next == units.Count) AddPending(list, kana, text.Length, unitsEnd, pending);
            u = rest.Next;
        }
        AddWords(list, prepared, units, text, u, kana, unitsEnd, pending, kanaInput);
        if (start == prepared.RawOffsets[unitOf[start]]) AddLoanwords(list, prepared, units, start, u);
        return list.Edges;
    }

    /// <summary>
    /// 辞書に無いカタカナ語 (ゲームのキャラクターの名前 ぶれっでぃ #2740)。外来語の音を含むかなの並びを 1 つの語として読む。
    /// かな 1 音ずつ (3) では、名前の途中の英単語 (ぶ|red|deli) より重くなる。
    /// </summary>
    private static void AddLoanwords(JapaneseEdgeList list, Prepared prepared, IReadOnlyList<CompositionUnit> units, int start, int u)
    {
        var reading = "";
        var hasLoanwordSound = false;
        for (var k = u; k < units.Count && prepared.RawOffsets[k + 1] - start <= MaxSpan && IsKanaUnit(units[k]) && !units[k].Raw.Any(char.IsAsciiLetterUpper); k++)
        {
            reading += units[k].Kana;
            if (!hasLoanwordSound)
                hasLoanwordSound = LoanwordSounds.Any(sound => reading.Contains(sound, StringComparison.Ordinal));
            if (hasLoanwordSound)
                list.Edges.Add((new LatticeEdge(start, prepared.RawOffsets[k + 1], false, reading, true, false),
                    Math.Max(UnknownKanaCost, LoanwordMoraCost * reading.Count(c => !KanaChars.IsSmallKana(c)))));
        }
    }

    /// <summary><see cref="JapaneseEdges"/> が集める、start から始まる日本語の候補。</summary>
    private sealed class JapaneseEdgeList(ReadingLattice lattice, string text, int start, List<(LatticeEdge, double)> edges)
    {
        public List<(LatticeEdge, double)> Edges { get; } = edges;
        /// <summary>まだ 1 音目を足していないか。</summary>
        public bool First { get; private set; } = true;

        public void Add(int end, string reading, bool wordOnly = false)
        {
            var (edge, cost) = lattice.JapaneseEdge(start, end, reading);
            // 数字の直後の助数詞は、連濁・半濁音化した読み (3ぷん・1ぽん) もよく使う語と同じ重みにする
            if (double.IsNaN(cost) && start > 0 && char.IsAsciiDigit(text[start - 1]) && CommonReadings.Counters.Contains(reading)) cost = JapaneseWordCost;
            if (First && !wordOnly)
            {
                // 1 音目は、語にならなくても読める (打っている途中の子音だけなら重み 0)
                // x で打った小書きの母音 (だめ|xe = ぇ) は伸ばす音なので ー と同じ
                var unknownCost = reading.Length == 0 ? 0 : reading is "ぁ" or "ぃ" or "ぅ" or "ぇ" or "ぉ" && text[start] == 'x' ? LightKanaCost : UnknownKana(reading);
                cost = double.IsNaN(cost) ? unknownCost : Math.Min(cost, unknownCost);
                First = false;
            }
            if (!double.IsNaN(cost)) Edges.Add((edge, cost + CRowCost * CRowSpellings(text, start, end)));
        }

        /// <summary>する の活用を打っている途中 (commit|す) を、入力の最後までの名詞に付く付属語にする。</summary>
        public void AddSuruPrefix(string kana) => Edges.Add((new LatticeEdge(start, text.Length, false, kana, true, true), JapaneseWordCost));

        public void AddLetter()
        {
            if (!char.IsAsciiLetterLower(text[start])) return;
            // かなか ? ! の後ろで語の終わりまで続く w は笑い (きた|w・ほんとw？|w)。知らない英字と同じ重みで、日本語のまま置ける
            var length = text.Length;
            var laughter = start;
            while (laughter < length && text[laughter] == 'w') laughter++;
            if (laughter > start && start > 0 && (char.IsAsciiLetterLower(text[start - 1]) || text[start - 1] is '?' or '!') &&
                (laughter == length || !char.IsAsciiLetter(text[laughter])))
                Edges.Add((new LatticeEdge(start, laughter, false, text[start..laughter], true, false), UnknownLetterCost));
            Edges.Add((new LatticeEdge(start, start + 1, false, text[start].ToString(), true, false), UnknownKanaCost));
        }
    }

    /// <summary>
    /// 単位 u の途中の start から: 残りをローマ字として読み直す。読み切れなければ、次の単位 (英字だけのもの) まで続けて読む
    /// (bacon|n + i の ni、quiz|k + a の ka)。Next は読んだ所の次の単位。
    /// </summary>
    private (int Next, string Kana)? ReadUnitRest(Prepared prepared, IReadOnlyList<CompositionUnit> units, string text, int start, int u, bool kanaInput)
    {
        for (var next = u + 1; !kanaInput && next <= Math.Min(units.Count, u + 3); next++)
        {
            if (next > u + 1 && units[next - 1].Raw is var raw && (raw.Length == 0 || !raw.All(char.IsAsciiLetterLower))) break;
            var rest = text[start..prepared.RawOffsets[next]];
            if (rest.Any(char.IsAsciiLetterUpper)) break;
            if (words.Romaji.AnalyzeFragment(rest) is { IsValid: true, Partial: "" } complete) return (next, complete.Kana);
        }
        return null;
    }

    /// <summary>単位 u から、読み kana に単位のかなを 1 つずつ足した語。</summary>
    private void AddWords(JapaneseEdgeList list, Prepared prepared, IReadOnlyList<CompositionUnit> units, string text, int u, string kana, int unitsEnd, string pending, bool kanaInput)
    {
        for (var k = u; k < units.Count; k++)
        {
            // 語の頭でなくなったら、それより長い語は無い (1 音目は語にならなくても読む)
            if (!list.First && !IsWordPrefix(kana)) break;
            var unit = units[k];
            if (!IsKanaUnit(unit) || !kanaInput && unit.Raw.Any(char.IsAsciiLetterUpper)) break;
            var from = prepared.RawOffsets[k];
            // 語が単位の途中で終わる (日本語の後ろの英語が単位の途中から始まる)
            for (var end = from + 1; !kanaInput && !list.First && end < prepared.RawOffsets[k + 1]; end++)
                if (words.Romaji.AnalyzeFragment(text[from..end].ToLowerInvariant()) is { IsValid: true, Partial: "" } head) list.Add(end, kana + head.Kana, wordOnly: true);
            kana += unit.Kana;
            list.Add(prepared.RawOffsets[k + 1], kana);
            if (k + 1 == units.Count) AddPending(list, kana, text.Length, unitsEnd, pending);
        }
    }

    private bool IsWordPrefix(string kana) =>
        JapaneseLexicon.CommonHasPrefix(kana) || JapaneseLexicon.RareHasPrefix(kana) || CommonReadings.Katakana.HasPrefix(kana) || CommonReadings.Brands.HasPrefix(kana) ||
        CommonReadings.Phrases.HasPrefix(kana) || words.UserJapanesePrefixes.Contains(kana);

    // 入力の最後まで: 後ろの入力途中の子音 (pending) と、する の活用を打っている途中 (commit|す・test|す|r。名詞に付く付属語)
    private void AddPending(JapaneseEdgeList list, string kana, int length, int unitsEnd, string pending)
    {
        if (unitsEnd == length)
        {
            if (kana.Length > 0 && WordJudge.SuruForms.Any(form => form.Length > kana.Length && form.StartsWith(kana, StringComparison.Ordinal))) list.AddSuruPrefix(kana);
            return;
        }
        if (pending.Any(char.IsAsciiLetterUpper)) return;
        if (words.Romaji.ConvertLenient(pending.ToLowerInvariant(), final: true) is var tail && tail.All(KanaChars.IsHiraganaOrLongMark)) list.Add(length, kana + tail);
        else if (IsPendingSuruForm(kana, pending)) list.AddSuruPrefix(kana);
    }

    /// <summary>kana の後ろに入力途中の子音 (す|r・し|t) を打っている所で、母音を足すと する の活用になるか。</summary>
    private bool IsPendingSuruForm(string kana, string pending) =>
        pending.All(char.IsAsciiLetterLower) &&
        "aiueo".Any(vowel => words.Romaji.ConvertLenient(pending + vowel, final: true) is var next && WordJudge.IsSuruForm(kana + next));

    /// <summary>
    /// start から始まる、綴りで決まる候補: 英語 (知っている英単語・知らない英字・短縮形) と、
    /// ユーザーがかなに直して覚えた語 (日本語の語として重み 1)。
    /// </summary>
    private List<(LatticeEdge, double)> EnglishEdges(Prepared prepared, LanguageLearning learning, string text, string lowerText, int start, int[] unknown, bool kanaInput, bool manual, Func<int, bool> isBoundary, bool afterEnglish,
        List<(LatticeEdge, double)> edges)
    {
        if (!char.IsAsciiLetter(text[start])) return edges;
        // 自動判定を使わないときは、Shift を押して打った大文字で始まる語だけ
        if (manual && !char.IsAsciiLetterUpper(text[start])) return edges;
        var length = text.Length;
        for (var end = start + 1; end <= length && end - start <= MaxSpan; end++)
        {
            var c = text[end - 1];
            if (!char.IsAsciiLetter(c) && c != '\'') break;
            if (!isBoundary(end)) continue;
            AddEnglishSpan(edges, prepared, learning, text, lowerText, start, end, unknown, kanaInput, afterEnglish);
        }
        return edges;
    }

    /// <summary>[start, end) の綴りで決まる候補 (<see cref="EnglishEdges"/>) を edges に足す。</summary>
    private void AddEnglishSpan(List<(LatticeEdge, double)> edges, Prepared prepared, LanguageLearning learning, string text, string lowerText, int start, int end, int[] unknown, bool kanaInput, bool afterEnglish)
    {
        var span = text.AsSpan(start, end - start);
        if (span.Contains('\''))
        {
            if (IsContraction(learning, text[start..end])) edges.Add((new LatticeEdge(start, end, true, "", false, false), KnownEnglishCost));
            return;
        }
        var lower = lowerText.AsSpan(start, end - start);
        if (words.IsWordCasing(span, lower) && words.IsLatticeEnglishWord(learning, lower) &&
            (span.Length > 1 || Standalone(text, start, end, afterEnglish)) &&
            !words.IsLowercaseJapaneseProperNoun(learning, span))
            AddKnownWord(edges, learning, span, lower, start, end, kanaInput);
        else if (learning.Get(lower) == false)
            // かなに直して覚えた語 (google を ごおgぇ に) は、日本語の語として読む
            edges.Add((new LatticeEdge(start, end, false, words.Romaji.ConvertLenient(lower.ToString(), final: true), true, false), JapaneseWordCost));
        else if (!kanaInput && end == text.Length && span.Length >= 4 && IsAllAsciiLower(span) &&
                 unknown[Math.Max(start, Math.Min(end, prepared.Raw.Length))] > unknown[start] && words.IsEnglishPrefix(span))
            // 入力の最後の、英単語の頭 (insta|ll)。入力途中の子音より前に、ローマ字で読めない英字があるときだけ (mala は まぁ、mits は みつ の途中)
            edges.Add((new LatticeEdge(start, end, true, "", false, false), EnglishPrefixCost));
        else if (!kanaInput && unknown[end] > unknown[start])
            edges.Add(UnknownWordEdge(start, end, span, lower));
    }

    private void AddKnownWord(List<(LatticeEdge, double)> edges, LanguageLearning learning, ReadOnlySpan<char> span, ReadOnlySpan<char> lower, int start, int end, bool kanaInput)
    {
        var allLower = IsAllAsciiLower(span);
        var cost = learning.Get(lower) == true ? LearnedEnglishCost
            : (WordJudge.IsReadableEnglish(lower) ? ReadableEnglishCost : KnownEnglishCost) + (span.Length <= 2 && allLower ? ShortEnglishCost : 0);
        if (kanaInput && span.Length >= 4) cost += KanaInputEnglishBias;
        // 日本語由来の語 (suzuki・sushi) は、ローマ字で読んだかなも日本語の語として並べる
        if (allLower && WordJudge.IsJapaneseOriginWord(span) &&
            words.Romaji.ConvertLenient(span.ToString(), final: true) is var reading && reading.All(KanaChars.IsHiraganaOrLongMark))
            edges.Add((new LatticeEdge(start, end, false, reading, true, false), JapaneseWordCost));
        edges.Add((new LatticeEdge(start, end, true, "", false, false), cost));
    }

    private (LatticeEdge, double) UnknownWordEdge(int start, int end, ReadOnlySpan<char> span, ReadOnlySpan<char> lower)
    {
        var name = span.Length >= 3 && char.IsAsciiLetterUpper(span[0]) && char.IsAsciiLetterLower(span[1]);
        // 日本人名 (Takahashi) は長さによらず知っている英単語と同じ重みにする。小文字 1 文字ごとの重みでは、長い名前ほど頭で切って日本語を続けた道 (T|赤橋・Toyo|だ) が軽くなる (#1744)。
        // 名前の頭で切る道 (Ai|かわ) には、知らない語と同じく NameSplit の重みを足すので、Name の印は残す
        double cost;
        if (name && words.IsJapaneseName(span, lower))
        {
            cost = KnownEnglishCost;
        }
        else
        {
            cost = 0;
            for (var i = 0; i < span.Length; i++)
                cost += char.IsAsciiLetterUpper(span[i]) ? UnknownUpperCost : name ? NameLetterCost : UnknownLetterCost;
        }
        return (new LatticeEdge(start, end, true, "", false, false, Name: name), cost);
    }

    private static bool IsAllAsciiLower(ReadOnlySpan<char> span)
    {
        for (var i = 0; i < span.Length; i++)
            if (!char.IsAsciiLetterLower(span[i])) return false;
        return true;
    }

    /// <summary>
    /// [start, end) の前後が英字以外で区切られているか (1 文字の英単語 a・i は、区切ったときだけ語)。
    /// 入力の頭は、前が英語のときだけ区切りとして数える (a だけを打ったら あ)。
    /// </summary>
    private static bool Standalone(string text, int start, int end, bool afterEnglish) =>
        (start == 0 ? afterEnglish : !char.IsAsciiLetter(text[start - 1])) && (end == text.Length || !char.IsAsciiLetter(text[end]));

    /// <summary>選んだ候補の並びを、英語・日本語の区間の並びにする (続いた日本語の候補は 1 つの区間にする。英語の候補は 1 つずつの区間)。</summary>
    private List<CompositionSegment> ToSegments(Prepared prepared, string text, int[] unitAt, int unitsEnd, List<LatticeEdge> edges)
    {
        var segments = new List<CompositionSegment>();
        foreach (var edge in edges)
        {
            var raw = text[edge.Start..edge.End];
            var kana = edge.English ? "" : EdgeKana(prepared, text, unitAt, unitsEnd, edge);
            if (segments.Count > 0 && !edge.English && !segments[^1].IsEnglish)
                segments[^1] = segments[^1] with { Kana = segments[^1].Kana + kana, Raw = segments[^1].Raw + raw };
            else segments.Add(new CompositionSegment(edge.English, kana, raw));
        }
        return segments.Count > 0 ? segments : [new CompositionSegment(false, "", text)];
    }

    /// <summary>
    /// 日本語の候補の表示の読み。単位の境目どうしなら単位の読み、単位の途中で区切ったなら候補の読み。
    /// 入力途中の子音 (pending) は表示・変換のときに後ろに足すので含めない。
    /// </summary>
    private string EdgeKana(Prepared prepared, string text, int[] unitAt, int unitsEnd, LatticeEdge edge)
    {
        var end = Math.Min(edge.End, unitsEnd);
        if (edge.Start >= end) return "";
        if (unitAt[edge.Start] >= 0 && unitAt[end] >= 0) return prepared.KanaRange(unitAt[edge.Start], unitAt[end]);
        if (edge.End <= unitsEnd) return edge.Kana;
        return words.Romaji.ConvertLenient(text[edge.Start..end].ToLowerInvariant(), final: false).Replace('-', 'ー');
    }

    /// <summary>ローマ字としても読める、よく使う拡張子 (Meltype.ace、setup.ini)。読めない拡張子 (dll、json) は一覧に無くても英字のまま。</summary>
    private static readonly HashSet<string> FileExtensions =
    [
        "a", "ace", "ada", "ado", "ann", "ape", "ase", "dae", "di", "do", "fifo", "fon", "geo", "go", "ifo", "ii", "ini", "ino", "ipa", "iso", "jade", "ko",
        "ma", "metadata", "midi", "mime", "mo", "mobi", "o", "oga", "ora", "oso", "otio", "po", "pyo", "ra", "re", "rego", "rei", "resi", "ru", "sami",
        "so", "suo", "tese", "ufo", "vue",
    ];

    // moe は meltype.moe のように使う (issue #1356)。ローマ字として読める前の語 (sugoku.moe) は、句点の後ろの日本語と重みで比べる
    private static readonly HashSet<string> DomainSuffixes = ["ai", "app", "au", "be", "biz", "ca", "cn", "co", "com", "de", "dev", "edu", "eu", "fr", "gg", "gov", "info", "in", "io", "jp", "kr", "me", "moe", "net", "org", "uk", "us", "xyz"];

    /// <summary>
    /// start から始まるユーザー名の終わり。無ければ -1。
    /// @ の後ろ (Discord・X のメンション @kuraido) と、_ の入った語 (upah_setu、cafely_latte) は、ローマ字として読めても英字のまま。
    /// 英字・数字・_ が続く所までがユーザー名 (@ の後ろは、メールアドレスのドメインの . - も含める)。
    /// </summary>
    /// englishMentions (設定「@ の後ろを英語にする」) が OFF なら、@ の後ろの名前は日本語と重みで比べる (メールアドレスのドメインは英字のまま)。
    private static int UserNameEnd(Prepared prepared, IReadOnlyList<CompositionUnit> units, int start, string pending, bool englishMentions)
    {
        var n = units.Count;
        if (!IsNameUnit(units[start]) || start > 0 && IsNameUnit(units[start - 1])) return -1;
        var mention = start > 0 && units[start - 1].Raw == "@";
        var end = NameUnitsEnd(units, start);
        // メールアドレスのドメイン (taro@gmail.com) の . - も続けて英字に。
        while (mention && end + 1 < n && units[end].Raw is "." or "-" && IsNameUnit(units[end + 1])) end = NameUnitsEnd(units, end + 1);
        var name = prepared.RawRange(start, end) + (end == n ? pending : "");
        if (!name.Any(char.IsAsciiLetter)) return -1;
        // 語の頭の @ (前が入力の頭・空白・括弧など) なら、メールアドレスでなくメンション
        var mentionAtStart = mention && MentionChars.StartsAfter(start == 1 ? null : units[start - 2].Raw is [.., var last] ? last : null);
        if (mention && (englishMentions || !mentionAtStart) || name.Contains('_')) return end;
        // メールアドレスの @ より前 (tanaka@、yamada.taro@): @ を打ったら、その前も英字のまま。
        // @ の後ろのドメインは、上の @ の後ろの決まりで英字になる (たなか@gmail.com になっていた: issue #59)。
        if (start == 0 || units[start - 1].Raw is " " or "<" or "(" or "\"" or "'" or ":" or ",") return EmailLocalPartEnd(units, end, pending);
        return -1;
    }

    private static bool IsNameUnit(CompositionUnit unit) => unit.Raw.Length > 0 && unit.Raw.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    private static int NameUnitsEnd(IReadOnlyList<CompositionUnit> units, int start)
    {
        var end = start;
        while (end < units.Count && IsNameUnit(units[end])) end++;
        return end;
    }

    /// <summary>名前の単位の終わり end から . - + でつないだメールアドレスの @ より前が続き、@ の後ろにドメインを打ち始めていれば、@ の次の単位。無ければ -1。</summary>
    private static int EmailLocalPartEnd(IReadOnlyList<CompositionUnit> units, int end, string pending)
    {
        var n = units.Count;
        var local = end;
        while (local + 1 < n && units[local].Raw is "." or "-" or "+" && IsNameUnit(units[local + 1])) local = NameUnitsEnd(units, local + 1);
        // @ の後ろに英字が続いたとき (ドメインを打ち始めた) だけ。あと@3人 (ato@3nin) のような @ は日本語のまま
        var domainStarts = local + 1 < n ? units[local + 1].Raw is [var first, ..] && char.IsAsciiLetter(first) : local + 1 == n && pending is [var p, ..] && char.IsAsciiLetter(p);
        return local < n && units[local].Raw == "@" && domainStarts ? local + 1 : -1;
    }

    /// <summary>
    /// ローマ字として読める英字のすぐ後ろに、読めない拡張子が続くとき (llama.cpp → っぁま。cpp)。
    /// 語の先頭から拡張子までを 1 つの英語区間の候補にする (句点の後ろの日本語 ryoukaidesu.|deha とは重みで比べる)。大文字で始まる語や知っている英単語 (Meltype.amr) と、大文字で始まる . の後ろ (kyouha.GitHub) は、拡張子を別区間のままにする。
    /// 数字の前 (3.14desu)・小数 (soudesu.1.5)・最後まで読める語 (Meltype.desu) は対象外。
    /// </summary>
    private int ReadableStemDotSuffixEnd(Prepared prepared, LanguageLearning learning, IReadOnlyList<CompositionUnit> units, int start, string pending)
    {
        if (start > 0 && units[start - 1].Raw.Length > 0 && units[start - 1].Raw.All(char.IsAsciiLetter)) return -1;
        var dot = start;
        if (dot >= units.Count || units[dot].Raw.Length == 0 || !units[dot].Raw.All(char.IsAsciiLetter)) return -1;
        if (char.IsAsciiLetterUpper(units[dot].Raw[0])) return -1;
        while (dot < units.Count && units[dot].Raw.Length > 0 && units[dot].Raw.All(char.IsAsciiLetter)) dot++;
        if (dot >= units.Count || units[dot].Raw != ".") return -1;
        // . の後ろも、大文字で始まる語 (GitHub・.NET の NET) は拡張子でなく名前なので、句点の後ろの文の頭として別区間のままにする (#2660)
        if (char.IsAsciiLetterUpper((prepared.Raw + pending).ElementAtOrDefault(prepared.RawOffsets[dot + 1]))) return -1;
        var stem = prepared.RawRange(start, dot);
        // ローマ字の頭 + 知っている英単語 + 拡張子は、頭と英単語の境目がはっきりしているとき、日本語 + ファイル名に区切る。
        // まとめると、. の前の 1 文字ごとの重みが軽いので、日本語 + 英単語 + 拡張子の道より軽くなっていた (#2581)。
        //   境目: 英単語が大文字で始まる (kore|README.md・imano|AGENTS.md) か、頭が助詞で終わる (imano|readme.txt)
        //   どちらでもない小文字の名前 (tokyo|guide.jp) は、ドメインのことが多いのでまとめたまま。
        //   既知の制限: 同じ形のファイル名 (kinou|readme.txt) も区切れない。拡張子でドメインとファイル名を分けても、
        //   どちらとも取れる名前 (obsidian.md) が残るので、ここでは分けていない。区切り方を見直すときはこの入力も確かめる
        for (var k = start + 1; k < dot; k++)
        {
            var tail = prepared.RawRange(k, dot);
            if (!words.IsKnownEnglishWord(learning, tail) ||
                words.Romaji.Analyze(prepared.RawRange(start, k).ToLowerInvariant()) is not { IsValid: true, Partial: "", Kana: [.., var last] }) continue;
            if (char.IsAsciiLetterUpper(tail[0]) || "のはをがにでともへ".Contains(last)) return -1;
        }
        // 小文字の、日本語の語と同じ綴りの固有名詞 (wakatte) は、区間分けでかなになるので、ここでドメインとしてまとめる (wakatte.tv)
        if (words.IsKnownEnglishWord(learning, stem) && !words.IsLowercaseJapaneseProperNoun(learning, stem)) return -1;
        var suffix = DotSuffixEnd(prepared, learning, units, dot + 1, pending);
        // 1.5 のような小数は拡張子ではない (soudesu.1.5 → そうです。1.5)。cpp のような英字の拡張子だけをまとめる。
        var suffixStart = prepared.RawOffsets[dot + 1];
        return suffix > suffixStart && !char.IsAsciiDigit((prepared.Raw + pending)[suffixStart]) ? suffix : -1;
    }

    /// <summary>
    /// 入力先頭のドットファイル (.gitignore / .env / .dll) の終わり。無ければ -1 (issue #431)。
    /// 途中の 3.14desu や「です。」の . には使わない (start == 0 のときだけ)。
    /// </summary>
    private int LeadingDotfileEnd(Prepared prepared, LanguageLearning learning, IReadOnlyList<CompositionUnit> units, int start, string pending, bool manual)
    {
        if (manual || start != 0 || units.Count == 0 || units[0].Raw != ".") return -1;
        return DotSuffixEnd(prepared, learning, units, 1, pending);
    }

    /// <summary>
    /// 英語の語のすぐ後ろの . に続く、ドメイン・拡張子 (tetr.io、MeltypeTip.dll、abi.json、go.mod) の終わり。無ければ -1 (issue #260)。
    /// ドメインは語全体が一致するときだけ (config の co、index の in を英字にして、残りをローマ字にしていた)。
    /// 拡張子は、ローマ字として読めない (dll、aab。. - でつないだ名前は読めない語を含む: go.mod)・数字や / を含む (e57、cargo/config)・よく使う拡張子 (ace、ini) なら英字のまま。
    /// 最後までローマ字として読める語 (Meltype.desu) は、今までどおり判定する。後ろの助詞からは日本語 (MeltypeTip.dll|wokesu)。
    /// </summary>
    private int DotSuffixEnd(Prepared prepared, LanguageLearning learning, IReadOnlyList<CompositionUnit> units, int start, string pending)
    {
        // 拡張子と助詞の間はローマ字の単位の途中にも来る (md|wo は dwo で どぉ)。
        var n = units.Count;
        int RawEnd(int unit) => prepared.RawOffsets[unit] + (unit == n ? pending.Length : 0);
        var end = SuffixPartsEnd(units, start);
        // . / - で続く所まで 1 つの名前 (abi.json、go.work.sum、cargo/config.toml、db-journal)
        while (end + 1 < n && units[end].Raw is "." or "/" or "-" && IsSuffixPart(units[end + 1])) end = SuffixPartsEnd(units, end + 1);
        var name = prepared.RawRange(start, end) + (end == n ? pending : "");
        if (!name.Any(char.IsAsciiLetter)) return -1;
        var lower = name.ToLowerInvariant();
        var lastLabel = lower[(lower.LastIndexOfAny(['.', '/']) + 1)..];
        if (IsKnownSuffix(lower) || IsKnownSuffix(lastLabel)) return RawEnd(end);
        if (lower.Any(c => char.IsAsciiDigit(c) || c is '/' or '_' or '+')) return RawEnd(end);
        var readable = IsReadableName(lower);
        if (ParticleAfterShortSuffix(learning, lower, readable) is > 0 and var stemLength) return prepared.RawOffsets[start] + stemLength;
        if (!readable && JapaneseAfterUnreadable(prepared, units, start, end, pending) is >= 0 and var split) return RawEnd(split);
        // 最後までローマ字として読める語 (Meltype.desu) は、ふつうに判定する
        return readable ? -1 : RawEnd(end);
    }

    private static bool IsSuffixPart(CompositionUnit unit) => unit.Raw.Length > 0 && unit.Raw.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '+');

    private static int SuffixPartsEnd(IReadOnlyList<CompositionUnit> units, int start)
    {
        var end = start;
        while (end < units.Count && IsSuffixPart(units[end])) end++;
        return end;
    }

    private static bool IsKnownSuffix(string label) => DomainSuffixes.Contains(label) || FileExtensions.Contains(label);

    // 打っている途中も、最後の子音までかなになるときだけ読めるとみなす (Meltype.bas を ばs と表示すると、確定で打ち間違いとして ば に直される)
    // . - でつないだ名前は区切りごとに調べる。ローマ字入力では . が 。なので、全体を 1 語として調べると、句点で区切った文 (kyouha.hare.desu) を読めない名前として英字にしていた (#1923)
    private bool IsReadableName(string text) => text.Split('.', '-').All(label => words.Romaji.Analyze(label) is { IsValid: true, Partial: "" or "n" });

    /// <summary>
    /// 短い語 (拡張子の長さ) の後ろが助詞で始まる日本語なら、その語の長さ。無ければ -1。
    ///   ドメイン・拡張子の後ろ: 助詞の後ろが読める・英単語でも分ける (tetr.io|de、github.com|ni|push)。全体が読める語では、今までどおりドメインだけ
    ///   読めない語の後ろ: 助詞から最後まで読めるとき (dll|wokesu、json|nokakikata)。長い名前の途中 (gitig|nore)・助詞だけ (gc|no、t|ga) では分けない
    /// </summary>
    private int ParticleAfterShortSuffix(LanguageLearning learning, string lower, bool readable)
    {
        for (var k = 1; k <= 4 && k < lower.Length; k++)
        {
            var stem = lower[..k];
            var rest = lower[k..];
            if (TrailingParticles.FirstOrDefault(p => rest.StartsWith(p, StringComparison.Ordinal)) is not { } particle) continue;
            var afterParticle = rest[particle.Length..];
            // 英単語が続くのは 3 文字以上のときだけ (au|to|mount にしない)
            if ((readable ? DomainSuffixes.Contains(stem) : IsKnownSuffix(stem)) &&
                (afterParticle.Length == 0 || IsReadableName(afterParticle) || stem.Length >= 3 && words.IsKnownEnglishWord(learning, afterParticle))) return k;
            if (!readable && afterParticle.Length > 0 && IsReadableName(rest) && !IsReadableName(stem)) return k;
        }
        return -1;
    }

    /// <summary>
    /// 読めない語の後ろに、(助詞 +) 3 音以上の日本語の語から始まる読める語が続く (.env|fairu、.zshrc|nosettei) なら、その語の頭の単位。無ければ -1。
    /// 短い語 (.js|on のおん) では分けない。
    /// </summary>
    private int JapaneseAfterUnreadable(Prepared prepared, IReadOnlyList<CompositionUnit> units, int start, int end, string pending)
    {
        for (var k = start + 1; k < end; k++)
        {
            var stem = prepared.RawRange(start, k).ToLowerInvariant();
            if (IsReadableName(stem)) continue;
            var rest = (prepared.RawRange(k, end) + (end == units.Count ? pending : "")).ToLowerInvariant();
            if (!IsReadableName(rest)) continue;
            var particle = TrailingParticles.FirstOrDefault(p => rest.StartsWith(p, StringComparison.Ordinal)) ?? "";
            var kana = words.Romaji.ConvertLenient(rest[particle.Length..], final: true);
            for (var length = 3; length <= kana.Length; length++)
                if (JapaneseLexicon.CommonWordCost(kana.AsSpan(0, length)) is not null || CommonReadings.Katakana.Contains(kana.AsSpan(0, length))) return k;
        }
        return -1;
    }

    /// <summary>
    /// 英字のほかに数字・記号を含む固有名詞 (propernouns.txt の yachi8000・.NET・Node.js) の終わり。start からの文字が一覧にあるとき (前後に日本語が続いてもよい)。
    /// 英字の部分がローマ字として読めても、数字の前で区切ってかなにしない (やち8000 にしない: issue #1013)。
    /// 名前の . は句点にしない (いまつくってる。NET にしない: #2660)。
    /// </summary>
    private int ProperNounWithSymbolsEnd(string text, int start)
    {
        // 固有名詞の末尾はローマ字の単位の途中に来ることがある (n8n|ni の nn)。
        // 生の文字で一覧を引いて、見つかった一番長い固有名詞の直後で区切る。
        var end = -1;
        var nonLetter = false;
        var letter = false;
        for (var i = start; i < text.Length && text[i] is > ' ' and < '\x7f'; i++)
        {
            var prefix = text.AsSpan(start, i - start + 1);
            if (!words.ProperNouns.HasPrefix(prefix)) break;
            nonLetter |= !char.IsAsciiLetter(text[i]);
            letter |= char.IsAsciiLetter(text[i]);
            if (nonLetter && letter && words.ProperNouns.Contains(prefix)) end = i + 1;
        }
        return end;
    }

    /// <summary>
    /// 打った文字の位置 p の \ と、すぐ後ろに続く英字の終わり (打った文字の位置)。無ければ -1。
    /// \ の後ろの英字は 1 文字でもローマ字として読まない (￥ん になっていた: issue #1543)。
    /// 続く英字が英単語 (\begin) か、2 文字目からがかなとして最後まで読めない (\frac) なら英字をまとめて英語にし、
    /// 読めるなら \ と 1 文字だけを英語にして、その先 (\n|desu・\t|de) の区切りはコストで決める。
    /// </summary>
    private int EscapeEnd(LanguageLearning learning, string text, int p)
    {
        if (text[p] != '\\' || p + 1 >= text.Length || !char.IsAsciiLetter(text[p + 1])) return -1;
        var end = p + 1;
        while (end < text.Length && char.IsAsciiLetter(text[end])) end++;
        var letters = text[(p + 1)..end].ToLowerInvariant();
        var whole = words.IsLatticeEnglishWord(learning, letters) || words.Romaji.AnalyzeFragment(letters[1..]) is not { IsValid: true, Partial: "" or "n" };
        return whole ? end : p + 2;
    }

    /// <summary>
    /// start から始まる - の入った英単語 (e-mail、co-op) の終わり。無ければ -1。
    /// 後ろに日本語が続いてもよい (e-mail|de) ので、- の後ろは長い方から英単語になる所を探す。
    /// </summary>
    private int HyphenatedWordEnd(Prepared prepared, LanguageLearning learning, IReadOnlyList<CompositionUnit> units, int start, string pending)
    {
        var n = units.Count;
        // 日本語を打っている最中のローマ字列では、明示した英数字表記だけを英語として切り出す。
        var afterJapaneseRomaji = start > 0 && units[start - 1].Raw.Length > 0 && units[start - 1].Raw.All(char.IsAsciiLetter) &&
                                  units[start - 1].Kana != units[start - 1].Raw;
        if (start > 0 && units[start - 1].Raw.Length > 0 && units[start - 1].Raw.All(char.IsAsciiLetter) && !afterJapaneseRomaji) return -1;
        var dash = start;
        while (dash < n && units[dash].Raw.Length > 0 && units[dash].Raw.All(char.IsAsciiLetter)) dash++;
        if (dash == start || dash >= n || units[dash].Raw != "-") return -1;
        for (var end = n; end > dash + 1; end--)
        {
            var word = (prepared.RawRange(start, end) + (end == n ? pending : "")).ToLowerInvariant();
            if (afterJapaneseRomaji ? WordJudge.NumericHyphenatedWords.Contains(word) : words.IsHyphenatedEnglishWord(learning, word)) return end;
        }
        return -1;
    }

    /// <summary>
    /// 版の番号 (1.4.1・1.10.0) の後ろの、- から始まるプレリリースの名前 (-pre・-beta.2・-rc1) の終わり。無ければ -1。
    /// 名前は PrereleaseNames の語 + 数字 + (. 数字) の並び。後ろの英字 (-pre|wodashita) からは日本語。
    /// </summary>
    private static int VersionSuffixEnd(IReadOnlyList<CompositionUnit> units, int start, string pending)
    {
        static bool IsDigits(string raw) => raw.Length > 0 && raw.All(char.IsAsciiDigit);
        var n = units.Count;
        if (units[start].Raw != "-") return -1;
        // - の前が x.y.z の 3 つの数字 (1.5-desu・3.14-kai は日本語のまま)
        var before = start;
        for (var part = 0; part < 3; part++)
        {
            var digits = before;
            while (before > 0 && IsDigits(units[before - 1].Raw)) before--;
            if (before == digits || part < 2 && (before == 0 || units[--before].Raw != ".")) return -1;
        }
        // 一番長く一致する名前 (pre|view でなく preview) の終わり。最後まで打っている途中 (-pr) は、名前の頭なら入力の最後まで
        var end = -1;
        var name = "";
        var k = start + 1;
        for (; k < n && PrereleaseNames.Any(p => p.StartsWith(name + units[k].Raw.ToLowerInvariant(), StringComparison.Ordinal)); k++)
        {
            name += units[k].Raw.ToLowerInvariant();
            if (PrereleaseNames.Contains(name)) end = k + 1;
        }
        if (k == n && name.Length + pending.Length > 0 && PrereleaseNames.Any(p => p.StartsWith(name + pending.ToLowerInvariant(), StringComparison.Ordinal))) return n;
        if (end < 0) return -1;
        while (end < n && IsDigits(units[end].Raw)) end++;
        while (end + 1 < n && units[end].Raw == "." && IsDigits(units[end + 1].Raw))
            for (end++; end < n && IsDigits(units[end].Raw); end++) { }
        return end;
    }

    private static readonly string[] PrereleaseNames =
        ["alpha", "beta", "canary", "dev", "edge", "experimental", "final", "hotfix", "insiders", "lts", "next", "nightly", "pre", "preview", "rc", "release",
         "snapshot", "stable", "test", "twilight", "unstable"];

    /// <summary>英語の短縮形 (don't, it's, I'm, you're, we'll, can't)。' の前が英単語か n't の形。</summary>
    private bool IsContraction(LanguageLearning learning, string span)
    {
        var apostrophe = span.IndexOf('\'');
        if (apostrophe <= 0 || apostrophe != span.LastIndexOf('\'')) return false;
        var stem = span[..apostrophe].ToLowerInvariant();
        var suffix = span[(apostrophe + 1)..].ToLowerInvariant();
        // 語の最後の g を ' にした書き方 (swingin' = swinging、rockin'): stem + g が英単語なら英語
        if (suffix.Length == 0 && stem.Length >= 3 && stem.EndsWith("in", StringComparison.Ordinal) && stem.All(char.IsAsciiLetterLower)) return words.IsKnownEnglishWord(learning, stem + "g");
        if (!stem.All(char.IsAsciiLetterLower) || suffix is not ("t" or "s" or "re" or "ve" or "ll" or "d" or "m")) return false;
        if (suffix == "t") return stem.Length >= 2 && stem[^1] == 'n';
        return stem == "i" || words.IsDictionaryWord(stem) || words.ProperNouns.Contains(stem);
    }

    private static readonly string[] TrailingParticles = ["kara", "made", "yori", "ga", "wo", "ni", "de", "no", "to", "mo", "ha", "wa", "ya"];

    /// <summary>
    /// 英字の後ろの記号 units[i] を、英文の記号 (半角のまま) として扱うか。
    /// すぐ後ろに英数字が続く . は、ドメイン・拡張子の区切り (tetr.io、MeltypeTip.dll)。
    /// </summary>
    private static bool KeepsPunctuationAfterEnglish(IReadOnlyList<CompositionUnit> units, int i, string pending, bool punctuateAfterEnglish)
    {
        if (units[i].Raw is not ("," or ".") || !punctuateAfterEnglish) return true;
        var next = i + 1 < units.Count ? units[i + 1].Raw : pending;
        return units[i].Raw == "." && next.Length > 0 && char.IsAsciiLetterOrDigit(next[0]);
    }

    /// <summary>英文の中では半角のままにする記号。[ ] は日本語の入力では「」なので含めない (英単語の後ろでも「」: bot「Thinking」)。</summary>
    private static bool IsAsciiSymbol(CompositionUnit unit) =>
        unit.Raw.Length == 1 && unit.Raw[0] is >= '!' and <= '~' && !char.IsAsciiLetterOrDigit(unit.Raw[0]) && unit.Raw[0] is not ('[' or ']');
}
