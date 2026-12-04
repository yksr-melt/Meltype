// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Globalization;
using System.Text;

namespace Meltype.Dictionary;

/// <summary>化学式の元素数を数え、Meltype の原子量で式量・分子量を計算する。化学名の解析は行わない。</summary>
internal static class ChemicalFormula
{
    private const string Subscripts = "₀₁₂₃₄₅₆₇₈₉";

    public static string ToSubscript(string formula)
    {
        var result = new StringBuilder(formula.Length);
        var hydrateCoefficient = false;
        foreach (var character in formula)
        {
            if (character is '·' or '.')
                hydrateCoefficient = true;
            else if (character is >= '0' and <= '9')
            {
                result.Append(hydrateCoefficient ? character : Subscripts[character - '0']);
                continue;
            }
            else
                hydrateCoefficient = false;
            result.Append(character);
        }
        return result.ToString();
    }

    public static bool TryCalculateMass(string formula, out decimal mass)
    {
        mass = 0;
        const string halfHydrateMarker = "·½";
        var halfHydrate = formula.IndexOf(halfHydrateMarker, StringComparison.Ordinal);
        if (halfHydrate >= 0)
        {
            if (formula.IndexOf("·½", halfHydrate + 1, StringComparison.Ordinal) >= 0 ||
                !TryCalculateMass(formula[..halfHydrate], out var baseMass) ||
                !TryCalculateMass(formula[(halfHydrate + halfHydrateMarker.Length)..], out var waterMass)) return false;
            // 半水和物では、付加された水分子の質量だけを 1/2 として式量に足す。
            try { mass = checked(baseMass + waterMass / 2m); }
            catch (OverflowException) { mass = 0; return false; }
            return true;
        }
        if (!TryParse(formula, out var counts)) return false;
        foreach (var (symbol, count) in counts)
        {
            if (AtomicWeights.Get(symbol) is not { } weight) return false;
            try { mass = checked(mass + checked(weight * count)); }
            catch (OverflowException) { mass = 0; return false; }
        }
        return true;
    }

    public static bool TryParse(string formula, out IReadOnlyDictionary<string, int> counts)
    {
        counts = new Dictionary<string, int>();
        if (string.IsNullOrWhiteSpace(formula)) return false;
        var text = formula.Trim();
        var total = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var part in text.Split(['·', '.'], StringSplitOptions.RemoveEmptyEntries))
        {
            var parser = new FormulaParser(part);
            if (!parser.TryParse(out var partCounts)) return false;
            foreach (var (symbol, count) in partCounts)
            {
                try { total[symbol] = checked(total.GetValueOrDefault(symbol) + count); }
                catch (OverflowException) { return false; }
            }
        }
        if (total.Count == 0) return false;
        counts = total;
        return true;
    }

    private sealed class FormulaParser(string text)
    {
        private int _position;

        public bool TryParse(out Dictionary<string, int> counts)
        {
            counts = [];
            var partMultiplier = ReadNumber();
            if (partMultiplier == 0) return false;
            if (!ReadSequence(counts, terminator: '\0') || _position != text.Length) return false;
            if (partMultiplier != 1)
            {
                foreach (var symbol in counts.Keys.ToArray())
                {
                    try { counts[symbol] = checked(counts[symbol] * partMultiplier); }
                    catch (OverflowException) { return false; }
                }
            }
            return counts.Count > 0;
        }

        private bool ReadSequence(Dictionary<string, int> counts, char terminator)
        {
            while (_position < text.Length)
            {
                var current = text[_position];
                if (current == terminator && terminator != '\0') { _position++; return true; }
                if (current == ':') { _position++; continue; } // カルベンのルイス式に付く孤立電子対の記号。
                if (current is '-' or '=' or '≡') { _position++; continue; }
                if (current is '(' or '[')
                {
                    var close = current == '(' ? ')' : ']';
                    _position++;
                    var nested = new Dictionary<string, int>(StringComparer.Ordinal);
                    if (!ReadSequence(nested, close) || nested.Count == 0) return false;
                    var multiplier = ReadNumber();
                    if (multiplier == 0) return false;
                    foreach (var (symbol, count) in nested)
                    {
                        try { counts[symbol] = checked(counts.GetValueOrDefault(symbol) + checked(count * multiplier)); }
                        catch (OverflowException) { return false; }
                    }
                    continue;
                }
                if (current is ')' or ']') return false;
                if (current is < 'A' or > 'Z') return false;
                var start = _position++;
                while (_position < text.Length && text[_position] is >= 'a' and <= 'z') _position++;
                var symbolName = text[start.._position];
                if (!AtomicWeights.IsElement(symbolName)) return false;
                var atomCount = ReadNumber();
                if (atomCount == 0) return false;
                try { counts[symbolName] = checked(counts.GetValueOrDefault(symbolName) + atomCount); }
                catch (OverflowException) { return false; }
            }
            return terminator == '\0';
        }

        private int ReadNumber()
        {
            var start = _position;
            while (_position < text.Length && char.IsAsciiDigit(text[_position])) _position++;
            if (start == _position) return 1;
            return int.TryParse(text.AsSpan(start, _position - start), NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0 ? number : 0;
        }
    }
}
