// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Tests;

// Version_PrintsMeltypePrefixAndExitsZero がプロセス全体の Console の出力先を替えるので、ほかのテストと並列に実行しない
// (並列に動くテストが Console に書くと、その行を出力として読んでしまう)
[Collection(nameof(CliTests))]
public static class CliTests
{
    [Fact]
    public static void Version_PrintsMeltypePrefixAndExitsZero()
    {
        var previous = Console.Out;
        using var writer = new StringWriter();
        Console.SetOut(writer);
        try
        {
            var code = Program.Main(["--version"]);
            Assert.Equal(0, code, "exit code");
            var line = writer.ToString().TrimEnd('\r', '\n');
            Assert.True(line.StartsWith("Meltype ", StringComparison.Ordinal), line);
            Assert.True(line.Length > "Meltype ".Length, line);
        }
        finally
        {
            Console.SetOut(previous);
        }
    }
    [Fact]
    public static void Repro_LearnsLessonsBeforeTyping()
    {
        // --learn の手順で選んだ変換を覚えてから打つ。打つ入力欄は覚えたものを読むだけで、覚えない
        var history = new Meltype.Learning.ConversionHistory(null);
        TypingHarness.Keyboard Create() => new(live: true, history: history) { Private = true };
        var learned = Repro.Learn(Create, [Repro.Lesson.Parse("toutennwo → 読点を")]);
        Assert.Equal("読点を", string.Join(",", learned ?? []), "手順で確定したもの");
        var result = Repro.Run(Create, "toutennwo", "enter", convert: true);
        Assert.Equal("読点を", result.Committed, "手順で選んだ変換で確定する。手順で確定したものは前の文にならない");
        Assert.Equal("読点を", result.Converted, "手順で選んだ変換が最初の候補になる");
        Assert.Equal(1, history.Count, "打った入力欄は覚えない");

        Assert.True(Repro.Learn(Create, []) is null, "手順が無ければ学習を出さない");
        var fresh = Repro.Run(() => new TypingHarness.Keyboard(live: true) { Private = true }, "toutennwo", "space", convert: true);
        Assert.True(fresh.Converted != "読点を", "覚えていなければ変換エンジンの最初の候補: " + fresh.Converted);
    }

    private sealed class ContextConverter : TestConverter
    {
        public string? Before { get; private set; }

        public override IReadOnlyList<Meltype.Conversion.Engines.ConversionClause>? ConvertClauses(string hiragana, string? before)
        {
            if (before is not null) Before = before;
            return null;
        }
    }

    [Fact]
    public static void Repro_TypesAfterContext()
    {
        // --context の前の文は変換エンジンに文脈として渡り、結果には含めない
        var converter = new ContextConverter();
        var result = Repro.Run(() => new TypingHarness.Keyboard(live: true, converter: converter) { Private = true }, "kyou", "enter", convert: true, context: "昨日は雨でしたが、");
        Assert.Equal("昨日は雨でしたが、", converter.Before ?? "(なし)");
        Assert.Equal("きょう", result.Committed);
        Assert.Equal("きょう", result.Converted);
    }

    [Fact]
    public static void Repro_OptionValuesAreNotReadAsOptions()
    {
        // 前の文・手順の値がオプションの名前と同じでも、値として読む
        var request = Repro.Request.Parse(["kyou", "space", "--context", "--learn", "--learn", "--context"]);
        Assert.Equal("space", request.Last);
        Assert.Equal("--learn", request.Context);
        Assert.Equal("--context", string.Join(",", request.Lessons.Select(l => l.Keys)));

        var withoutLast = Repro.Request.Parse(["kyou", "--context", "AI"]);
        Assert.Equal("enter", withoutLast.Last, "最後のキーが無ければ enter");
        Assert.Equal("AI", withoutLast.Context);
    }

    [Fact]
    public static void Repro_LessonWithoutWordCommitsAsTyped()
    {
        var lesson = Repro.Lesson.Parse("niti");
        Assert.True(lesson.Text is null, "確定した語が無ければ、打って Enter で確定する");
        Assert.Equal("niti", Repro.Lesson.Parse(" niti → ").Keys, "前後の空白は打たない");
    }
}

[CollectionDefinition(nameof(CliTests), DisableParallelization = true)]
public sealed class CliTestsWithoutParallelization;
