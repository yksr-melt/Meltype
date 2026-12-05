// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Config;
using Meltype.Detection;
using Meltype.Diagnostics;
using Meltype.Input;

namespace Meltype;

/// <summary>
/// Meltype.exe のアプリの部分: 設定、キーボードフック (登録画面のキーの取り込み・Ctrl + 半角/全角 の一時停止・打鍵数)。
/// 入力の判断はしない。フックのキーは、動作モードが Meltype キーボードのときだけ <see cref="Keyboard.KeyboardFront"/> に渡す
/// (Meltype IME は TSF の DLL が受け取る)。
/// </summary>
internal sealed class MeltypeEngine : IDisposable
{
    private readonly ForegroundTracker _foreground = new();
    private readonly KeyboardMonitor _monitor;
    // Chrome リモート デスクトップ・Parsec で操作されているか (#372)
    private readonly RemoteControl _remote = new();
    // config.json の設定と、動かしている設定 (Running)・登録済みの別のビルドの Meltype IME の版 (OtherTipVersion) の写し。
    // フックの中でファイル・レジストリを見ないように、土台が読み直したときに差し替える
    private volatile Settings _settings = null!;
    private volatile Settings _running = null!;
    private volatile string? _otherTipVersion;
    private bool _disposed;

    /// <summary>動かしている設定 (<see cref="Running"/>) が変わった (前と後)。どのスレッドからも呼ばれる。受け取った側で UI スレッドに移して <see cref="OnSettingsChanged"/> を呼ぶ。</summary>
    public event Action<Settings, Settings>? SettingsChanged;

    /// <summary>動作モードに Meltype IME を選んだが、使えないので Meltype キーボードで動かしている。どのスレッドからも呼ばれる。</summary>
    public event Action? TsfUnavailable;

    /// <summary>Ctrl + 半角/全角 が押された (フックのスレッドから呼ばれる。受け取った側で UI スレッドに移して切り替える)。</summary>
    public event Action? ToggleRequested;

    private readonly HashSet<int> _toggleKeyDown = [];

    /// <summary>打鍵数のカウンター (トレイの「打鍵数...」)。</summary>
    public KeyCounter KeyCounter { get; }

    // ほかのソフトが送ったキーを通したことを、1 回だけログに書いたか (#250)
    private bool _injectedHintLogged;

    public MeltypeEngine(Ime.MeltypeRuntime runtime)
    {
        Runtime = runtime;
        // 先に受け取り始める (読んでから受け取り始めるまでに読み直した分を逃さないように。その間に届いた分は、下で読む)
        runtime.SettingsChanged += next =>
        {
            if (_running is not { } previous) return;
            // 使えなければ Running は Meltype キーボードになるので、選んだかは config.json の設定で比べる
            var choseTsf = SwitchesToTsf(_settings.Mode, next.Mode);
            Load(next);
            SettingsChanged?.Invoke(previous, _running);
            if (choseTsf && _running.Mode != InputMode.Tsf) TsfUnavailable?.Invoke();
            SaveKeyboardIfTsfUnusable();
        };
        Load(runtime.Settings.Current);
        SaveKeyboardIfTsfUnusable();
        _monitor = new KeyboardMonitor(OnKey, OnMouseButton, OnForegroundChanged, OnFocusChanged);
        KeyCounter = runtime.StartKeyCount();
    }

    /// <summary>設定・辞書・学習データ (どの OS も同じもの)。</summary>
    public Ime.MeltypeRuntime Runtime { get; }

    /// <summary>config.json の設定。設定画面・トレイはこれを写して変える (<see cref="Running"/> を写すと、Meltype キーボードを保存してしまう)。</summary>
    public Settings Settings => _settings;

    /// <summary>動かしている設定。入力・表示・報告はこれを読む。動作モードが Meltype IME でも、使えなければ Meltype キーボード。</summary>
    public Settings Running => _running;

    /// <summary>
    /// 動作モードが Meltype IME で、登録済みの Meltype IME がこの Meltype.exe と別ビルドなら、その Meltype IME の版 (<see cref="Tip.TipServer.OtherRegisteredVersion"/>)。
    /// 動作モードが Meltype キーボードなら、登録済みの Meltype IME は入力に関わらないので null。
    /// </summary>
    public string? OtherTipVersion => _otherTipVersion;

    private void Load(Settings next)
    {
        _running = RunningSettings(_settings, next);
        _otherTipVersion = next.Mode == InputMode.Tsf ? Tip.TipServer.OtherRegisteredVersion : null;
        _settings = next;
    }

