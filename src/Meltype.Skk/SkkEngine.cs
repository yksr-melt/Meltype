// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 MeltypeSKK Contributors

namespace Meltype.Skk;

/// <summary>
/// SKK方式の変換制御。送り仮名の有無判定・数値変換 (#0〜#4) ・候補並び替え・学習呼び出しを行う。
/// </summary>
public sealed class SkkEngine
{
    private readonly SkkDictionary _system;
    private readonly SkkUserDictionary _user;

    public SkkEngine(SkkDictionary system, SkkUserDictionary user)
    {
        _system = system;
        _user = user;
    }

    /// <summary>
    /// 変換要求。ユーザー辞書をシステム辞書より優先して検索する。
    /// 送り仮名あり (▼ + *) の場合は漢字部+送り仮名頭1文字で okuri-ari 索引を引く。
    /// </summary>
    public IReadOnlyList<Candidate> Convert(string midasi) => throw new NotImplementedException();
}
