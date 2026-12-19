// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text.Json.Serialization;

namespace Meltype.Dictionary;

/// <summary>ユーザー辞書の一覧・登録・編集・削除 (Android の設定画面。<see cref="UserDictionaryRequests"/>) の JSON の受け渡し。</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(UserDictionaryRequest))]
[JsonSerializable(typeof(UserDictionaryResponse))]
internal sealed partial class UserDictionaryJsonContext : JsonSerializerContext;
