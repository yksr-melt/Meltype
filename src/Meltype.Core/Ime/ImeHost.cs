// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text.Json;
using Meltype.Composition;
using Meltype.Config;
using Meltype.Dictionary;

namespace Meltype.Ime;

/// <summary>ImeHost が使う OS 側の機能。1 つのフロント (TSF ではパイプのつながり = 1 つのアプリ) ごとに 1 つ。判断はしない。</summary>
public interface IImeEnvironment
{
    /// <summary>このフロントが Windows のどちらの入力方式 (設定「動作モード」) か。入力方式が 1 つしかない OS では null。</summary>
    InputMode? InputMethod { get; }

    /// <summary>ユーザーが登録した定型文。</summary>
    SnippetStore Snippets { get; }

    /// <summary>クリップボードの文字 (設定 Settings.ClipboardCandidates が ON のときだけ、変換した瞬間に読む)。読めなければ null。</summary>
    string? ClipboardText { get; }

    /// <summary>
    /// Windows に登録されている Meltype IME が Meltype.exe と別のビルドなら、その Meltype IME を同梱した Meltype の版 (分からなければ "?")。
    /// 同じビルド・登録されていない・ほかの OS では null。キーを処理するスレッドで読むので、読むたびに I/O をしない。
    /// </summary>
    string? OtherTipVersion { get; }
}

/// <summary>
/// フロントからの出来事を受け取り、入力欄ごとの <see cref="ImeSession"/> に振り分ける。
/// 別の ImeHost の instance には触れない (TSF では、つなぎ直した DLL が古い入力の続きを拾わない・ほかのアプリの入力を読めない)。
/// 呼ぶスレッドは 1 つに決める (排他しない)。フロントは <see cref="MeltypeRuntime.CreateHost"/> で作る。
/// </summary>
public sealed class ImeHost
{
    private readonly IImeEnvironment _environment;
    private readonly SessionParts _parts;
    private readonly Func<Settings> _settings;
    private readonly Action<ImeKey>? _keyPressed;

    /// <param name="parts">入力欄の本体を作る部品 (<see cref="MeltypeRuntime.SessionParts"/>)。辞書・学習データ・変換エンジンは入力欄で共有する。</param>
    /// <param name="settings">設定 (config.json)。アプリ別設定は ImeSession が ImeField.App で反映する。フロントは読まない。</param>
    /// <param name="keyPressed">受け持つ入力欄で押したキー (打鍵数)。</param>
    internal ImeHost(IImeEnvironment environment, SessionParts parts, Func<Settings> settings, Action<ImeKey>? keyPressed = null)
    {
        _environment = environment;
        _parts = parts;
        _settings = settings;
        _keyPressed = keyPressed;
    }

    public const int Version = 1;

    /// <summary>1 つの ImeHost で持つ入力欄の数の上限 (TSF では 1 つのスレッドに 1 つなので、ふつうは 1 つ)。</summary>
    private const int MaxSessions = 16;

    // 入力欄ごとの状態。処理は ImeSession の関数が受け取って書き換える
    private readonly Dictionary<string, ImeSessionState> _sessions = [];
    private static long s_rev;

    public int SessionCount => _sessions.Count;

    /// <summary>JSON の出来事を処理する。読めない・版が違う出来事には、何も受け持たない応答を返す。</summary>
    public string Handle(string json) => (Parse(json) is { } e ? Handle(e) : Inactive()).ToJson();

