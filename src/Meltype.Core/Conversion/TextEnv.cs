// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Detection;
using Meltype.Learning;
using Meltype.Rewriting;

namespace Meltype.Conversion;

/// <summary>打ったものを読む処理 (<see cref="TypedText"/>) が使う、入力欄の状態でないもの (判定器・入力欄のアプリの設定)。</summary>
internal record TextEnv(CompositionDetector Detector, Config.Settings Settings, ConversionHistory? History = null, LanguageMemory? Languages = null)
{
    /// <summary>打った英字を読み直す断片なら、読み直す元の入力 (<see cref="ForFragment"/>)。断片でなければ null。</summary>
    public FragmentOrigin? Fragment { get; init; }

    /// <summary>
    /// 英語 / 日本語の学習を引く文脈: 前が英語か (true)・日本語か (false)。設定 Settings.ContextualLearning が OFF なら null。
    /// </summary>
    public bool? LearningContext => LearnedLanguages.Context;

    /// <summary>判定に使う英語 / 日本語の学習。打った英字を読み直す断片は、読み直す元の入力のものを使う。</summary>
    public LanguageLearning LearnedLanguages =>
        Fragment is { } origin ? origin.Languages : new(Languages, Settings.ContextualLearning ? Context().PrecedingEnglish : null);

    /// <summary><see cref="LearnedLanguages"/> の学習だけ。文脈 (<see cref="Context"/>) を計算しない。</summary>
    public LanguageMemory? LearnedMemory => Fragment is { } origin ? origin.Languages.Memory : Languages;

    /// <summary>
    /// 打った英字の一部を読み直すために作る断片に渡すもの。この env は読み直す元の入力のもの。
    /// 断片は設定によらず既定の設定 (自動判定・z の記号・/ のまま) で読む。英語 / 日本語の学習は元の入力のもの。
    /// </summary>
    public TextEnv ForFragment() =>
        new(Detector, FragmentSettings) { Fragment = new FragmentOrigin(LearnedLanguages), Context = () => TextContext.None };

    private static readonly Config.Settings FragmentSettings = new();

    /// <summary>コードの入力欄の文字列リテラルの中か (require('jquery') などの識別子を自動で大文字にしない)。</summary>
    public bool CodeString { get; init; }

    /// <summary>入力欄の文脈。使うたびに、そのときの入力欄の文字と自分の確定の記録から決める (Composition の CompositionContext.ContextOf)。</summary>
    public required Func<TextContext> Context { get; init; }

    /// <summary>
    /// すべて小文字で打った英単語を、自動で正しい大文字小文字に直した形 (iphone → iPhone、iphone's → iPhone's)。直さないなら null。
    /// コードの文字列の中 (require('jquery')) や、ユーザーが小文字で確定して覚えた語は直さない。
    /// </summary>
    internal string? ProperNoun(string raw)
    {
        if (CodeString) return null;
        var stem = raw.EndsWith("'s", StringComparison.Ordinal) ? raw[..^2] : raw;
        if (History?.Get(stem) == stem) return null;
        return Detector.ProperNouns.AutoCanonical(raw);
    }

    /// <summary>書き換えの規則に渡す文脈。</summary>
    internal TypedContext Rewriting => new(ProperNoun);
}

/// <summary>
/// 入力欄の文脈。PrecedingText・FollowingText はキャレットの前後の確定済みの文字列 (変換エンジンに渡す・英単語の前後の空白を決める)。
/// PrecedingEnglish・FollowingEnglish は、前・後ろの文字が英語なら true、日本語なら false、分からなければ null。英語とも日本語とも読める語 (sushi など) の扱いを決める。
/// PrecedingEnglishSentence は、キャレットの前が英文の途中 ("I want ") か。日本語の文の中の英単語 (GitHub の) より強い英語の根拠。
/// PrecedingEnglishName は、キャレットの前が名前を言う英文 ("my name is ") か。
/// </summary>
internal sealed record TextContext(string? PrecedingText, bool? PrecedingEnglish, bool PrecedingEnglishSentence, bool PrecedingEnglishName, string? FollowingText, bool? FollowingEnglish)
{
    public static readonly TextContext None = new(null, null, false, false, null, null);

    /// <summary>キャレットの前が空白で終わる英語 ("Hello "・"GitHub ") か。英単語を確定したすぐ後 ("GitHub") は含まない。</summary>
    public bool EndsWithEnglishAndSpace => PrecedingEnglish == true && PrecedingText is [.., ' '];
}

/// <summary>打った英字を読み直す断片が、読み直す元の入力から引き継ぐもの。Languages は元の入力で使う英語 / 日本語の学習。</summary>
internal sealed record FragmentOrigin(LanguageLearning Languages);
