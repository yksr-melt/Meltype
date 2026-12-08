// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Tests;

/// <summary>
/// Typing/Cases/ の TSV の 1 行を 1 件のテストにする。アプリと同じ Meltype キーボード (<see cref="Henkan.Keyboard()"/>。ライブ変換 ON、Mozc で変換) で
/// 打鍵列を打って Enter で確定し、確定した文字を比べる。
/// TSV は 1 行に「打鍵列&lt;Tab&gt;確定した文字」。# で始まる行はコメントで、すぐ下のケースの理由を書く。
/// ケースはテーマのフォルダーに、テストの名前のファイルで足す (別々の Pull Request が同じファイルの末尾に足すと、コンフリクトする)。
/// </summary>
public sealed class TypingCaseTests : IClassFixture<TypingCaseTests.Mozc>
{
    /// <summary>テストが終わったら Mozc の変換ヘルパーを止める。</summary>
    public sealed class Mozc : IDisposable
    {
        public void Dispose() => Henkan.Shutdown();
    }

    public static IEnumerable<TheoryDataRow<string, int, string, string>> Cases()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Meltype.sln"))) root = Path.GetDirectoryName(root) ?? throw new InvalidOperationException("リポジトリ (Meltype.sln) が見つからない");
        var typing = Path.Combine(root, "src", "Meltype.Core.Tests", "Typing", "Cases");
        foreach (var file in Directory.GetFiles(typing, "*.tsv", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var name = Path.GetRelativePath(typing, file).Replace('\\', '/');
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                if (lines[i].Length == 0 || lines[i].StartsWith('#')) continue;
                if (lines[i].Split('\t') is not [{ Length: > 0 } keys, var expected])
                    throw new FormatException($"{name}:{i + 1} は「打鍵列<Tab>確定した文字」の形ではありません: {lines[i]}");
                yield return new(name, i + 1, keys, expected) { TestDisplayName = $"{name}:{i + 1} {keys}" };
            }
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public static void TypedAndEntered_CommitsTheExpectedText(string file, int line, string keys, string expected)
    {
        // 前のケースの変換の控えを持ち越さない
        Henkan.Reset();
        var k = Henkan.Keyboard();
        k.Type(keys + "\n");
        Assert.Equal(expected, k.Host.Document, $"{file}:{line} {keys}");
    }
}
