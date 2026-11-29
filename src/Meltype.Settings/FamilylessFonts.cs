// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 aster-void

using System.Runtime.InteropServices;
using System.Security;

namespace Meltype.SettingsApp;

/// <summary>
/// ワークアラウンド: Skia の fontconfig のフォントマネージャー (SkFontMgr_fontconfig::GetFamilyNames) は、
/// ファミリー名を持たないフォントが 1 つでもあると、初期化で無限ループする (#2415、https://github.com/mono/SkiaSharp/issues/5210)。
/// 古い fontconfig のキャッシュに残った WOFF・WOFF2 のフォントが、ファミリー名を持たないことがある。
/// Avalonia が Skia を初期化する前に、そのフォントを fontconfig の rejectfont で外した設定を FONTCONFIG_FILE に入れる。
/// SkiaSharp が直ったら消す。
/// </summary>
internal static partial class FamilylessFonts
{
    private const string Fontconfig = "libfontconfig.so.1";
    private const int FcSetSystem = 0;
    private const int FcSetApplication = 1;
    private const int FcResultMatch = 0;

    public static void Exclude()
    {
        if (!OperatingSystem.IsLinux()) return;
        var files = Find();
        if (files.Count == 0) return;
        var original = OriginalConfig();
        var path = Path.Combine(Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") is { Length: > 0 } runtime ? runtime : Path.GetTempPath(), "meltype-settings-fonts.conf");
        // fontconfig の glob は * と ? だけを特別に扱い、エスケープできない。パスにそれらがあると、ほかのファイルも外すことがある
        File.WriteAllText(path, $"""
            <?xml version="1.0"?>
            <!DOCTYPE fontconfig SYSTEM "urn:fontconfig:fonts.dtd">
            <fontconfig>
              <include>{SecurityElement.Escape(original)}</include>
              <selectfont>
                <rejectfont>
            {string.Join("\n", files.Select(f => $"      <glob>{SecurityElement.Escape(f)}</glob>"))}
                </rejectfont>
              </selectfont>
            </fontconfig>
            """);
        // Environment.SetEnvironmentVariable は .NET の中の環境変数 (子プロセスの fc-match に渡す) だけを変え、このプロセスの fontconfig (getenv) には届かない
        if (setenv("FONTCONFIG_FILE", path, 1) != 0) throw new InvalidOperationException($"FONTCONFIG_FILE を設定できませんでした: {Marshal.GetLastPInvokeError()}");
        Environment.SetEnvironmentVariable("FONTCONFIG_FILE", path);
    }

    /// <summary>fontconfig が読み込んだフォントのうち、ファミリー名を持たないもののファイル。</summary>
    private static List<string> Find()
    {
        var config = FcInitLoadConfigAndFonts();
        if (config == IntPtr.Zero) throw new InvalidOperationException("fontconfig を初期化できませんでした");
        try
        {
            var files = new List<string>();
            foreach (var set in new[] { FcSetSystem, FcSetApplication })
            {
                var fonts = FcConfigGetFonts(config, set);
                if (fonts == IntPtr.Zero) continue;
                // FcFontSet: { int nfont; int sfont; FcPattern **fonts; }
                var count = Marshal.ReadInt32(fonts);
                var patterns = Marshal.ReadIntPtr(fonts, 8);
                for (var i = 0; i < count; i++)
                {
                    var pattern = Marshal.ReadIntPtr(patterns, i * IntPtr.Size);
                    if (FcPatternGetString(pattern, "family", 0, out _) == FcResultMatch) continue;
                    if (FcPatternGetString(pattern, "file", 0, out var file) == FcResultMatch) files.Add(Marshal.PtrToStringUTF8(file)!);
                }
            }
            return files;
        }
        finally
        {
            FcConfigDestroy(config);
        }
    }

    /// <summary>今の fontconfig の設定ファイル (FONTCONFIG_FILE か、既定の fonts.conf)。</summary>
    private static string OriginalConfig()
    {
        var name = FcConfigFilename(IntPtr.Zero);
        if (name == IntPtr.Zero) throw new InvalidOperationException("fontconfig の設定ファイルが見つかりません");
        try
        {
            return Marshal.PtrToStringUTF8(name)!;
        }
        finally
        {
            FcStrFree(name);
        }
    }

    [LibraryImport(Fontconfig)] private static partial IntPtr FcInitLoadConfigAndFonts();
    [LibraryImport(Fontconfig)] private static partial void FcConfigDestroy(IntPtr config);
    [LibraryImport(Fontconfig)] private static partial IntPtr FcConfigGetFonts(IntPtr config, int set);
    [LibraryImport(Fontconfig, StringMarshalling = StringMarshalling.Utf8)] private static partial int FcPatternGetString(IntPtr pattern, string obj, int id, out IntPtr value);
    [LibraryImport(Fontconfig)] private static partial IntPtr FcConfigFilename(IntPtr url);
    [LibraryImport(Fontconfig)] private static partial void FcStrFree(IntPtr value);
    [LibraryImport("libc", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)] private static partial int setenv(string name, string value, int overwrite);
}
