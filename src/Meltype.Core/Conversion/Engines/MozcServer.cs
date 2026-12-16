// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Diagnostics;
using System.IO.Pipes;
using System.Net.Sockets;
using Google.Protobuf;
using Mozc.Commands;
using Mozc.Ipc;
using Mozc.UserDictionary;

namespace Meltype.Conversion.Engines;

// Meltype.Input (名前空間) と同じ名前なので、この名前空間の中で別名にする
using Input = Mozc.Commands.Input;

/// <summary>
/// 同梱の mozc_server (Mozc に native/mozc/mozc.patch を当ててビルドしたもの) を動かし、Mozc の IPC で Mozc の命令 (commands.proto の Input) を送る。
/// 変換は Mozc の入力の操作と同じ手順で行う (セッションを作り、読みを置いて Space で変換し、Right で次の文節に移る)。確定はしないので、Mozc は学習しない。
/// mozc_server はプロファイル (環境変数 MELTYPE_MOZC_PROFILE。パッチで足したもの) ごとに 1 つだけ動く (プロファイルの .server.lock)。
/// 同じデータフォルダーを使うほかの Meltype (IBus・fcitx5・端末) が起動した mozc_server が動いていれば、それを使う。
/// </summary>
/// <param name="serverPath">mozc_server の実行ファイル。</param>
/// <param name="profileDirectory">Mozc のプロファイル (ユーザー辞書と IPC のキーのファイルを置く)。</param>
internal sealed class MozcServer(string serverPath, string profileDirectory) : IMozcEngine
{
    // 1 回のやり取り
    private const int TimeoutMs = 1500;
    // 1 回の変換 (セッションを作ってから捨てるまで)。Android の MozcConverter.kt と同じ
    private const int SessionTimeoutMs = 2000;
    private const int StartTimeoutMs = 10000;
    // Mozc に渡す読みの長さの上限 (これより長い読みは変換できないものとして扱う。Android と同じ)
    private const int MaxReadingLength = 100;
    // Mozc の IPC の版 (ipc/ipc.h の IPC_PROTOCOL_VERSION)。違う版の mozc_server とはやり取りできない
    private const uint ProtocolVersion = 3;
    // Mozc の設定を切り替える候補 (rewriter/command_rewriter.cc の kDescription)。セッションの出力では属性で区別できないので、注釈で見分ける。
    // 入力する文字ではないので候補にしない (#2442)
    private const string CommandCandidateDescription = "設定を変更します";
    /// <summary>mozc_server のプロファイルの場所を渡す環境変数 (native/mozc/mozc.patch で足したもの)。</summary>
    internal const string ProfileVariable = "MELTYPE_MOZC_PROFILE";

    // このプロセスが起動した mozc_server
    private Process? _process;
    // つないでいる mozc_server (IPC のキーのファイルの中身)。つないでいなければ null
    private IPCPathInfo? _server;
    // 最後につないだ mozc_server のプロセス ID (起動し直したかを見る)
    private uint _attachedProcessId;
    // 要る DLL が無くて起動できない (Visual C++ のランタイムが無いなど)。起動し直しても同じなので、もう試さない
    private volatile bool _missingDependency;

    public bool IsInstalled => File.Exists(serverPath) && !_missingDependency;

    public int Launches { get; private set; }

    public long WorkingSet
    {
        get
        {
            if (_process is not { HasExited: false } process) return 0;
            try
            {
                process.Refresh();
                return process.WorkingSet64;
            }
            catch (InvalidOperationException)
            {
                // 読むあいだに終わった
                return 0;
            }
        }
    }

    private string KeyFile => Path.Combine(profileDirectory, OperatingSystem.IsWindows() ? "session.ipc" : ".session.ipc");

    public bool Start() => _server is not null || Connect();

