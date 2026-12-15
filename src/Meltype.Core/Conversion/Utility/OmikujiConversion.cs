// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Immutable;
namespace Meltype.Conversion.Utility;

/// <summary>
/// おみくじ に、その日のおみくじを出す (【大吉】…。ラッキーキー: F7)。
/// 結果は日付だけで決めるので、何度変換しても、Meltype を起動し直しても、次の更新まで同じ結果になる (保存しない)。
/// 日付は午前 4 時に変わる (夜ふかしして 0 時を過ぎても、寝る前は同じ日のおみくじ)。
/// </summary>
internal sealed class OmikujiConversion : IUtilityConversion
{
    // 運勢は、良いものほど多く入れて出やすくする (凶は 1/16)
    private static readonly ImmutableArray<string> Fortunes = ["大吉", "大吉", "中吉", "中吉", "中吉", "小吉", "小吉", "小吉", "吉", "吉", "吉", "末吉", "末吉", "半吉", "末小吉", "凶"];

    private static readonly ImmutableArray<string> Messages =
    [
        "打ったとおりに変換される日。迷わず長い文を書こう",
        "英語と日本語の切り替えが冴える日。カタカナ語も怖くない",
        "誤変換が少ない日。送る前の見直しは軽めで大丈夫",
        "言葉がすらすら出る日。下書きを一気に書き上げよう",
        "思わぬ候補に出会う日。Space をもう一回押してみよう",
        "Backspace の回数が減る日。指が軽い",
        "いつもの言い回しを変えてみると吉。新しい語を辞書に",
        "短く書くほど伝わる日。一文を短く切ろう",
        "返信は早めが吉。打ちかけのメッセージを片付けよう",
        "読み返すと良いことがある日。確定の前にひと呼吸",
        "同音異義語に注意。候補をよく見て選ぼう",
        "コードを書くと捗る日。コメントは日本語で丁寧に",
        "絵文字が効く日。かたい文に 1 つ添えてみよう",
        "久しぶりの人に連絡すると吉",
        "ローマ字の打ち間違いに注意。nn を忘れずに",
        "敬語が冴える日。大事なメールは今日のうちに",
    ];

    private static readonly ImmutableArray<string> LuckyKeys = ["Space", "Enter", "Tab", "Esc", "F6", "F7", "F8", "F9", "F10", "Backspace", "変換", "無変換"];

    public UtilityCandidates? Convert(UtilityInput input) =>
        input.Reading == "おみくじ" ? new([Draw(input.Context.Now)], UtilityPlacement.Append) : null;

    internal static string Draw(DateTime now)
    {
        var day = (ulong)DateOnly.FromDateTime(now.AddHours(-4)).DayNumber;
        // 日付の番号を混ぜて (乗算で散らす)、運勢・言葉・キーを別の桁から選ぶ。string.GetHashCode は起動ごとに変わるので使わない
        var hash = (day + 1) * 0x9E3779B97F4A7C15UL;
        hash ^= hash >> 29;
        return $"【{Fortunes[(int)(hash % (ulong)Fortunes.Length)]}】{Messages[(int)(hash / 16 % (ulong)Messages.Length)]}。ラッキーキー: {LuckyKeys[(int)(hash / 256 % (ulong)LuckyKeys.Length)]}";
    }
}
