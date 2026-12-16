// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Conversion.Engines;

/// <summary>Zenzai の答えを Mozc の候補で文節に分けた結果 (<see cref="MozcConverter.BuildNow"/>)。</summary>
internal abstract record ClauseBuild
{
    private ClauseBuild() { }

    /// <summary>答えを作れた文節の並び。</summary>
    public sealed record Built(IReadOnlyList<ConversionClause> Clauses) : ClauseBuild;

    /// <summary>Mozc の候補で答えを作れない。</summary>
    public sealed record Unbuildable : ClauseBuild;

    /// <summary>Mozc が答えなかった (起動の途中・失敗が続いて休んでいる間)。Mozc が戻れば作れることがある。</summary>
    public sealed record Unanswered : ClauseBuild;
}
