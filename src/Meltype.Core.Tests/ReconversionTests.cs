// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Composition;
using Meltype.Composition.Utility;
using Meltype.Config;
using Meltype.Detection;
using Meltype.Diagnostics;
using Meltype.Dictionary;
using Meltype.Conversion;
using Meltype.Conversion.Engines;
using Meltype.Ime;
using Meltype.Input;
using Meltype.Learning;
using Meltype.Libraries.Chars;
using Meltype.Notation;
using static Meltype.DevTools.TypingHarness;

namespace Meltype.Tests;

/// <summary>選択した文字の再変換。</summary>
public static class ReconversionTests
{
    [Fact]
    public static void Reconversion_RomajiTextBecomesJapanese()
    {
        // #288: ローマ字のまま入った文を選んで変換キー → Meltype の判定で日本語の所だけを日本語にして候補に出す。Enter で置き換える
        foreach (var (selected, expected) in new[]
        {
            ("kyouha iitenki desu ne", "きょうはいいてんきですね"),
            ("asita no meeting de review shimasu", "あしたの meeting で review します"),
            ("PR no review onegai shimasu", "PR の review おねがいします"),
            ("iphone wo kau", "iPhone をかう"),
        })
        {
            var k = new Keyboard();
            var selection = new ReconversionSelection(selected, selected);
            k.Host.Selection = selection;
            k.Press(VirtualKeys.Convert);
            Assert.True(k.Host.View?.Converting == true, selected + ": 候補を出す");
            Assert.Equal(expected, k.Showing, selected);
            Assert.True(k.Host.View!.Candidates.Contains(selected), "選んだままの文も候補に");
            Assert.Equal(0, k.Host.Output.Count, "Enter まで置き換えない");
            k.Press(VirtualKeys.Return);
            Assert.True(k.Host.Events.Any(e => e == $"replace:{selected}:{expected}"), string.Join(" ", k.Host.Events));
        }
        // 選んだ文は、設定「自動判定」が OFF でも同じく読む (打っている入力の設定は使わない)
        var manual = new Keyboard { Manual = true };
        manual.Host.Selection = new ReconversionSelection("asita no meeting de review shimasu", "asita no meeting de review shimasu");
        manual.Press(VirtualKeys.Convert);
        Assert.Equal("あしたの meeting で review します", manual.Showing);
        // 日本語にする所が無い英文は、今までの再変換と同じく扱う (英文を勝手に日本語にしない)
        var english = new Keyboard(direct: true);
        english.Host.Selection = new ReconversionSelection("this is a pen", "this is a pen");
        english.Press(VirtualKeys.Convert);
        Assert.True(english.Showing is null || !english.Showing.Any(c => c is >= 'ぁ' and <= 'ゖ'), "英文を日本語にしない: " + english.Showing);
    }
    [Fact]
    public static void Reconversion_ReplacesSelectedTextOnlyOnCommit()
    {
        var k = new Keyboard();
        var selection = new ReconversionSelection("今日", "きょう");
        k.Host.Selection = selection;
        k.Press(VirtualKeys.Convert);
        Assert.True(k.Host.View?.Converting == true, "選択文字の候補を表示する");
        Assert.True(ReferenceEquals(selection, k.Host.Selection), "確定前は選択文字を維持する");
        Assert.Empty(k.Host.Output);
        var candidate = k.Showing;
        k.Press(VirtualKeys.Return);
        Assert.Equal(candidate, k.Host.Document);
        Assert.True(k.Host.Events.Any(e => e.StartsWith("replace:今日:", StringComparison.Ordinal)), "選択範囲を置き換える");
        Assert.True(!k.Captured, "確定後はキーを解放する");

        k = new Keyboard();
        k.Host.Selection = new ReconversionSelection("単位を取る", "たんいをとる");
        k.Press(VirtualKeys.Convert);
        Assert.True(k.Host.View?.Converting == true, "選択範囲を再変換");
        Assert.Equal("単位を|取る", string.Join("|", k.Host.View!.Clauses!));
        Assert.Equal(0, k.Host.View.SelectedClause, "先頭の文節を選ぶ");
        Assert.Equal(0, k.Host.Output.Count, "確定までは選択範囲を置き換えない");
    }
    [Fact]
    public static void Reconversion_EscapeLeavesSelectionUntouched()
    {
        var k = new Keyboard();
        var selection = new ReconversionSelection("今日", "きょう");
        k.Host.Selection = selection;
        k.Press(VirtualKeys.Convert);
        k.Press(VirtualKeys.Escape);
        Assert.True(ReferenceEquals(selection, k.Host.Selection), "Esc で元の選択文字が残る");
        Assert.True(!k.Host.Events.Any(e => e.StartsWith("replace:", StringComparison.Ordinal)), "取消時は置換しない");
        Assert.True(!k.Captured, "取消後はキーを解放する");
        k.Host.Selection = null; // 選択を外してから打つ
        k.Type("kana");
        k.Press(VirtualKeys.Return);
        Assert.True(k.Host.Output.Count > 0, "取消後も通常入力できる");
    }
    [Fact]
    public static void Reconversion_WithoutSelectionDoesNothing()
    {
        var k = new Keyboard();
        k.Press(VirtualKeys.Convert);
        Assert.True(!k.Captured, "選択文字なしでは変換を開始しない");
        Assert.True(!k.Host.Events.Contains("down:1C"), "Windows IME に変換キーを渡さない");
        Assert.Empty(k.Host.Output);
    }
    [Fact]
    public static void Reconversion_DeletingReadingDoesNotAffectNextInput()
    {
        var k = new Keyboard();
        k.Host.Selection = new ReconversionSelection("橋", "はし");
        k.Press(VirtualKeys.Convert);
        k.Press(VirtualKeys.Back); // 候補選択から読みの編集に戻る。
        k.Press(VirtualKeys.Back);
        k.Press(VirtualKeys.Back);
        Assert.True(!k.Captured, "読みを消し切ったら再変換を終了する");
        k.Host.Selection = null; // 選択を外してから打つ
        k.Type("kana");
        k.Press(VirtualKeys.Return);
        Assert.True(!k.Host.Events.Any(e => e.StartsWith("replace:", StringComparison.Ordinal)), "次の入力に再変換の状態を持ち越さない");
        Assert.True(k.Host.Output.Count > 0, "次の入力は普通に確定する");
    }
    [Fact]
    public static void Reconversion_PartialCommitTreatsRemainingClausesAsNormalComposition()
    {
        // 再変換で途中の文節までを確定したら、選択範囲の置換はそこで終わり、残りの文節は通常の未確定入力として扱われる
        var converter = new SplitConverter(new()
        {
            ["たんいをとる"] = [new("たんいを", "単位を"), new("とる", "取る")],
            ["とる"] = [new("とる", "取る")],
        });
        var k = new Keyboard(converter: converter) { PartialCommit = true, ContinueAfterConversion = true };
        k.Settings.SpaceAroundEnglish = true;
        k.Host.Selection = new ReconversionSelection("単位を取る", "たんいをとる");
        k.Press(VirtualKeys.Convert);
        Assert.Equal("単位を|取る", string.Join("|", k.Host.View!.Clauses!));
        k.TypeKeys((VirtualKeys.Return, true));
        Assert.True(k.Host.Events.Contains("replace:単位を取る:単位を"), string.Join(" ", k.Host.Events));
        Assert.Equal("単位を", k.Host.Document);
        Assert.Equal("とる", k.Showing);

        // 残りの文節は再変換ではないので、変換したあとに続けて打っても確定せず、確定時は前後の空白の規則も効く
        k.Press(VirtualKeys.Space);
        Assert.Equal("取る", k.Showing);
        k.Type("PR\n");
        Assert.Equal("単位をとる PR", k.Host.Document);
    }
    private sealed class RecordingReconversionConverter : TestConverter
    {
        public List<(string Hiragana, string? Before)> Calls { get; } = [];
        public override IReadOnlyList<ConversionClause>? ConvertClauses(string hiragana, string? before)
        {
            Calls.Add((hiragana, before));
            return hiragana switch
            {
                "たんいをとる" => [new("たんいを", "単位を"), new("とる", "取る")],
                "とる" => [new("とる", "取る")],
                _ => null,
            };
        }
    }
    [Fact]
    public static void Reconversion_PartialCommitDoesNotDuplicatePrecedingContext()
    {
        // 再変換の部分確定では、置き換えた文字が直前の文脈に 2 重で記録されない (NoteCommit は Commit より前に呼ぶ)
        var converter = new RecordingReconversionConverter();
        var k = new Keyboard(live: true, converter: converter) { PartialCommit = true };
        k.Host.PrecedingText = "今日は";
        k.Host.Selection = new ReconversionSelection("単位を取る", "たんいをとる");
        k.Press(VirtualKeys.Convert);
        converter.Calls.Clear();
        k.TypeKeys((VirtualKeys.Return, true));
        Assert.Equal("取る", k.Showing);
        Assert.True(converter.Calls.Contains(("とる", "今日は単位を")), string.Join(", ", converter.Calls));
    }
}
