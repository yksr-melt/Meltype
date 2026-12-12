// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Immutable;
using System.Collections.Frozen;

namespace Meltype.Conversion.Utility;

/// <summary>
/// LaTeX の記号コマンド (\alpha・\sum・\to・\neq 等) を変換キーで Unicode 数学記号へ変換する。
/// Enter / Space では保護区間 (ProtectedKind.LatexCommand) として原文のまま確定されるため、LaTeX 本文の執筆を妨げない。
/// </summary>
internal sealed class LatexSymbolConversion : IUtilityConversion
{
    private static readonly FrozenDictionary<string, ImmutableArray<string>> Symbols = new Dictionary<string, ImmutableArray<string>>(StringComparer.Ordinal)
    {
        // ギリシャ文字 (小文字)
        [@"\alpha"] = ["α"],
        [@"\beta"] = ["β"],
        [@"\gamma"] = ["γ"],
        [@"\delta"] = ["δ"],
        [@"\epsilon"] = ["ε"],
        [@"\varepsilon"] = ["ε"],
        [@"\zeta"] = ["ζ"],
        [@"\eta"] = ["η"],
        [@"\theta"] = ["θ"],
        [@"\vartheta"] = ["ϑ", "θ"],
        [@"\iota"] = ["ι"],
        [@"\kappa"] = ["κ"],
        [@"\lambda"] = ["λ"],
        [@"\mu"] = ["μ"],
        [@"\nu"] = ["ν"],
        [@"\xi"] = ["ξ"],
        [@"\pi"] = ["π"],
        [@"\rho"] = ["ρ"],
        [@"\sigma"] = ["σ"],
        [@"\tau"] = ["τ"],
        [@"\upsilon"] = ["υ"],
        [@"\phi"] = ["φ"],
        [@"\varphi"] = ["φ"],
        [@"\chi"] = ["χ"],
        [@"\psi"] = ["ψ"],
        [@"\omega"] = ["ω"],

        // ギリシャ文字 (大文字)
        [@"\Gamma"] = ["Γ"],
        [@"\Delta"] = ["Δ"],
        [@"\Theta"] = ["Θ"],
        [@"\Lambda"] = ["Λ"],
        [@"\Xi"] = ["Ξ"],
        [@"\Pi"] = ["Π"],
        [@"\Sigma"] = ["Σ"],
        [@"\Phi"] = ["Φ"],
        [@"\Psi"] = ["Ψ"],
        [@"\Omega"] = ["Ω"],

        // 演算子・関係記号
        [@"\pm"] = ["±"],
        [@"\mp"] = ["∓"],
        [@"\times"] = ["×"],
        [@"\div"] = ["÷"],
        [@"\cdot"] = ["·", "・"],
        [@"\neq"] = ["≠"],
        [@"\ne"] = ["≠"],
        [@"\le"] = ["≤", "≦"],
        [@"\leq"] = ["≤", "≦"],
        [@"\ge"] = ["≥", "≧"],
        [@"\geq"] = ["≥", "≧"],
        [@"\approx"] = ["≈", "≒"],
        [@"\equiv"] = ["≡"],
        [@"\sim"] = ["∼"],
        [@"\propto"] = ["∝"],
        [@"\ll"] = ["≪"],
        [@"\gg"] = ["≫"],

        // 集合・論理・微積・その他
        [@"\in"] = ["∈"],
        [@"\notin"] = ["∉"],
        [@"\ni"] = ["∋"],
        [@"\subset"] = ["⊂"],
        [@"\supset"] = ["⊃"],
        [@"\subseteq"] = ["⊆"],
        [@"\supseteq"] = ["⊇"],
        [@"\cup"] = ["∪"],
        [@"\cap"] = ["∩"],
        [@"\emptyset"] = ["∅"],
        [@"\varnothing"] = ["∅"],
        [@"\forall"] = ["∀"],
        [@"\exists"] = ["∃"],
        [@"\neg"] = ["¬"],
        [@"\land"] = ["∧"],
        [@"\lor"] = ["∨"],
        [@"\sum"] = ["∑"],
        [@"\prod"] = ["∏"],
        [@"\int"] = ["∫"],
        [@"\oint"] = ["∮"],
        [@"\partial"] = ["∂"],
        [@"\nabla"] = ["∇"],
        [@"\infty"] = ["∞"],
        [@"\sqrt"] = ["√"],
        [@"\degree"] = ["°"],
        [@"\therefore"] = ["∴"],
        [@"\because"] = ["∵"],
        [@"\cdots"] = ["⋯"],
        [@"\ldots"] = ["…"],

        // 矢印
        [@"\to"] = ["→"],
        [@"\rightarrow"] = ["→"],
        [@"\leftarrow"] = ["←"],
        [@"\leftrightarrow"] = ["↔"],
        [@"\Rightarrow"] = ["⇒"],
        [@"\Leftarrow"] = ["⇐"],
        [@"\Leftrightarrow"] = ["⇔"],
        [@"\iff"] = ["⇔"],
        [@"\mapsto"] = ["↦"],
    }.ToFrozenDictionary(StringComparer.Ordinal);

    public UtilityCandidates? Convert(UtilityInput input)
    {
        if (input.Text.KanaInput || input.Text.Mode != DisplayMode.Auto) return null;
        var raw = CompositionText.Raw(input.Text);
        return Symbols.TryGetValue(raw, out var symbols)
            ? new([.. symbols, raw], UtilityPlacement.Replace)
            : null;
    }
}
