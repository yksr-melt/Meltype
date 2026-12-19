// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Libraries.Lexicon;

namespace Meltype.Detection;

/// <summary>
/// かな入力の判定 (設計書 §14)。IME が閉じている状態で打たれたキーを設定のかな配列で読んだかなが、
/// 日本語として妥当か (辞書との前方一致) を評価する。
/// ローマ字入力かかな入力かを厳密に識別する必要はなく、日本語らしさの加点だけを返す。
/// </summary>
internal sealed class KanaDetector
{
    private readonly PackedWordSet _words;

    public KanaDetector(IEnumerable<string> canonicalRomajiWords, RomajiDetector romaji)
    {
        var words = new List<string>();
        foreach (var word in canonicalRomajiWords)
        {
            var analysis = romaji.Analyze(word, final: true);
            if (!analysis.IsValid || analysis.Partial.Length > 0) continue;
            words.Add(analysis.Kana);
        }
        _words = PackedWordSet.FromWords(words);
    }

    /// <summary>辞書 (treat-as-japanese.txt) の日本語の語のかなか。</summary>
    public bool IsJapaneseWord(string kana) => _words.Contains(kana);

    /// <summary>かなとして妥当なら true を返し、加点を output に積む。kana が null なら、かな配列として読めないキーがある。</summary>
    public bool Evaluate(string? kana, List<Contribution> output)
    {
        if (kana is null)
        {
            output.Add(new Contribution("Kana", 0, 0, "かな配列として読めない"));
            return false;
        }
        if (kana.Length == 0) return true;
        if (kana[0] is 'ん' or 'ー')
        {
            output.Add(new Contribution("Kana", 0, 0, $"「{kana}」は語頭として不自然"));
            return false;
        }

        if (kana.Length >= 2 && _words.Contains(kana))
        {
            output.Add(new Contribution("Kana", 5, 0, $"かな入力「{kana}」が辞書の語と一致"));
        }
        else if (kana.Length >= 3 && _words.HasPrefix(kana))
        {
            output.Add(new Contribution("Kana", 4, 0, $"かな入力「{kana}」が辞書の語の先頭と一致"));
        }
        else if (kana.Length == 2 && _words.HasPrefix(kana))
        {
            output.Add(new Contribution("Kana", 2, 0, $"かな入力「{kana}」"));
        }
        else if (kana.Length >= 3)
        {
            // 辞書に無い 3 文字以上のかな列は日本語としての根拠が弱い。
            return false;
        }
        return true;
    }
}