    // 動作モードが Meltype IME なのに使えなければ (ポータブル版・登録されていない・登録済みの Meltype IME がこの Meltype.exe と別ビルド・
    // キーボードの一覧に無い)、Meltype キーボードで動かす。config.json を書き換えるのは SaveKeyboardIfTsfUnusable
    private static Settings RunningSettings(Settings? previous, Settings next)
    {
        if (next.Mode != InputMode.Tsf || (!AppPaths.IsPortable && Tip.TipServer.IsUsable)) return next;
        if (previous?.Mode != next.Mode) Log.Warn("Meltype IME を使えない (ポータブル版・登録されていない・登録済みの Meltype IME がこの Meltype.exe と別ビルド・キーボードの一覧に無い) ので、Meltype キーボードで動かします。");
        var running = next.Clone();
        running.Mode = InputMode.Keyboard;
        return running;
    }

    /// <summary>
    /// 動作モードが Meltype IME なのに使えないと確かに分かる (<see cref="Tip.TipServer.IsKnownUnusable"/>) なら、config.json も Meltype キーボードにする。
    /// 設定アプリは config.json の動作モードを出すので、書き換えないと Meltype キーボードで動いているのに「Meltype IME」と出て、
    /// 選び直しても値が変わらず登録を聞かれなかった (#2547)。登録すると EnableTsf が Meltype IME に戻す。
    /// レジストリを読めないときは、次に読めたら Meltype IME で動くように書き換えない。別ビルドの Meltype IME が登録されているときは、
    /// 更新を聞く (OfferTsfUpdate) ので書き換えない。ポータブル版は動作モードを選べないので書き換えない
    /// </summary>
    private void SaveKeyboardIfTsfUnusable()
    {
        if (_settings.Mode != InputMode.Tsf || AppPaths.IsPortable || !Tip.TipServer.IsKnownUnusable) return;
        Log.Info("Meltype IME を使えないので、動作モードを Meltype キーボードにしました。");
        EditSettings(settings => settings.Mode = InputMode.Keyboard);
    }

    /// <summary>前面のアプリの独自の種類 (自動判定・ライブ変換) を反映した設定。</summary>
    public Settings AppSettings => _running.ForApp(_foreground.Current.ProcessName);

    /// <summary>Meltype キーボード (UI スレッドで作ったもの)。</summary>
    public Keyboard.KeyboardFront? Keyboard { get; set; }

    /// <summary>Meltype IME (TSF)。フックで見た左右の Alt を DLL に知らせる (TipServer.OnKey)。</summary>
    public Tip.TipServer? ImeServer { get; set; }

    /// <summary>フォーカスのある要素 (打鍵数をパスワード欄で数えないため)。</summary>
    public Composition.FocusInspector? Focus { get; set; }

    public void Start()
    {
        _monitor.Start();
        Log.Info($"Meltype を開始しました (モード: {_running.Mode}, 有効: {(_running.Enabled ? "ON" : "OFF")})。");
    }

    public bool Enabled
    {
        get => _settings.Enabled;
        set
        {
            EditSettings(settings => settings.Enabled = value);
        }
    }

    private bool OnKey(KeyEvent e)
    {
        var settings = _running;
        // 遠隔操作 (AnyDesk・VNC) のキーは、ほかのソフトが送ったキー (LLKHF_INJECTED) として届く。設定で許可していれば手で打ったキーとして扱う。
        // Meltype 自身が送り直したキーは、印 (InjectedMarker) でフックの入口で除いているので、ここには来ない (自分の出力を処理し直さない)。
        // Chrome リモート デスクトップ・Parsec で操作されている間も同じ (#372)。
        if (e.Injected && (settings.AllowInjectedInput || _remote.Active is not null)) e = e with { Injected = false };
        else if (e.Injected && e.IsDown && !_injectedHintLogged && settings.Mode == InputMode.Keyboard &&
            KeyText.CharFromKey(e.Vk, e.Scan, IsDown(VirtualKeys.Shift)) is { } injected && injected > ' ')
        {
            // キー配列を変えるソフト (ULE4JIS: US 配列にする) も、押したキーを別のキーとして送り直すので、ほかのソフトが送ったキーとして届く (issue #250)。
            // Windows のタッチキーボードの打鍵も同じ (issue #729)
            _injectedHintLogged = true;
            Log.Info("ほかのソフトが送ったキーを、変換せずにそのままアプリに通しました。Windows のタッチキーボード・ULE4JIS などキー配列を変えるソフト・遠隔操作で打っているなら、設定「遠隔操作などの入力も処理する」を ON にしてください。");
        }
        if (e.Injected) return false;
        KeyCounter.Count(e, DateTime.Now, KeyCountAllowed(settings));
        if (e.IsUp && _toggleKeyDown.Remove(e.Vk)) return true;
        // Ctrl + 半角/全角: Meltype 全体の有効/無効 (どちらのモードでも)。変換ボックスの後始末が要るので切り替え自体は UI スレッドで行う。
        if (VirtualKeys.IsHankakuZenkaku(e.Vk) && e.IsDown && IsDown(VirtualKeys.Control))
        {
            _toggleKeyDown.Add(e.Vk);
            ToggleRequested?.Invoke();
            return true;
        }
        return settings.Mode == InputMode.Keyboard ? Keyboard?.OnKey(e) == true : ImeServer?.OnKey(e, _foreground.Current) == true;
    }

