// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text.Json.Serialization;

namespace Meltype.Learning;

/// <summary>学習データ (conversions.json・translations.json・utility-formats.json・fieldmodes.json) の JSON の読み書き (issue #151)。</summary>
[JsonSerializable(typeof(Dictionary<string, ConversionHistory.Entry>), TypeInfoPropertyName = "Conversions")]
[JsonSerializable(typeof(Dictionary<string, Dictionary<string, int>>), TypeInfoPropertyName = "Translations")]
[JsonSerializable(typeof(Dictionary<string, bool>), TypeInfoPropertyName = "FieldModes")]
internal sealed partial class LearningJsonContext : JsonSerializerContext;
