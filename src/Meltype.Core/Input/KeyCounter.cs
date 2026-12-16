// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Frozen;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Meltype.Config;

namespace Meltype.Input;

/// <summary>
/// 打鍵数のカウンター (typect / タイプ数カウンターのように、合計・日ごと・キーごとに数える)。
/// キーを処理するスレッドから Count を呼び、ファイル (keycount.json) には Save でまとめて書く。
/// keycount.json は、入力している Meltype (Mac・Linux はアプリごとにプロセスが分かれることがある) と設定アプリ (取り込み・リセット) が書く。
/// どのプロセスも、ロックファイル (keycount.json.lock) を取ってから読み直し・変更・書き込みをし、保存ではまだ保存していない分だけを足す
/// (ほかのプロセスが書いた分を上書きしない)。
/// 打った文字は残さない (どのキーを何回押したかだけ)。数えるかどうかは設定 (<see cref="KeyCountMode"/>) で決め、ここでは見ない。
/// </summary>
public sealed partial class KeyCounter
{
    internal const string FileName = "keycount.json";

    public sealed class Data
    {
        public long Total { get; set; }
        /// <summary>日 (yyyy-MM-dd) ごとの打鍵数。</summary>
        public Dictionary<string, long> Days { get; set; } = [];
        /// <summary>時刻 (0〜23 時) ごとの打鍵数。</summary>
        public long[] Hours { get; set; } = new long[24];
        /// <summary>キーの名前 (A・Space・Enter など) ごとの打鍵数。</summary>
        public Dictionary<string, long> Keys { get; set; } = [];
        /// <summary>取り込んだテキストの SHA-256 (取り込んだ順)。同じものを 2 回取り込んで 2 倍にしないため。</summary>
        public List<string> ImportedHashes { get; set; } = [];
        /// <summary>前の版が書いた、数えるかどうか・Discord に出すか。設定に移す (<see cref="LegacyMode"/>) ので、読んでも保存しない。</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? Enabled { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? DiscordPresence { get; set; }
    }

    // path が null (テスト) のときは、ファイルの代わりに _memory に書く
    private readonly string? _path;
    private Data _memory = new();
    private readonly Lock _lock = new();
    private readonly HashSet<int> _held = [];
    // 最後に読んだファイルの中身に、まだ保存していない分 (_pending) を足したもの。画面と Discord に出す
    private Data _data = new();
    private Data _pending = new();

    public KeyCounter(string? path)
    {
        _path = path;
        Refresh();
    }

    /// <summary>データフォルダーの keycount.json。</summary>
    public static KeyCounter Open(string dataDirectory) => new(Path.Combine(dataDirectory, FileName));

    /// <summary>keycount.json を読み直す (ほかのプロセスが保存した分を出す)。読めなければ前の数のまま。</summary>
    public void Refresh()
    {
        if (Read() is { } file) Show(file.Data);
    }

    private void Show(Data file)
    {
        lock (_lock) _data = Sum(file, _pending);
    }

    /// <summary>ファイルの中身。無ければ空、壊れていれば空 (DataFile.Load が .broken に残す)、読めなければ null。Legacy は前の版の設定が書いてあったこと。</summary>
    private (Data Data, bool Legacy)? Read()
    {
        if (_path is null) return (_memory, false);
        var read = (Data: new Data(), Legacy: false);
        var readable = DataFile.Load(_path, "打鍵数", json =>
        {
            var data = JsonSerializer.Deserialize(json, KeyCountJsonContext.Default.Data) ?? new Data();
            data.Days ??= [];
            data.Keys ??= [];
            data.ImportedHashes ??= [];
            if (data.Hours is not { Length: 24 }) data.Hours = new long[24];
            // 設定は先に移してある (Settings.LoadOrThrow)。書き直して消す
            var legacy = LegacyMode(data) is not null;
            (data.Enabled, data.DiscordPresence) = (null, null);
            read = (data, legacy);
        });
        return readable != DataFileRead.Unreadable ? read : null;
    }

