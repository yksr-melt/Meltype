// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text;

namespace Meltype.Setup;

/// <summary>
/// インストールする Meltype の版と、展開したファイルの合計の大きさ (進み具合に使う)・Meltype IME を同梱しているか。
/// Parts は、インストール先の直下のフォルダーごとの大きさ (ウィザードの「入るもの」に出す)。直下のファイルは <see cref="Payload.RootPart"/> にまとめる。
/// </summary>
public sealed record PayloadInfo(string Version, long Size, bool HasIme, IReadOnlyList<(string Name, long Size)> Parts);

/// <summary>
/// setup.exe の中身。setup.exe は、エンジン (MeltypeSetup.exe) の後ろに、インストールするファイルを tar にして Brotli で圧縮したものと、
/// 末尾の 16 バイト (印と、中身の始まりの位置) を付けたもの。Authenticode の署名は、その後ろの証明書のテーブルに入る (署名しても中身の位置は変わらない)。
/// 中身の順は、情報 (<see cref="PayloadInfo"/>) → ウィザードの画面に要るファイル (<see cref="WizardFiles"/>) → 残りのファイル。
/// 圧縮したまま先頭から順にしか読めないので、ウィザードを出すときは先頭のファイルだけを展開する。1 つの <see cref="Payload"/> は 1 回だけ読める。
/// </summary>
public sealed class Payload : IDisposable
{
    /// <summary>
    /// ウィザードの画面 (設定アプリの --setup) を動かすのに要るファイル。設定アプリと、その描画に使う DLL (SkiaSharp・HarfBuzzSharp・ANGLE)。
    /// ウィザードの「ライセンス」で開く LICENSE.txt も入れる。Avalonia の版を上げて DLL が変わったら、ここも変える (無ければ作るときに止まる)。
    /// </summary>
    public static readonly string[] WizardFiles = ["MeltypeSettings.exe", "libSkiaSharp.dll", "libHarfBuzzSharp.dll", "av_libglesv2.dll", "LICENSE.txt"];

    /// <summary>エンジン自身をインストール先に置く名前。「設定 → アプリ」のアンインストールは、これを /UNINSTALL で実行する。</summary>
    public const string Uninstaller = "uninstall.exe";

    /// <summary>インストール先の直下にあるファイル (Meltype.exe・設定アプリなど) の <see cref="PayloadInfo.Parts"/> の名前。</summary>
    public const string RootPart = ".";

    private const string InfoEntry = ".meltype-setup";
    private static ReadOnlySpan<byte> Magic => "MLTSETUP"u8;
    private const int TrailerSize = 16;

    private readonly Stream _file;
    private readonly TarReader _reader;

    public PayloadInfo Info { get; }

