// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 MeltypeSKK Contributors

namespace Meltype.Skk;

/// <summary>
/// SKK-JISYO.L 系システム辞書の読み込みと索引保持。
/// okuri-nasi 索引: midasi -> 候補リスト (辞書出現順)、
/// okuri-ari 索引: 漢字部ローマ字 + 送り仮名頭1文字 -> 候補リスト (例: おおk)。
/// </summary>
public sealed class SkkDictionary
{
    private readonly Dictionary<string, List<Candidate>> _okuriNasi = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Candidate>> _okuriAri = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, List<Candidate>> OkuriNasi => _okuriNasi;
    public IReadOnlyDictionary<string, List<Candidate>> OkuriAri => _okuriAri;

    /// <summary>辞書ファイルを読み込んで索引を作る。EUC-JP は UTF-8 へ変換してから読む。</summary>
    public static SkkDictionary Load(string path) => throw new NotImplementedException();
}
