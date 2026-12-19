// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Immutable;
using Meltype.Composition;

namespace Meltype.Ime;

/// <summary>
/// 出来事 1 つ分の入力。ミドルウェアは with で書き換えて次のミドルウェアに渡す。
/// Core はこの入力欄のコア機能。カーネル (このファイル) は中身を知らない。
/// </summary>
internal sealed record Turn<TCore>(ImeEvent Event, TCore Core)
{
    /// <summary>この入力欄を受け持つか。</summary>
    public bool Active { get; init; }

    /// <summary>押したキーを正規化したもの。キーを押した出来事でなければ null。</summary>
    public SessionKey? Key { get; init; }
}

/// <summary>
/// 押したキーを正規化したもの。Key は CapsLock を反映したキー、Vk は正規化した仮想キーコード、Position はかな配列で使うキーの位置、
/// OriginalCh は CapsLock を反映する前の文字 (アプリに通したときに入る文字)。
/// </summary>
internal sealed record SessionKey(ImeKey Key, int Vk, int Position, int OriginalCh)
{
    public char? Ch => Key.Ch > 0 ? (char)Key.Ch : null;

    public bool Modifier => Key.Ctrl || Key.Alt || Key.Command;
}

/// <summary>
/// 出来事を処理した結果。SwitchedFromJapanese は、入力モードを明示的に切り替えたときの切り替える前の表示するモード (日本語なら true。切り替えていなければ null)。
/// CapturedKeys は、何も打っていないときもフロントから受け取るキー (修飾キーなし)。
/// </summary>
internal sealed record TurnOutput(SessionResult Result, bool? SwitchedFromJapanese = null)
{
    public ImmutableArray<int> CapturedKeys { get; init; } = [];

    public static implicit operator TurnOutput(SessionResult result) => new(result);
}

internal delegate TurnOutput Next<TCore>(Turn<TCore> turn);

/// <summary>型を消したミドルウェア。パイプラインだけが使う。ミドルウェアは <see cref="SessionMiddleware{TState, TCore}"/> を継承する。</summary>
internal interface ISessionMiddleware<TCore>
{
    object Initial { get; }

    (object State, TurnOutput Output) Handle(object state, Turn<TCore> turn, Next<TCore> next);
}

/// <summary>
/// ミドルウェア。next を呼ぶと次のミドルウェアに処理を渡し、呼ばなければそこで処理を終える。
/// 状態は自分の型 TState だけを受け取り、新しい状態を返す。クラスはフィールドを持たない (1 つのインスタンスをすべての入力欄で共有する)。
/// 1 つの出来事の間だけ使う値は、next の呼び出しをまたぐローカル変数で持つ。
/// </summary>
internal abstract class SessionMiddleware<TState, TCore> : ISessionMiddleware<TCore> where TState : class
{
    public abstract TState Initial { get; }

    public abstract (TState State, TurnOutput Output) Handle(TState state, Turn<TCore> turn, Next<TCore> next);

    object ISessionMiddleware<TCore>.Initial => Initial;

    // パイプラインは i 番目のミドルウェアに i 番目の状態だけを渡すので、キャストは外れない
    (object State, TurnOutput Output) ISessionMiddleware<TCore>.Handle(object state, Turn<TCore> turn, Next<TCore> next) => Handle((TState)state, turn, next);
}

/// <summary>状態を持たないミドルウェアの状態。</summary>
internal sealed record NoState
{
    public static readonly NoState Instance = new();
}

/// <summary>状態を持たないミドルウェア。</summary>
internal abstract class StatelessMiddleware<TCore> : SessionMiddleware<NoState, TCore>
{
    public sealed override NoState Initial => NoState.Instance;

    public sealed override (NoState State, TurnOutput Output) Handle(NoState state, Turn<TCore> turn, Next<TCore> next) => (state, Handle(turn, next));

    public abstract TurnOutput Handle(Turn<TCore> turn, Next<TCore> next);
}

/// <summary>ミドルウェアを登録順に呼び出す。最後のミドルウェアが next を呼んだら、Last を呼ぶ。</summary>
internal sealed class SessionPipeline<TCore>
{
    // プライマリコンストラクターの引数は readonly でないフィールドになるので、static でプロセス中で共有するパイプラインは readonly のフィールドに持つ (SharedStateTests)
    private readonly ImmutableArray<ISessionMiddleware<TCore>> middlewares;
    private readonly Func<Turn<TCore>, TurnOutput> last;

    public SessionPipeline(ImmutableArray<ISessionMiddleware<TCore>> middlewares, Func<Turn<TCore>, TurnOutput> last)
    {
        this.middlewares = middlewares;
        this.last = last;
    }

    /// <summary>入力欄 1 つ分の、ミドルウェアの状態の配列 (ミドルウェアと同じ並び)。</summary>
    public object[] NewStates() => [.. middlewares.Select(m => m.Initial)];

    public TurnOutput Run(object[] states, Turn<TCore> turn) => Run(states, 0, turn);

    private TurnOutput Run(object[] states, int i, Turn<TCore> turn)
    {
        if (i == middlewares.Length) return last(turn);
        var (state, output) = middlewares[i].Handle(states[i], turn, t => Run(states, i + 1, t));
        states[i] = state;
        return output;
    }
}