    private static Data Sum(Data file, Data pending)
    {
        var sum = new Data { Total = file.Total, Days = new(file.Days), Hours = (long[])file.Hours.Clone(), Keys = new(file.Keys), ImportedHashes = [.. file.ImportedHashes] };
        AddTo(sum, pending);
        return sum;
    }

    private static void AddTo(Data target, Data counts)
    {
        target.Total += counts.Total;
        foreach (var (d, v) in counts.Days) target.Days[d] = target.Days.GetValueOrDefault(d) + v;
        foreach (var (k, v) in counts.Keys) target.Keys[k] = target.Keys.GetValueOrDefault(k) + v;
        for (var h = 0; h < 24; h++) target.Hours[h] += counts.Hours[h];
    }

    /// <summary>
    /// ほかのプロセスと重ならないように、ファイルを読み直して change に渡し、返した中身を書く (null なら書かない)。
    /// ファイルを読めない・書けない・ロックを取れないときは IOException などを投げる (0 から数えた打鍵数で上書きしない)。
    /// </summary>
    private void Update(Func<Data, bool, Data?> change)
    {
        using var fileLock = LockFile();
        var (file, legacy) = Read() ?? throw new IOException("keycount.json を読めませんでした");
        var written = change(file, legacy);
        if (written is null)
        {
            Show(file);
            return;
        }
        if (_path is null) _memory = written;
        else
        {
            var json = JsonSerializer.Serialize(written, KeyCountJsonContext.Default.Data);
            DataFile.Write(_path, temp => File.WriteAllText(temp, json));
        }
        Show(written);
    }

    private FileStream? LockFile()
    {
        if (_path is null) return null;
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        // ほかのプロセスの読み書き (数ミリ秒) が終わるまで、1 秒まで待つ。.NET は Mac・Linux でも FileShare.None をロック (flock) にする
        for (var attempt = 0; ; attempt++)
        {
            try { return new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (attempt < 50) { Thread.Sleep(20); }
        }
    }

    public static string DayKey(DateTime day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>前の版が keycount.json に書いた設定。無い・読めないなら null (読めないことは、打鍵数を読むときにログに書く)。</summary>
    internal static KeyCountMode? LegacyMode(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(path), KeyCountJsonContext.Default.Data) is { } data ? LegacyMode(data) : null;
        }
        // 利用者が書き換えられる中身なので、型で絞らない (DataFile)。ここで投げると、config.json ごと読めなくなる
        catch (Exception)
        {
            return null;
        }
    }

    private static KeyCountMode? LegacyMode(Data data) => (data.Enabled, data.DiscordPresence) switch
    {
        (null, null) => null,
        (true, true) => KeyCountMode.CountAndDiscord,
        (true, _) => KeyCountMode.Count,
        _ => KeyCountMode.Off,
    };

    /// <summary>
    /// フックで見た 1 打鍵を数える。押しっぱなしの繰り返しは数えない (離すまで 1 回)。
    /// allowed が false (数えない設定・一時停止中・アプリ別に OFF・パスワード欄など) のときは数えないが、離したことは覚えておく。
    /// 押したキーと離したキーは物理キー (PhysicalId) で対にする (押下と解放で仮想キーコードが変わっても、押したままにしない)。
    /// </summary>
    public void Count(KeyEvent e, DateTime now, bool allowed)
    {
        lock (_lock)
        {
            if (e.IsUp)
            {
                _held.Remove(e.PhysicalId);
                return;
            }
            if (!_held.Add(e.PhysicalId) || !allowed) return;
            Add(KeyName(e.Vk), now);
        }
    }

    /// <summary>
    /// フロントが送った 1 打鍵を数える (フックの無い OS)。vk は仮想キーコード、ch は入力される文字で、無ければ 0
    /// (どちらも無いのは、1 回のキーで文字が複数入るとき。キーごとには数えない)。
    /// 文字を入力するキーは仮想キーコードが無く、Shift を押して入る記号は Windows と違ってその記号の名前で数える。
    /// </summary>
    public void Count(int vk, int ch, DateTime now)
    {
        var key = vk != 0 ? KeyName(vk) : Rune.TryCreate(ch, out var rune) && ch != 0 ? Rune.ToUpperInvariant(rune).ToString() : null;
        lock (_lock) Add(key, now);
    }