    public IReadOnlyList<(string Reading, IReadOnlyList<string> Candidates, bool UserWord)>? Convert(string context, string reading)
    {
        if (!IsConvertible(reading)) return [];
        return WithSession(session =>
        {
            session.Command(new SessionCommand { Type = SessionCommand.Types.CommandType.TurnOnIme, CompositionMode = CompositionMode.Hiragana });
            var compose = new SessionCommand { Type = SessionCommand.Types.CommandType.UpdateComposition };
            compose.CompositionEvents.Add(new SessionCommand.Types.CompositionEvent { CompositionString = reading });
            session.Command(compose, context);
            var output = session.Key(KeyEvent.Types.SpecialKey.Space, context);
            var segments = output.Preedit?.Segment ?? [];
            var readings = ClauseReadings(segments, reading);
            // 読みの一部しか変換しなかった (読みの文字を変えて返した) ものは、変換できなかったものとして扱う
            if (segments.Count == 0 || string.Concat(readings) != reading) return [];
            var clauses = new List<(string, IReadOnlyList<string>, bool)>();
            for (var i = 0; i < segments.Count; i++)
            {
                if (i > 0) output = session.Key(KeyEvent.Types.SpecialKey.Right);
                var value = segments[i].Value;
                var words = (output.AllCandidateWords?.Candidates ?? []).Where(w => w.Annotation?.Description != CommandCandidateDescription).ToList();
                var userWord = words.Any(w => w.Value == value && w.Attributes.Contains(CandidateAttribute.UserDictionary));
                clauses.Add((readings[i], words.Select(w => w.Value).Prepend(value).Where(c => c.Length > 0).Distinct().ToList(), userWord));
            }
            return clauses;
        });
    }

    /// <summary>
    /// 半角の数字は 1 字ずつ読む (2026年 → にぜろにろくねん) ので、全角にして渡し (２０２６年 → ２０２６ねん)、読みの数字は半角に戻す。
    /// </summary>
    public string? Reading(string text)
    {
        var key = string.Concat(text.Select(c => c is >= '0' and <= '9' ? (char)('０' + (c - '0')) : c));
        if (!IsConvertible(key)) return "";
        return WithSession(session =>
        {
            var output = session.Command(new SessionCommand { Type = SessionCommand.Types.CommandType.ConvertReverse, Text = key });
            return string.Concat(string.Concat(output.Preedit?.Segment.Select(s => s.Key) ?? []).Select(c => c is >= '０' and <= '９' ? (char)('0' + (c - '０')) : c));
        });
    }

    /// <summary>
    /// Mozc の辞書の取り込み (IMPORT_USER_DICTIONARY) は終わるのを待てない (非同期) ので、プロファイルのユーザー辞書のファイル (user_dictionary.db) を書いてから、
    /// 待てる読み直し (RELOAD_AND_WAIT) で読ませる。ファイルには Meltype の語だけを書く (毎回 Core の語から作る)。
    /// Mozc が登録できない語 (読みが長すぎる・使えない文字) は、Mozc が読み込むときに飛ばす。
    /// </summary>
    public bool? SetUserDictionary(IReadOnlyList<(string Reading, string Word, string Pos)> words)
    {
        var dictionary = new UserDictionary { Id = 1, Name = "Meltype" };
        foreach (var (reading, word, pos) in words)
        {
            if (MozcPos.Of(pos) is { } type) dictionary.Entries.Add(new UserDictionary.Types.Entry { Key = reading, Value = word, Pos = type });
        }
        var storage = new UserDictionaryStorage();
        storage.Dictionaries.Add(dictionary);
        var file = Path.Combine(profileDirectory, "user_dictionary.db");
        var temporary = file + ".tmp";
        try
        {
            // 途中で止まっても半端なものが残らないよう、別の名前で書いてから置き換える
            File.WriteAllBytes(temporary, storage.ToByteArray());
            File.Move(temporary, file, overwrite: true);
        }
        catch (Exception ex) when (Config.DataFile.IsFileError(ex))
        {
            Diagnostics.Log.Warn($"Mozc のユーザー辞書を書けませんでした: {ex.Message}");
            return null;
        }
        return Eval(new Input { Type = Input.Types.CommandType.ReloadAndWait }) is null ? null : true;
    }

    public void Reset()
    {
        _server = null;
        Stop();
    }

    public void Dispose() => Reset();

    // Mozc に渡せる読みか。渡せない読みは変換できないものとして扱う (失敗ではない)
    private static bool IsConvertible(string text) => text.Length is > 0 and <= MaxReadingLength && !text.Any(char.IsControl);

    /// <summary>
    /// 文節ごとの読み。Mozc は読みの中の一部の記号を半角にして返す (「（」→「(」、「？」→「?」など) ので、
    /// 長さが変わっていなければ、渡した読みを同じ区切りで切って返す。
    /// </summary>
    private static List<string> ClauseReadings(IReadOnlyList<Preedit.Types.Segment> segments, string reading)
    {
        var keys = segments.Select(s => s.Key).ToList();
        if (keys.Sum(k => k.Length) != reading.Length) return keys;
        var start = 0;
        return keys.Select(k => reading.Substring((start += k.Length) - k.Length, k.Length)).ToList();
    }

