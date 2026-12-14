// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 MeltypeSKK Contributors

namespace Meltype.Skk;

/// <summary>
/// ユーザー辞書 (例: SKK-MY-JISYO) への追記と、okuri-ari の使用順ソートを担う。
/// ファイルへの書き込みは追記のみ。既存エントリの改変は行わない。
/// </summary>
public sealed class SkkUserDictionary
{
    /// <summary>登録された候補をユーザー辞書の末尾へ追記する。</summary>
    public void Register(string midasi, Candidate candidate) => throw new NotImplementedException();
}
