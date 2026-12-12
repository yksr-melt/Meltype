// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Text;
using Meltype.Config;

namespace Meltype.Tests;

/// <summary>設定・学習データ・ユーザー辞書のバックアップ (別の PC への移行)。</summary>
public static class BackupTests
{
    [Fact]
    public static void Backup_TimestampUsesGregorianCalendarInEveryLocale()
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        using var directory = new TempDirectory();
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("th-TH");
            var (content, _) = Backup.Create(directory.Path, "test");
            var created = Backup.Read(content).Created;
            var date = DateTime.ParseExact(created, "yyyy-MM-ddTHH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal(DateTime.Now.Year, date.Year, "仏暦ではなく西暦で保存する");
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public static void Backup_RoundTrips_AndStaysInsideDataFolder()
    {
        using var directory = new TempDirectory();
        var source = directory.File("source");
        var target = directory.File("target");
        directory.Write("source/config.json", "{\"Mode\":\"Keyboard\"}");
        directory.Write("source/userdict.txt", "ゆきしろ\t雪代\n");
        directory.Write("source/dictionaries/candidates.txt", "てすと テスト\n");
        directory.Write("source/meltype.log", "ログは入れない");

        var (content, files) = Backup.Create(source, "0.2.0");
        Assert.Equal(3, files, "ログは入れない");
        var backup = Backup.Read(content);
        Assert.Equal("0.2.0", backup.App);
        Assert.True(backup.Files.Any(file => file.Name == "dictionaries/candidates.txt"), "ユーザーの辞書も入る");

        directory.Write("target/userdict.txt", "まえ\t前\n");
        Assert.Equal(3, backup.Restore(target));
        Assert.Equal("ゆきしろ\t雪代\n", File.ReadAllText(Path.Combine(target, "userdict.txt")));
        Assert.True(File.Exists(Path.Combine(target, "userdict.txt.before-restore")), "今までのファイルを残す");

        // データフォルダーの外を指す名前は書かない
        var evil = Encoding.UTF8.GetBytes("{\"format\":\"meltype-backup\",\"version\":1,\"app\":\"x\",\"created\":\"x\",\"files\":{\"../evil.txt\":\"AA==\",\"sub/x.txt\":\"AA==\"}}");
        Assert.Equal(0, Backup.Read(evil).Restore(target), "../ や知らないフォルダーは無視");
        Assert.True(!File.Exists(directory.File("evil.txt")), "データフォルダーの外に書かない");

        // 決まった名前 (バックアップに入れるもの) 以外は戻さない
        foreach (var name in new[] { "evil.exe", "C:evil.txt", "config.json:ads", "dictionaries/a:b.txt", "dictionaries/../x.txt", "dictionaries/sub/x.txt", "dictionaries/con.txt", "dictionaries/x.ps1", "..\\evil.txt", "/etc/x.txt" })
        {
            Assert.True(!Backup.IsRestorableName(name), name);
        }
        Assert.True(Backup.IsRestorableName("config.json") && Backup.IsRestorableName("dictionaries/candidates.txt"), "バックアップに入れるものは戻す");

        Assert.True(IsBroken(Encoding.UTF8.GetBytes("{\"a\":1}")), "Meltype のバックアップでないファイルは読まない");
    }

    [Fact]
    public static void Backup_IncludesPhraseHistory()
    {
        using var directory = new TempDirectory();
        var source = directory.File("source");
        var target = directory.File("target");
        directory.Write("source/phrases.txt", "ゆきしろ\t雪代\t1\t0\n");

        var (content, files) = Backup.Create(source, "0.2.0");
        Assert.Equal(1, files, "予測変換の学習 (phrases.txt) も入る");
        Assert.True(Backup.IsRestorableName("phrases.txt"), "phrases.txt は戻す");

        Directory.CreateDirectory(target);
        Assert.Equal(1, Backup.Read(content).Restore(target));
        Assert.Equal("ゆきしろ\t雪代\t1\t0\n", File.ReadAllText(Path.Combine(target, "phrases.txt")));
    }

    [Fact]
    public static void Restore_KeepsThisPcValues()
    {
        // 起動する llama-server・モデル・GPU と、ログ・記録・ほかのアプリが送ったキーの扱いは、受け取ったバックアップで変えない
        using var directory = new TempDirectory();
        var target = directory.Path;
        var config = directory.File("config.json");
        new Settings { ZenzaiServerPath = "B:\\server.exe", Mode = InputMode.Tsf }.Save(config);
        const string Restored = "{\"Mode\":\"Keyboard\",\"ZenzaiServerPath\":\"A:\\\\server.exe\",\"ZenzaiModelPath\":\"A:\\\\model.gguf\",\"ZenzaiDevice\":\"Vulkan0\"," +
            "\"FileLog\":true,\"LogTypedText\":true,\"AllowInjectedInput\":true}";
        Assert.Equal(1, Contents(Restored).Restore(target));
        var settings = Settings.Load(config);
        Assert.Equal(InputMode.Keyboard, settings.Mode, "ほかの設定は戻す");
        Assert.Equal("B:\\server.exe", settings.ZenzaiServerPath, "llama-server の場所は今のまま");
        Assert.True(settings.ZenzaiModelPath == "" && settings.ZenzaiDevice == "", "モデル・GPU は今のまま");
        Assert.True(!settings.FileLog && !settings.LogTypedText && !settings.AllowInjectedInput, "ログ・記録・ほかのアプリが送ったキーの扱いは今のまま");

        // v8 の移行 (MigrateToV9) は、この PC の場所でなくバックアップの場所で決める: 場所を書いて Zenzai を OFF にしていたなら、場所が空の PC に戻しても OFF のまま
        new Settings().Save(config);
        Assert.Equal(1, Contents("{\"SettingsVersion\":8,\"UseZenzai\":false,\"ZenzaiServerPath\":\"A:\\\\server.exe\"}").Restore(target));
        settings = Settings.Load(config);
        Assert.True(!settings.UseZenzai && settings.ZenzaiServerPath == "", "v8 の OFF は OFF のまま、場所は今のまま");

        // 同じ項目が 2 つある・JSON でない設定は、どのファイルも書かずに失敗にする (どちらの値が使われるかに頼らない)
        foreach (var broken in new[] { "{\"FileLog\":false,\"FileLog\":true}", "not json" })
        {
            var userDict = directory.File("userdict.txt");
            var contents = new BackupContents("x", "x", [("userdict.txt", Encoding.UTF8.GetBytes("x")), ("config.json", Encoding.UTF8.GetBytes(broken))]);
            Assert.True(Throws<InvalidDataException>(() => contents.Restore(target)), broken);
            Assert.True(!File.Exists(userDict) && !Settings.Load(config).FileLog, broken);
        }

        static BackupContents Contents(string config) => new("x", "x", [("config.json", Encoding.UTF8.GetBytes(config))]);
        static bool Throws<T>(Action action) where T : Exception
        {
            try { action(); return false; }
            catch (T) { return true; }
        }
    }

    [Fact]
    public static void Read_BrokenBackup_IsInvalidData()
    {
        // 1 つ目のファイルは読める。壊れたファイルが 1 つでもあれば、読めるファイルも戻さない
        const string Good = "\"config.json\":\"AA==\"";
        foreach (var json in new[]
        {
            "", "[]", "{\"format\":1}", "{\"format\":\"\\ud800\"}",
            Json(files: "[]"), Json(files: "1"), Json(app: "1"), Json(app: "\"\\ud800\""), Json(created: "\"\\ud800\""),
            Json(files: "{" + Good + ",\"\\ud800\":\"\"}"),
            Json(files: "{" + Good + ",\"userdict.txt\":1}"),
            Json(files: "{" + Good + ",\"userdict.txt\":null}"),
            Json(files: "{" + Good + ",\"userdict.txt\":\"!!\"}"),
            Json(files: "{" + Good + ",\"userdict.txt\":\"\\ud800\"}"),
            "{\"format\":\"meltype-backup\",\"app\":\"x\",\"created\":\"x\"}",
        })
        {
            Assert.True(IsBroken(Encoding.UTF8.GetBytes(json)), json);
        }

        // base64 の 1 バイトが UTF-8 でない値に化けている
        var corrupted = Encoding.UTF8.GetBytes(Json(files: "{" + Good + "}"));
        corrupted[corrupted.AsSpan().IndexOf("AA=="u8)] = 0xFF;
        Assert.True(IsBroken(corrupted), "0xFF");

        static string Json(string app = "\"x\"", string created = "\"x\"", string files = "{}") =>
            "{\"format\":\"meltype-backup\",\"version\":1,\"app\":" + app + ",\"created\":" + created + ",\"files\":" + files + "}";
    }

    // 設定画面 (BackupPage) が捕まえる、壊れたバックアップの例外か
    private static bool IsBroken(byte[] content)
    {
        try { Backup.Read(content); return false; } catch (InvalidDataException) { return true; }
    }
}
