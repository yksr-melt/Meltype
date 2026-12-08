// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Composition;
using Meltype.Config;
using Meltype.Dictionary;
using Meltype.Engine;
using Meltype.Ime;
using Meltype.Input;

namespace Meltype.Tests;

/// <summary>どの OS のアプリも 1 つ作る土台 (<see cref="MeltypeRuntime"/>)。</summary>
public static class RuntimeTests
{
    private static void WithRuntime(Action<MeltypeRuntime, string> body, TimeProvider? time = null)
    {
        var directory = Path.Combine(Path.GetTempPath(), "meltype-runtime-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var runtime = new MeltypeRuntime(directory, time: time);
            body(runtime, directory);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public static void MissingZenzai_ConvertsWithInProcessMozc()
    {
        WithRuntime((runtime, directory) =>
        {
            Assert.True(runtime.Settings.Current.UseZenzai);
            var converter = runtime.CreateConverter(directory, new FakeMozcHelper(FakeMozcHelper.Answer));
            Assert.True(converter.ConvertClauses("きょう", null) is [{ Text: "今日", Zenzai: false }]);
            Assert.Equal("llama-server かモデルが見つかりません", runtime.ZenzaiStatus());
        });
    }

    [Fact]
    public static void Dispose_EndsTheZenzaiServer()
    {
        // Mac・Linux には Windows のジョブオブジェクトが無いので、終了するとき (meltype_shutdown) に解放して llama-server を終わらせる
        if (OperatingSystem.IsWindows() || !File.Exists("/bin/sh")) return;
        var app = Path.Combine(Path.GetTempPath(), "meltype-app-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(app, "zenzai"));
        var server = Path.Combine(app, "zenzai", "llama-server");
        File.WriteAllText(server, "#!/bin/sh\nexec sleep 120\n");
        File.SetUnixFileMode(server, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        File.WriteAllText(Path.Combine(app, "zenzai", "model.gguf"), "");
        try
        {
            WithRuntime((runtime, _) =>
            {
                // 変換すると Zenzai (偽の llama-server) を起動する
                runtime.CreateConverter(app).ConvertClauses("きょう", null);
                string? record = null;
                for (var i = 0; i < 100 && record is null; i++)
                {
                    record = Directory.Exists(ZenzaiConverter.PidDirectory)
                        ? Directory.GetFiles(ZenzaiConverter.PidDirectory, "*.pid").FirstOrDefault(f => File.ReadAllLines(f) is [_, "llama-server", _, var owner, _, _] && owner == Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture))
                        : null;
                    if (record is null) Thread.Sleep(50);
                }
                Assert.True(record is not null, "llama-server を起動して記録した");
                using var process = System.Diagnostics.Process.GetProcessById(int.Parse(File.ReadAllLines(record!)[0], System.Globalization.CultureInfo.InvariantCulture));
                runtime.Dispose();
                Assert.True(process.WaitForExit(5000), "解放したら llama-server を終わらせる");
                Assert.True(!File.Exists(record), "終わらせた llama-server の記録を消す");
            });
        }
        finally { Directory.Delete(app, recursive: true); }
    }

    [Fact]
    public static void Issue2014_MozcLearningOfOlderVersions_IsDiscarded()
    {
        // 前の版が Mozc に覚えさせた区切り (boundary.db・segment.db) は、読みを誤った位置で区切る変換 (しょうひ → ショウ日) を固定する。変換エンジンを作るときに捨てる
        WithRuntime((runtime, directory) =>
        {
            var profile = Path.Combine(directory, "mozc");
            Directory.CreateDirectory(profile);
            File.WriteAllText(Path.Combine(profile, "boundary.db"), "");
            File.WriteAllText(Path.Combine(profile, "segment.db"), "");
            var helper = Path.Combine(profile, "meltype_mozc_helper");
            File.WriteAllText(helper, "installed helper");
            runtime.CreateConverter(directory);
            Assert.True(!File.Exists(Path.Combine(profile, "boundary.db")), "前の版の区切りの学習を捨てる");
            Assert.True(!File.Exists(Path.Combine(profile, "segment.db")), "前の版の候補の学習を捨てる");
            Assert.Equal("installed helper", File.ReadAllText(helper), "アプリの配置先と同じデータフォルダーでも、ヘルパーを残す");
        });
    }

    [Fact]
    public static void Issue2014_UnremovableMozcLearningDoesNotPreventStartup()
    {
        WithRuntime((runtime, directory) =>
        {
            // 学習ファイルの名前にフォルダーがある場合も、消せないユーザーデータとして扱って起動を続ける。
            // File.Delete は Windows・Linux とも UnauthorizedAccessException を投げる。
            var blocked = Path.Combine(directory, "mozc", "boundary.db");
            Directory.CreateDirectory(blocked);
            runtime.CreateConverter(directory);
            Assert.True(Directory.Exists(blocked), "消せなくても変換エンジンを作れる");
        });
    }

    [Fact]
    public static void DirectModeDetection_ReturnsRomajiToJapanese()
    {
        // 英数状態で打ち始めた語がローマ字なら日本語に戻す (設定「英数状態で自動判定」)。Mac・Linux ではまだ判定しない (#1724)
        WithRuntime((runtime, _) =>
        {
            Assert.True(!runtime.Settings.Current.DirectModeAutoDetect, "既定では英数状態を維持する");
            if (!OperatingSystem.IsWindows()) return;
            runtime.Settings.Edit(current =>
            {
                var settings = current.Clone();
                settings.DirectModeAutoDetect = true;
                return settings;
            });
            var parts = runtime.SessionParts(new TypingHarness.FakeConverter(), null, _ => null);
            var session = new TestSession(parts, () => runtime.Settings.Current);
            session.Direct = true;
            foreach (var c in "konnnichiha") session.HandleKey(char.ToUpperInvariant(c), c, false, false, false, false);
            Assert.True(!session.Direct && session.IsComposing, "ローマ字だと分かったら日本語入力に戻る");
            var english = new TestSession(parts, () => runtime.Settings.Current);
            english.Direct = true;
            foreach (var c in "hello ") english.HandleKey(c == ' ' ? 0x20 : char.ToUpperInvariant(c), c, false, false, false, false);
            Assert.True(english.Direct, "英語なら英数のまま");
        });
    }

    [Fact]
    public static void UserDictionary_PlistIsReadForTheNextSession()
    {
        // dictionaries/ に置いた macOS の「ユーザ辞書」の .plist は、次に作る入力欄から使う (#40)。Windows でも同じ
        WithRuntime((runtime, directory) =>
        {
            Assert.True(runtime.UserDictionary.Lookup("ゆきしろ").Count == 0, "置く前は無い");
            var dictionaries = Path.Combine(directory, "dictionaries");
            Directory.CreateDirectory(dictionaries);
            File.WriteAllText(Path.Combine(dictionaries, "mac.plist"), """
                <?xml version="1.0" encoding="UTF-8"?>
                <plist version="1.0"><array><dict><key>phrase</key><string>雪代</string><key>shortcut</key><string>ゆきしろ</string></dict></array></plist>
                """);
            new TestSession(runtime.SessionParts(new TypingHarness.FakeConverter(), null, _ => null), () => runtime.Settings.Current)
                .HandleKey('A', 'a', false, false, false, false);
            Assert.Equal("雪代", runtime.UserDictionary.Lookup("ゆきしろ") is [var word, ..] ? word : "(なし)");
        });
    }

    [Fact]
    public static void UserDictionary_ExternalWriteReachesOpenSessions()
    {
        // Mac は取り込んだ語を Swift で userdict.txt に書く。Meltype キーボードは入力欄が変わっても同じ本体を使うので、入力を始めたときに確かめる
        WithRuntime((runtime, directory) =>
        {
            var now = 0L;
            var session = new TestSession(() => runtime.Settings.Current, services: new CompositionServices { UserDictionary = runtime.UserDictionary },
                detector: runtime.Detector, timeMs: () => now);
            session.HandleKey(Input.VirtualKeys.Escape, null, false, false, false, false);
            runtime.UserDictionary.Add("あおい", "葵");
            var path = Path.Combine(directory, "userdict.txt");
            File.WriteAllText(path, "あおい\t葵\nゆきしろ\t雪代\n");
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
            now = 1000;
            session.HandleKey('A', 'a', false, false, false, false);
            Assert.Equal("雪代", runtime.UserDictionary.Lookup("ゆきしろ") is [var word, ..] ? word : "(なし)", "開いている入力欄で読み直す");
            Assert.Equal("葵", runtime.UserDictionary.Lookup("あおい") is [var registered, ..] ? registered : "(なし)", "自分で登録した語も残る");
        });
    }

    [Fact]
    public static void SettingsLoadedAfterDispose_DoesNotStartTheLogFile()
    {
        // 設定の読み込みと終了 (Dispose) が重なっても、終了したランタイムがログのファイルを作り直さない
        WithRuntime((runtime, directory) =>
        {
            using var editing = new ManualResetEventSlim();
            using var disposed = new ManualResetEventSlim();
            var edit = Task.Run(() => runtime.Settings.Edit(settings =>
            {
                editing.Set();
                disposed.Wait();
                settings.FileLog = true;
                return settings;
            }));
            editing.Wait();
            runtime.Dispose();
            disposed.Set();
            edit.Wait();
            Diagnostics.Log.Info("終了した後のログ");
            runtime.FlushLog();
            Assert.True(!File.Exists(Path.Combine(directory, "meltype.log")), "終了した後はログのファイルを作らない");
        });
    }

    [Fact]
    public static void ExternalWrite_NotifiesWithoutInput()
    {
        // config.json を外で書き換えたら、入力しなくても MeltypeRuntime が自分で確かめて知らせる
        var time = new FakeTimeProvider();
        WithRuntime((runtime, directory) =>
        {
            Settings? notified = null;
            runtime.SettingsChanged += next => notified = next;
            var next = runtime.Settings.Current.Clone();
            next.Punctuation = PunctuationStyle.FullWidthCommaPeriod;
            var path = Path.Combine(directory, "config.json");
            next.Save(path);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
            Assert.True(notified is null, "間隔の間は確かめない");
            time.Advance(SettingsFile.CheckInterval);
            Assert.Equal(PunctuationStyle.FullWidthCommaPeriod, notified?.Punctuation ?? PunctuationStyle.Japanese);
        }, time);
    }

    [Fact]
    public static void UserDictionary_KeepsWordsWhileFileIsUnreadable()
    {
        // 読めない間 (ほかのプロセスが開いている) は前の語のままにし、登録で上書きしない。読めるようになったら読み直す
        WithRuntime((runtime, directory) =>
        {
            runtime.UserDictionary.Add("あおい", "葵");
            var path = Path.Combine(directory, "userdict.txt");
            var changedAt = DateTime.UtcNow.AddMinutes(1);
            using (var locked = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                File.SetLastWriteTimeUtc(path, changedAt);
                runtime.UserDictionary.Refresh();
                Assert.Equal("葵", runtime.UserDictionary.Lookup("あおい") is [var kept, ..] ? kept : "(なし)", "読めなければ前の語のまま");
                Assert.True(runtime.UserDictionary.Add("ゆきしろ", "雪代") is not null, "読めない間は登録しない");
                var refused = false;
                try { runtime.UserDictionary.AddRange([new UserWord("ゆきしろ", "雪代")]); }
                catch (IOException) { refused = true; }
                Assert.True(refused, "取り込みも、理由を返して止める");
            }
            File.WriteAllText(path, "あおい\t葵\nみどり\t翠\n");
            File.SetLastWriteTimeUtc(path, changedAt);
            runtime.UserDictionary.Refresh();
            Assert.Equal("翠", runtime.UserDictionary.Lookup("みどり") is [var word, ..] ? word : "(なし)", "読めるようになったら、更新時刻が同じでも読み直す");
        });
    }

    [Fact]
    public static void SettingsApply_SavesAndNotifies()
    {
        WithRuntime((runtime, directory) =>
        {
            Settings? notified = null;
            runtime.SettingsChanged += next => notified = next;
            runtime.Settings.Edit(current =>
            {
                var next = current.Clone();
                next.Punctuation = PunctuationStyle.FullWidthCommaPeriod;
                return next;
            });
            Assert.Equal(PunctuationStyle.FullWidthCommaPeriod, notified?.Punctuation ?? PunctuationStyle.Japanese, "変えたことを知らせる");
            Assert.Equal(PunctuationStyle.FullWidthCommaPeriod, Settings.Load(Path.Combine(directory, "config.json")).Punctuation, "config.json に保存する");
            Assert.Equal(PunctuationStyle.FullWidthCommaPeriod, runtime.Settings.Current.Punctuation);
        });
    }

    [Fact]
    public static void KeyCountMode_MovesFromKeyCountFile()
    {
        const string on = "{\"Total\":5,\"Enabled\":true,\"DiscordPresence\":true}";
        foreach (var (config, keyCount, expected) in new[]
        {
            (null, "{\"Total\":5}", KeyCountMode.Off),
            (null, "{\"Total\":5,\"Enabled\":false,\"DiscordPresence\":true}", KeyCountMode.Off),
            (null, "{\"Total\":5,\"Enabled\":true,\"DiscordPresence\":false}", KeyCountMode.Count),
            (null, on, KeyCountMode.CountAndDiscord),
            (null, "{\"Enabled\":", KeyCountMode.Off),
            ("{\"SettingsVersion\":12}", on, KeyCountMode.CountAndDiscord),
            ("{\"SettingsVersion\":13}", on, KeyCountMode.CountAndDiscord),
            // 選んだ値を、前の版の値で上書きしない
            ("{\"SettingsVersion\":13,\"KeyCount\":\"Off\"}", on, KeyCountMode.Off),
            ("{\"SettingsVersion\":13,\"KeyCount\":\"Count\"}", on, KeyCountMode.Count),
        })
        {
            var directory = Path.Combine(Path.GetTempPath(), "meltype-runtime-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var (configPath, keyCountPath) = (Path.Combine(directory, "config.json"), Path.Combine(directory, "keycount.json"));
                if (config is not null) File.WriteAllText(configPath, config);
                File.WriteAllText(keyCountPath, keyCount);
                var label = $"{config} {keyCount}";
                Assert.Equal(expected, Settings.Load(configPath).KeyCount, label);
                // 前の版の値が消えても (打鍵数を保存した)、移した設定は残る
                new KeyCounter(keyCountPath).Save();
                if (keyCount == on)
                {
                    Assert.True(!File.ReadAllText(keyCountPath).Contains("Enabled", StringComparison.Ordinal), label);
                    Assert.Equal(5L, new KeyCounter(keyCountPath).Total, label);
                }
                Assert.Equal(expected, Settings.Load(configPath).KeyCount, label);
            }
            finally { Directory.Delete(directory, recursive: true); }
        }
    }

    [Fact]
    public static void KeyCount_CountsKeysTheHostHandles()
    {
        WithRuntime((runtime, directory) =>
        {
            runtime.StartConverter(directory);
            var counter = runtime.StartKeyCount();
            var host = runtime.CreateHost(new FakeEnvironment(runtime), () => runtime.Settings.Current, () => true, countKeys: true);
            long Press(string key, string traits = "")
            {
                host.Handle($"{{\"version\":{ImeHost.Version},\"type\":\"KeyPressed\",\"instance\":\"t\",\"field\":{{\"traits\":[{traits}]}},\"key\":{{{key}}}}}");
                return counter.Total;
            }
            Assert.Equal(0L, Press("\"ch\":97"), "既定では数えない");
            runtime.Settings.Edit(settings => { var next = settings.Clone(); next.KeyCount = KeyCountMode.Count; return next; });
            Assert.Equal(1L, Press("\"ch\":97"));
            Assert.Equal(1L, Press("\"ch\":97,\"repeat\":true"), "押しっぱなし");
            Assert.Equal(1L, Press("\"vk\":164"), "修飾キー");
            Assert.Equal(1L, Press("\"ch\":97", "\"Password\""), "パスワード欄");
            Assert.Equal(2L, Press("\"ch\":98"));
        });
    }

    private sealed class FakeEnvironment(MeltypeRuntime runtime) : IImeEnvironment
    {
        public InputMode? InputMethod => null;
        public SnippetStore Snippets => runtime.Snippets;
        public string? ClipboardText => null;
        public string? OtherTipVersion => null;
    }
}
