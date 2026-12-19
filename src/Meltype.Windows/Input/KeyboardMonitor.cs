// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Runtime.InteropServices;

namespace Meltype.Input;

/// <summary>マウスボタンの押下/解放 (変換中にクリックされたとき、確定してからクリックを通すため)。</summary>
public readonly record struct MouseButtonEvent(int Message, int X, int Y, uint MouseData);

/// <summary>
/// キー入力監視 (設計書 §11)。WH_KEYBOARD_LL / WH_MOUSE_LL / WinEvent を専用スレッドで受ける。
///
/// フックの呼び出しは一定時間 (レジストリの LowLevelHooksTimeout) 内に返らないと Windows に飛ばされ、打鍵が保留を追い越してしまう。
/// Windows 7 以降は、そのままフックも通知なしに外される。
/// そのためこのスレッドは自前のメッセージループだけを回し、IME 操作や SendInput など
/// 待ちが発生しうる処理は行わない (それらは再入力ワーカーの仕事)。
/// 例外は打ち始めの判定で、フォーカスを調べ終わるのを合わせて 150ms ほどまで待つ (FocusInspector.CanCaptureWaiting・RecheckStale)。
/// もう 1 つの例外は Alt の単独押しの解放で、止めた解放を 0xE8 のあとにこのスレッドから送り直す (次の打鍵より先に届くように。Meltype IME のときの TipServer.OnKey)。
/// LowLevelHooksTimeout の値が無いときは 300ms ほどとされ (Microsoft のドキュメントには書かれていない)、これより短い。
/// </summary>
internal sealed class KeyboardMonitor : IDisposable
{
    /// <summary>Meltype 自身が SendInput した打鍵に付ける印 ("MELT")。InjectedInput と PhysicalInput の区別に使う (設計書 §7)。</summary>
    public static readonly UIntPtr InjectedMarker = unchecked((UIntPtr)0x4D454C54u);

    /// <summary>Meltype IME の DLL が送り直した打鍵に付ける印 ("MLTP"。native/tip/impl/src/tip/keyboard.rs の REINJECT_MARKER)。</summary>
    public static readonly UIntPtr TipReinjectMarker = unchecked((UIntPtr)0x4D4C5450u);

    private readonly Func<KeyEvent, bool> _onKey;
    private readonly Func<MouseButtonEvent, bool> _onMouseButton;
    private readonly Action<IntPtr> _onForegroundChanged;
    private readonly Action _onFocusChanged;
    private readonly Native.HookProc _keyboardProc;
    private readonly Native.HookProc _mouseProc;
    private readonly Native.WinEventProc _winEventProc;
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _started = new();
    private Exception? _startError;
    private uint _threadId;
    private IntPtr _keyboardHook, _mouseHook, _foregroundHook, _focusHook;

    /// <summary>
    /// 打鍵からフックが返事をするまでにかかった時間が、これ以上ならログに出す。Windows の待ち時間 (LowLevelHooksTimeout) を超えるとキーがアプリにも渡るので、
    /// その手前で気付けるようにする。打ち始めの判定はフォーカスを調べ終わるのを 150ms ほどまで待つ (上の説明) ので、それより長くする。
    /// </summary>
    private const int LateHookMs = 200;

    // 前の打鍵のときの GC の累計。遅れた打鍵で、その間に GC がスレッドを止めていたかを出す。このスレッドだけが使う
    private TimeSpan _gcPause;
    private int _gen0, _gen1, _gen2;

    public KeyboardMonitor(Func<KeyEvent, bool> onKey, Func<MouseButtonEvent, bool> onMouseButton, Action<IntPtr> onForegroundChanged, Action onFocusChanged)
    {
        _onKey = onKey;
        _onMouseButton = onMouseButton;
        _onForegroundChanged = onForegroundChanged;
        _onFocusChanged = onFocusChanged;
        // デリゲートを GC されないようフィールドで保持する。
        _keyboardProc = KeyboardCallback;
        _mouseProc = MouseCallback;
        _winEventProc = WinEventCallback;
        _thread = new Thread(Run) { IsBackground = true, Name = "Meltype keyboard hook", Priority = ThreadPriority.Highest };
    }

