// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
//
// この PC の OS 向けのリリースの zip から変換エンジン (zip の mozc/ と zenzai/ のフォルダー) を取り出し、
// native/mozc/bin/release/<タグ>/<OS>/・native/zenzai/bin/release/<タグ>/<OS>/ に置く。タグは native/ENGINES_RELEASE。
// DevTools とテストは、環境変数 (MELTYPE_MOZC・MELTYPE_ZENZAI_SERVER・MELTYPE_ZENZAI_MODEL) が無いときここを使う。
//   node tools/fetch-engines.ts
// zip は 130〜190 MB あるので、HTTP の Range で zip の末尾の目次と mozc/・zenzai/ のファイルだけを取る。
// ヘルパーと llama-server は隣のライブラリ (Windows の VC++ ランタイム・ggml) を読むので、フォルダーごと取り出す。
import { existsSync, mkdirSync, readFileSync, renameSync, rmSync, writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { crc32, inflateRawSync } from "node:zlib";

const nativeDirectory = join(dirname(fileURLToPath(import.meta.url)), "..", "native");
const tag = readFileSync(join(nativeDirectory, "ENGINES_RELEASE"), "utf8").trim();
const version = tag.replace(/^v/, "");

// OS ごとの zip と、取り出す場所の名前。src/Meltype.Core.DevTools/EnginePaths.cs の Platform と同じ名前にする
const platforms: Record<string, { zip: string; name: string }> = {
  "linux-x64": { zip: `Meltype-${version}-linux.zip`, name: "linux" },
  "linux-arm64": { zip: `Meltype-${version}-linux-arm64.zip`, name: "linux-arm64" },
  "darwin-arm64": { zip: `Meltype-${version}-mac.zip`, name: "mac" },
  "win32-x64": { zip: `Meltype-${version}-windows-portable.zip`, name: "windows" },
};
const platform = platforms[`${process.platform}-${process.arch}`];
if (!platform) throw new Error(`この OS・CPU の変換エンジンはリリースにありません: ${process.platform}-${process.arch}`);

const engines = ["mozc", "zenzai"].map(engine => ({ engine, out: join(nativeDirectory, engine, "bin", "release", tag, platform.name) }));
if (engines.every(e => existsSync(e.out))) {
  console.log(`取得済みです: ${engines.map(e => e.out).join("、")}`);
  process.exit(0);
}

const url = `https://github.com/yksr-melt/Meltype/releases/download/${tag}/${platform.zip}`;
async function range(start: number, end: number): Promise<{ bytes: Buffer; total: number }> {
  const response = await fetch(url, { headers: { Range: `bytes=${start}-${end}` } });
  if (response.status !== 206) throw new Error(`${url} の ${start}-${end} を読めません: ${response.status}`);
  const total = Number(/\/(\d+)$/.exec(response.headers.get("content-range") ?? "")?.[1]);
  return { bytes: Buffer.from(await response.arrayBuffer()), total };
}

// 末尾の目次の終わり (End of central directory) は、最大 64 KiB のコメントの前にある。zip64 の zip は作っていないので読まない
const { total } = await range(0, 0);
const tail = (await range(Math.max(0, total - 22 - 0xffff), total - 1)).bytes;
const end = tail.lastIndexOf(Buffer.from([0x50, 0x4b, 0x05, 0x06]));
if (end < 0) throw new Error(`${platform.zip} の目次が見つかりません`);
const directorySize = tail.readUInt32LE(end + 12);
const directoryOffset = tail.readUInt32LE(end + 16);
if (directoryOffset === 0xffffffff) throw new Error(`${platform.zip} は zip64 なので読めません`);
const directory = (await range(directoryOffset, directoryOffset + directorySize - 1)).bytes;

// Windows の zip は区切りが \ で、Unix のファイルの権限 (実行できるか) を持たない
type Entry = { engine: string; name: string; method: number; compressedSize: number; size: number; crc: number; offset: number; mode: number };
const entries: Entry[] = [];
for (let p = 0; p < directory.length;) {
  if (directory.readUInt32LE(p) !== 0x02014b50) throw new Error(`${platform.zip} の目次を読めません`);
  const nameLength = directory.readUInt16LE(p + 28);
  const path = directory.toString("utf8", p + 46, p + 46 + nameLength).replaceAll("\\", "/");
  const match = /(?:^|\/)(mozc|zenzai)\/([^/]+)$/.exec(path);
  if (match?.[1] && match[2]) {
    entries.push({
      engine: match[1],
      name: match[2],
      method: directory.readUInt16LE(p + 10),
      crc: directory.readUInt32LE(p + 16),
      compressedSize: directory.readUInt32LE(p + 20),
      size: directory.readUInt32LE(p + 24),
      offset: directory.readUInt32LE(p + 42),
      mode: (directory.readUInt32LE(p + 38) >>> 16) & 0o777 || 0o644,
    });
  }
  p += 46 + nameLength + directory.readUInt16LE(p + 30) + directory.readUInt16LE(p + 32);
}
const exe = process.platform === "win32" ? ".exe" : "";
for (const [engine, program] of [["mozc", `meltype_mozc_helper${exe}`], ["zenzai", `llama-server${exe}`]]) {
  if (!entries.some(e => e.engine === engine && e.name === program)) throw new Error(`${platform.zip} の ${engine}/ に ${program} がありません`);
}

for (const { engine, out } of engines) {
  if (existsSync(out)) continue;
  // 取り出し終わってから名前を付ける (途中で止まっても、取得済みに見えないように)
  const partial = `${out}.partial`;
  rmSync(partial, { recursive: true, force: true });
  mkdirSync(partial, { recursive: true });
  for (const entry of entries.filter(e => e.engine === engine)) {
    // ローカルヘッダーの後ろのファイル名と拡張フィールドの長さは、目次のものと違うことがあるので、ヘッダーから読む
    const header = (await range(entry.offset, entry.offset + 29)).bytes;
    const start = entry.offset + 30 + header.readUInt16LE(26) + header.readUInt16LE(28);
    const stored = entry.compressedSize === 0 ? Buffer.alloc(0) : (await range(start, start + entry.compressedSize - 1)).bytes;
    const data = entry.method === 8 ? inflateRawSync(stored) : entry.method === 0 ? stored : undefined;
    if (!data) throw new Error(`${entry.name} の圧縮の形式 (${entry.method}) を読めません`);
    if (data.length !== entry.size || crc32(data) !== entry.crc) throw new Error(`${entry.name} の中身が目次と合いません`);
    writeFileSync(join(partial, entry.name), data, { mode: entry.mode });
  }
  renameSync(partial, out);
  console.log(`${tag} の ${platform.zip} から取り出しました: ${out}`);
}
