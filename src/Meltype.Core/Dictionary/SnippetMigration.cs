// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text.Json;
using Meltype.Libraries.Chars;

namespace Meltype.Dictionary;

/// <summary>
/// 前の版の定型文 (snippets.json。{"名前": "文"}) を、ユーザー辞書の読み「;名前」の語に移す。起動したときに 1 回呼ぶ。
/// 移したら snippets.json.migrated に名前を変え、次に起動したときに移し直さない。バックアップから snippets.json を戻したら、次に起動したときにまた移す。
/// userdict.txt を読めない・保存できない・snippets.json を読めないときは snippets.json をそのまま残し、次に起動したときにやり直す。
/// </summary>
internal static class SnippetMigration
{
    // 前の版の定型文の記号の既定。設定で記号を変えていても、読みはこの記号で始める
    private const string Prefix = ";";

    // Mozc の品詞名 (ABBREVIATION)。前の版の定型文は ;名前 全体を打って出す語なので、略語の品詞にする
    private const string Shortened = "短縮よみ";

    public static void Run(string path, UserDictionary dictionary)
    {
        if (!File.Exists(path)) return;
        List<UserWord> words = [];
        List<string> multiLine = [];
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllBytes(path), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            foreach (var snippet in json.RootElement.EnumerateObject())
            {
                if (snippet.Value.GetString() is not { Length: > 0 } text) continue;
                // userdict.txt は 1 行に 1 語なので、改行・タブの入った文は入らない。読みは小文字にする (変換は打った半角を小文字にして引く)
                if (TextChars.IsOneLine(text)) words.Add(new UserWord(Prefix + snippet.Name.ToLowerInvariant(), text, Shortened));
                else multiLine.Add(snippet.Name);
            }
            var added = dictionary.AddRange(words);
            File.Move(path, path + ".migrated", overwrite: true);
            Diagnostics.Log.Info($"定型文 {added} 件をユーザー辞書に移しました (登録済み: {words.Count - added} 件)。");
        }
        catch (Exception ex)
        {
            // 利用者が書いた中身から出る例外は型で分けられない (Config.DataFile)
            const string failed = "定型文 (snippets.json) をユーザー辞書に移せませんでした。次に起動したときにやり直します";
            if (Config.DataFile.IsFileError(ex) || Config.DataFile.IsBrokenContent(ex)) Diagnostics.Log.Warn($"{failed}: {ex.Message}");
            else Diagnostics.Log.Error($"{failed}: {ex}");
            return;
        }
        if (multiLine.Count > 0)
            Diagnostics.Log.Warn($"改行・タブなどの制御文字の入った定型文はユーザー辞書に入らないので、移していません ({Path.GetFileName(path)}.migrated に残しています): {string.Join(", ", multiLine)}");
    }
}