    private void Add(string? key, DateTime now)
    {
        Add(_data, key, now);
        Add(_pending, key, now);
    }

    private static void Add(Data data, string? key, DateTime now)
    {
        data.Total++;
        var day = DayKey(now);
        data.Days[day] = data.Days.GetValueOrDefault(day) + 1;
        if (key is not null) data.Keys[key] = data.Keys.GetValueOrDefault(key) + 1;
        data.Hours[now.Hour]++;
    }

    public long Total { get { lock (_lock) return _data.Total; } }

    public long OnDay(DateTime day) { lock (_lock) return _data.Days.GetValueOrDefault(DayKey(day)); }

    /// <summary>多い順のキー。</summary>
    public List<KeyValuePair<string, long>> TopKeys()
    {
        lock (_lock) return [.. _data.Keys.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal)];
    }

    /// <summary>日の新しい順。</summary>
    public List<KeyValuePair<string, long>> RecentDays()
    {
        lock (_lock) return [.. _data.Days.OrderByDescending(p => p.Key, StringComparer.Ordinal)];
    }

    public sealed record Analysis(
        int ActiveDays, long DailyAverage, string? BestDay, long BestDayCount, int Streak,
        long Last7Days, long Previous7Days, int PeakHour, long[] Hours,
        double LeftHandShare, double CorrectionShare, double SpaceShare, double ModifierShare);

    // 英字・数字をタッチタイピングで打つ手 (左手)
    private static readonly FrozenSet<string> LeftHandKeys = [.. "QWERTASDFGZXCVB12345".Select(c => c.ToString())];
    private static readonly FrozenSet<string> RightHandKeys = [.. "YUIOPHJKLNM67890".Select(c => c.ToString()), "-", "^", "\\", "@", "[", ";", ":", "]", ",", ".", "/"];

    /// <summary>打鍵の傾向 (1 日の平均・いちばん打った日・続けて打った日数・先週との比較・よく打つ時間帯・左右の手・打ち直しの割合)。</summary>
    public Analysis Analyze(DateTime today)
    {
        lock (_lock)
        {
            var active = _data.Days.Where(p => p.Value > 0).ToList();
            var best = active.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal).FirstOrDefault();
            var streak = 0;
            // 今日まだ打っていなければ昨日から数える
            var day = _data.Days.GetValueOrDefault(DayKey(today)) > 0 ? today : today.AddDays(-1);
            while (_data.Days.GetValueOrDefault(DayKey(day)) > 0) { streak++; day = day.AddDays(-1); }
            long Range(int from, int to) => Enumerable.Range(from, to - from).Sum(i => _data.Days.GetValueOrDefault(DayKey(today.AddDays(-i))));
            var keyTotal = (double)Math.Max(1, _data.Keys.Values.Sum());
            double Share(params string[] keys) => keys.Sum(k => _data.Keys.GetValueOrDefault(k)) / keyTotal;
            var left = _data.Keys.Where(p => LeftHandKeys.Contains(p.Key)).Sum(p => p.Value);
            var right = _data.Keys.Where(p => RightHandKeys.Contains(p.Key)).Sum(p => p.Value);
            var hours = (long[])_data.Hours.Clone();
            var peak = hours.Max() > 0 ? Array.IndexOf(hours, hours.Max()) : -1;
            return new Analysis(
                active.Count,
                active.Count == 0 ? 0 : active.Sum(p => p.Value) / active.Count,
                best.Key, best.Value, streak,
                Range(0, 7), Range(7, 14), peak, hours,
                left + right == 0 ? 0 : (double)left / (left + right),
                Share("BackSpace", "Delete"), Share("Space"), Share("Shift", "Ctrl", "Alt", "Win"));
        }
    }

    /// <summary>数えた分をすべて 0 に戻して保存する。保存できなければ IOException などを投げる (<see cref="DataFile.IsFileError"/>)。</summary>
    public void Reset() =>
        Update((_, _) =>
        {
            lock (_lock) _pending = new Data();
            return new Data();
        });

    /// <summary>まだ保存していない打鍵数を、ファイルの中身に足して書く。読めない・書けないときは、次の保存でまた足す。</summary>
    public void Save()
    {
        Data pending;
        lock (_lock) (pending, _pending) = (_pending, new Data());
        try
        {
            Update((file, legacy) =>
            {
                if (pending.Total == 0 && !legacy) return null;
                AddTo(file, pending);
                return file;
            });
        }
        catch (Exception ex) when (DataFile.IsFileError(ex))
        {
            lock (_lock) AddTo(_pending, pending);
            Diagnostics.Log.Warn($"打鍵数を保存できませんでした: {ex.Message}");
        }
    }

    /// <summary>取り込みの結果。Duplicate は、前に取り込んだものと同じテキストだったため何も足さなかったこと。</summary>
    public readonly record struct ImportResult(long Total, int Keys, int Days, bool Duplicate = false);

    /// <summary>
    /// typect (タイプ数カウンター) などで数えた打鍵数を足す。typect の一覧をコピーしたものや CSV / TSV を読む。
    ///   「A,123」「A	123」「A: 123」… キーごと
    ///   「2026/10/19,4567」 … 日ごと
    ///   「合計 12345」「Total=12345」「12345」 … 合計 (キーごと・日ごとの和より大きければこちらを合計にする)
    /// 数の桁区切り (12,345) も読む。読めなかった行は飛ばす。
    /// </summary>
    public ImportResult Import(string text)
    {
        var keys = new Dictionary<string, long>(StringComparer.Ordinal);
        var days = new Dictionary<string, long>(StringComparer.Ordinal);
        long? total = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Replace("\"", "").Trim().Trim('\uFEFF');
            if (line.Length == 0) continue;
            var m = ImportLine().Match(line);
            if (!m.Success) continue;
            var label = m.Groups[1].Value.Trim();
            if (!long.TryParse(m.Groups[2].Value.Replace(",", "").Replace("_", ""), NumberStyles.None, CultureInfo.InvariantCulture, out var count)) continue;
            if (label.Length == 0 || IsTotalLabel(label))
            {
                total = Math.Max(total ?? 0, count);
                continue;
            }
            if (TryParseDay(label, out var day))
            {
                days[day] = days.GetValueOrDefault(day) + count;
                continue;
            }
            var key = NormalizeKeyName(label);
            if (key is null) continue;
            keys[key] = keys.GetValueOrDefault(key) + count;
        }
        var sum = Math.Max(keys.Values.Sum(), days.Values.Sum());
        return Add(Encoding.UTF8.GetBytes(text), Math.Max(total ?? 0, sum), keys, days, null);
    }

    /// <summary>
    /// ファイルの中身を取り込む。typect の保存ファイル (バイナリ) ならそれを読み、そうでなければテキストとして <see cref="Import(string)"/> で読む
    /// (UTF-8 で読めなければ Shift_JIS。古い Windows のソフトの書き出し)。
    /// </summary>
    public ImportResult ImportFile(byte[] bytes)
    {
        if (TryReadTypect(bytes, out var total, out var hours, out var keys)) return Add(bytes, total, keys, [], hours);
        string text;
        try { text = new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            text = Encoding.GetEncoding(932).GetString(bytes);
        }
        return Import(text);
    }

    // typect の保存ファイルは 4 バイトの整数 (リトルエンディアン) の並び:
    //   [0] 不明, [1..3] 年・月・日, [4] 合計, [5..28] 0〜23 時ごと, [29..284] 仮想キーコードごと, そのあとに曜日ごとなどの表。
    // 書式の説明は無く、実際のファイルから読み取った。時刻ごとの和が合計と一致することで typect のファイルと見なす
    // (テキストをこの形と取り違えないため)。キーごとの表は、和が合計と一致するときだけ読む (キーごとに数えない版は表がほぼ 0)。
    // 日ごとの打鍵数は入っていないので読まない。
    private static bool TryReadTypect(byte[] bytes, out long total, out long[] hours, out Dictionary<string, long> keys)
    {
        total = 0;
        hours = new long[24];
        keys = new Dictionary<string, long>(StringComparer.Ordinal);
        if (bytes.Length % 4 != 0 || bytes.Length < 29 * 4) return false;
        long Word(int i) => System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i * 4));
        if (Word(1) is < 2000 or > 2100 || Word(2) is < 1 or > 12 || Word(3) is < 1 or > 31) return false;
        total = Word(4);
        for (var h = 0; h < 24; h++) hours[h] = Word(5 + h);
        if (total == 0 || hours.Sum() != total) return false;
        if (bytes.Length < 285 * 4 || Enumerable.Range(0, 256).Sum(vk => Word(29 + vk)) != total) return true;
        // 0 は仮想キーコードではない (typect がキーを判別できなかった分)。合計には入れたまま、キーごとには数えない
        for (var vk = 1; vk < 256; vk++)
        {
            var count = Word(29 + vk);
            if (count == 0) continue;
            var key = KeyName(vk);
            keys[key] = keys.GetValueOrDefault(key) + count;
        }
        return true;
    }

    /// <summary>
    /// 取り込んだ分を足して保存する。source は二重に取り込まないためのハッシュの元。
    /// 保存できなければ IOException などを投げる (<see cref="DataFile.IsFileError"/>)。
    /// </summary>
    private ImportResult Add(byte[] source, long added, Dictionary<string, long> keys, Dictionary<string, long> days, long[]? hours)
    {
        var hash = Convert.ToHexString(SHA256.HashData(source));
        if (added == 0) return new ImportResult(0, keys.Count, days.Count);
        var duplicate = false;
        Update((file, _) =>
        {
            duplicate = file.ImportedHashes.Contains(hash);
            if (duplicate) return null;
            AddTo(file, new Data { Total = added, Keys = keys, Days = days, Hours = hours ?? new long[24] });
            file.ImportedHashes.Add(hash);
            return file;
        });
        return duplicate ? new ImportResult(0, 0, 0, Duplicate: true) : new ImportResult(added, keys.Count, days.Count);
    }

    // 名前 (無くてもよい) と、行の最後の数。区切りは , タブ : = 空白
    [GeneratedRegex(@"^(?:(.*?\S)[\s,;:=]+)?([0-9][0-9,_]*)\s*(?:回|打|keys?)?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex ImportLine();

    private static bool IsTotalLabel(string label) =>
        label.Replace(" ", "").ToLowerInvariant() is "合計" or "総計" or "総数" or "total" or "合計打鍵数" or "総打鍵数" or "タイプ数" or "総タイプ数" or "全キー" or "sum" or "all";

    private static bool TryParseDay(string label, out string day)
    {
        foreach (var format in (string[])["yyyy/M/d", "yyyy-M-d", "yyyy.M.d", "yyyy年M月d日"])
        {
            if (DateTime.TryParseExact(label, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                day = DayKey(date);
                return true;
            }
        }
        day = "";
        return false;
    }

    /// <summary>ほかのソフトのキーの名前を、Meltype の名前にそろえる (知らない名前はそのまま残す)。</summary>
    internal static string? NormalizeKeyName(string label)
    {
        var name = label.Trim();
        if (name.Length == 0 || name.Length > 32) return null;
        var lower = name.ToLowerInvariant().Replace(" ", "").Replace("_", "");
        if (lower.StartsWith("vk", StringComparison.Ordinal) && lower.Length > 2 &&
            int.TryParse(lower.AsSpan(2).TrimStart("0x"), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var vk))
            return KeyName(vk);
        if (name.Length == 1) return char.ToUpperInvariant(name[0]).ToString();
        return Aliases.TryGetValue(lower, out var alias) ? alias : name;
    }

    private static readonly FrozenDictionary<string, string> Aliases = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["space"] = "Space",
        ["スペース"] = "Space",
        ["spacebar"] = "Space",
        ["enter"] = "Enter",
        ["return"] = "Enter",
        ["エンター"] = "Enter",
        ["backspace"] = "BackSpace",
        ["back"] = "BackSpace",
        ["bs"] = "BackSpace",
        ["バックスペース"] = "BackSpace",
        ["delete"] = "Delete",
        ["del"] = "Delete",
        ["tab"] = "Tab",
        ["escape"] = "Esc",
        ["esc"] = "Esc",
        ["shift"] = "Shift",
        ["lshift"] = "Shift",
        ["rshift"] = "Shift",
        ["leftshift"] = "Shift",
        ["rightshift"] = "Shift",
        ["ctrl"] = "Ctrl",
        ["control"] = "Ctrl",
        ["lctrl"] = "Ctrl",
        ["rctrl"] = "Ctrl",
        ["lcontrol"] = "Ctrl",
        ["rcontrol"] = "Ctrl",
        ["alt"] = "Alt",
        ["menu"] = "Alt",
        ["lalt"] = "Alt",
        ["ralt"] = "Alt",
        ["lmenu"] = "Alt",
        ["rmenu"] = "Alt",
        ["win"] = "Win",
        ["lwin"] = "Win",
        ["rwin"] = "Win",
        ["windows"] = "Win",
        ["半角/全角"] = "半角/全角",
        ["半角全角"] = "半角/全角",
        ["変換"] = "変換",
        ["無変換"] = "無変換",
        ["capslock"] = "CapsLock",
        ["caps"] = "CapsLock",
        ["英数"] = "CapsLock",
        ["left"] = "←",
        ["right"] = "→",
        ["up"] = "↑",
        ["down"] = "↓",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>仮想キーコードの名前。左右のある修飾キーは 1 つにまとめる。設定アプリの打鍵数のキーボードの図も、この名前で数を引く。</summary>
    public static string KeyName(int vk) => vk switch
    {
        >= 0x41 and <= 0x5A or >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        >= 0x60 and <= 0x69 => $"Num{vk - 0x60}",
        >= 0x70 and <= 0x87 => $"F{vk - 0x6F}",
        VirtualKeys.Space => "Space",
        VirtualKeys.Return => "Enter",
        VirtualKeys.Back => "BackSpace",
        VirtualKeys.Tab => "Tab",
        VirtualKeys.Escape => "Esc",
        0x2E => "Delete",
        0x2D => "Insert",
        0x24 => "Home",
        0x23 => "End",
        0x21 => "PageUp",
        0x22 => "PageDown",
        VirtualKeys.Left => "←",
        VirtualKeys.Up => "↑",
        VirtualKeys.Right => "→",
        VirtualKeys.Down => "↓",
        0x14 => "CapsLock",
        VirtualKeys.Shift or VirtualKeys.LShift or VirtualKeys.RShift => "Shift",
        VirtualKeys.Control or VirtualKeys.LControl or VirtualKeys.RControl => "Ctrl",
        VirtualKeys.Menu or VirtualKeys.LMenu or VirtualKeys.RMenu => "Alt",
        VirtualKeys.LWin or VirtualKeys.RWin => "Win",
        VirtualKeys.OemAuto or VirtualKeys.OemEnlw or VirtualKeys.Kanji => "半角/全角",
        VirtualKeys.Convert => "変換",
        VirtualKeys.NonConvert => "無変換",
        VirtualKeys.Kana or VirtualKeys.OemCopy => "カタカナ/ひらがな",
        VirtualKeys.OemMinus => "-",
        VirtualKeys.OemComma => ",",
        VirtualKeys.OemPeriod => ".",
        VirtualKeys.Oem2 => "/",
        VirtualKeys.Oem4 => "[",
        VirtualKeys.Oem6 => "]",
        0xBA => ":",
        0xBB => ";",
        0xC0 => "@",
        0xDC or 0xE2 => "\\",
        0xDE => "^",
        0x6A => "Num*",
        0x6B => "Num+",
        0x6D => "Num-",
        0x6E => "Num.",
        0x6F => "Num/",
        _ => $"VK{vk:X2}",
    };
}
