// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Dictionary;
using Meltype.Ime;

namespace Meltype.Tests;

/// <summary>前の版の定型文 (snippets.json) を、起動したときにユーザー辞書の読み ;名前 の語に移す (<see cref="SnippetMigration"/>)。</summary>
public static class SnippetMigrationTests
{
    [Fact]
    public static void Startup_MovesOneLineSnippetsToTheUserDictionary()
    {
        using var directory = new TempDirectory();
        var snippets = directory.Write("snippets.json", """
            {
              "ty": "ありがとうございます。",
              "Sig": "雪代",
              "addr": "東京都\n千代田区",
              "tab": "a\tb",
              "dup": "登録済み"
            }
            """);
        directory.Write("userdict.txt", ";dup\t登録済み\t短縮よみ\n");
        using (var runtime = new MeltypeRuntime(directory.Path))
        {
            Assert.Equal("ありがとうございます。", runtime.UserDictionary.Lookup(";ty").Single(), "読みは ; + 名前");
            Assert.Equal("雪代", runtime.UserDictionary.Lookup(";sig").Single(), "変換は打った半角を小文字にして引くので、読みも小文字にする");
        }
        var words = new UserDictionary(directory.File("userdict.txt"), builtIn: false).Words;
        Assert.Equal(";dup:登録済み:短縮よみ ;ty:ありがとうございます。:短縮よみ ;sig:雪代:短縮よみ", string.Join(" ", words.Select(w => $"{w.Reading}:{w.Word}:{w.Pos}")),
            "改行・タブの入った文は userdict.txt に入らないので移さない。登録済みの語は増やさない");
        Assert.True(!File.Exists(snippets) && File.Exists(snippets + ".migrated"), "移したら名前を変える (移さなかった文は .migrated に残る)");

        // 次に起動したときは移し直さない
        File.WriteAllText(directory.File("userdict.txt"), "");
        using (var runtime = new MeltypeRuntime(directory.Path)) Assert.Equal(0, runtime.UserDictionary.Count);
    }

    [Fact]
    public static void UnreadableFiles_LeaveSnippetsForTheNextStartup()
    {
        using var directory = new TempDirectory();
        var snippets = directory.Write("snippets.json", "{\"ty\": \"ありがとうございます。\"}");
        var path = directory.Write("userdict.txt", "あ\t亜\n");
        var dictionary = new UserDictionary(path, builtIn: false);
        Thread.Sleep(30);
        File.AppendAllText(path, "い\t伊\n");
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            SnippetMigration.Run(snippets, dictionary);
        Assert.True(File.Exists(snippets), "userdict.txt を読めなければ snippets.json を残す");
        SnippetMigration.Run(snippets, dictionary);
        Assert.True(!File.Exists(snippets), "読めるようになったら移す");
        Assert.Equal("あ い ;ty", string.Join(" ", new UserDictionary(path, builtIn: false).Words.Select(w => w.Reading)));

        var broken = directory.Write("snippets.json", "{\"ty\": \"ありがとう");
        SnippetMigration.Run(broken, dictionary);
        Assert.True(File.Exists(broken), "壊れた snippets.json は残す");
    }
}