    private Payload(Stream file, long start)
    {
        _file = file;
        file.Position = start;
        _reader = new TarReader(new BrotliStream(file, CompressionMode.Decompress));
        var entry = _reader.GetNextEntry() ?? throw new InvalidDataException("インストーラーの中身が空です。");
        if (entry.Name != InfoEntry || entry.DataStream is null) throw new InvalidDataException("インストーラーの中身の情報がありません。");
        // 1 行に 1 つ「名前=値」。part は何行もある (part=フォルダー<TAB>大きさ)
        var lines = new StreamReader(entry.DataStream, Encoding.UTF8).ReadToEnd()
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('=', 2))
            .ToList();
        string Value(string name) => lines.First(pair => pair[0] == name)[1];
        var parts = lines.Where(pair => pair[0] == "part").Select(pair => pair[1].Split('\t')).Select(part => (part[0], ParseLong(part[1]))).ToList();
        Info = new PayloadInfo(Value("version"), ParseLong(Value("size")), Value("ime") == "true", parts);
    }

    private static long ParseLong(string text) => long.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>setup.exe の中身を開く。中身の無い exe (インストール先の uninstall.exe・途中までしかダウンロードできなかったもの) なら null。</summary>
    public static Payload? Open(string setup)
    {
        var file = File.OpenRead(setup);
        try
        {
            var end = OverlayEnd(file);
            Span<byte> trailer = stackalloc byte[TrailerSize];
            if (end < TrailerSize) return Close(file);
            file.Position = end - TrailerSize;
            file.ReadExactly(trailer);
            if (!trailer[..Magic.Length].SequenceEqual(Magic)) return Close(file);
            var start = BinaryPrimitives.ReadInt64LittleEndian(trailer[Magic.Length..]);
            if (start <= 0 || start >= end - TrailerSize) throw new InvalidDataException("インストーラーの中身の位置が壊れています。");
            return new Payload(file, start);
        }
        catch
        {
            file.Dispose();
            throw;
        }

        static Payload? Close(FileStream file)
        {
            file.Dispose();
            return null;
        }
    }

    /// <summary>ウィザードの画面に要るファイル (<see cref="WizardFiles"/>) を directory に展開する。ほかのファイルは読まない。</summary>
    public void ExtractWizardFiles(string directory)
    {
        foreach (var name in WizardFiles)
        {
            var entry = _reader.GetNextEntry();
            if (entry?.Name != name) throw new InvalidDataException($"インストーラーの中身の順が違います ({name} がありません)。");
            entry.ExtractToFile(Path.Combine(directory, name), overwrite: true);
        }
    }

    /// <summary>すべてのファイルを directory に展開する。progress には、展開したファイルの名前と、それまでに展開した大きさを渡す。</summary>
    public void ExtractAll(string directory, Action<string, long> progress)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)) + Path.DirectorySeparatorChar;
        long done = 0;
        while (_reader.GetNextEntry() is { } entry)
        {
            // 作るのはこのクラスだけだが、壊れた中身でインストール先の外に書かないように確かめる
            var path = Path.GetFullPath(Path.Combine(root, entry.Name));
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException($"インストール先の外を指すファイル: {entry.Name}");
            if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile)) throw new InvalidDataException($"ファイル以外のもの: {entry.Name}");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            entry.ExtractToFile(path, overwrite: true);
            done += entry.Length;
            progress(entry.Name, done);
        }
    }

    public void Dispose()
    {
        _reader.Dispose();
        _file.Dispose();
    }

    /// <summary>
    /// setup.exe を作る: engine の後ろに、inputs (フォルダーは中身を、ファイルはそのものを、インストール先の直下に置く) と engine 自身 (<see cref="Uninstaller"/>) を付ける。
    /// </summary>
    public static void Pack(string engine, string output, IEnumerable<string> inputs)
    {
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var input in inputs.Select(Path.GetFullPath))
        {
            if (Directory.Exists(input))
            {
                foreach (var file in Directory.EnumerateFiles(input, "*", SearchOption.AllDirectories))
                    files.Add(Path.GetRelativePath(input, file).Replace('\\', '/'), file);
            }
            else if (File.Exists(input))
            {
                files.Add(Path.GetFileName(input), input);
            }
            else
            {
                throw new FileNotFoundException($"インストーラーに入れるものがありません: {input}");
            }
        }
        files.Add(Uninstaller, engine);
        var missing = WizardFiles.Where(name => !files.ContainsKey(name)).ToList();
        if (missing.Count > 0) throw new FileNotFoundException($"ウィザードの画面に要るファイルがありません: {string.Join(", ", missing)}");
        var meltype = files.GetValueOrDefault("Meltype.exe") ?? throw new FileNotFoundException("Meltype.exe がありません。");
        var version = FileVersionInfo.GetVersionInfo(meltype).ProductVersion ?? throw new InvalidDataException("Meltype.exe に版がありません。");
        // setup-ime.ps1 は、tip フォルダー (Meltype IME の DLL) と一緒に Build-Package.ps1 が置く
        var hasIme = files.ContainsKey("setup-ime.ps1") && files.Keys.Any(name => name.StartsWith("tip/", StringComparison.Ordinal));
        var size = files.Values.Sum(file => new FileInfo(file).Length);

        var tar = output + ".tar";
        try
        {
            using (var tarFile = File.Create(tar))
            using (var writer = new TarWriter(tarFile, TarEntryFormat.Pax))
            {
                var parts = files.GroupBy(file => file.Key.Contains('/', StringComparison.Ordinal) ? file.Key[..file.Key.IndexOf('/', StringComparison.Ordinal)] : RootPart)
                    .Select(part => $"part={part.Key}\t{part.Sum(file => new FileInfo(file.Value).Length)}\n");
                var info = $"version={version}\nsize={size}\nime={(hasIme ? "true" : "false")}\n{string.Concat(parts)}";
                writer.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, InfoEntry) { DataStream = new MemoryStream(Encoding.UTF8.GetBytes(info)) });
                foreach (var name in WizardFiles.Concat(files.Keys.Except(WizardFiles))) writer.WriteEntry(files[name], name);
            }
            using var setup = File.Create(output);
            setup.Write(Unsigned(File.ReadAllBytes(engine)));
            var start = setup.Position;
            using (var source = File.OpenRead(tar)) Compress(source, setup);
            // 署名の証明書のテーブルは 8 バイトの境目から始まる。末尾を境目にそろえておけば、署名しても末尾の 16 バイトの位置がずれない
            setup.Write(new byte[(8 - (setup.Position + TrailerSize) % 8) % 8]);
            Span<byte> trailer = stackalloc byte[TrailerSize];
            Magic.CopyTo(trailer);
            BinaryPrimitives.WriteInt64LittleEndian(trailer[Magic.Length..], start);
            setup.Write(trailer);
        }
        finally
        {
            File.Delete(tar);
        }
    }

    // 圧縮の度合いは、大きさと作る時間の兼ね合い。1.8.0 の app (PDB を除いて 358 MB) は、9 なら 175 MB。最大の 11 は 163 MB だが、作るのに 2 倍以上かかる。
    // BrotliStream は窓の大きさを選べない。既定 (4 MB) より大きい窓 (16 MB) のほうが、.NET のランタイムなど似たファイルの多い中身をよく縮める
    private static void Compress(Stream source, Stream destination)
    {
        using var encoder = new BrotliEncoder(quality: 9, window: 24);
        var input = new byte[1 << 20];
        var output = new byte[1 << 21];
        int read;
        while ((read = source.Read(input)) > 0)
        {
            var span = input.AsSpan(0, read);
            while (!span.IsEmpty)
            {
                encoder.Compress(span, output, out var consumed, out var written, isFinalBlock: false);
                destination.Write(output, 0, written);
                span = span[consumed..];
            }
        }
        OperationStatus status;
        do
        {
            status = encoder.Compress(ReadOnlySpan<byte>.Empty, output, out _, out var written, isFinalBlock: true);
            destination.Write(output, 0, written);
        }
        while (status == OperationStatus.DestinationTooSmall);
    }

    /// <summary>
    /// 中身の終わり (末尾の 16 バイトの終わり) の位置。署名した exe では、証明書のテーブルの始まり。
    /// PE のオプションヘッダーのデータディレクトリの 5 つ目 (IMAGE_DIRECTORY_ENTRY_SECURITY) が、証明書のテーブルのファイルの中の位置を持つ。
    /// </summary>
    private static long OverlayEnd(FileStream file)
    {
        var header = new byte[4096];
        file.Position = 0;
        var length = file.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        return CertificateTable(header.AsSpan(0, length)) is (_, var offset) ? offset : file.Length;
    }

    /// <summary>
    /// 署名したエンジンから、証明書のテーブルを除いたもの。setup.exe の PE ヘッダーはエンジンのものなので、残すと <see cref="OverlayEnd"/> が
    /// 中身より前のエンジンの証明書のテーブルを中身の終わりと読む。setup.exe の署名は、作った後に setup.exe 全体に付ける (Build-Package.ps1 の SignSetup)。
    /// </summary>
    private static byte[] Unsigned(byte[] engine)
    {
        if (CertificateTable(engine) is not (var directory, var offset)) return engine;
        var unsigned = engine[..(int)offset];
        unsigned.AsSpan(directory, 8).Clear();
        return unsigned;
    }

    /// <summary>証明書のテーブルを指すデータディレクトリの位置と、テーブルのファイルの中の位置。署名していない exe・PE でないものは null。</summary>
    private static (int Directory, long Offset)? CertificateTable(ReadOnlySpan<byte> header)
    {
        if (header.Length < 0x40) return null;
        var pe = BinaryPrimitives.ReadInt32LittleEndian(header[0x3C..]);
        // "PE\0\0" (4 バイト) と COFF ヘッダー (20 バイト) の後ろがオプションヘッダー。データディレクトリは PE32+ なら 112 バイト目から、PE32 なら 96 バイト目から
        var optional = pe + 24;
        if (pe < 0 || optional + 2 > header.Length || BinaryPrimitives.ReadUInt32LittleEndian(header[pe..]) != 0x4550) return null;
        var directories = optional + (BinaryPrimitives.ReadUInt16LittleEndian(header[optional..]) == 0x20B ? 112 : 96);
        var security = directories + 4 * 8;
        if (security + 8 > header.Length) return null;
        var offset = BinaryPrimitives.ReadUInt32LittleEndian(header[security..]);
        var size = BinaryPrimitives.ReadUInt32LittleEndian(header[(security + 4)..]);
        return offset > 0 && size > 0 ? (security, offset) : null;
    }
}
