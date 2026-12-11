// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Setup;

/// <summary>インストール・アンインストールの記録。失敗したときに、利用者が報告に付けられるようにファイルに書く (前の記録は消す)。</summary>
public sealed class SetupLog
{
    private readonly Lock _lock = new();

    public string Path { get; }

    public SetupLog(string path)
    {
        Path = path;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!);
        File.WriteAllText(path, "");
    }

    public void Write(string line)
    {
        lock (_lock) File.AppendAllText(Path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {line}{Environment.NewLine}");
    }
}
