// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Meltype.Dictionary;

/// <summary>定型文 (snippets.json) の JSON の読み書き (issue #290)。手で読み書きしやすいように字下げする。</summary>
[JsonSourceGenerationOptions(WriteIndented = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true)]
[JsonSerializable(typeof(Dictionary<string, string>), TypeInfoPropertyName = "Snippets")]
internal sealed partial class SnippetJsonContext : JsonSerializerContext;

/// <summary>ユーザー辞書の一覧・登録・編集・削除 (Android の設定画面。<see cref="UserDictionaryRequests"/>) の JSON の受け渡し。</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(UserDictionaryRequest))]
[JsonSerializable(typeof(UserDictionaryResponse))]
internal sealed partial class UserDictionaryJsonContext : JsonSerializerContext;