    private bool OnMouseButton(MouseButtonEvent e)
    {
        if (_running.Mode == InputMode.Keyboard) return Keyboard?.OnMouseButton(e) == true;
        ImeServer?.OnMouseButton(e);
        return false;
    }

    // フォーカスのある要素は、どちらのフロントも入力欄の事実として使う (Meltype IME はコードの入力欄の判定に)
    private void OnForegroundChanged(IntPtr window)
    {
        _foreground.Refresh(window);
        Focus?.InvalidateForeground();
        if (_running.Mode == InputMode.Keyboard) Keyboard?.OnForegroundChanged(window);
    }

    private void OnFocusChanged()
    {
        Focus?.Invalidate();
        if (_running.Mode == InputMode.Keyboard) Keyboard?.OnFocusChanged();
    }

    /// <summary>入力欄に入った (FocusInspector のスレッドから呼ばれる)。</summary>
    public void OnTextInputEntered()
    {
        if (_running.Mode == InputMode.Keyboard) Keyboard?.OnTextInputEntered();
    }

    /// <summary>
    /// 打鍵数に数えるか。設定「打鍵数」が「数えない」のとき・Meltype を一時停止しているとき・アプリ別に OFF のとき・パスワード欄では数えない。
    /// フォーカスが移った先をまだ調べている間も数えない (前の入力欄の判定のままパスワード欄の打鍵を数えないように)。
    /// </summary>
    private bool KeyCountAllowed(Settings settings) =>
        settings.KeyCount != KeyCountMode.Off && settings.Enabled && settings.IsAppEnabled(_foreground.Current.ProcessName) && Focus is { Resolved: true, Current.IsPassword: false };

    /// <summary>
    /// config.json を読み直してから change で 1 項目を変えて保存する (設定アプリが直前に書いた値を戻さない)。
    /// 保存できなくても、このプロセスでは変えた設定を使う (一時停止などが効かなくならないように)。
    /// </summary>
    public void EditSettings(Action<Settings> change) => ReplaceSettings(settings =>
    {
        var next = settings.Clone();
        change(next);
        return next;
    });

    /// <summary><see cref="EditSettings"/> と同じで、プロファイルの切り替えなど設定全体を作り直す。</summary>
    public void ReplaceSettings(Func<Settings, Settings> change) => Runtime.Settings.Edit(change, useUnsaved: true);

    /// <summary>設定が変わった後の処理 (UI スレッド)。設定画面で変えたときも、config.json を外で書き換えたときも呼ぶ。</summary>
    public void OnSettingsChanged(Settings previous, Settings next)
    {
        // Meltype キーボードを使わなくなった: 変換中の内容を確定する。どちらでも、本体の状態を受け取り直す
        if (previous is { Enabled: true, Mode: InputMode.Keyboard } && next is not { Enabled: true, Mode: InputMode.Keyboard }) Keyboard?.Stop();
        else Keyboard?.Refresh();
        // Meltype IME のモードにしたら (トレイでも設定画面でも)、いま使う入力方式も Meltype IME にする (Win + Space で選び直さなくてよいように)
        if (SwitchesToTsf(previous.Mode, next.Mode)) Tip.TipServer.ActivateForSession();
        if (next.Mode == InputMode.Tsf) Tip.TipServer.NotifySettingsChanged();
        Log.Info($"設定を反映しました (モード: {next.Mode}, 有効: {(next.Enabled ? "ON" : "OFF")}, 自動判定: {(next.AutoDetection ? "ON" : "OFF")}, 入力方式: {next.InputStyle})。");
    }

    /// <summary>動かす動作モードを Meltype IME に変えたか (選んでも使えなければ Meltype キーボードのまま)。</summary>
    internal static bool SwitchesToTsf(InputMode previous, InputMode next) => previous != InputMode.Tsf && next == InputMode.Tsf;

    public DetectionResult Evaluate(string letters) => Runtime.Evaluate(letters, final: false, _settings);

    private static bool IsDown(int vk) => (Native.GetAsyncKeyState(vk) & 0x8000) != 0;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _monitor.Dispose();
        _remote.Dispose();
        Runtime.Dispose();
        Log.Info("Meltype を終了しました。");
        Log.FlushFile();
    }
}
