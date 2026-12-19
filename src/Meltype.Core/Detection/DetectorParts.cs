// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Libraries.Lexicon;

namespace Meltype.Detection;

/// <summary>
/// 判定の部品 (<see cref="CompositionDetector"/> と <see cref="ScoreEngine"/> が使う)。どれも作った後は書き換えない。
/// 組み込みの辞書だけから作る部品は、作るのに数 ms かかるので、プロセスで 1 つを共有する。
/// </summary>
internal sealed record DetectorParts(RomajiDetector Romaji, EnglishDetector English, ProperNouns Proper, KanaDetector Kana, Lazy<DictionaryDetector> Dictionary)
{
    private static readonly Lazy<DetectorParts> BuiltIn = new(() => Create(null, Config.RomajiTable.Standard));

    /// <summary>userDictionaryDirectory のユーザー辞書を重ねた部品。null なら組み込みの辞書だけ。</summary>
    public static DetectorParts Load(string? userDictionaryDirectory, Config.RomajiTable romajiTable) =>
        userDictionaryDirectory is null && romajiTable == Config.RomajiTable.Standard ? BuiltIn.Value : Create(userDictionaryDirectory, romajiTable);

    private static DetectorParts Create(string? userDictionaryDirectory, Config.RomajiTable romajiTable)
    {
        var romaji = RomajiDetector.CreateDefault(userDictionaryDirectory, romajiTable);
        var japaneseWords = DictionarySource.ParseWords(DictionarySource.ReadEmbedded("treat-as-japanese.txt")).Concat(DictionarySource.LoadUser("japanese.txt", userDictionaryDirectory)).ToList();
        var proper = ProperNouns.Load(userDictionaryDirectory);
        var english = new EnglishDetector(DictionarySource.LoadEnglish(userDictionaryDirectory).Concat(proper.LowercaseWords));
        return new(romaji, english, proper, new KanaDetector(japaneseWords, romaji), new(() => new DictionaryDetector(japaneseWords, romaji)));
    }
}
