// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Meltype.Ime;

/// <summary>
/// Linux で、X の前面のウィンドウ (_NET_ACTIVE_WINDOW) が Proton で動く Steam のゲームか。Proton はゲームのウィンドウの WM_CLASS を steam_app_&lt;appid&gt; にする。
/// IBus・fcitx5 はゲームと知らせてこないので、Windows のフロントと同じく ImeTrait.Game を付ける (仕様は docs/dev/TEXT_ENTRY.md)。
/// 前面が Wayland のウィンドウのとき、mutter は _NET_ACTIVE_WINDOW を WM_CLASS の無い自分のウィンドウにする (GNOME Shell 50 で実測)。
/// X の問い合わせは待つので、キーを処理するスレッドでは読まず、別のスレッドが PropertyNotify を受けて覚える。
/// Xlib はエラーで既定のハンドラーがプロセスを終了させ、ハンドラーはプロセスで 1 つなので、エラーを要求ごとに返す xcb を使う。
/// </summary>
[SupportedOSPlatform("linux")]
public static unsafe class LinuxGameWindow
{
    private static volatile bool s_foreground;
    private static int s_started;

    /// <summary>前面のウィンドウがゲームなら、入力欄に ImeTrait.Game を付ける。初めて呼ばれたときに見張りを始める。</summary>
    public static ImeField WithFacts(ImeField field)
    {
        if (Interlocked.Exchange(ref s_started, 1) == 0 && Environment.GetEnvironmentVariable("DISPLAY") is { Length: > 0 })
            new Thread(Watch) { IsBackground = true, Name = "Meltype X の前面のウィンドウ" }.Start();
        return s_foreground ? field with { Traits = [.. field.Traits, ImeTrait.Game] } : field;
    }

    private static void Watch()
    {
        try
        {
            var connection = xcb_connect(null, out var screen);
            if (xcb_connection_has_error(connection) != 0)
            {
                Diagnostics.Log.Warn("X に接続できないので、Proton のゲームを判定しません");
                xcb_disconnect(connection);
                return;
            }
            var screens = xcb_setup_roots_iterator(xcb_get_setup(connection));
            for (var i = 0; i < screen; i++) xcb_screen_next(&screens);
            var root = screens.Data->Root;
            var activeWindow = Atom(connection, "_NET_ACTIVE_WINDOW"u8);
            var events = XcbEventMaskPropertyChange;
            // 戻り値は要求の番号 (cookie) で、エラーは返さない
            _ = xcb_change_window_attributes(connection, root, XcbCwEventMask, &events);
            Update(connection, root, activeWindow);
            // 接続が切れると null (X が終わった)
            for (byte* e; (e = xcb_wait_for_event(connection)) is not null; free(e))
            {
                if ((e[0] & 0x7F) == XcbPropertyNotify && *(uint*)(e + 8) == activeWindow) Update(connection, root, activeWindow);
            }
            Diagnostics.Log.Info("X との接続が切れたので、Proton のゲームの判定をやめます");
            s_foreground = false;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            Diagnostics.Log.Warn($"libxcb を読み込めないので、Proton のゲームを判定しません: {ex.Message}");
        }
    }

    private static void Update(IntPtr connection, uint root, uint activeWindow)
    {
        var window = Property(connection, root, activeWindow, XcbAtomWindow, 1);
        // WM_CLASS はインスタンス名と class 名を NUL で区切ったもの。Proton はどちらも steam_app_<appid> にする
        var foreground = window.Length == 4 &&
            Property(connection, MemoryMarshal.Read<uint>(window), XcbAtomWmClass, XcbAtomString, 64).AsSpan().StartsWith("steam_app_"u8);
        if (foreground == s_foreground) return;
        s_foreground = foreground;
        Diagnostics.Log.Info(foreground ? "前面のウィンドウが Proton のゲームになりました" : "前面のウィンドウが Proton のゲームでなくなりました");
    }

    /// <summary>ウィンドウのプロパティの値。無い・ウィンドウが閉じた (エラー) なら空。</summary>
    private static byte[] Property(IntPtr connection, uint window, uint property, uint type, uint longs)
    {
        IntPtr error;
        var reply = xcb_get_property_reply(connection, xcb_get_property(connection, 0, window, property, type, 0, longs), &error);
        free((void*)error);
        if (reply == IntPtr.Zero) return [];
        try
        {
            return new ReadOnlySpan<byte>(xcb_get_property_value(reply), xcb_get_property_value_length(reply)).ToArray();
        }
        finally
        {
            free((void*)reply);
        }
    }

    private static uint Atom(IntPtr connection, ReadOnlySpan<byte> name)
    {
        fixed (byte* p = name)
        {
            var reply = xcb_intern_atom_reply(connection, xcb_intern_atom(connection, 0, (ushort)name.Length, p), null);
            if (reply is null) return 0;
            var atom = *(uint*)(reply + 8);
            free(reply);
            return atom;
        }
    }

    private const byte XcbPropertyNotify = 28;
    private const uint XcbCwEventMask = 2048;
    private const uint XcbEventMaskPropertyChange = 4194304;
    private const uint XcbAtomString = 31;
    private const uint XcbAtomWindow = 33;
    private const uint XcbAtomWmClass = 67;

    [StructLayout(LayoutKind.Sequential)]
    private struct XcbScreen
    {
        public uint Root;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XcbScreenIterator
    {
        public XcbScreen* Data;
        public int Rem;
        public int Index;
    }

    private const string Xcb = "libxcb.so.1";

    [DllImport(Xcb)]
    private static extern IntPtr xcb_connect(byte* display, out int screen);

    [DllImport(Xcb)]
    private static extern int xcb_connection_has_error(IntPtr connection);

    [DllImport(Xcb)]
    private static extern void xcb_disconnect(IntPtr connection);

    [DllImport(Xcb)]
    private static extern IntPtr xcb_get_setup(IntPtr connection);

    [DllImport(Xcb)]
    private static extern XcbScreenIterator xcb_setup_roots_iterator(IntPtr setup);

    [DllImport(Xcb)]
    private static extern void xcb_screen_next(XcbScreenIterator* iterator);

    [DllImport(Xcb)]
    private static extern uint xcb_intern_atom(IntPtr connection, byte onlyIfExists, ushort nameLength, byte* name);

    [DllImport(Xcb)]
    private static extern byte* xcb_intern_atom_reply(IntPtr connection, uint cookie, IntPtr* error);

    [DllImport(Xcb)]
    private static extern uint xcb_change_window_attributes(IntPtr connection, uint window, uint valueMask, uint* values);

    [DllImport(Xcb)]
    private static extern uint xcb_get_property(IntPtr connection, byte delete, uint window, uint property, uint type, uint longOffset, uint longLength);

    [DllImport(Xcb)]
    private static extern IntPtr xcb_get_property_reply(IntPtr connection, uint cookie, IntPtr* error);

    [DllImport(Xcb)]
    private static extern void* xcb_get_property_value(IntPtr reply);

    [DllImport(Xcb)]
    private static extern int xcb_get_property_value_length(IntPtr reply);

    [DllImport(Xcb)]
    private static extern byte* xcb_wait_for_event(IntPtr connection);

    [DllImport("libc")]
    private static extern void free(void* pointer);
}
