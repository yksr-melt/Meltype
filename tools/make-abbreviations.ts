// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
//
// Wikidata から、英字の略語と日本語の正式名を括弧で添えた語の辞書 dictionaries/words/abbreviations.txt を作る
// (なとー → NATO(北大西洋条約機構)、きたたいせいようじょうやくきこう → 北大西洋条約機構(NATO) の候補)。Meltype は使うときにネットにつながず、作った辞書を同梱する。
//   curl -s https://qlever.dev/api/wikidata -H 'Accept: text/tab-separated-values' --data-urlencode query@tools/make-abbreviations.rq > abbreviations.tsv
//   MELTYPE_MOZC=… node tools/make-abbreviations.ts abbreviations.tsv
// 問い合わせ (どの項目を略語にするか) は tools/make-abbreviations.rq。
// 略語の読みは、英字で書く語の辞書 (loanwords.txt。JMdict の読み: なとー・あせあん) にあればその読み、無ければ英字を 1 字ずつ読んだもの (えーえーえーえす)。
// 略語は Mozc に読ませない。丸ごと読ませると略語の一部を別の語として読み (AAP → あすきーあーとぴー)、英字 1 字は読まない (A → A) ので。
// 正式名の読みは Mozc (MELTYPE_MOZC の mozc_server) の逆変換で作る (DevTools の --mozc-convert --reverse)。Wikidata の仮名表記 (P1814) は日本の項目にしか無いので。
// Wikidata のデータは CC0 (https://www.wikidata.org/wiki/Wikidata:Licensing)。
// Wikidata 公式の問い合わせ (query.wikidata.org) では、略称を持つ項目すべてを調べると時間切れになるので、
// 同じ Wikidata のデータを引ける QLever (https://qlever.dev) に問い合わせる。
import { execFileSync } from "node:child_process";
import { readFileSync, writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const rows = readFileSync(process.argv[2]!, "utf8")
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

const pairs = [...best]
  .sort(([a], [b]) => (a < b ? -1 : a > b ? 1 : 0))
  .map(([abbreviation, { name }]) => ({ abbreviation, name }));
const root = join(dirname(fileURLToPath(import.meta.url)), "..");
const texts = pairs.map(({ name }) => name);
const answer = execFileSync(
  "dotnet",
  [
    "run",
    "-c",
    "Release",
    "--project",
    join(root, "src", "Meltype.Core.DevTools"),
    "--",
    "--mozc-convert",
    "--reverse",
  ],
  {
    input: texts.join("\n") + "\n",
    encoding: "utf8",
    maxBuffer: 64 * 1024 * 1024,
  },
);
const readings = new Map(
  answer
    .replace(/\r/g, "")
    .split("\n")
    .slice(0, texts.length)
    // 1 行に [[読み]] の JSON
    .map((line, i) => [texts[i]!, (JSON.parse(line) as string[][])[0]![0]!]),
);
if (readings.get("北大西洋条約機構") !== "きたたいせいようじょうやくきこう")
  throw new Error(
    "Mozc の読みが期待と違います (MELTYPE_MOZC を確かめてください)",
  );
// 英字で書く語の辞書の読み (表記 → 読み)
const loanwords = new Map<string, string[]>();
for (const line of readFileSync(
  join(root, "dictionaries", "words", "loanwords.txt"),
  "utf8",
).split("\n")) {
  const [surface, ...facts] = line.split("\t");
  if (!surface || surface.startsWith("#")) continue;
  loanwords.set(
    surface,
    facts.filter((f) => f.startsWith("READING ")).map((f) => f.split(" ")[1]!),
  );
}
// 英字 1 字の読み。loanwords.txt の 1 字ずつ読む語 (NHK: えぬえいちけー・WHO: だぶりゅーえいちおー) と同じ読み方
const letterReadings: Record<string, string> = {
  A: "えー",
  B: "びー",
  C: "しー",
  D: "でぃー",
  E: "いー",
  F: "えふ",
  G: "じー",
  H: "えいち",
  I: "あい",
  J: "じぇー",
  K: "けー",
  L: "える",
  M: "えむ",
  N: "えぬ",
  O: "おー",
  P: "ぴー",
  Q: "きゅー",
  R: "あーる",
  S: "えす",
  T: "てぃー",
  U: "ゆー",
  V: "ぶい",
  W: "だぶりゅー",
  X: "えっくす",
  Y: "わい",
  Z: "ぜっと",
};
const spelled = (abbreviation: string) =>
  [...abbreviation].map((letter) => letterReadings[letter]).join("");

// 読みは、変換で打てるひらがな (と ー) だけのもの。Mozc が読めなかった語 (空の読み・記号の残る読み) は入れない。
// 読みは SHORTENED (ライブ変換で出さず、Space の候補の後ろにだけ出す。Mozc に渡さない) と RARE (日英の判定で重い語にし、読みで文節をまとめない) にする。
// 括弧を添えた形は、打った語の言い換えでなく補足なので、ライブ変換や最初の候補にはしない
const typeable = /^[ぁ-ゖー]+$/;
const words: string[] = [];
const line = (surface: string, readings: string[]) =>
  `${surface}\tCLASS PROPER_NOUN\t${readings.map((reading) => `READING ${reading} RARE SHORTENED`).join("\t")}`;
for (const { abbreviation, name } of pairs) {
  const short = (loanwords.get(abbreviation) ?? [spelled(abbreviation)]).filter(
    (reading) => typeable.test(reading),
  );
  const full = readings.get(name)!;
  if (short.length > 0) words.push(line(`${abbreviation}(${name})`, short));
  if (typeable.test(full)) words.push(line(`${name}(${abbreviation})`, [full]));
}

const lines = [
  "# Meltype 語の辞書: 英字の略語と正式名 (略語に正式名を、正式名に略語を括弧で添えた語)",
  "# 元データ: Wikidata (https://www.wikidata.org/)。略称 (P1813) か日本語の別名が英大文字の略語で、記事のある言語が 30 以上の項目の日本語のラベル",
  "# ライセンス: CC0 1.0 (https://creativecommons.org/publicdomain/zero/1.0/)。",
  "# 加工: 読みは Mozc の逆変換で作った。手で直さず、スクリプトを流して作り直す (tools/make-abbreviations.ts の先頭のコメント)",
  `# 日付: ${new Date().toISOString().slice(0, 10)}`,
  ...words,
];
writeFileSync(
  join(root, "dictionaries", "words", "abbreviations.txt"),
  lines.join("\n") + "\n",
);
console.log(
  `dictionaries/words/abbreviations.txt を作りました (${pairs.length} 組、${words.length} 語)`,
);
