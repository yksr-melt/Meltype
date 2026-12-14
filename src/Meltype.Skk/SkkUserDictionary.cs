// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 MeltypeSKK Contributors

namespace Meltype.Skk;

/// <summary>
/// ユーザー辞書 (例: SKK-MY-JISYO) への追記と、okuri-ari の使用順ソートを担う。
/// ファイルへの書き込みは追記のみ。既存エントリの改変は行わない。
/// 書式はシステム辞書と同じなので、読み込みと索引は <see cref="SkkDictionary"/> を使う。
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "日本語入力の辞書を表す名前。コレクション型を表すものではない。")]
public sealed class SkkUserDictionary
{
    private readonly SkkDictionary _entries;

    /// <summary>ユーザー辞書がまだ無いとき。</summary>
    public SkkUserDictionary() : this(SkkDictionary.Empty) { }

    public SkkUserDictionary(SkkDictionary entries) => _entries = entries;

    /// <summary>ユーザー辞書のファイルを読み込む。</summary>
    public static SkkUserDictionary Load(string path) => new(SkkDictionary.Load(path));

    /// <summary>見出しの候補 (ファイルの出現順)。無ければ空。</summary>
    public IReadOnlyList<Candidate> Lookup(string midasi, bool okuriAri) => _entries.Lookup(midasi, okuriAri);

    /// <summary>登録された候補をユーザー辞書の末尾へ追記する。</summary>
    public void Register(string midasi, Candidate candidate) => throw new NotImplementedException();
}
