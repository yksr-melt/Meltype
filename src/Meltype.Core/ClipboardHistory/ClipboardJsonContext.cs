// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text.Json.Serialization;

namespace Meltype.ClipboardHistory;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true,
    AllowOutOfOrderMetadataProperties = true,
    RespectRequiredConstructorParameters = true,
    RespectNullableAnnotations = true)]
[JsonSerializable(typeof(ClipboardRequest))]
[JsonSerializable(typeof(ClipboardResponse))]
[JsonSerializable(typeof(LegacyClipboardSettings))]
[JsonSerializable(typeof(ClipboardRuntimeState))]
[JsonSerializable(typeof(ClipboardHistoryData))]
internal sealed partial class ClipboardJsonContext : JsonSerializerContext;
