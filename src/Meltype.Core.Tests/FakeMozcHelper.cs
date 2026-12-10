// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Conversion;
using Meltype.Conversion.Engines;

namespace Meltype.Tests;

/// <summary>
/// Mozc の変換ヘルパーの代わりに、同じプロセスで答える。変換 (C) は <paramref name="convert"/> (文脈, 読み) の答えを返し、
/// 答えが null ならヘルパーが落ちたとして扱う (次の <see cref="Start"/> で起動し直す)。受け取った要求は <see cref="Requests"/> に残す。
/// </summary>
/// <param name="readingOf">逆変換 (R) の答え。null なら 漢字 だけ読める。</param>
/// <param name="startupMs">起動にかかる時間 (起動を待たずに変換するかのテスト用)。</param>
internal sealed class FakeMozcHelper(Func<string, string, string?> convert, Func<string, string?>? readingOf = null, int startupMs = 0) : IMozcHelper
{
    private bool _running;

    public List<string> Requests { get; } = [];
    public bool IsInstalled => true;
    public int Launches { get; private set; }
    public long WorkingSet => 0;

    /// <summary>1 秒かけて起動し、<see cref="Answer"/> で答える Mozc。</summary>
    public static MozcConverter Converter() => new(new FakeMozcHelper(Answer, startupMs: 1000));

    public bool Start()
    {
        if (_running) return true;
        Thread.Sleep(startupMs);
        Launches++;
        return _running = true;
    }

    public string? Send(string request)
    {
        Start();
        Requests.Add(request);
        var fields = request.Split('\t');
        var answer = fields[0] switch
        {
            "C" => convert(fields[1], fields[2]),
            "R" => readingOf is not null ? readingOf(fields[1]) : fields[1] == "漢字" ? "かんじ" : "",
            _ => "OK",
        };
        _running = answer is not null;
        return answer;
    }

    public void Reset() => _running = false;

    public void Dispose() { }

    /// <summary>読みをそのまま候補にして返す。読みが おちる なら落ちる。テストで使う読みには、それぞれの答えを返す。</summary>
    public static string? Answer(string context, string reading)
    {
        switch (reading)
        {
            case "おちる":
                return null;
            // 応答が遅い読み (ヘルパーの応答を待っている間も、キャッシュの答えを読めるかのテスト)
            case "おそい":
                Thread.Sleep(1000);
                return reading + '\x1f' + reading;
            // 応答が遅く、読みと違う表記を返す (答えが届くまでかなを見せるかのテスト: BackgroundConversionTests)
            case "おそくきた":
                Thread.Sleep(1000);
                return "おそく\x1f遅く" + '\x1e' + "きた\x1f来た";
            // 2 つの文節に分けて、文節ごとの候補も返す (Zenzai の結果を Mozc の文節に当てはめるテスト: ZenzaiConverterTests)
            case "きしゃがきた":
                return "きしゃが\x1f記者が\x1f汽車が\x1f帰社が" + '\x1e' + "きた\x1f来た\x1f着た\x1f北";
            // 読みと表記が違う候補 (ず の読みの 気づく) がある (Zenzai の答えを Mozc の候補で確かめるテスト: ZenzaiConverterTests)
            case "きずくのがはやい":
                return "きずくのが\x1f築くのが\x1f気づくのが" + '\x1e' + "はやい\x1f早い\x1f速い";
            // 助詞と同じ読みの文節 (に・か) を、かな以外にする (ZenzaiConverterTests)
            case "いっぱんか":
                return "いっぱん\x1f一般" + '\x1e' + "か\x1f化\x1fか";
            case "にもつをにかいにはこぶ":
                // (\x1f の後ろに 2 を続けて書くと \x1f2 という 1 文字になるので、区切りは別の文字として足す)
                return "にもつを\x1f荷物を" + '\x1e' + "に\x1fに" + '\x1f' + "2" + '\x1f' + "二" + '\x1e' + "かいに\x1f階に\x1f回に" + '\x1e' + "はこぶ\x1f運ぶ";
            // TypingHarness.FakeConverter と同じ答え (Zenzai を組み合わせるテスト: ZenzaiConverterTests)
            case "たんいをとる":
                return "たんいを\x1f単位を" + '\x1e' + "とる\x1f取る";
            case "にほんごをかく":
                return "にほんごを\x1f日本語を" + '\x1e' + "かく\x1f書く";
            case "たんい":
                return "たんい\x1f単位";
            case "きょう":
                return "きょう\x1f今日";
            // 文脈によって候補が変わっても、同じ区切りなら文脈付きの候補を表示する。
            case "かわいいね":
                return context == "猫は"
                    ? "かわいい\x1fかわいい\x1f可愛い" + '\x1e' + "ね\x1fね"
                    : "かわいい\x1f可愛い\x1fカワイイ" + '\x1e' + "ね\x1fね";
            case "かわいいよ" when context == "猫は":
                return "";
            default:
                return reading + '\x1f' + reading;
        }
    }
}