    /// <summary>セッションを作り、block を実行し、必ずセッションを捨てる。失敗・時間切れなら null。</summary>
    private T? WithSession<T>(Func<Session, T> block) where T : class
    {
        if (Eval(new Input { Type = Input.Types.CommandType.CreateSession }) is not { Id: not 0 } created) return null;
        var session = new Session(this, created.Id, Environment.TickCount64 + SessionTimeoutMs);
        try
        {
            var result = block(session);
            // 最後の命令が締め切りを過ぎて終わったら、その結果は使わない
            return Environment.TickCount64 > session.Deadline ? null : result;
        }
        catch (SessionFailedException)
        {
            return null;
        }
        finally
        {
            Eval(new Input { Type = Input.Types.CommandType.DeleteSession, Id = created.Id });
        }
    }

    private sealed class SessionFailedException : Exception;

    /// <summary>1 つのセッションに送る命令。うまくいかなければ SessionFailedException を投げる (WithSession が受ける)。</summary>
    private sealed class Session(MozcServer server, ulong id, long deadline)
    {
        public long Deadline => deadline;

        public Output Command(SessionCommand command, string? context = null) =>
            Send(new Input { Type = Input.Types.CommandType.SendCommand, Command = command }, context);

        public Output Key(KeyEvent.Types.SpecialKey key, string? context = null) =>
            Send(new Input { Type = Input.Types.CommandType.SendKey, Key = new KeyEvent { SpecialKey = key } }, context);

        private Output Send(Input input, string? precedingText)
        {
            if (Environment.TickCount64 > deadline) throw new SessionFailedException();
            input.Id = id;
            if (!string.IsNullOrEmpty(precedingText)) input.Context = new Context { PrecedingText = precedingText };
            // 確定を頼んでいないのに確定された文字が返ったら、手順がずれている (Mozc に学習させない)
            if (server.Eval(input) is not { Result: null } output) throw new SessionFailedException();
            return output;
        }
    }

    /// <summary>命令を 1 つ送って答えを受け取る。つないでいない・やり取りが切れた・答えない・失敗したら null。</summary>
    private Output? Eval(Input input)
    {
        if (_server is not { } server) return null;
        var output = Call(server.Key, input);
        if (output is null) Diagnostics.Log.Warn($"Mozc が応答しませんでした ({input.Type})。");
        return output is { ErrorCode: Output.Types.ErrorCode.SessionSuccess } ? output : null;
    }

    /// <summary>
    /// key の mozc_server に 1 つ送って 1 つ受け取る。送るのも受け取るのも 1 回の接続で、送ったら書き込み側を閉じ、終わりまで読む
    /// (Linux・macOS は ipc/unix_ipc.cc。Windows はメッセージ型の名前付きパイプで、1 つのメッセージを送って 1 つ受け取る: ipc/win32_ipc.cc)。
    /// </summary>
    private static Output? Call(string key, Input input)
    {
        try
        {
            return Output.Parser.ParseFrom(OperatingSystem.IsWindows() ? CallPipe(key, input.ToByteArray()) : CallSocket(key, input.ToByteArray()));
        }
        catch (Exception ex) when (ex is IOException or SocketException or TimeoutException or UnauthorizedAccessException or InvalidProtocolBufferException)
        {
            return null;
        }
    }

    private static byte[] CallSocket(string key, byte[] request)
    {
        // ipc/ipc_path_manager.cc の GetPathName。Linux は先頭の '/' を NUL にした抽象名前空間の名前
        var path = $"/tmp/.mozc.{key}.session";
        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified) { SendTimeout = TimeoutMs, ReceiveTimeout = TimeoutMs };
        socket.Connect(new UnixDomainSocketEndPoint(OperatingSystem.IsLinux() ? "\0" + path[1..] : path));
        socket.Send(request);
        socket.Shutdown(SocketShutdown.Send);
        using var response = new MemoryStream();
        var buffer = new byte[16384];
        int read;
        while ((read = socket.Receive(buffer)) > 0) response.Write(buffer, 0, read);
        return response.ToArray();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static byte[] CallPipe(string key, byte[] request)
    {
        using var pipe = new NamedPipeClientStream(".", $"mozc.{key}.session", PipeDirection.InOut, PipeOptions.None, System.Security.Principal.TokenImpersonationLevel.Identification);
        pipe.Connect(TimeoutMs);
        pipe.ReadMode = PipeTransmissionMode.Message;
        pipe.Write(request);
        using var response = new MemoryStream();
        var buffer = new byte[16384];
        do
        {
            var read = pipe.ReadAsync(buffer).AsTask();
            if (!read.Wait(TimeoutMs)) throw new TimeoutException();
            if (read.Result == 0) break;
            response.Write(buffer, 0, read.Result);
        } while (!pipe.IsMessageComplete);
        return response.ToArray();
    }

