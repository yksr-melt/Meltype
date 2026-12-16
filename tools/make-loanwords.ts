// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
//
// JMdict (EDRDG、CC BY-SA 4.0) から、英字で書く語 (Ｌｉｎｕｘ、ＧＨＱ) とそのカタカナの読みの表
// dictionaries/words/loanwords.txt を作る。リナックス を変換したとき、候補に Linux を出すのに使う。
//   node tools/make-loanwords.ts JMdict_e.xml | node tools/to-word-dictionary.ts > dictionaries/words/loanwords.txt
import fs from "node:fs";

const xml = fs.readFileSync(process.argv[2]!, "utf8");
const toHiragana = (s: string): string =>
  s.replace(/[ァ-ヶ]/g, (c) => String.fromCharCode(c.charCodeAt(0) - 0x60));
// 全角の英数字・記号を半角に
const toHalfWidth = (s: string): string =>
  s.replace(/[！-～]/g, (c) => String.fromCharCode(c.charCodeAt(0) - 0xfee0));

/** JMdict の品詞 (&n; など) から CLASS。英字で書く語は名詞か固有名詞かサ変名詞だけ。 */
function classOf(pos: Set<string>): string {
  if (pos.has("vs")) return "SURU_NOUN";
  if (pos.has("n-pr")) return "PROPER_NOUN";
  return "NOUN";
}

// 読み → [表記, CLASS] (エントリーの順)。同じ表記の別のエントリー (I: 私 / 1) は、最初のエントリーの CLASS にする
const classes = new Map<string, string>();
const lines = new Map<string, string[]>();
for (const match of xml.matchAll(/<entry>([\s\S]*?)<\/entry>/g)) {
  const entry = match[1]!;
  // 英字 (と数字・. + & -) だけで書く書き方。空白や ・ の入るもの、まれな書き方 (&rK; など) は除く。
  const spellings = [...entry.matchAll(/<k_ele>([\s\S]*?)<\/k_ele>/g)]
    .filter((m) => !/<ke_inf>/.test(m[1]!))
    .map((m) => toHalfWidth(m[1]!.match(/<keb>(.*?)<\/keb>/)![1]!))
    .filter((k) => /^[A-Za-z0-9.+&-]+$/.test(k) && /[A-Za-z]/.test(k));
  if (spellings.length === 0) continue;
  // 読みはカタカナのものだけ (ベースろくじゅうよん のような数字の読みは除く)。まれな読み (&rk;) も除く。
  const readings = [...entry.matchAll(/<r_ele>([\s\S]*?)<\/r_ele>/g)]
    .filter((m) => !/<re_inf>/.test(m[1]!))
    .map((m) => m[1]!.match(/<reb>(.*?)<\/reb>/)![1]!.replace(/・/g, ""))
    .filter((r) => /^[ァ-ヶー]+$/.test(r))
    .map(toHiragana);
  const wordClass = classOf(
    new Set([...entry.matchAll(/<pos>&(.*?);<\/pos>/g)].map((m) => m[1]!)),
  );
  for (const s of spellings)
    if (readings.length > 0 && !classes.has(s)) classes.set(s, wordClass);
  for (const reading of readings) {
    const list = lines.get(reading) ?? [];
    for (const s of spellings) if (!list.includes(s)) list.push(s);
    lines.set(reading, list);
  }
}

const out = [
  "# Meltype 英字で書く語の候補。リナックス → Linux、じーえいちきゅー → GHQ",
  "# JMdict (Electronic Dictionary Research and Development Group) の英字で書く語から tools/make-loanwords.ts で作成。CLASS は JMdict の品詞から付けた。",
  "# JMdict は Creative Commons Attribution-ShareAlike 4.0 (CC BY-SA 4.0) で公開されている: https://www.edrdg.org/edrdg/licence.html",
  ...[...lines]
    .sort(([a], [b]) => (a < b ? -1 : a > b ? 1 : 0))
    .flatMap(([r, list]) => list.map((s) => `${r}\t${s}\t${classes.get(s)}`)),
];
process.stdout.write(out.join("\n") + "\n");
