// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Conversion.Utility;
using Meltype.Detection;
using Meltype.Dictionary;
using Meltype.Learning;

namespace Meltype.Conversion;

/// <summary>
/// 文節を作る処理 (<see cref="EngineClauses"/>・<see cref="LiveConversion"/>・<see cref="Sentences"/>・<see cref="ClauseCandidates"/>) が使う、入力欄の状態でないもの
/// (判定器・変換サービス・辞書・学習データ・入力欄のアプリの設定・OS の値)。Composition の CompositionEnv がこれを継いで、出来事ごとに作る。
/// </summary>
internal record ConversionEnv(CompositionDetector Detector, ConversionService Conversion, ConversionSources Sources, Config.Settings Settings)
    : TextEnv(Detector, Settings, Sources.History, Sources.Languages)
{
    /// <summary>
    /// 変換エンジンの答えを後から受け取れるフロント (答えが届いたら Composition の CompositionController.RefreshConversion を呼ぶ) か。
    /// false なら答えるまで待つ (--repro・--self-test)。
    /// </summary>
    public bool LateResults { get; init; }

    /// <summary>変換エンジンの答えを待ってよい時刻 (Environment.TickCount64。long.MaxValue なら答えるまで待つ)。</summary>
    public long Deadline { get; init; } = long.MaxValue;

    /// <summary>打っている間に見せる答えの問い合わせ (<see cref="ConversionService.Shown"/>)。null なら <see cref="Deadline"/> まで待って変換する。</summary>
    public ConversionService.ShownView? ShownConversion { get; init; }

    /// <summary>
    /// クリップボードの文字 (設定 Settings.ClipboardCandidates が ON のときだけ、変換した瞬間に 1 回読む)。
    /// 読めない・文字ではない・履歴に残さない印がある (パスワード管理ソフトなど) ときは null。
    /// </summary>
    public Func<string?> Clipboard { get; init; } = () => null;

    /// <summary>今再生している曲 (曲名・アーティスト。「なう」の候補に出す。issue #1400)。読めない・再生していなければ null。</summary>
    public Func<(string Title, string Artist)?> NowPlaying { get; init; } = () => null;

    /// <summary>Windows に登録されている、別のビルドの Meltype IME の版 (Ime の IImeEnvironment.OtherTipVersion。「ばーじょん」の候補に出す)。</summary>
    public Func<string?> OtherTipVersion { get; init; } = () => null;

    /// <summary>ユーザーが選び直して覚えた、読み reading の変換 (次から最初の候補にする)。無ければ null。</summary>
    public string? LearnedConversion(string reading) => History?.Get(reading);
}

/// <summary>文節を作る処理が使う辞書・学習データと、設定でない外の入力。Composition の CompositionServices がこれを継ぐ。</summary>
internal record ConversionSources
{
    /// <summary>同音異義語などの補助候補。</summary>
    public CandidateDictionary? Candidates { get; init; }

    /// <summary>前後の文字列の手がかりで候補を選ぶ規則 (気温 → 暑い)。</summary>
    public ContextRules? ContextRules { get; init; }

    /// <summary>ユーザーが選び直した変換の記録 (次から最初の候補にする)。</summary>
    public ConversionHistory? History { get; init; }

    /// <summary>英訳の候補 (複雑な → complex)。null なら出さない。</summary>
    public TranslationDictionary? Translations { get; init; }

    /// <summary>今の時刻 (いま・なう → 17:22 の候補に使う。テストで差し替える)。</summary>
    public Func<DateTime> Now { get; init; } = () => DateTime.Now;

    /// <summary>選んだ英訳の記録 (普通の変換の学習より弱く効かせる)。</summary>
    public ChoiceCounts? TranslationHistory { get; init; }

    /// <summary>選んだユーティリティ変換の書式の記録。</summary>
    public ChoiceCounts? UtilityFormats { get; init; }

    /// <summary>ユーザー辞書 (変換で最優先に使う)。</summary>
    public UserDictionary? UserDictionary { get; init; }

    internal Func<GitHubIssueTitles?> GitHubTitles { get; init; } = () => null;

    /// <summary>ユーザーが入れたプラグイン (変換エンジンを用意する前とテストでは null)。</summary>
    internal Func<PluginHost?> Plugins { get; init; } = () => null;

    /// <summary>ユーザーが英字 / かなに直した語の学習。</summary>
    public LanguageMemory? Languages { get; init; }
}