    /// <summary>動いている mozc_server につなぐ。無ければ起動してつなぐ。つなげなければ false (理由はログに書く)。</summary>
    private bool Connect()
    {
        if (!IsInstalled) return false;
        // ほかの Meltype が起動した mozc_server (前に起動して残ったものも) があれば使う
        if (Attach(endForeign: true)) return true;
        if (!Launch()) return false;
        var deadline = Environment.TickCount64 + StartTimeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (Attach(endForeign: false)) return true;
            // 起動した mozc_server が終わった: ほかの mozc_server がプロファイルを使っている (それが答えればつなぐ) か、起動できなかった
            if (_process is { HasExited: true } exited)
            {
                if (Attach(endForeign: false)) return true;
                if (OperatingSystem.IsWindows() && IsLoaderFailure(exited.ExitCode))
                {
                    _missingDependency = true;
                    Diagnostics.Log.Warn($"Mozc を起動できません (DLL を読み込めない: 0x{exited.ExitCode:X8}。同梱の Visual C++ のランタイムが無いか壊れている)。漢字に変換できません。");
                }
                else Diagnostics.Log.Warn($"Mozc が起動しませんでした (終了コード {exited.ExitCode})。");
                Stop();
                return false;
            }
            Thread.Sleep(20);
        }
        Diagnostics.Log.Warn($"Mozc が起動しませんでした ({StartTimeoutMs}ms で応答なし)。");
        Stop();
        return false;
    }

    // STATUS_DLL_NOT_FOUND / STATUS_ENTRYPOINT_NOT_FOUND / STATUS_INVALID_IMAGE_FORMAT (起動のときに DLL を読み込めなかった)
    private static bool IsLoaderFailure(int exitCode) => exitCode is unchecked((int)0xC0000135) or unchecked((int)0xC0000139) or unchecked((int)0xC000007B);

    /// <summary>
    /// キーのファイルの mozc_server が答えればつなぐ。endForeign なら、同梱の mozc_server と違う実行ファイル (更新の前の版が残したもの) を終わらせる
    /// (つながない。プロファイルが空くので、次に起動する mozc_server が使える)。
    /// </summary>
    private bool Attach(bool endForeign)
    {
        IPCPathInfo info;
        try
        {
            // Windows の mozc_server は、キーのファイルを書き込みのロックを持ったまま開いている (base/process_mutex.cc)。
            // Mozc の読み方 (ipc/ipc_path_manager.cc) と同じく、書き込み・削除を共有して読む
            using var file = new FileStream(KeyFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            info = IPCPathInfo.Parser.ParseFrom(file);
        }
        catch (Exception ex) when (Config.DataFile.IsFileError(ex) || ex is InvalidProtocolBufferException)
        {
            // まだ無い・書いている途中
            return false;
        }
        if (info.Key.Length == 0) return false;
        if (info.ProtocolVersion != ProtocolVersion)
        {
            if (endForeign) End(info.ProcessId, $"IPC の版が違う ({info.ProtocolVersion})");
            return false;
        }
        if (endForeign && info.ProcessId != (uint?)_process?.Id && ServerPath(info.ProcessId) is { } running && running != RealPath(serverPath))
        {
            End(info.ProcessId, $"同梱のものと違う実行ファイル ({running})");
            return false;
        }
        if (Call(info.Key, new Input { Type = Input.Types.CommandType.NoOperation }) is null) return false;
        if (info.ProcessId != _attachedProcessId)
        {
            _attachedProcessId = info.ProcessId;
            Launches++;
            Diagnostics.Log.Info($"Mozc の変換エンジンにつなぎました ({info.ProductVersion})。");
            LoadData(info.Key);
        }
        _server = info;
        return true;
    }

    /// <summary>
    /// Meltype の語の辞書の語を足した Mozc のデータ (native/mozc/build-mozc.sh が mozc_server の隣に置く) を、key の mozc_server に読ませる。
    /// Mozc は読み直しを受け付けると裏でデータを確かめ、セッションが 1 つも無いときに作ったセッションからそのデータで変換する
    /// (Mozc の session/session_handler.cc の MaybeReloadEngine)。読めないデータ (版が違う・壊れている) なら、Mozc は前のデータのまま変換する。
    /// </summary>
    private void LoadData(string key)
    {
        // mozc_server は Meltype と別の作業ディレクトリで動くので、相対パス (MELTYPE_MOZC=native/mozc/bin/...) は Meltype の作業ディレクトリで解決して渡す
        var data = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(serverPath) ?? "", "mozc.data"));
        if (!File.Exists(data))
        {
            Diagnostics.Log.Warn($"Mozc のデータ ({data}) がありません。Meltype の語の辞書の語は、Mozc の変換に出ません。");
            return;
        }
        var request = new Input { Type = Input.Types.CommandType.SendEngineReloadRequest, EngineReloadRequest = new Mozc.EngineReloadRequest { FilePath = data } };
        if (Call(key, request)?.EngineReloadResponse?.Status != Mozc.EngineReloadResponse.Types.Status.Accepted)
        {
            Diagnostics.Log.Warn($"Mozc がデータ ({data}) の読み直しを受け付けませんでした。Meltype の語の辞書の語は、Mozc の変換に出ません。");
            return;
        }
        // 入れ替わるまで待つ。入れ替わった新しいエンジンは、前のエンジンに渡したユーザー辞書を読まない。
        // つないだ後に渡すユーザー辞書 (MozcConverter.SetUserDictionary) が新しいエンジンに届くよう、ここで入れ替える
        var deadline = Environment.TickCount64 + StartTimeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (Call(key, new Input { Type = Input.Types.CommandType.CreateSession }) is not { Id: not 0 } created) break;
            Call(key, new Input { Type = Input.Types.CommandType.DeleteSession, Id = created.Id });
            if (created.EngineReloadResponse is { } response)
            {
                Diagnostics.Log.Info($"Mozc が Meltype の語の辞書の語を足したデータを読みました ({response.Status})。");
                return;
            }
            Thread.Sleep(20);
        }
        Diagnostics.Log.Warn($"Mozc がデータ ({data}) に入れ替わりませんでした (読めないデータか、ほかのセッションが残っている)。Meltype の語の辞書の語は、Mozc の変換に出ません。");
    }

    // 動いているプロセスの実行ファイル (シンボリックリンクを解決したもの)。終わっている・読めなければ null
    private static string? ServerPath(uint processId)
    {
        try
        {
            using var process = Process.GetProcessById((int)processId);
            return process.MainModule?.FileName is { } file ? RealPath(file) : null;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    // パスのシンボリックリンクをすべて解決する (Linux の /proc/<pid>/exe は解決したパスなので、同梱のパスもそろえて比べる)
    private static string RealPath(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full) ?? "";
        var current = root;
        foreach (var part in full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            // 循環したリンクで止まらないよう、解決する回数に上限を付ける (Linux の SYMLOOP_MAX と同じ 40)
            for (var i = 0; i < 40 && new FileInfo(current).LinkTarget is { } target; i++)
            {
                current = RealPath(Path.Combine(Path.GetDirectoryName(current) ?? root, target));
            }
        }
        return current;
    }

    private void End(uint processId, string reason)
    {
        try
        {
            using var process = Process.GetProcessById((int)processId);
            // キーのファイルの PID は、mozc_server が終わったあとに別のプロセスへ再利用されていることがある
            if (process.ProcessName != Path.GetFileNameWithoutExtension(serverPath)) return;
            Diagnostics.Log.Info($"動いている Mozc を終わらせます: {reason}");
            process.Kill();
            process.WaitForExit(StartTimeoutMs);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // もう終わっていた・終わらせる権限が無い
        }
    }

    private bool Launch()
    {
        Stop();
        try
        {
            Directory.CreateDirectory(profileDirectory);
            _process = OperatingSystem.IsWindows() ? WindowsMozcServer.Start(serverPath, profileDirectory) : StartProcess();
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or ArgumentException || Config.DataFile.IsFileError(ex))
        {
            // 実行ファイルを動かせない (権限が無い・壊れている)・起動してすぐ終わった (Windows) か、プロファイルのフォルダを作れない
            Diagnostics.Log.Warn($"Mozc を起動できませんでした: {ex.Message}");
            return false;
        }
    }

    private Process StartProcess()
    {
        var info = new ProcessStartInfo(serverPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(serverPath) ?? "",
        };
        info.Environment[ProfileVariable] = profileDirectory;
        var process = Process.Start(info) ?? throw new System.ComponentModel.Win32Exception("mozc_server を起動できませんでした");
        // Mozc のログ (標準出力・標準エラー) は読み捨てる (溜まると mozc_server が止まる)
        process.OutputDataReceived += (_, _) => { };
        process.ErrorDataReceived += (_, _) => { };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process;
    }

    // このプロセスが起動した mozc_server を終わらせる
    private void Stop()
    {
        if (_process is not { } process) return;
        _process = null;
        try
        {
            if (!process.HasExited) process.Kill();
        }
        catch (InvalidOperationException)
        {
            // 止めるあいだに終わった
        }
        process.Dispose();
    }
}
