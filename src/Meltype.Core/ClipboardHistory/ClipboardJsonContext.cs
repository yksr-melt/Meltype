// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text.Json.Serialization;

namespace Meltype.ClipboardHistory;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true,
    RespectNullableAnnotations = true)]
[JsonSerializable(typeof(ClipboardRequest))]
[JsonSerializable(typeof(ClipboardResponse))]
[JsonSerializable(typeof(ClipboardSettings))]
[JsonSerializable(typeof(ClipboardHistoryData))]
internal sealed partial class ClipboardJsonContext : JsonSerializerContext;
