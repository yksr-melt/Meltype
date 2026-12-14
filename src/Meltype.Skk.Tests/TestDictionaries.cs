// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 MeltypeSKK Contributors

namespace Meltype.Skk.Tests;

/// <summary>テストで読む辞書。EUC-JP の辞書は TestData/ のファイル、UTF-8 の辞書はテストの中で書いた一時ファイル。</summary>
internal static class TestDictionaries
{
    /// <summary>TestData/SKK-JISYO.test (EUC-JP で保存した自作の小さな辞書)。</summary>
    public static string EucJpPath => Path.Combine(AppContext.BaseDirectory, "TestData", "SKK-JISYO.test");

    public static SkkDictionary LoadEucJp() => SkkDictionary.Load(EucJpPath);

    /// <summary>lines を UTF-8 (BOM なし) で一時ファイルに書いて読み込む。</summary>
    public static SkkDictionary LoadUtf8(params string[] lines)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, string.Join('\n', lines) + "\n");
            return SkkDictionary.Load(path);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
