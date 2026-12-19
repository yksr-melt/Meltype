// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
//
// コミックマーケット準備会のトップページに載っている開催回と会期から、「こみけ」の候補に使う表 dictionaries/tables/comiket.txt を作る。
// Meltype は使うときにネットにつながず、リリースのときに作った表を同梱する。
// リリースの前に実行してコミットする (docs/dev/RELEASE.md)。
//   node tools/make-comiket.ts
import { writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const url = "https://www.comiket.co.jp/";
const response = await fetch(url);
if (!response.ok)
  throw new Error(`準備会のページを読めません: ${response.status}`);
const bytes = new Uint8Array(await response.arrayBuffer());
// ページは ISO-2022-JP で、文字コードは meta の charset にだけ書いてある
const charset = /charset=["']?([\w-]+)/i.exec(
  new TextDecoder("latin1").decode(bytes),
)?.[1];
if (!charset) throw new Error("準備会のページの文字コードが分かりません");
const text = new TextDecoder(charset)
  .decode(bytes)
  .replace(/<[^>]*>/g, "")
  .replace(/[０-９]/g, (c) => String.fromCharCode(c.charCodeAt(0) - 0xfee0));

const pad = (n: string) => n.padStart(2, "0");
const editions = new Map<number, [string, string]>();
// 「コミックマーケット109は、東京ビッグサイトにて2026年12月29日～31日の３日間開催です」
for (const m of text.matchAll(
  /コミックマーケット(\d+)は、[^。\n]*?(\d{4})年(\d{1,2})月(\d{1,2})日(?:[～〜~](?:(\d{1,2})月)?(\d{1,2})日)?/g,
)) {
  const [number, year, month, day] = [m[1]!, m[2]!, m[3]!, m[4]!];
  const [endMonth = month, endDay = day] = [m[5], m[6]];
  editions.set(Number(number), [
    `${year}-${pad(month)}-${pad(day)}`,
    `${year}-${pad(endMonth)}-${pad(endDay)}`,
  ]);
}
if (editions.size === 0)
  throw new Error(
    "準備会のページに会期が見つかりません (ページの書き方が変わったら、このスクリプトの正規表現を直す)",
  );

const lines = [
  "# Meltype 「こみけ」の候補に出すコミックマーケットの開催回と会期 (回<Tab>初日<Tab>最終日。開催順)",
  "# コミックマーケット準備会のページから tools/make-comiket.ts で作成。手で直さず、スクリプトを流して作り直す。",
  `# 出典: ${url}`,
  ...[...editions]
    .sort(([a], [b]) => a - b)
    .map(([number, [start, end]]) => `${number}\t${start}\t${end}`),
];
const out = join(
  dirname(fileURLToPath(import.meta.url)),
  "..",
  "dictionaries",
  "tables",
  "comiket.txt",
);
writeFileSync(out, lines.join("\n") + "\n");
console.log(
  `dictionaries/tables/comiket.txt を作りました (${[...editions.keys()].map((n) => `C${n}`).join("・")})`,
);
