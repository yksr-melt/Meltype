// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 MeltypeSKK Contributors

using System.Text;

namespace Meltype.Skk;

/// <summary>
/// SKK-JISYO.L 系システム辞書の読み込みと索引保持。
/// okuri-nasi 索引: midasi -> 候補リスト (辞書出現順)、
/// okuri-ari 索引: 漢字部の読み + 送り仮名頭1文字のローマ字 -> 候補リスト (例: おおk)。
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "日本語入力の辞書を表す名前。コレクション型を表すものではない。")]
public sealed class SkkDictionary
{
    /// <summary>SKK 辞書の区切りの行。この行より後の行が、それぞれ okuri-ari・okuri-nasi の見出しになる。</summary>
    private const string OkuriAriMarker = ";; okuri-ari entries.";
    private const string OkuriNasiMarker = ";; okuri-nasi entries.";

    /// <summary>EUC-JP のコードページ (System.Text.Encoding.CodePages の 51932)。</summary>
    private const int EucJpCodePage = 51932;

    private readonly Dictionary<string, List<Candidate>> _okuriNasi = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Candidate>> _okuriAri = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, List<Candidate>> OkuriNasi => _okuriNasi;
    public IReadOnlyDictionary<string, List<Candidate>> OkuriAri => _okuriAri;

    /// <summary>空の辞書 (ユーザー辞書がまだ無いときなど)。</summary>
    public static SkkDictionary Empty { get; } = new();

    /// <summary>辞書ファイルを読み込んで索引を作る。EUC-JP は UTF-8 へ変換してから読む。</summary>
    public static SkkDictionary Load(string path) => Parse(Decode(File.ReadAllBytes(path)));

    /// <summary>見出しの候補 (辞書の出現順)。無ければ空。</summary>
    public IReadOnlyList<Candidate> Lookup(string midasi, bool okuriAri) =>
        (okuriAri ? _okuriAri : _okuriNasi).TryGetValue(midasi, out var candidates) ? candidates : [];

    /// <summary>
    /// UTF-8 として正しく読めれば UTF-8、読めなければ EUC-JP として読む。
    /// SKK-JISYO.L などの配布辞書は EUC-JP、ユーザー辞書や utf8 版の辞書は UTF-8 で、どちらも来る。
    /// EUC-JP の仮名・漢字の 2 バイト (0xA1〜0xFE の組) が、辞書 1 つ分すべて UTF-8 の並びとして正しくなることはまず無い。
    /// 先頭行の coding: を見ないのは、coding: の無いユーザー辞書もあり、判定の経路を 1 つにするため。
    /// </summary>
    private static string Decode(byte[] bytes)
    {
        try
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            // Encoding.GetEncoding は登録済みのプロバイダーしか見ないので、CodePages から直接取る (プロセス全体への登録はしない)。
            // JIS X 0213 (EUC-JIS-2004) にだけある字は 51932 に無く、置換文字になる。
            var eucJp = CodePagesEncodingProvider.Instance.GetEncoding(EucJpCodePage)
                ?? throw new InvalidOperationException("EUC-JP (51932) のエンコーディングが使えない");
            return eucJp.GetString(bytes);
        }
    }

    private static SkkDictionary Parse(string text)
    {
        var dictionary = new SkkDictionary();
        // 区切りの行より前の行は okuri-nasi とみなす (区切りの無い小さな辞書のため)
        var index = dictionary._okuriNasi;
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (line.StartsWith(OkuriAriMarker, StringComparison.Ordinal))
            {
                index = dictionary._okuriAri;
            }
            else if (line.StartsWith(OkuriNasiMarker, StringComparison.Ordinal))
            {
                index = dictionary._okuriNasi;
            }
            else if (!line.StartsWith(';'))
            {
                AddEntry(index, line);
            }
        }
        return dictionary;
    }

    /// <summary>「見出し /候補1/候補2;注釈/」の 1 行を索引に足す。同じ見出しが 2 度出たら、後の行で増えた候補を末尾に足す。</summary>
    private static void AddEntry(Dictionary<string, List<Candidate>> index, string line)
    {
        var separator = line.IndexOf(" /", StringComparison.Ordinal);
        if (separator <= 0)
        {
            return;
        }
        var midasi = line[..separator];
        if (!index.TryGetValue(midasi, out var candidates))
        {
            candidates = [];
            index[midasi] = candidates;
        }
        foreach (var candidate in ParseCandidates(line[(separator + 2)..]))
        {
            if (!candidates.Exists(c => c.Text == candidate.Text))
            {
                candidates.Add(candidate);
            }
        }
    }

    /// <summary>
    /// 「候補1/候補2;注釈/[く/多/]/」を候補に分ける。
    /// [く/多/] は送り仮名ごとの候補 (okuri-ari の厳密な送り仮名) で、M0 では使わないので読み飛ばす。
    /// (concat "...") の式は評価せず、書かれたままの文字列で持つ。
    /// </summary>
    private static IEnumerable<Candidate> ParseCandidates(string body)
    {
        var inOkuriBlock = false;
        foreach (var token in body.Split('/'))
        {
            if (inOkuriBlock)
            {
                inOkuriBlock = token != "]";
            }
            else if (token.StartsWith('['))
            {
                inOkuriBlock = true;
            }
            else if (token.Length > 0)
            {
                yield return ParseCandidate(token);
            }
        }
    }

    /// <summary>「漢字;注釈」を本文と注釈に分ける。注釈が空なら null。</summary>
    private static Candidate ParseCandidate(string token)
    {
        var semicolon = token.IndexOf(';');
        if (semicolon < 0)
        {
            return new Candidate(token, null);
        }
        var annotation = token[(semicolon + 1)..];
        return new Candidate(token[..semicolon], annotation.Length > 0 ? annotation : null);
    }
}
