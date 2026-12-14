// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 MeltypeSKK Contributors

namespace Meltype.Skk;

/// <summary>SKK辞書の候補1件。本文と注釈 (；以降) を分けて保持する。</summary>
public sealed record Candidate(string Text, string? Annotation);