    public void Start()
    {
        _thread.Start();
        _started.Wait();
        if (_startError is not null) throw _startError;
    }

    private void Run()
    {
        try
        {
            _threadId = Native.GetCurrentThreadId();
            var module = Native.GetModuleHandle(null);
            _keyboardHook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, _keyboardProc, module, 0);
            if (_keyboardHook == IntPtr.Zero)
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "キーボードフックを設定できませんでした。");
            _mouseHook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, _mouseProc, module, 0);
            _foregroundHook = Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _winEventProc, 0, 0, Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS);
            _focusHook = Native.SetWinEventHook(Native.EVENT_OBJECT_FOCUS, Native.EVENT_OBJECT_FOCUS, IntPtr.Zero, _winEventProc, 0, 0, Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS);
        }
        catch (Exception ex)
        {
            _startError = ex;
            Unhook();
            _started.Set();
            return;
        }
        _started.Set();

        while (Native.GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            Native.TranslateMessage(ref msg);
            Native.DispatchMessage(ref msg);
        }
        Unhook();
    }

    private IntPtr KeyboardCallback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            try
            {
                var message = unchecked((int)wParam.ToInt64());
                if (message is Native.WM_KEYDOWN or Native.WM_SYSKEYDOWN or Native.WM_KEYUP or Native.WM_SYSKEYUP)
                {
                    var data = Marshal.PtrToStructure<Native.KBDLLHOOKSTRUCT>(lParam);
                    if (!PassesThrough(data))
                    {
                        var entered = Environment.TickCount;
                        var e = new KeyEvent(
                            Vk: (int)data.vkCode,
                            Scan: (int)data.scanCode,
                            Extended: (data.flags & Native.LLKHF_EXTENDED) != 0,
                            IsUp: (data.flags & Native.LLKHF_UP) != 0,
                            Injected: (data.flags & Native.LLKHF_INJECTED) != 0,
                            TimeMs: Environment.TickCount64);
                        if (e.Scan == 0x29 && !e.Extended)
                        {
                            var thread = Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out _);
                            e = e with { UnmodifiedKey = (int)Native.MapVirtualKeyEx(0x29, 3, Native.GetKeyboardLayout(thread)) };
                        }
                        var swallowed = _onKey(e);
                        NoteLatency(data, entered, swallowed);
                        if (swallowed) return new IntPtr(1);
                    }
                }
            }
            catch (Exception ex)
            {
                // ネイティブのフックに例外を伝播させない。素通しにして入力を失わないようにする。
                Diagnostics.Log.Error($"キーボードフックで例外: {ex.Message}");
            }
        }
        return Native.CallNextHookEx(_keyboardHook, code, wParam, lParam);
    }

    /// <summary>
    /// 打鍵からフックが返事をするまでの時間を調べ、長ければログに出す。打鍵の時刻 (KBDLLHOOKSTRUCT.time) と Environment.TickCount はどちらも GetTickCount の値。
    /// 呼ばれるまでが長ければ、このスレッドが動けなかった (GC で止まった・メモリを読み戻していた・CPU を割り当てられなかった)。処理が長ければ OnKey の中で待った。
    /// </summary>
    private void NoteLatency(in Native.KBDLLHOOKSTRUCT data, int entered, bool swallowed)
    {
        var took = Environment.TickCount - entered;
        var waited = unchecked((uint)entered - data.time);
        var (pause, gen0, gen1, gen2) = (GC.GetTotalPauseDuration(), GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));
        // ほかのソフトが送った打鍵は時刻が古いことがあるので、1 分を超えるものは打鍵の時刻が当てにならないとみなす
        if (waited + took >= LateHookMs && waited < 60000)
        {
            Diagnostics.Log.Warn($"キーボードフックの返事が遅れました: 打鍵から呼ばれるまで {waited} ms・処理 {took} ms " +
                $"(vk 0x{data.vkCode:X2} {((data.flags & Native.LLKHF_UP) != 0 ? "解放" : "押下")}、{(swallowed ? "止めた" : "通した")})。" +
                $"前の打鍵から GC で {(pause - _gcPause).TotalMilliseconds:F0} ms 停止 (gen0 +{gen0 - _gen0}・gen1 +{gen1 - _gen1}・gen2 +{gen2 - _gen2})、" +
                $"メモリにある量 {Environment.WorkingSet / (1024 * 1024)} MB。" +
                "Windows の待ち時間を超えると、止めたキーもアプリに渡ります");
        }
        (_gcPause, _gen0, _gen1, _gen2) = (pause, gen0, gen1, gen2);
    }

    /// <summary>
    /// 判定せずにそのままアプリに通す打鍵。
    /// Meltype 自身 (Meltype.exe と Meltype IME の DLL) が再入力した打鍵 (ループ防止) と、整合性レベルの低いプロセスが送った打鍵。
    /// 後者を手で打ったキーとして扱うと、Meltype の整合性レベルで送り直すことになり、Windows がそのプロセスに許していない入力の制限 (UIPI) を越えてしまう。
    /// そのため設定「ほかのソフトが送ったキーも処理する」が ON でも、遠隔操作の接続中でも通す。同じか高い整合性レベルのソフトからの入力には、この印は付かない。
    /// </summary>
    internal static bool PassesThrough(in Native.KBDLLHOOKSTRUCT data) =>
        data.dwExtraInfo == InjectedMarker || data.dwExtraInfo == TipReinjectMarker || (data.flags & Native.LLKHF_LOWER_IL_INJECTED) != 0;

    private IntPtr MouseCallback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            var message = unchecked((int)wParam.ToInt64());
            if (message is Native.WM_LBUTTONDOWN or Native.WM_RBUTTONDOWN or Native.WM_MBUTTONDOWN or Native.WM_XBUTTONDOWN
                or Native.WM_LBUTTONUP or Native.WM_RBUTTONUP or Native.WM_MBUTTONUP or Native.WM_XBUTTONUP)
            {
                try
                {
                    var data = Marshal.PtrToStructure<Native.MSLLHOOKSTRUCT>(lParam);
                    if (data.dwExtraInfo != InjectedMarker &&
                        _onMouseButton(new MouseButtonEvent(message, data.x, data.y, data.mouseData)))
                    {
                        return new IntPtr(1);
                    }
                }
                catch (Exception ex) { Diagnostics.Log.Error($"マウスフックで例外: {ex.Message}"); }
            }
        }
        return Native.CallNextHookEx(_mouseHook, code, wParam, lParam);
    }

    private void WinEventCallback(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        try
        {
            if (eventType == Native.EVENT_SYSTEM_FOREGROUND) _onForegroundChanged(hwnd);
            else if (eventType == Native.EVENT_OBJECT_FOCUS) _onFocusChanged();
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error($"WinEvent で例外: {ex.Message}");
        }
    }

    private void Unhook()
    {
        if (_keyboardHook != IntPtr.Zero) { Native.UnhookWindowsHookEx(_keyboardHook); _keyboardHook = IntPtr.Zero; }
        if (_mouseHook != IntPtr.Zero) { Native.UnhookWindowsHookEx(_mouseHook); _mouseHook = IntPtr.Zero; }
        if (_foregroundHook != IntPtr.Zero) { Native.UnhookWinEvent(_foregroundHook); _foregroundHook = IntPtr.Zero; }
        if (_focusHook != IntPtr.Zero) { Native.UnhookWinEvent(_focusHook); _focusHook = IntPtr.Zero; }
    }

    public void Dispose()
    {
        if (_threadId != 0 && _thread.IsAlive)
        {
            Native.PostThreadMessage(_threadId, Native.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            _thread.Join(2000);
        }
        _started.Dispose();
    }
}
