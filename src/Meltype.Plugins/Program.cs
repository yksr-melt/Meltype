// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

// プラグイン (データフォルダーの plugins/*.js) を動かす子プロセス。Core (src/Meltype.Core/Conversion/Utility/PluginHost.cs) が起動する。
//   MeltypePlugins <プラグインのフォルダー>
// 標準入力・標準出力で 1 行ずつ JSON をやり取りする (PluginProtocol.cs)。標準入力が閉じたら (Meltype が終わったら) 終わる。

using System.Text;
using System.Text.Json;
using Meltype.Conversion.Utility;
using Meltype.Plugins;

// 1 つのプラグインの 1 回の呼び出しが、Jint の制限 (Plugin.TimeLimit) をこれだけ超えても終わらなければ、プロセスごと終わる。
// Jint の制限が効かない経路 (yield* の深い再帰) は止まらず、スレッドは外から止められないため (Core が次の問い合わせで起動し直す)
var grace = TimeSpan.FromSeconds(1);

// 標準入力・標準出力の既定の文字コードは OS の設定による (Windows は CP932 など) ので、Core と同じ UTF-8 にする
var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
using var input = new StreamReader(Console.OpenStandardInput(), utf8);
using var output = new StreamWriter(Console.OpenStandardOutput(), utf8);
// 答えはプラグインのスレッドから届くので、1 行ずつ書く
var writing = new Lock();
var sandbox = new PluginSandbox(Send);
new Thread(Watch) { IsBackground = true }.Start();
Send(await sandbox.Load(args[0]));
// 要求は答えを待たずに読み続ける (fetch を待っている convert の間も、onKey に答える)。
// プラグインに呼び出しを渡す (Handle の最初の await の前) までは、読んだ順に行う (打ったキーが、打った順にプラグインに届くように)
while (await input.ReadLineAsync() is { } line)
{
    var request = JsonSerializer.Deserialize(line, PluginJsonContext.Default.PluginRequest) ?? throw new InvalidDataException("要求が null です");
    _ = sandbox.Handle(request).ContinueWith(answer => Send(answer.Result), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
}
return 0;

// 止まらないプラグインがあれば、理由を送って終わる
void Watch()
{
    while (true)
    {
        Thread.Sleep(100);
        if (sandbox.Stuck(Plugin.TimeLimit + grace) is not { } name) continue;
        Send(new PluginResponse(0) { Errors = [new PluginError(name, $"{(Plugin.TimeLimit + grace).TotalSeconds} 秒で終わらないので、プラグインを動かすプロセスを終了しました", null)] });
        Environment.Exit(1);
    }
}

void Send(PluginResponse response)
{
    lock (writing)
    {
        output.WriteLine(JsonSerializer.Serialize(response, PluginJsonContext.Default.PluginResponse));
        output.Flush();
    }
}
