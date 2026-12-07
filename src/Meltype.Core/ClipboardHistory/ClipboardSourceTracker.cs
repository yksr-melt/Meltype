// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.ClipboardHistory;

internal sealed record ClipboardSource(string? PackageName, bool PreserveExisting);

internal sealed class ClipboardSourceTracker
{
    private readonly Lock _sourceLock = new();
    private string? _token;
    private string? _internalSource;
    private bool _observed;
    private string? _editorSource;

    public void RegisterInternalCopy(string token, string? sourcePackage)
    {
        lock (_sourceLock)
        {
            if (_token == token) return;
            _token = token;
            _internalSource = sourcePackage;
            _observed = false;
        }
    }

    public void EnterEditor(string? sourcePackage)
    {
        lock (_sourceLock) _editorSource = sourcePackage;
    }

    public void LeaveEditor() => EnterEditor(null);

    public ClipboardSource? Resolve(string selfPackage, ClipboardField? field, string? internalToken)
    {
        lock (_sourceLock)
        {
            if (_token is not null && _token == internalToken)
            {
                // 同じ setPrimaryClip の通知は重複する。本文で判定すると外部アプリでの同文コピーも落としてしまう。
                if (_observed) return null;
                _observed = true;
                return new(ExternalPackage(_internalSource, selfPackage), PreserveExisting: true);
            }

            return field?.PackageName == selfPackage
                ? new(ExternalPackage(_editorSource, selfPackage), PreserveExisting: true)
                : new(ExternalPackage(field?.PackageName, selfPackage), PreserveExisting: false);
        }
    }

    public static string? ExternalPackage(string? packageName, string selfPackage) =>
        string.IsNullOrWhiteSpace(packageName) || packageName == selfPackage ? null : packageName;
}
