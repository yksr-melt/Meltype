// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

// プラグイン (データフォルダーの plugins/*.js) を動かす子プロセス。Core (src/Meltype.Core/Conversion/Utility/PluginHost.cs) が起動する。
//   MeltypePlugins <プラグインのフォルダー>
// 標準入力・標準出力で 1 行ずつ JSON をやり取りする (PluginProtocol.cs)。標準入力が閉じたら (Meltype が終わったら) 終わる。

using System.Text;
using System.Text.Json;
using Meltype.Conversion.Utility;
using Meltype.Plugins;

// プラグインは大きいスタックのスレッドで動かす。PluginSandbox がスタックの残りを確かめる間に、普通のスレッド (Windows は 1MB) では使い切ることがある
const int StackSize = 16 * 1024 * 1024;
// 1 つのプラグインの 1 回の呼び出しが、Jint の制限 (PluginSandbox.TimeLimit) をこれだけ超えても終わらなければ、プロセスごと終わる。
// Jint の制限が効かない経路 (yield* の深い再帰) は止まらず、スレッドは外から止められないため (Core が次の問い合わせで起動し直す)
var grace = TimeSpan.FromSeconds(1);

// 標準入力・標準出力の既定の文字コードは OS の設定による (Windows は CP932 など) ので、Core と同じ UTF-8 にする
var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
using var input = new StreamReader(Console.OpenStandardInput(), utf8);
using var output = new StreamWriter(Console.OpenStandardOutput(), utf8);
var sandbox = new PluginSandbox();
PluginResponse? response = null;
if (!Watch(() => response = sandbox.Load(args[0]))) return 1;
Send(response!);
while (input.ReadLine() is { } line)
{
    var request = JsonSerializer.Deserialize(line, PluginJsonContext.Default.PluginRequest) ?? throw new InvalidDataException("要求が null です");
    if (!Watch(() => response = sandbox.Run(request))) return 1;
    Send(response!);
}
return 0;

// work を大きいスタックのスレッドで動かし、終わるまで待つ。1 つのプラグインが止まらなければ、理由を送って false
bool Watch(Action work)
{
    var worker = new Thread(() => work(), StackSize) { IsBackground = true };
    worker.Start();
    while (!worker.Join(100))
    {
        var (name, elapsed) = sandbox.Running;
        if (elapsed <= PluginSandbox.TimeLimit + grace) continue;
        Send(new PluginResponse([], [new PluginError(name ?? "", $"{(PluginSandbox.TimeLimit + grace).TotalSeconds} 秒で終わらないので、プラグインを動かすプロセスを終了しました", null)], []));
        return false;
    }
    return true;
}

void Send(PluginResponse response)
{
    output.WriteLine(JsonSerializer.Serialize(response, PluginJsonContext.Default.PluginResponse));
    output.Flush();
}
