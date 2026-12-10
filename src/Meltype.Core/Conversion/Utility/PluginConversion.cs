// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Conversion.Utility;

/// <summary>
/// ユーザーが入れたプラグイン (データフォルダーの plugins/*.js) の候補を、通常の候補の後ろに足す (<see cref="PluginHost"/>)。
/// プラグインは時刻や乱数で違う候補を返すことがあるので、選んでも学習しない。
/// </summary>
internal sealed class PluginConversion : IUtilityConversion
{
    public UtilityCandidates? Convert(UtilityInput input)
    {
        // 入力の全体が日本語の区間 1 つ (Reading がある) のときだけ問い合わせる。ユーティリティ変換の候補を足すと、入力の全体を最初の区間の読みの 1 つの文節にする
        // (Sentences.WithUtility) ので、英語と日本語が混ざった入力 (kyouhagoogle) では、文節の候補が最初の区間 (きょうは) だけの変換になる
        if (input.Context.Plugins is not { } plugins || input.Reading is not { } reading) return null;
        var candidates = plugins.Candidates(reading, input.Context.Deadline);
        return candidates.Count > 0 ? new(candidates, UtilityPlacement.Append) : null;
    }
}
