// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
//
// chemical-compounds.txt の 5 列目に書いた出典が、いまも存在するかを確かめる。
//
//   node tools/verify-chemical-compounds.ts [--report ファイル] [--only 名前] [--limit 行数] [--strict]
//
// 物質を探し直したり、式や名前を照合したりはしない。行を足すときは PubChem か Wikidata で
// 物質を探し、5 列目にそのページの URL を書く。名前・式と出典の対応は、出典を選ぶときに
// 人が見て、レビューで追う。
//
// ネットワークを使うので CI では実行しない。出典を変えたときに手元で動かす。
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const self = fileURLToPath(import.meta.url);
const dictionaryPath = path.join(
  path.dirname(self),
  "..",
  "dictionaries",
  "tables",
  "chemical-compounds.txt",
);

type Source =
  | { kind: "pubchem"; id: string }
  | { kind: "wikidata"; id: string }
  | { kind: "unknown" };

type Row = {
  reading: string;
  name: string;
  url: string;
  parsed: Source;
};

function readRows(): Row[] {
  const rows: Row[] = [];
  for (const [lineIndex, line] of fs
    .readFileSync(dictionaryPath, "utf8")
    .split("\n")
    .entries()) {
    if (line === "" || line.startsWith("#")) continue;
    const fields = line.split("\t");
    if (fields.length !== 5)
      throw new Error(
        `${lineIndex + 1} 行目: タブ区切りの欄が ${fields.length} 個です。`,
      );
    const [reading, name, , , url] = fields as [
      string,
      string,
      string,
      string,
      string,
    ];
    rows.push({ reading, name, url, parsed: parseSource(url) });
  }
  return rows;
}

function parseSource(url: string): Source {
  const pubchem =
    /^https:\/\/pubchem\.ncbi\.nlm\.nih\.gov\/compound\/(\d+)$/.exec(url);
  if (pubchem) return { kind: "pubchem", id: pubchem[1]! };
  const wikidata = /^https:\/\/www\.wikidata\.org\/wiki\/(Q\d+)$/.exec(url);
  if (wikidata) return { kind: "wikidata", id: wikidata[1]! };
  return { kind: "unknown" };
}

// --- ネットワーク -----------------------------------------------------------------------------

const userAgent =
  "Meltype-source-check/1.0 (https://github.com/yksr-melt/Meltype)";
const sleep = (ms: number): Promise<void> =>
  new Promise((resolve) => setTimeout(resolve, ms));

async function getJson(url: string): Promise<unknown | null> {
  for (let attempt = 0; attempt < 3; attempt++) {
    try {
      const response = await fetch(url, {
        headers: { "User-Agent": userAgent },
        signal: AbortSignal.timeout(30000),
      });
      if (response.ok) return (await response.json()) as unknown;
      if (response.status !== 429 && response.status < 500) return null;
    } catch {
      // 通信の失敗はやり直す。
    }
    await sleep(1000 * (attempt + 1));
  }
  return null;
}

/** PubChem に存在する CID を返す。存在しない CID は応答に含まれない。 */
async function existingCids(cids: string[]): Promise<Set<string>> {
  const found = new Set<string>();
  for (let i = 0; i < cids.length; i += 80) {
    const batch = cids.slice(i, i + 80);
    const data = await getJson(
      `https://pubchem.ncbi.nlm.nih.gov/rest/pug/compound/cid/${batch.join(",")}/cids/JSON`,
    );
    if (data === null)
      throw new Error(`PubChem の応答を読めません (${batch.length} 件)。`);
    const list =
      (data as { IdentifierList?: { CID?: number[] } }).IdentifierList?.CID ??
      [];
    for (const id of list) found.add(String(id));
    // PubChem は 1 秒に 5 回まで。
    await sleep(220);
  }
  return found;
}

/** Wikidata に存在する QID を返す。 */
async function existingQids(qids: string[]): Promise<Set<string>> {
  const found = new Set<string>();
  for (let i = 0; i < qids.length; i += 50) {
    const batch = qids.slice(i, i + 50);
    const data = await getJson(
      `https://www.wikidata.org/w/api.php?action=wbgetentities&format=json&formatversion=2&props=info&ids=${batch.join("|")}`,
    );
    if (data === null)
      throw new Error(`Wikidata の応答を読めません (${batch.length} 件)。`);
    const entities =
      (data as { entities?: Record<string, { missing?: unknown }> }).entities ??
      {};
    for (const id of batch)
      if (entities[id] !== undefined && entities[id]!.missing === undefined)
        found.add(id);
    await sleep(220);
  }
  return found;
}

// --- 入口 -------------------------------------------------------------------------------------

function argument(name: string): string | undefined {
  const index = process.argv.indexOf(name);
  return index >= 0 ? process.argv[index + 1] : undefined;
}

type Problem = { row: Row; detail: string };

async function main(): Promise<void> {
  const reportPath = argument("--report");
  const strict = process.argv.includes("--strict");
  const limitText = argument("--limit");
  const limit =
    limitText === undefined ? Number.POSITIVE_INFINITY : Number(limitText);
  const only = argument("--only");

  const rows = readRows()
    .filter(
      (row) =>
        only === undefined ||
        row.name.includes(only) ||
        row.reading.includes(only),
    )
    .slice(0, limit);

  const problems: Problem[] = [];
  const cids = rows.flatMap((row) =>
    row.parsed.kind === "pubchem" ? [row.parsed.id] : [],
  );
  const qids = rows.flatMap((row) =>
    row.parsed.kind === "wikidata" ? [row.parsed.id] : [],
  );
  console.error(
    `出典を引いています (PubChem ${cids.length} 件、Wikidata ${qids.length} 件)…`,
  );
  const foundCids = await existingCids([...new Set(cids)]);
  const foundQids = await existingQids([...new Set(qids)]);

  for (const row of rows) {
    const { parsed } = row;
    if (parsed.kind === "unknown")
      problems.push({
        row,
        detail: "PubChem か Wikidata のページの URL ではない",
      });
    else if (parsed.kind === "pubchem" && !foundCids.has(parsed.id))
      problems.push({ row, detail: `PubChem に CID ${parsed.id} が無い` });
    else if (parsed.kind === "wikidata" && !foundQids.has(parsed.id))
      problems.push({ row, detail: `Wikidata に ${parsed.id} が無い` });
  }

  if (reportPath !== undefined) {
    const lines = problems.map(
      ({ row, detail }) => `${detail}\t${row.name}\t${row.url}`,
    );
    fs.writeFileSync(reportPath, `${lines.join("\n")}\n`);
  }

  for (const { row, detail } of problems)
    console.error(`${row.name} (${row.reading}): ${detail} ${row.url}`);
  console.error("");
  console.error(
    `確かめた行: ${rows.length - problems.length} / ${rows.length}`,
  );
  console.error(`  出典が無い行: ${problems.length}`);
  if (reportPath !== undefined) console.error(`報告: ${reportPath}`);
  if (strict && problems.length > 0) process.exitCode = 1;
}

await main();
