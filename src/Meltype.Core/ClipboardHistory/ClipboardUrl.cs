// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.ClipboardHistory;

internal static class ClipboardUrl
{
    public static bool IsNetworkUrl(string value) =>
        value.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || value.StartsWith("http://", StringComparison.OrdinalIgnoreCase);

    public static string StripParameters(string value)
    {
        int index = value.AsSpan().IndexOfAny('?', '#');
        return index < 0 ? value : value[..index];
    }
}
