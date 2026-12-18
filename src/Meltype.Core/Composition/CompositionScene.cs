// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Conversion;
using System.Collections.Immutable;

namespace Meltype.Composition;

/// <summary>
/// 英数で打ち始めた語の判定中の値。Keys は打った順のキー。ResumeAt は、英語と早く判定したときに通常の判定を再開する位置 (延長していなければ null)。
/// Private は学習しない入力 (<see cref="LearningRecord.Private"/>)。InEnglishWord は英語と判定した語の続きか
/// (打鍵の間が空いて語を英語と判定した (<see cref="CompositionDirectInput.Tick"/>) そのキーが英字なら、そのキーから新しい判定も始まる)。
/// </summary>
internal sealed record JudgedWord(ImmutableList<JudgedKey> Keys, long LastKeyTime, int? ResumeAt, bool Private, bool InEnglishWord)
{
    public string Letters => string.Concat(Keys.Select(k => k.Letter));

    /// <summary>アプリに通した文字 (文字の無いキーは \0)。</summary>
    public string Sent => string.Concat(Keys.Where(k => k.Sent is not null).Select(k => k.Sent!.Value));
}

/// <summary>
/// 判定中に打ったキー。Letter は英字か -、Position は打ったキーの位置 (<see cref="KeyPress.Position"/>。かな入力で日本語に戻すとき、かなを位置で決める。- は 0)、
/// Sent はアプリに通した文字 (文字の無いキーは \0。通していなければ null)。
/// </summary>
internal readonly record struct JudgedKey(char Letter, int Position, char? Sent);

/// <summary>
/// 入力欄でしていること。日本語 / 英数 (<see cref="CompositionState.Direct"/>) とは別に持つ。場面と一緒に終わる値は、その場面の型が持つ。
/// 場面を移すのは <see cref="CompositionLifecycle"/> だけ。英数の判定 (<see cref="Judging"/>・<see cref="EnglishWord"/>) は英数のときだけ。
/// すべての場面で場合分けするときは <see cref="Match"/> を使う (場面を足すと、直していない所がコンパイルエラーになる)。
/// </summary>
internal abstract class CompositionScene
{
    private CompositionScene() { }

    internal abstract T Match<T>(Cases<T> cases);

    internal readonly record struct Cases<T>
    {
        public required Func<Idle, T> Idle { get; init; }
        public required Func<Judging, T> Judging { get; init; }
        public required Func<EnglishWord, T> EnglishWord { get; init; }
        public required Func<Typing, T> Typing { get; init; }
        public required Func<Converting, T> Converting { get; init; }
    }

    /// <summary>何も打っていない。英数ならキーをアプリに渡す (Mac の「英数」キー、「かな」キーで戻す)。</summary>
    internal sealed class Idle : CompositionScene
    {
        public static readonly Idle Instance = new();

        private Idle() { }

        internal override T Match<T>(Cases<T> cases) => cases.Idle(this);
    }

    /// <summary>英数で打ち始めた語がローマ字かを判定している。打鍵はすぐアプリに送り (待たせない)、ローマ字と分かったら消して変換ボックスに入れ直す。</summary>
    internal sealed class Judging(JudgedWord word) : CompositionScene
    {
        public JudgedWord Word { get; } = word;

        internal override T Match<T>(Cases<T> cases) => cases.Judging(this);
    }

    /// <summary>英数で打ち始めた語を英語と判定して、その続きを打っている。</summary>
    internal sealed class EnglishWord : CompositionScene
    {
        public static readonly EnglishWord Instance = new();

        private EnglishWord() { }

        internal override T Match<T>(Cases<T> cases) => cases.EnglishWord(this);
    }

    /// <summary>変換ボックスに入力がある。</summary>
    internal abstract class WithInput : CompositionScene
    {
        private protected WithInput(CompositionInput input) => Input = input;

        public CompositionInput Input { get; }

        /// <summary>同じ場面で、入力を next にしたもの。変換中なら変換はそのまま。</summary>
        internal abstract WithInput With(CompositionInput next);
    }

