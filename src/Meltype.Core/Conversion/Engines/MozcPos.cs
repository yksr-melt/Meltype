// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Frozen;
using Mozc.UserDictionary;

namespace Meltype.Conversion.Engines;

/// <summary>
/// ユーザー辞書の品詞名 → Mozc の品詞。Mozc の品詞名 (user_pos.def) と、ほかの日本語入力 (Microsoft IME・ATOK など) の品詞名
/// (third_party_pos_map.def) を、Mozc の辞書の取り込み (dictionary/user_dictionary_importer.cc の ConvertEntry) と同じ規則で読み替える。
/// 表は native/mozc/src/data/rules の、Mozc の版 (MOZC_COMMIT) の写し。
/// </summary>
internal static class MozcPos
{
    private static readonly Lazy<FrozenDictionary<string, UserDictionary.Types.PosType?>> s_map = new(() =>
    {
        var map = Load();
        return map.ToFrozenDictionary(map.Comparer);
    });

    /// <summary>品詞名の Mozc の品詞。Mozc で使わない品詞 (表で捨てる品詞) は null、知らない品詞名は名詞 (語を落とさない)。</summary>
    public static UserDictionary.Types.PosType? Of(string pos)
    {
        // ConvertEntry と同じく全角英数を半角・半角カナを全角にし、「:」の後ろ (ロケール) と ATOK の自動登録の印 ($・*) を除く
        var name = pos.Normalize(System.Text.NormalizationForm.FormKC).Split(':', 2)[0];
        if (name.EndsWith('$')) name = name[..^1];
        if (name.EndsWith('*')) name = name[..^1];
        return s_map.Value.TryGetValue(name, out var type) ? type : UserDictionary.Types.PosType.Noun;
    }

    private static Dictionary<string, UserDictionary.Types.PosType?> Load()
    {
        // user_pos.def は 1 行に「品詞名 enum の名前 活用…」(活用形ごとに同じ品詞名の行が続く)
        var mozc = new Dictionary<string, UserDictionary.Types.PosType?>(StringComparer.Ordinal);
        foreach (var columns in Rows("user_pos.def"))
        {
            var value = UserDictionary.Descriptor.EnumTypes.Single(e => e.Name == "PosType").FindValueByName(columns[1])
                ?? throw new InvalidDataException($"user_pos.def の {columns[1]} は Mozc の品詞にありません");
            mozc.TryAdd(columns[0], (UserDictionary.Types.PosType)value.Number);
        }
        // third_party_pos_map.def は 1 行に「ほかの日本語入力の品詞名 Mozc の品詞名」(Mozc の品詞名が無い行は、その品詞の語を捨てる)
        var map = new Dictionary<string, UserDictionary.Types.PosType?>(mozc, StringComparer.Ordinal);
        foreach (var columns in Rows("third_party_pos_map.def"))
        {
            map.TryAdd(columns[0], columns.Length > 1 ? mozc[columns[1]] : null);
        }
        return map;
    }

    private static IEnumerable<string[]> Rows(string name)
    {
        using var stream = typeof(MozcPos).Assembly.GetManifestResourceStream("Meltype.mozc." + name)
            ?? throw new InvalidOperationException($"Mozc の品詞の表 {name} が埋め込まれていません");
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line.StartsWith('#')) continue;
            yield return line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        }
    }
}
