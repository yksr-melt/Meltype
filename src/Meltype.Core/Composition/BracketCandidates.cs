// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Dictionary;
using Meltype.Libraries.Chars;
using Meltype.Notation;

namespace Meltype.Composition;

/// <summary>
/// 片括弧と空の括弧ペアの候補を、Meltype の定義だけから生成する。
/// OS・外部変換エンジンの候補は混ぜず、入力した系統だけを、入力形とその幅違いから順に出す。
/// 片括弧の閉じ括弧は、同じ行のキャレットより前に同じ系統の未閉じ開き括弧があれば、その閉じ括弧を第一候補にする。
/// Notes は Windows の幅の表示用。Mac・Linux の候補表示には新しい注記処理を追加しない。
/// </summary>
internal sealed record BracketCandidates(List<string> Candidates, List<CandidateNote> Notes)
{
    private enum Group { Round, Square, Curly, Angle, Quote, SingleQuote }

    // 幅違いの対応形がある記号だけに注記を付ける。None は「半角」の意味ではなく、注記を表示しない指定。
    private sealed record Entry(string Pair, Group Group, CandidateNote Note = CandidateNote.None, string? OtherWidth = null);

    private static readonly char[] LineBreaks = ['\r', '\n'];

    // 第一候補とその幅違いを取り出した後の基準順。左右・ペアを別々に管理せず、この定義を共用する。
    private static readonly Entry[] Entries =
    [
        new("「」", Group.Square, CandidateNote.FullWidth, "｢｣"),
        new("『』", Group.Square),
        new("（）", Group.Round, CandidateNote.FullWidth, "()"),
        new("()", Group.Round, CandidateNote.HalfWidth, "（）"),
        new("［］", Group.Square, CandidateNote.FullWidth, "[]"),
        new("[]", Group.Square, CandidateNote.HalfWidth, "［］"),
        new("｛｝", Group.Curly, CandidateNote.FullWidth, "{}"),
        new("{}", Group.Curly, CandidateNote.HalfWidth, "｛｝"),
        new("【】", Group.Square),
        new("〈〉", Group.Angle),
        new("《》", Group.Angle),
        new("〔〕", Group.Square),
        new("｢｣", Group.Square, CandidateNote.HalfWidth, "「」"),
        new("＜＞", Group.Angle, CandidateNote.FullWidth, "<>"),
        new("<>", Group.Angle, CandidateNote.HalfWidth, "＜＞"),
        // 引用符は開きと閉じが同じ記号なので、片方だけの入力 (" ') は対象外 (組の候補だけを出す)
        new("””", Group.Quote),
        new("“”", Group.Quote),
        new("〝〟", Group.Quote),
        new("＂＂", Group.Quote, CandidateNote.FullWidth, "\"\""),
        new("\"\"", Group.Quote, CandidateNote.HalfWidth, "＂＂"),
        new("’’", Group.SingleQuote),
        new("‘’", Group.SingleQuote),
        new("＇＇", Group.SingleQuote, CandidateNote.FullWidth, "''"),
        new("''", Group.SingleQuote, CandidateNote.HalfWidth, "＇＇"),
    ];

    /// <summary>空の括弧ペア (候補に出す組) か。設定「カッコを打ったら中にカーソルを移動」の対象。</summary>
    internal static bool IsEmptyPair(string text) => Entries.Any(e => e.Pair == text);

    internal static BracketCandidates? For(string input, string? precedingText = null)
    {
        // 本文・空白・不一致の組・複数組は対象外。文章中の括弧の変換には介入しない。
        if (input.Length is not (1 or 2)) return null;
        var first = Entries.FirstOrDefault(e => input.Length == 2 ? e.Pair == input : e.Group is not (Group.Quote or Group.SingleQuote) && e.Pair.Contains(input[0]));
        if (first is null) return null;
        var side = input.Length == 2 ? -1 : first.Pair[0] == input[0] ? 0 : 1;
        var preferred = side == 1 ? UnclosedOpener(precedingText, first.Group) ?? first : first;
        var ordered = Entries.Where(e => e.Group == first.Group)
            .OrderBy(e => e == preferred ? 0 : e.Pair == preferred.OtherWidth ? 1 : 2).ToList();
        return new BracketCandidates(
            ordered.Select(e => side < 0 ? e.Pair : e.Pair[side].ToString()).ToList(),
            ordered.Select(e => e.Note).ToList());
    }

    // 候補ウィンドウに「括弧で囲んだ選択文字」を複数並べて表示するため、段落や長文の選択で候補一覧が極端に長くなったり
    // 上書き打ち直しの意図と衝突したりしないよう、1 語〜短い 1 文を想定した上限を 256 文字とする。
    private const int MaxSelectionLength = 256;

    /// <summary>
    /// 選択中の 1 行テキスト selected を、押した開き記号 opener に対応する括弧ペアで両端から囲んだ候補を生成する。
    /// 末尾には単体の開き記号を残し、選択を上書きして打ち直したい場合にも対応する。
    /// 対象外の記号・空・複数行・制御文字・<see cref="MaxSelectionLength"/> 文字超の選択には null を返す。
    /// </summary>
    internal static BracketCandidates? Wrap(char opener, string selected, SymbolStyle symbols)
    {
        if (selected.Length is 0 or > MaxSelectionLength || string.IsNullOrWhiteSpace(selected) || !TextChars.IsOneLine(selected))
            return null;
        if (opener == '`')
            return new([$"`{selected}`", "`"], [CandidateNote.None, CandidateNote.None]);

        var preferredPair = opener switch
        {
            '[' => $"{NotationRules.Symbol('[', symbols)}{NotationRules.Symbol(']', symbols)}",
            '(' => $"{NotationRules.Symbol('(', symbols)}{NotationRules.Symbol(')', symbols)}",
            '{' => $"{NotationRules.Symbol('{', symbols)}{NotationRules.Symbol('}', symbols)}",
            '"' => $"{NotationRules.Symbol('"', symbols)}{NotationRules.Symbol('"', symbols)}",
            '\'' => $"{NotationRules.Symbol('\'', symbols)}{NotationRules.Symbol('\'', symbols)}",
            _ => null,
        };
        if (preferredPair is null || For(preferredPair) is not { } pairs) return null;

        var candidates = pairs.Candidates.Select(pair => $"{pair[0]}{selected}{pair[1]}").ToList();
        var notes = pairs.Notes.ToList();
        candidates.Add(preferredPair[0].ToString());
        notes.Add(CandidateNote.None);
        return new(candidates, notes);
    }

    // 同じ行の閉じられていない括弧を探す。
    private static Entry? UnclosedOpener(string? precedingText, Group group)
    {
        if (string.IsNullOrEmpty(precedingText)) return null;
        var start = precedingText.LastIndexOfAny(LineBreaks) + 1;
        var open = new List<Entry>();
        for (var i = start; i < precedingText.Length; i++)
        {
            var c = precedingText[i];
            var entry = Entries.FirstOrDefault(e => e.Group == group && (e.Pair[0] == c || e.Pair[1] == c));
            if (entry is null) continue;
            if (entry.Pair[0] == c)
            {
                open.Add(entry);
            }
            else if (open.LastIndexOf(entry) is >= 0 and var matched)
            {
                // 外側の括弧を閉じたときは内側で閉じられなかった括弧も終わらせる。
                open.RemoveRange(matched, open.Count - matched);
            }
        }
        return open.Count > 0 ? open[^1] : null;
    }
}
