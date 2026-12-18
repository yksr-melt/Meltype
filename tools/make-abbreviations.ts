// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
//
// Wikidata から、英字の略語と日本語の正式名の表 dictionaries/tables/abbreviations.txt を作る
// (NATO → NATO(北大西洋条約機構)、北大西洋条約機構 → 北大西洋条約機構(NATO) の候補)。Meltype は使うときにネットにつながず、作った表を同梱する。
//   node tools/make-abbreviations.ts
// Wikidata のデータは CC0 (https://www.wikidata.org/wiki/Wikidata:Licensing)。
// Wikidata 公式の問い合わせ (query.wikidata.org) では、略称を持つ項目すべてを調べると時間切れになるので、
// 同じ Wikidata のデータを引ける QLever (https://qlever.dev) に問い合わせる。
import { writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

// 略語: 略称 (P1813) の英語・日本語・全言語の値か、日本語の別名。英大文字 2〜6 字だけ (数字・記号を含む G7・AT&T は、打つと英語の区切りが変わるので入れない)。
// 記事のある言語 (sitelinks) が 30 未満の項目は、日本語で略語を目にすることがまず無いので入れない。
// 次の項目は、略称がその名前の略語でなく割り当てた記号 (インドの県の HMP、空港・航空会社・通貨・国の ISO のコード) なので除く:
// インドの県 (Q1149652)・アメリカの州 (Q35657)・曖昧さ回避 (Q4167410)・人 (Q5)・時間帯 (Q12143)・通貨 (Q8142)・空港 (Q1248784・Q644371・Q1194951)・航空会社 (Q46970)、
// 略語が ISO の国コード (P297・P298)・航空会社のコード (P229・P230)・空港のコード (P238・P239)・通貨のコード (P498) と同じもの。
const query = `
PREFIX wd: <http://www.wikidata.org/entity/>
PREFIX wdt: <http://www.wikidata.org/prop/direct/>
PREFIX wikibase: <http://wikiba.se/ontology#>
PREFIX rdfs: <http://www.w3.org/2000/01/rdf-schema#>
PREFIX skos: <http://www.w3.org/2004/02/skos/core#>
SELECT DISTINCT ?item ?short ?ja ?links WHERE {
  { ?item wdt:P1813 ?short . FILTER(LANG(?short) = "en" || LANG(?short) = "ja" || LANG(?short) = "mul") }
  UNION { ?item skos:altLabel ?short . FILTER(LANG(?short) = "ja") }
  FILTER(REGEX(STR(?short), "^[A-Z]{2,6}$"))
  ?item rdfs:label ?ja . FILTER(LANG(?ja) = "ja")
  ?item wikibase:sitelinks ?links . FILTER(?links >= 30)
  MINUS { ?item wdt:P31 ?class . VALUES ?class { wd:Q1149652 wd:Q35657 wd:Q4167410 wd:Q5 wd:Q12143 wd:Q8142 wd:Q1248784 wd:Q644371 wd:Q1194951 wd:Q46970 } }
  FILTER NOT EXISTS { VALUES ?code { wdt:P297 wdt:P298 wdt:P229 wdt:P230 wdt:P238 wdt:P239 wdt:P498 } ?item ?code ?value . FILTER(STR(?value) = STR(?short)) }
}`;

const response = await fetch("https://qlever.dev/api/wikidata", {
  method: "POST",
  headers: {
    "Content-Type": "application/x-www-form-urlencoded",
    Accept: "text/tab-separated-values",
  },
  body: new URLSearchParams({ query }),
});
if (!response.ok)
  throw new Error(
    `Wikidata (QLever) に問い合わせられません: ${response.status}`,
  );
const rows = (await response.text())
  .split("\n")
  .slice(1)
  .filter((line) => line !== "")
  .map((line) => line.split("\t"));

// 略語ごとに、記事のある言語がいちばん多い 1 つの正式名だけにする。
// 2 つ目以降 (PC → はがき・枢密院) まで入れると、逆向きの候補 (はがき → はがき(PC)) が、ふつうの語の変換に混ざるので
const best = new Map<string, { name: string; links: number }>();
for (const [, short, label, links] of rows) {
  const abbreviation = /^"(.*)"@/.exec(short!)?.[1];
  const name = /^"(.*)"@ja$/.exec(label!)?.[1];
  // 正式名は、日本語の字を含み、英字・括弧・空白を含まないもの。
  // 英字を含む名前 (NHK交響楽団) は略語の言い換えにならず、括弧・空白を含む名前 (ハミールプル県 (ヒマーチャル・プラデーシュ州)) は Wikipedia の見出しの区別なので
  if (
    !abbreviation ||
    !name ||
    /[A-Za-z()（）\s]/.test(name) ||
    !/[\p{Script=Han}\p{Script=Katakana}\p{Script=Hiragana}]/u.test(name)
  )
    continue;
  const count = Number(links);
  const current = best.get(abbreviation);
  if (
    !current ||
    count > current.links ||
    (count === current.links && name < current.name)
  )
    best.set(abbreviation, { name, links: count });
}
if (best.get("NATO")?.name !== "北大西洋条約機構" || best.size < 1000)
  throw new Error(`略語が足りません (${best.size} 語)`);

const today = new Date().toISOString().slice(0, 10);
const lines = [
  "# Meltype 英字の略語と日本語の正式名 (略語<Tab>正式名)",
  "# Wikidata から tools/make-abbreviations.ts で作成。手で直さず、スクリプトを流して作り直す。",
  "# 出典: Wikidata (https://www.wikidata.org/)、CC0。略称 (P1813) か日本語の別名が英大文字の略語で、記事のある言語が 30 以上の項目の日本語の名前。",
  `# 日付: ${today}`,
  ...[...best]
    .sort(([a], [b]) => (a < b ? -1 : a > b ? 1 : 0))
    .map(([abbreviation, { name }]) => `${abbreviation}\t${name}`),
];
const out = join(
  dirname(fileURLToPath(import.meta.url)),
  "..",
  "dictionaries",
  "tables",
  "abbreviations.txt",
);
writeFileSync(out, lines.join("\n") + "\n");
console.log(
  `dictionaries/tables/abbreviations.txt を作りました (${best.size} 語)`,
);