    /// <summary>JSON の出来事を読む。読めない・要る値が無い・知らない項目や値 (出来事・入力欄の性質の名前) がある出来事なら、警告をログに出して null。</summary>
    public static ImeEvent? Parse(string json)
    {
        ImeEvent? e;
        try
        {
            e = JsonSerializer.Deserialize(json, ImeJsonContext.Default.ImeEvent);
        }
        // type の無い JSON は NotSupportedException になる (ImeEvent は abstract)
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            Diagnostics.Log.Warn($"フロントから読めない出来事が届いたので、受け持ちません: {ex.Message}");
            return null;
        }
        // 文字列の名前のほかに数も読めてしまうので、名前の無い値も知らない値として扱う
        if (e?.Field?.Traits.Any(trait => !Enum.IsDefined(trait)) == true)
        {
            Diagnostics.Log.Warn("フロントから知らない値の出来事が届いたので、受け持ちません");
            return null;
        }
        return e;
    }

    /// <summary>フロントがいなくなった (TSF のパイプが切れた): 入力欄をすべて閉じる。</summary>
    public void CloseAll()
    {
        var env = new ImeEnv(_environment, _parts, _settings());
        foreach (var session in _sessions.Values)
        {
            ImeSession.Close(session, env);
        }
        _sessions.Clear();
    }

    public ImeOutput Handle(ImeEvent e)
    {
        var field = e.Field ?? _sessions.GetValueOrDefault(e.Instance)?.Field;
        var output = _parts.Services.Plugins() is { } plugins && ReadableByPlugins(e, field)
            ? PluginHooks.Handle(plugins, e, Composing(e), PastePolicy.ShouldPaste(_settings(), field?.App, PastePolicy.IsQtWindowClass(field?.WindowClass)), Respond)
            : Respond(e);
        if (e is ImeEvent.KeyPressed pressed && output.State.HandlesInput) _keyPressed?.Invoke(pressed.Key);
        return output;
    }

    /// <summary>
    /// 許可 input のあるプラグインに、打つ文字を読ませてよい入力欄か。受け持つ入力欄 (一時停止中・パスワード欄などでない) で、
    /// 学習しない入力欄 (シークレットウィンドウなど) でもない。
    /// </summary>
    private bool ReadableByPlugins(ImeEvent e, ImeField? field) =>
        e.Version == Version && ImeFields.IsActive(_environment, _settings(), field) && !ImeFields.ForbidsLearning(field);

    /// <summary>入力欄の変換中の文字。変換していなければ空。</summary>
    private string Composing(ImeEvent e) =>
        _sessions.GetValueOrDefault(e.Instance) is { } session && ImeSession.IsComposing(session) ? session.ShownView?.Text ?? "" : "";

    private ImeOutput Respond(ImeEvent e)
    {
        if (e.Version != Version)
        {
            Diagnostics.Log.Warn($"フロントのプロトコルの版 ({e.Version}) が本体 ({Version}) と違うので、受け持ちません");
            return Inactive();
        }
        var id = e.Instance;
        // 1 つの出来事の中の判断は、ここで 1 回読んだ設定でそろえる
        var current = _settings();
        var env = new ImeEnv(_environment, _parts, current);
        if (e is ImeEvent.InstanceDestroyed)
        {
            if (_sessions.Remove(id, out var closing)) ImeSession.Close(closing, env, e.Field);
            return Inactive();
        }
        if (!_sessions.TryGetValue(id, out var session))
        {
            var active = ImeFields.IsActive(_environment, current, e.Field);
            // フロントは変換中なのに入力の続きが無い (つなぎ直した): 新しく始めると変換中の文字を消したり置き換えたりするので受け持たない
            // (フロントは変換中の文字をそのまま確定し、キーをアプリに通す)
            if (!active || e is not (ImeEvent.KeyPressed or ImeEvent.ModeToggleRequested or ImeEvent.JapaneseModeSelected or ImeEvent.AlphanumericModeSelected) ||
                e.Field?.Composing == true || _sessions.Count >= MaxSessions)
            {
                // 入力欄に入ったら、前にその入力欄で切り替えたモードにする (切り替えたのは、キーでセッションを作ってから)
                var open = e is ImeEvent.WithCaret { Caret.FocusEntered: true } && active && InputModes.LearnedMode(env, e.Field) is { } learned ? learned : e.ImeOpen ?? true;
                return new(ImeStates.InitialState(active, open, current.ForApp(e.Field?.App), ImeFields.IsGame(current, e.Field), ImeFields.AnnouncesFocus(e), NextRev()), Pass);
            }
            session = ImeSession.Create(env);
            _sessions[id] = session;
        }
        return ImeSession.Handle(session, env, e, NextRev());
    }

    private static long NextRev() => Interlocked.Increment(ref s_rev);

    private static SessionResult Pass => new(false, [], null);

    private static ImeOutput Inactive() =>
        new(new ImeState { Capture = new ImeCapture(), Revision = NextRev() }, Pass);
}
