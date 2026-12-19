// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Notation;

namespace Meltype.Composition;

/// <summary>
/// 予測変換の候補。Text は一覧に出す語、Before は選んだときに語の前に残す文字 (最後の文節の続きの候補なら前の文節の見えている文字、
/// 読み全体の続きの候補なら空)、Reading は語に置き換わる打ちかけの読み。
/// </summary>
internal sealed record Prediction(string Text, string Before, string Reading);