    /// <summary>変換ボックスに打っている。</summary>
    internal sealed class Typing(CompositionInput input) : WithInput(input)
    {
        internal override WithInput With(CompositionInput next) => new Typing(next);

        internal override T Match<T>(Cases<T> cases) => cases.Typing(this);
    }

    /// <summary>変換して候補を選んでいる。取り消すと、打っている場面に戻る。</summary>
    internal sealed class Converting(CompositionInput input, Conversion conversion) : WithInput(input)
    {
        public Conversion Conversion { get; } = conversion;

        internal override WithInput With(CompositionInput next) => new Converting(next, Conversion);

        internal override T Match<T>(Cases<T> cases) => cases.Converting(this);
    }
}

/// <summary>
/// 変換ボックスの入力 1 つ分 (打ち始めてから、確定するか取り消すまで) の値。変えるときは、変えた値で場面を作り直す (<see cref="CompositionLifecycle.UpdateInput"/>)。
/// 予測・ModeByKey・Learning.EscReverted は打っている間の値だが、Space で変換して Esc で戻っても残す (Tab で選んだ予測は選んだまま、F6 の後なら次に打つと確定する、
/// Esc で戻した読みは ← → で直せる) ので、打っている場面でなく入力に置く。
/// </summary>
internal sealed record CompositionInput
{
    public required CompositionTextState Text { get; init; }

    /// <summary>再変換で置き換える、選択していた文字。</summary>
    public ReconversionSelection? Reconversion { get; init; }

    /// <summary>入力を始めたときに入力欄で選択されていた文字（無ければ null）。入力開始後に選択範囲が消えるフロントでも、開き記号の Space 変換で囲み候補を出せるように保持する。</summary>
    public string? SelectionAtStart { get; init; }

    /// <summary>予測変換の候補。null なら、次に表示するときに今の打ちかけから作る。</summary>
    public PredictionList? Predictions { get; init; }

    /// <summary>
    /// 最後に表示した、予測の候補の後ろに並べた入力中の文節の候補 (<see cref="TypingCandidates.TypingConversion"/>。出していなければ null)。
    /// タップした番号はこの候補で読む。表示のあとに変換エンジンの答えが変わっても、見せていない候補を確定しない。
    /// </summary>
    public Conversion? ShownTypingCandidates { get; init; }

    /// <summary>F6〜F10 (Ctrl+U/I/O/P・無変換・ひらがなキーも) でかな・英字にしたか。次に文字を打ったら確定する。</summary>
    public bool ModeByKey { get; init; }

    /// <summary>続けて打つ前に選んでいた候補 (読み → 文字)。</summary>
    public ImmutableDictionary<string, string> KeptChoices { get; init; } = ImmutableDictionary<string, string>.Empty;

    /// <summary>確定するときに、確定の記録と学習が読む事実。</summary>
    public required LearningRecord Learning { get; init; }
}

/// <summary>
/// 入力 1 つ分の、確定の記録と学習が読む事実 (打ち始めてから、確定するか取り消すまで)。
/// Private は学習しない入力か (入力を覚えないように求める入力欄で打った入力は、欄を離れて確定しても学習しない)。
/// EscReverted は Esc で戻したか (戻した語は判定として覚えない。戻した読みは ← → で直せる)。
/// LeftConversion は F6〜F10 (と同じ表示の形を選ぶキー) で抜けた変換と、そのときの打った文字 (確定の記録 <see cref="CompositionCommit.CommittedClauses"/> に使う。打った文字が変わっていたら使わない)。
/// ShownBeforeForm は、自動の表示から F6〜F10 (と同じ表示の形を選ぶキー) で形を選んだときに見えていた文節と、そのときの打った文字 (F6〜F8 で確定したときのかなの学習に使う。打った文字が変わっていたら使わない)。
/// </summary>
internal sealed record LearningRecord(bool Private, bool EscReverted, (Conversion Conversion, string Raw)? LeftConversion)
{
    public (IReadOnlyList<(CommittedClause Clause, bool Japanese, bool Converted)> Clauses, string Raw)? ShownBeforeForm { get; init; }

    public static LearningRecord Of(bool @private) => new(@private, false, null);
}
