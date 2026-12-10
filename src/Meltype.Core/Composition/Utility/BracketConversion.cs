// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Composition;
using Meltype.Notation;

namespace Meltype.Composition.Utility;

/// <summary>
/// 片括弧と空の括弧ペアだけの入力に、括弧の候補だけを出す (issue #870。<see cref="BracketCandidates"/>)。
/// 第一候補は入力方式と記号設定を反映した形を優先する。通常の [ ] は設定に従い「」または［］になる。
/// 波括弧・不等号形には専用の幅設定がないため、自動全角化だけを戻し、入力した幅を第一候補にする。
/// かな入力の Raw は物理キーの表記なので、同じ幅の戻し方は適用しない。
/// </summary>
internal sealed class BracketConversion : IUtilityConversion
{
    public UtilityCandidates? Convert(UtilityInput input)
    {
        var text = input.Text;
        var units = CompositionText.Units(text);
        if (input.Direct || text.Mode is DisplayMode.HalfWidthAlphanumeric or DisplayMode.FullWidthAlphanumeric ||
            CompositionText.Pending(text).Length > 0 || units.Count is not (1 or 2) || CompositionText.ProtectedSpans(text).Count > 0) return null;
        // 対になる記号は読みでは打った半角なので、日本語の中の形 ([ → 「) にする
        var bracket = string.Concat(units.Select(u => !text.KanaInput && u.Raw is "{" or "}" or "<" or ">" ? u.Raw
            : u.Kana is [var c] ? NotationRules.Symbol(c, text.Symbols).ToString() : u.Kana));
        // z] のように特定の括弧を明示した入力は、前の開き括弧で上書きせず入力形を第一候補に保つ。
        var precedingText = units is [{ Raw.Length: 1 }] ? input.Context.PrecedingText : null;
        var brackets = BracketCandidates.For(bracket, precedingText);
        // 設定「カッコを打ったら中にカーソルを移動」ON で、入力開始時に 1 行の選択文字がある状態で
        // 開き記号だけを Space で変換したときは、選択文字を囲んだ候補を括弧の候補の前に並べる。
        if (input.Context.Trigger == ConversionTrigger.Space && !text.KanaInput && input.Context.Settings.CursorIntoBrackets &&
            units is [{ Raw: [var opener] }] && input.Context.SelectionAtStart is { Length: > 0 } selected &&
            BracketCandidates.Wrap(opener, selected, text.Symbols) is { } wrapped)
        {
            List<string> candidates = [.. wrapped.Candidates];
            List<Dictionary.CandidateNote> notes = [.. wrapped.Notes];
            if (brackets is not null)
            {
                candidates.AddRange(brackets.Candidates);
                notes.AddRange(brackets.Notes);
            }
            else
            {
                candidates.Add(bracket);
                notes.Add(Dictionary.CandidateNote.None);
            }
            return new(candidates, UtilityPlacement.Replace) { Reading = bracket, Notes = notes };
        }
        return brackets is not null
            ? new(brackets.Candidates, UtilityPlacement.Replace) { Reading = bracket, Notes = brackets.Notes }
            : null;
    }
}
