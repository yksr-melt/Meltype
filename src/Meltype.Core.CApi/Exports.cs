// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Meltype.ClipboardHistory;
using Meltype.Dictionary;
using Meltype.Conversion;
using Meltype.Conversion.Engines;
using Meltype.Ime;

namespace Meltype.CApi;

/// <summary>
/// Mac 版の IME (Swift, Input Method Kit)、Linux 版の IME (Python の IBus・C++ の fcitx5)、Android 版 (JNI) から呼ぶ C の関数。入力は meltype_ime_handle の 1 つで受ける。
/// NativeAOT で libMeltypeNative.dylib (mac/build.sh) / libMeltypeNative.so (native/build-core-linux.sh) にする。
///
/// 文字列はすべて UTF-8 の NUL 終端。こちらが返す文字列は meltype_free で解放する。
/// Input Method Kit はメインスレッドから呼ぶので、排他はしない。
/// 例外は C の側に投げられない (投げるとアプリごと落ちる) ので、どの関数も一番外ですべて捕まえ、中身 (場所) を Log.Error に書いて失敗の値を返す。
/// </summary>
public static unsafe class Exports
{
    /// <summary>
    /// 最初に 1 回呼ぶ。appDirectory は同梱の Mozc (mozc/mozc_server) と Zenzai (zenzai/) を置いたフォルダー。
    /// Mozc があれば 1、無ければ 0 (変換はかなのまま)。
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "meltype_init")]
    public static int Init(byte* appDirectory)
    {
        try
        {
            var directory = FromUtf8(appDirectory);
            if (string.IsNullOrEmpty(directory)) throw new ArgumentException("appDirectory が空です");
            return Runtime.StartConverter(directory) ? 1 : 0;
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error($"変換エンジンを用意できませんでした: {ex}");
            return 0;
        }
    }

    /// <summary>設定・辞書・学習データ (最初に使うときに作る)。</summary>
    private static MeltypeRuntime Runtime => s_runtime ??= MeltypeRuntime.OpenDefault();

    private static MeltypeRuntime? s_runtime;

    // meltype_set_conversion_ready を呼んだ (変換エンジンの答えを後から受け取れる) フロントか
    private static bool s_lateResults;

    /// <summary>
    /// Android 版の meltype_init。Mozc はアプリのプロセスで動くので、要求 1 行 (<see cref="LineMozcEngine"/>) を
    /// mozcRequest に渡し、答えの 1 行を受け取る。mozcRequest は変換のスレッドから呼ばれ、malloc した UTF-8 (失敗なら NULL) を返す。
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "meltype_android_init")]
    public static int AndroidInit(delegate* unmanaged<byte*, byte*> mozcRequest)
    {
        try
        {
            if (mozcRequest == null) return 0;
            // llama-server は同梱していないので、Zenzai は使えない (変換は Mozc だけ)
            Runtime.StartConverter(AppContext.BaseDirectory, new CallbackMozc(mozcRequest));
            return 1;
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error($"Android の Mozc 変換を登録できませんでした: {ex}");
            return 0;
        }
    }

    /// <summary>
    /// 変換エンジンを入力のスレッドで待たず、結果が届いたら notify を呼ぶ。meltype_init (Android は meltype_android_init) の後、meltype_ime_create の前に 1 回呼ぶ。
    /// notify はワーカーのスレッドで呼ばれるので、フロントはメインループに移してから、フォーカスのある入力欄に refresh の出来事を送る。
    /// 呼ばないフロント (古いフロント・--self-test) では、結果を反映する経路が無いので、答えが出るまで待つ。
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "meltype_set_conversion_ready")]
    public static void SetConversionReady(delegate* unmanaged<void> notify)
    {
        try
        {
            s_lateResults = true;
            Runtime.ConversionReady += () => notify();
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error($"変換の結果の通知を登録できませんでした: {ex}");
        }
    }

    /// <summary>
    /// 打鍵数を数え始める (数えるかは設定「打鍵数」で決まる)。meltype_init の後に 1 回呼ぶ。同時に 1 つしか動かないフロント (Mac・IBus・fcitx5) だけが呼ぶ
    /// (<see cref="MeltypeRuntime.StartKeyCount"/>)。
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "meltype_start_key_count")]
    public static void StartKeyCount()
    {
        try
        {
            Runtime.StartKeyCount();
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error($"打鍵数を数えられません: {ex}");
        }
    }

    /// <summary>
    /// 起動したときに設定アプリで出す画面 (<see cref="Config.StartupScreen"/>: 0 なし・1 使い方・2 リリースノート)。出したことにして state.json に残す。
    /// フロント (Mac・IBus・fcitx5) は 1 なら設定アプリを --welcome、2 なら --release-notes で開く。meltype_init の後に 1 回呼ぶ。失敗なら 0。
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "meltype_take_startup_screen")]
    public static int TakeStartupScreen()
    {
        try
        {
            return (int)Config.AppState.TakeStartupScreenOf(Runtime.DataDirectory, Config.ProjectInfo.CoreVersion, Runtime.Settings.Current.ShowReleaseNotesAfterUpdate);
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error($"起動したときに出す画面を決められませんでした: {ex}");
            return 0;
        }
    }

    /// <summary>
    /// 終了するときに 1 回呼ぶ。変換エンジンを止め (Zenzai の llama-server を含む)、打鍵数を保存する。
    /// 呼ばずに終わると llama-server が残り、次に起動した Meltype が終わらせるまで動き続ける。
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "meltype_shutdown")]
    public static void Shutdown()
    {
        // ログアウトでは、終了の通知と SIGTERM の両方から呼ばれることがある
        if (Interlocked.Exchange(ref s_shutDown, 1) == 1) return;
        try
        {
            s_runtime?.Dispose();
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error($"変換エンジンを止められませんでした: {ex}");
        }
    }

    private static int s_shutDown;

    /// <summary>フロント 1 つ (IBus・fcitx5 のエンジン、Input Method Kit のコントローラー) の <see cref="ImeHost"/> を作る。meltype_ime_destroy で解放する。作れなければ NULL (meltype_ime_handle は NULL に何も返さない)。</summary>
    [UnmanagedCallersOnly(EntryPoint = "meltype_ime_create")]
    public static IntPtr ImeCreate()
    {
        try
        {
            return GCHandle.ToIntPtr(GCHandle.Alloc(Runtime.CreateHost(new NativeEnvironment(), () => Runtime.Settings.Current, () => s_lateResults, countKeys: true)));
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error($"入力の本体を作れませんでした: {ex}");
            return IntPtr.Zero;
        }
    }

    /// <summary>出来事 (<see cref="ImeEvent"/> の JSON) を処理して、<see cref="ImeOutput"/> の JSON を返す。</summary>
    [UnmanagedCallersOnly(EntryPoint = "meltype_ime_handle")]
    public static byte* ImeHandle(IntPtr handle, byte* json)
    {
        try
        {
            if (handle == IntPtr.Zero || GCHandle.FromIntPtr(handle).Target is not ImeHost host) return null;
            return ToUtf8(host.Handle(FromUtf8(json) ?? ""));
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error($"入力の処理で例外: {ex}");
            return null;
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "meltype_ime_destroy")]
    public static void ImeDestroy(IntPtr handle)
    {
        try
        {
            if (handle != IntPtr.Zero) GCHandle.FromIntPtr(handle).Free();
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error($"入力の本体を解放できませんでした: {ex}");
        }
    }

    /// <summary>Mac・Linux の環境。設定は config.json、コードの入力欄はフロントが知らせるターミナルの印で決める。</summary>
    private sealed class NativeEnvironment : IImeEnvironment
    {
        public Config.InputMode? InputMethod => null;

        public string? ClipboardText => null;

        public string? OtherTipVersion => null;
    }

    /// <summary>データの保存場所 (設定・学習・ユーザー辞書)。meltype_free で解放する。失敗なら NULL。</summary>
    [UnmanagedCallersOnly(EntryPoint = "meltype_data_directory")]
    public static byte* DataDirectory()
    {
        try
        {
            return ToUtf8(Config.AppPaths.DataDirectory);
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error($"データの保存場所を取得できませんでした: {ex}");
            return null;
        }
    }

    /// <summary>Meltype.Core の版 (csproj の Version)。meltype_free で解放する。失敗なら NULL。</summary>
    [UnmanagedCallersOnly(EntryPoint = "meltype_version")]
    public static byte* Version()
    {
        try
        {
            return ToUtf8(Config.ProjectInfo.CoreVersion);
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error($"Meltype.Core の版を取得できませんでした: {ex}");
            return null;
        }
    }

    /// <summary>
    /// Android の設定画面のユーザー辞書の登録で打った読みを、ひらがなにする (設定アプリと同じ <see cref="TypedReading"/>。kigoutou → きごうとう)。
    /// dataDirectory の dictionaries/romaji.txt (ユーザーのローマ字の表) も使う。英字が無ければ前後の空白を除いただけで返す。
    /// meltype_free で解放する。変換できなければ NULL。
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "meltype_typed_reading")]
    public static byte* TypedReadingToHiragana(byte* dataDirectory, byte* input)
    {
        try
        {
            var directory = FromUtf8(dataDirectory);
            if (string.IsNullOrEmpty(directory)) throw new ArgumentException("dataDirectory が空です");
            // ローマ字の表は、登録の画面を開いているあいだに変わることがまずないので、フォルダーごとに 1 回だけ読む
            if (s_typedReading is not { } typed || typed.Directory != directory)
                s_typedReading = typed = (directory, new TypedReading(directory));
            return ToUtf8(typed.Reading.ToHiragana(FromUtf8(input) ?? ""));
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error($"読みをひらがなにできませんでした: {ex}");
            return null;
        }
    }

    private static (string Directory, TypedReading Reading)? s_typedReading;

    /// <summary>
    /// Android の設定画面のユーザー辞書 (dataDirectory の userdict.txt) の一覧・登録・編集・削除。
    /// 頼みと答えは JSON (<see cref="UserDictionaryRequests"/>)。meltype_free で解放する。失敗なら NULL。
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "meltype_user_dictionary")]
    public static byte* HandleUserDictionary(byte* dataDirectory, byte* request)
    {
        try
        {
            var directory = FromUtf8(dataDirectory);
            if (string.IsNullOrEmpty(directory)) throw new ArgumentException("dataDirectory が空です");
            return ToUtf8(UserDictionaryRequests.Handle(directory, FromUtf8(request) ?? ""));
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error($"ユーザー辞書を読み書きできませんでした: {ex}");
            return null;
        }
    }

    // 設定画面・IME・定期ジョブから同じ保存先に来る要求は、一つのストアで同期する。
    private static readonly ClipboardRequests s_clipboard = new();

    /// <summary>
    /// IME の初期化前から使えるクリップボード履歴の JSON 入口。答えは meltype_free で解放する。失敗なら NULL。
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "meltype_clipboard")]
    public static byte* HandleClipboard(byte* dataDirectory, byte* request)
    {
        try
        {
            var directory = FromUtf8(dataDirectory);
            if (string.IsNullOrEmpty(directory)) return null;
            return ToUtf8(s_clipboard.Handle(directory, FromUtf8(request) ?? ""));
        }
        catch (Exception ex)
        {
            // 履歴や HTML が例外メッセージに含まれる場合があるので、診断ログにも本文を書かない。
            Diagnostics.Log.Error($"クリップボード履歴の要求を処理できませんでした: {ex.GetType().Name}");
            return null;
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "meltype_free")]
    public static void Free(byte* text) => NativeMemory.Free(text);

    /// <summary>
    /// Android: アプリのプロセスの Mozc (android/app/src/main/kotlin/app/meltype/keyboard/core/CoreMozcCallbacks.kt)。
    /// 動かすのも止めるのもアプリなので、Start・Reset・Dispose では何もしない。
    /// </summary>
    private sealed class CallbackMozc(delegate* unmanaged<byte*, byte*> request) : LineMozcEngine
    {
        protected override string? Send(string line)
        {
            var input = ToUtf8(line);
            try
            {
                return TakeUtf8(request(input));
            }
            finally
            {
                NativeMemory.Free(input);
            }
        }
    }

    private static string? TakeUtf8(byte* text)
    {
        if (text == null) return null;
        try { return Marshal.PtrToStringUTF8((IntPtr)text); }
        finally { NativeMemory.Free(text); }
    }

    // ---- UTF-8 の文字列 ----

    private static string? FromUtf8(byte* text) => text == null ? null : Marshal.PtrToStringUTF8((IntPtr)text);

    /// <summary>malloc した UTF-8 の文字列にする (呼び出し側が解放する)。</summary>
    private static byte* ToUtf8(string text)
    {
        var length = Encoding.UTF8.GetByteCount(text);
        var buffer = (byte*)NativeMemory.Alloc((nuint)length + 1);
        fixed (char* chars = text) Encoding.UTF8.GetBytes(chars, text.Length, buffer, length);
        buffer[length] = 0;
        return buffer;
    }
}
