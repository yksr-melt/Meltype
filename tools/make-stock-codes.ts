// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
//
// 金融庁 EDINET のコードリスト (Edinetcode.zip の EdinetcodeDlInfo.csv) から、上場会社の証券コード → 社名の表
// dictionaries/tables/stock-codes.txt を作る (5253 → カバー(株) の候補)。Meltype は使うときにネットにつながず、リリースのときに作った表を同梱する。
// リリースの前に実行してコミットする (docs/dev/RELEASE.md)。
//   node tools/make-stock-codes.ts
// EDINET の情報は公共データ利用規約 (第1.0版) で、出典と加工したことを書けば再配布できる
// (https://disclosure2dl.edinet-fsa.go.jp/guide/static/disclosure/WZEK0030.html)。
// 東証の上場銘柄一覧 (JPX) は、規約で許諾なしの二次利用・再配信を禁じているので使わない。
import { writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { inflateRawSync } from "node:zlib";

const url =
  "https://disclosure2dl.edinet-fsa.go.jp/searchdocument/codelist/Edinetcode.zip";
const response = await fetch(url);
if (!response.ok)
  throw new Error(`EDINET のコードリストを読めません: ${response.status}`);
const csv = new TextDecoder("shift_jis").decode(
  onlyFileInZip(Buffer.from(await response.arrayBuffer())),
);

// 1 行目は「ダウンロード実行日,2026年12月18日現在,…」、2 行目は列名
const [first, header, ...rows] = csv
  .split(/\r?\n/)
  .filter((line) => line !== "")
  .map(parseCsvLine);
if (!first || !header) throw new Error("コードリストが空です");
const date = /^(\d{4})年(\d{1,2})月(\d{1,2})日/.exec(first[1] ?? "");
if (!date) throw new Error(`コードリストの日付を読めません: ${first[1]}`);
const day = `${date[1]}-${date[2]?.padStart(2, "0")}-${date[3]?.padStart(2, "0")}`;
const column = (name: string) => {
  const i = header.indexOf(name);
  if (i < 0) throw new Error(`コードリストに列「${name}」がありません`);
  return i;
};
const [listed, name, code] = [
  column("上場区分"),
  column("提出者名"),
  column("証券コード"),
];

// 証券コードは 5 桁で、末尾の 0 を除いた 4 桁 (52530 → 5253) が取引で使うコード。末尾が 0 でないもの (優先株など) は打たないので除く。
// 英字を含むコード (285A) は、打つと英語として確定され変換の候補を出せないので除く
const entries = new Map<string, string>();
for (const row of rows) {
  const [status, stockCode, company] = [row[listed], row[code], row[name]];
  if (
    status !== "上場" ||
    !stockCode ||
    !company ||
    !/^[0-9]{4}0$/.test(stockCode)
  )
    continue;
  entries.set(stockCode.slice(0, 4), companyName(company));
}
if (entries.size < 3000 || entries.get("7203") !== "トヨタ自動車(株)")
  throw new Error(`上場会社が足りません (${entries.size} 社)`);

const lines = [
  "# Meltype 上場会社の証券コードと社名 (証券コード<Tab>社名)",
  "# 金融庁 EDINET のコードリストから tools/make-stock-codes.ts で作成。手で直さず、スクリプトを流して作り直す。",
  `# 出典: EDINET (${url})、公共データ利用規約 第1.0版 (https://www.digital.go.jp/resources/open_data/public_data_license_v1.0)`,
  "# 加工: 上場している提出者の数字だけの証券コードを 4 桁にし、社名の英数字を半角に、株式会社を (株) にした。",
  `# 日付: ${day}`,
  ...[...entries]
    .sort(([a], [b]) => a.localeCompare(b))
    .map(([c, n]) => `${c}\t${n}`),
];
const out = join(
  dirname(fileURLToPath(import.meta.url)),
  "..",
  "dictionaries",
  "tables",
  "stock-codes.txt",
);
writeFileSync(out, lines.join("\n") + "\n");
console.log(
  `dictionaries/tables/stock-codes.txt を作りました (${day}、${entries.size} 社)`,
);

/** 提出者名 (カバー株式会社・Ｓａｎｓａｎ株式会社) を、候補に出す社名 (カバー(株)・Sansan(株)) にする。 */
function companyName(text: string): string {
  // NFKC で全角の英数字・記号を半角にする。全角の空白も半角になるので、続く空白を 1 つにする
  return text
    .normalize("NFKC")
    .replace(/\s+/g, " ")
    .trim()
    .replace(/ ?株式会社 ?/, "(株)");
}

/** ファイルが 1 つだけの zip から、そのファイルの中身を取り出す (中央ディレクトリの大きさと位置を使う)。 */
function onlyFileInZip(zip: Buffer): Buffer {
  const end = zip.lastIndexOf(Buffer.from([0x50, 0x4b, 0x05, 0x06]));
  if (end < 0 || zip.readUInt16LE(end + 10) !== 1)
    throw new Error("コードリストの zip がファイル 1 つの zip でありません");
  const central = zip.readUInt32LE(end + 16);
  const [method, size, local] = [
    zip.readUInt16LE(central + 10),
    zip.readUInt32LE(central + 20),
    zip.readUInt32LE(central + 42),
  ];
  const start =
    local + 30 + zip.readUInt16LE(local + 26) + zip.readUInt16LE(local + 28);
  const data = zip.subarray(start, start + size);
  if (method === 0) return data;
  if (method === 8) return inflateRawSync(data);
  throw new Error(`コードリストの zip の圧縮方式 ${method} を読めません`);
}

/** CSV の 1 行を列に分ける。列は "…" で囲まれ、中の " は "" と書かれる。 */
function parseCsvLine(line: string): string[] {
  return [...line.matchAll(/(?:^|,)(?:"((?:[^"]|"")*)"|([^,]*))/g)].map(
    (m) => m[1]?.replaceAll('""', '"') ?? m[2] ?? "",
  );
}
