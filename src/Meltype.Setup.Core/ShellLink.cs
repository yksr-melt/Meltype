// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;

namespace Meltype.Setup;

/// <summary>ショートカット (.lnk) を作る。NativeAOT では組み込みの COM ([ComImport]) を使えないので、ソース生成の COM で IShellLinkW を呼ぶ。</summary>
[SupportedOSPlatform("windows")]
internal static partial class ShellLink
{
    public static void Create(string path, string target, string description)
    {
        // 呼んだスレッドで COM を使えるようにする (どのアパートメントでもよい。もう初期化されていれば何もしない)
        _ = CoInitializeEx(0, CoinitMultithreaded);
        var clsid = new Guid("00021401-0000-0000-C000-000000000046");
        var iid = typeof(IShellLinkW).GUID;
        Marshal.ThrowExceptionForHR(CoCreateInstance(clsid, 0, ClsctxInprocServer, iid, out var pointer));
        try
        {
            var instance = new StrategyBasedComWrappers().GetOrCreateObjectForComInstance(pointer, CreateObjectFlags.None);
            var link = (IShellLinkW)instance;
            link.SetPath(target);
            link.SetWorkingDirectory(Path.GetDirectoryName(target)!);
            link.SetDescription(description);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            ((IPersistFile)instance).Save(path, true);
        }
        finally
        {
            Marshal.Release(pointer);
        }
    }

    private const uint CoinitMultithreaded = 0;
    private const uint ClsctxInprocServer = 1;

    [LibraryImport("ole32.dll")]
    private static partial int CoInitializeEx(nint reserved, uint coInit);

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint instance);

    // 関数表の順に並べる (使わないものも、位置を合わせるために書く)
    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    internal partial interface IShellLinkW
    {
        void GetPath(nint file, int length, nint findData, uint flags);
        void GetIDList(out nint idList);
        void SetIDList(nint idList);
        void GetDescription(nint name, int length);
        void SetDescription(string name);
        void GetWorkingDirectory(nint directory, int length);
        void SetWorkingDirectory(string directory);
        void GetArguments(nint arguments, int length);
        void SetArguments(string arguments);
        void GetHotkey(out ushort hotkey);
        void SetHotkey(ushort hotkey);
        void GetShowCmd(out int showCommand);
        void SetShowCmd(int showCommand);
        void GetIconLocation(nint iconPath, int length, out int icon);
        void SetIconLocation(string iconPath, int icon);
        void SetRelativePath(string relativePath, uint reserved);
        void Resolve(nint window, uint flags);
        void SetPath(string file);
    }

    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
    [Guid("0000010b-0000-0000-C000-000000000046")]
    internal partial interface IPersistFile
    {
        void GetClassID(out Guid classId);
        [PreserveSig]
        int IsDirty();
        void Load(string fileName, uint mode);
        void Save(string fileName, [MarshalAs(UnmanagedType.Bool)] bool remember);
        void SaveCompleted(string fileName);
        void GetCurFile(out nint fileName);
    }
}
