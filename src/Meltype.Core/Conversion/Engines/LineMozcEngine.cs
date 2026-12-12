// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.Conversion.Engines;

/// <summary>
/// 1 行の要求を送り、1 行の答えを受け取る Mozc (UTF-8)。Android のアプリのプロセスの Mozc (Meltype.Core.CApi・CoreMozcCallbacks.kt) と、テストの Mozc の代わりが使う。
/// <code>
/// C&lt;TAB&gt;前の文字列&lt;TAB&gt;読み
///     変換。文節ごとに「読み&lt;US&gt;候補1&lt;US&gt;候補2…」を &lt;RS&gt; でつないで返す (US = 0x1F, RS = 0x1E)。変換できなければ空行。
///     最初の候補がユーザー辞書の語を含むなら、その候補の頭に &lt;GS&gt; (0x1D) を付ける。
/// R&lt;TAB&gt;文字列
///     逆変換。文字列の読み (ひらがな) を返す。逆変換できなければ空行。
/// D&lt;TAB&gt;読み1&lt;US&gt;語1&lt;US&gt;品詞1&lt;RS&gt;読み2&lt;US&gt;語2&lt;US&gt;品詞2…
///     ユーザー辞書。語をすべて入れ替え、変換に使えるようにしてから "OK" (できなければ "NG") を返す。
/// </code>
/// 区切りに使う文字 (タブ・改行・US・RS) は、要求に入れる前に空白にする。
/// Android の Mozc には、Meltype の語の辞書の語を足した Mozc のデータ (デスクトップの mozc.data。MozcServer.LoadData) をまだ渡していない。
/// Android の Mozc の辞書には、mozc.txt の活用しない語 (ブルアカ・競プロ) が無い。
/// </summary>
public abstract class LineMozcEngine : IMozcEngine
{
    private const char UnitSeparator = '\x1f';
    private const char RecordSeparator = '\x1e';
    private const char UserDictionaryMark = '\x1d';

    /// <summary>1 行送って 1 行受け取る。答えなければ null。</summary>
    protected abstract string? Send(string line);

    public virtual bool IsInstalled => true;

    public virtual int Launches => 1;

    public virtual long WorkingSet => 0;

    public virtual bool Start() => true;

    public virtual void Reset()
    {
    }

    public virtual void Dispose()
    {
        GC.SuppressFinalize(this);
    }

    public IReadOnlyList<(string Reading, IReadOnlyList<string> Candidates, bool UserWord)>? Convert(string context, string reading) =>
        Send($"C\t{Field(context)}\t{Field(reading)}") is not { } line ? null
        : line.Length == 0 ? []
        : line.Split(RecordSeparator).Select(record => record.Split(UnitSeparator)).Select(fields =>
            (fields[0], (IReadOnlyList<string>)fields.Skip(1).Select(c => c.TrimStart(UserDictionaryMark)).ToList(), fields.Length > 1 && fields[1].StartsWith(UserDictionaryMark))).ToList();

    public string? Reading(string text) => Send($"R\t{Field(text)}");

    public bool? SetUserDictionary(IReadOnlyList<(string Reading, string Word, string Pos)> words) =>
        Send("D\t" + string.Join(RecordSeparator, words.Select(w => string.Join(UnitSeparator, Field(w.Reading), Field(w.Word), Field(w.Pos))))) is { } answer
            ? answer == "OK"
            : null;

    private static string Field(string text) =>
        text.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ').Replace(UnitSeparator, ' ').Replace(RecordSeparator, ' ');
}
