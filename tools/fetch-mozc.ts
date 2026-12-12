// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
//
// この PC の OS 向けのリリースの zip から Mozc の mozc_server (zip の mozc/ フォルダー) を取り出し、
// native/mozc/bin/release/<タグ>/<OS>/ に置く。タグは native/mozc/MOZC_RELEASE。DevTools とテストは MELTYPE_MOZC が無いときここを使う。
//   node tools/fetch-mozc.ts
// zip は 130〜190 MB あるので、HTTP の Range で zip の末尾の目次と mozc/ のファイルだけを取る。
// Windows の mozc_server は隣の VC++ ランタイムの DLL を読むので、mozc_server 1 つでなくフォルダーごと取り出す。
import {
  existsSync,
  mkdirSync,
  readFileSync,
  renameSync,
  rmSync,
  writeFileSync,
} from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { crc32, inflateRawSync } from "node:zlib";

const mozcDirectory = join(
  dirname(fileURLToPath(import.meta.url)),
  "..",
  "native",
  "mozc",
);
const tag = readFileSync(join(mozcDirectory, "MOZC_RELEASE"), "utf8").trim();
const version = tag.replace(/^v/, "");

// OS ごとの zip と、取り出す場所の名前。src/Meltype.Core.DevTools/MozcServerPath.cs の Platform と同じ名前にする
const platforms: Record<string, { zip: string; name: string }> = {
  "linux-x64": { zip: `Meltype-${version}-linux.zip`, name: "linux" },
  "linux-arm64": {
    zip: `Meltype-${version}-linux-arm64.zip`,
    name: "linux-arm64",
  },
  "darwin-arm64": { zip: `Meltype-${version}-mac.zip`, name: "mac" },
  "win32-x64": {
    zip: `Meltype-${version}-windows-portable.zip`,
    name: "windows",
  },
};
const platform = platforms[`${process.platform}-${process.arch}`];
if (!platform)
  throw new Error(
    `この OS・CPU の mozc_server はリリースにありません: ${process.platform}-${process.arch}`,
  );

const out = join(mozcDirectory, "bin", "release", tag, platform.name);
if (existsSync(out)) {
  console.log(`取得済みです: ${out}`);
  process.exit(0);
}

const url = `https://github.com/yksr-melt/Meltype/releases/download/${tag}/${platform.zip}`;
async function range(
  start: number,
  end: number,
): Promise<{ bytes: Buffer; total: number }> {
  const response = await fetch(url, {
    headers: { Range: `bytes=${start}-${end}` },
  });
  if (response.status !== 206)
    throw new Error(
      `${url} の ${start}-${end} を読めません: ${response.status}`,
    );
  const total = Number(
    /\/(\d+)$/.exec(response.headers.get("content-range") ?? "")?.[1],
  );
  return { bytes: Buffer.from(await response.arrayBuffer()), total };
}

// 末尾の目次の終わり (End of central directory) は、最大 64 KiB のコメントの前にある。zip64 の zip は作っていないので読まない
const { total } = await range(0, 0);
const tail = (await range(Math.max(0, total - 22 - 0xffff), total - 1)).bytes;
const end = tail.lastIndexOf(Buffer.from([0x50, 0x4b, 0x05, 0x06]));
if (end < 0) throw new Error(`${platform.zip} の目次が見つかりません`);
const directorySize = tail.readUInt32LE(end + 12);
const directoryOffset = tail.readUInt32LE(end + 16);
if (directoryOffset === 0xffffffff)
  throw new Error(`${platform.zip} は zip64 なので読めません`);
const directory = (
  await range(directoryOffset, directoryOffset + directorySize - 1)
).bytes;

// Windows の zip は区切りが \ になっている
type Entry = {
  name: string;
  method: number;
  compressedSize: number;
  size: number;
  crc: number;
  offset: number;
};
const entries: Entry[] = [];
for (let p = 0; p < directory.length; ) {
  if (directory.readUInt32LE(p) !== 0x02014b50)
    throw new Error(`${platform.zip} の目次を読めません`);
  const nameLength = directory.readUInt16LE(p + 28);
  const path = directory
    .toString("utf8", p + 46, p + 46 + nameLength)
    .replaceAll("\\", "/");
  const match = /(?:^|\/)mozc\/([^/]+)$/.exec(path);
  if (match?.[1]) {
    entries.push({
      name: match[1],
      method: directory.readUInt16LE(p + 10),
      crc: directory.readUInt32LE(p + 16),
      compressedSize: directory.readUInt32LE(p + 20),
      size: directory.readUInt32LE(p + 24),
      offset: directory.readUInt32LE(p + 42),
    });
  }
  p +=
    46 +
    nameLength +
    directory.readUInt16LE(p + 30) +
    directory.readUInt16LE(p + 32);
}
const server = process.platform === "win32" ? "mozc_server.exe" : "mozc_server";
// 1.8.0 以前のリリースには mozc_server が無い (Mozc の変換ヘルパー meltype_mozc_helper が入っている)
if (!entries.some((e) => e.name === server)) {
  throw new Error(
    `${tag} の ${platform.zip} の mozc/ に ${server} がありません。` +
      `main の linux・mac・windows のワークフローの Artifacts の zip から ${server} を取り出し、MELTYPE_MOZC にその場所を入れてください`,
  );
}

// 取り出し終わってから名前を付ける (途中で止まっても、取得済みに見えないように)
const partial = `${out}.partial`;
rmSync(partial, { recursive: true, force: true });
mkdirSync(partial, { recursive: true });
for (const entry of entries) {
  // ローカルヘッダーの後ろのファイル名と拡張フィールドの長さは、目次のものと違うことがあるので、ヘッダーから読む
  const header = (await range(entry.offset, entry.offset + 29)).bytes;
  const start =
    entry.offset + 30 + header.readUInt16LE(26) + header.readUInt16LE(28);
  const stored =
    entry.compressedSize === 0
      ? Buffer.alloc(0)
      : (await range(start, start + entry.compressedSize - 1)).bytes;
  const data =
    entry.method === 8
      ? inflateRawSync(stored)
      : entry.method === 0
        ? stored
        : undefined;
  if (!data)
    throw new Error(
      `${entry.name} の圧縮の形式 (${entry.method}) を読めません`,
    );
  if (data.length !== entry.size || crc32(data) !== entry.crc)
    throw new Error(`${entry.name} の中身が目次と合いません`);
  writeFileSync(join(partial, entry.name), data, {
    mode: entry.name === server ? 0o755 : 0o644,
  });
}
renameSync(partial, out);
console.log(
  `${tag} の ${platform.zip} から取り出しました: ${join(out, server)}`,
);
