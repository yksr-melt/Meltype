// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
//
// JMdict (EDRDG、CC BY-SA 4.0) から、英字の略語と日本語の正式名を括弧で添えた語の辞書 dictionaries/words/abbreviations.txt を作る
// (なとー → NATO(北大西洋条約機構)、きたたいせいようじょうやくきこう → 北大西洋条約機構(NATO) の候補)。
//   node tools/make-abbreviations.ts JMdict_e.xml
// 日本語の辞書が載せている略語と正式名だけにするため、略語も正式名も JMdict の見出しから取る。
// 組にするのは、次をすべて満たすもの。
// - 正式名の見出しの英訳に、略語がそのまま並んでいる (北大西洋条約機構: North Atlantic Treaty Organization; NATO)
// - 略語も英字の見出しとして載っている (ＮＡＴＯ)
// - 略語の見出しと正式名の見出しに、同じ英語の正式名の英訳があり、略語がその頭字になっている。
//   英訳に略語が並んでいるだけの語 (大丈夫: all right; OK) は、略語の言い換えでなく意味の近い語なので
// - 正式名の見出しが、それ自体は略語でない (国緊隊 は 国際緊急援助隊 の略語で、JICA の正式名ではない)
import { readFileSync, writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const xml = readFileSync(process.argv[2]!, "utf8");
// 全角の英数字・記号を半角に (ＮＡＴＯ → NATO)
const toHalfWidth = (s: string): string =>
  s.replace(/[！-～]/g, (c) => String.fromCharCode(c.charCodeAt(0) - 0xfee0));
const toHiragana = (s: string): string =>
  s.replace(/[ァ-ヶ]/g, (c) => String.fromCharCode(c.charCodeAt(0) - 0x60));
const tags = (body: string, tag: string): string[] =>
  [...body.matchAll(new RegExp(`<${tag}>([^<]*)</${tag}>`, "g"))].map(
    (m) => m[1]!,
  );

interface Entry {
  /** 表記。当て字・まれな書き方など、印 (ke_inf) の付いた表記 (英吉利) は除く */
  surfaces: string[];
  /** 表記 → 読み (ひらがな)。印 (re_inf) の付いた読みは除く */
  readings: (surface: string) => string[];
  glosses: string[];
  /** 名詞 (&n;・&n-pr;) の語義があるか */
  noun: boolean;
  /** 語義の数 */
  senses: number;
  /** 略語の印 (&abbr;) があるか */
  abbreviated: boolean;
  /** よく使う語の印 (ke_pri・re_pri。ichi1・news1 など) があるか */
  common: boolean;
}
const entries: Entry[] = [];
for (const [, body] of xml.matchAll(/<entry>([\s\S]*?)<\/entry>/g)) {
  const surfaces = [...body!.matchAll(/<k_ele>([\s\S]*?)<\/k_ele>/g)]
    .filter(([, k]) => !k!.includes("<ke_inf>"))
    .map(([, k]) => toHalfWidth(tags(k!, "keb")[0]!));
  const rs = [...body!.matchAll(/<r_ele>([\s\S]*?)<\/r_ele>/g)]
    .filter(
      ([, r]) => !r!.includes("<re_inf>") && !r!.includes("<re_nokanji/>"),
    )
    .map(([, r]) => ({
      // 英字を 1 字ずつ読む読みは中黒で区切ってある (ダブリュー・エイチ・オー) ので、中黒を外す
      reading: toHiragana(tags(r!, "reb")[0]!).replaceAll("・", ""),
      only: tags(r!, "re_restr").map(toHalfWidth),
    }));
  entries.push({
    surfaces,
    readings: (surface) =>
      rs
        .filter(({ only }) => only.length === 0 || only.includes(surface))
        .map(({ reading }) => reading),
    glosses: tags(body!, "gloss").map((g) => g.trim()),
    noun: /<pos>&n(-pr)?;<\/pos>/.test(body!),
    senses: (body!.match(/<sense>/g) ?? []).length,
    abbreviated: body!.includes("<misc>&abbr;</misc>"),
    common: /<(ke|re)_pri>/.test(body!),
  });
}

const isAbbreviation = (s: string): boolean => /^[A-Z]{2,6}$/.test(s);
// 英訳の正式名。括弧の説明を外して小文字にし、2 語以上のものだけ (略語の言い換えは 1 語にならない)
const fullNames = (entry: Entry): string[] =>
  entry.glosses
    .map((g) =>
      g
        .toLowerCase()
        .replace(/\s*\(.*?\)\s*/g, " ")
        .trim(),
    )
    .filter((g) => g.includes(" "));
// 略語が正式名の頭字か。先頭の字がそろい、略語の字が正式名に順に現れる (deoxyribonucleic acid → DNA)
const isInitialism = (abbreviation: string, fullName: string): boolean => {
  const letters = fullName.replace(/[^a-z]/g, "");
  let i = 0;
  for (const c of abbreviation.toLowerCase()) {
    i = letters.indexOf(c, i);
    if (i < 0) return false;
    i++;
  }
  return letters[0] === abbreviation[0]!.toLowerCase();
};

// 略語 → 読みと英訳の正式名 (同じ略語の見出しが 2 つあれば合わせる)。
// 略語も正式名も名詞の見出しだけ。副詞・句の略語 (ASAP・RIP) を英訳に持つ語は、言い換えの句 (なる早・安らかに眠れ) なので
const abbreviations = new Map<
  string,
  { readings: Set<string>; names: Set<string>; senses: number }
>();
for (const entry of entries.filter((e) => e.noun))
  for (const surface of entry.surfaces.filter(isAbbreviation)) {
    const a = abbreviations.get(surface) ?? {
      readings: new Set<string>(),
      names: new Set<string>(),
      senses: 0,
    };
    a.senses += entry.senses;
    for (const r of entry.readings(surface)) a.readings.add(r);
    for (const n of fullNames(entry)) a.names.add(n);
    abbreviations.set(surface, a);
  }

// [略語, 正式名, 正式名の読み, 正式名がよく使う語なら "common"]。正式名は、見出しの最初の表記で、漢字かカタカナを含み英字を含まないもの
type Pair = [string, string, string, string];
const pairs: Pair[] = [];
for (const entry of entries) {
  const name = entry.surfaces[0];
  if (
    !entry.noun ||
    entry.abbreviated ||
    !name ||
    /[A-Za-z]/.test(name) ||
    !/[\p{Script=Han}\p{Script=Katakana}]/u.test(name)
  )
    continue;
  const reading = entry.readings(name)[0];
  if (!reading) continue;
  const names = fullNames(entry);
  for (const abbreviation of new Set(entry.glosses.filter(isAbbreviation))) {
    const a = abbreviations.get(abbreviation);
    if (a && names.some((n) => a.names.has(n) && isInitialism(abbreviation, n)))
      pairs.push([abbreviation, name, reading, entry.common ? "common" : ""]);
  }
}

// 同じ組を 1 つに (同じ正式名の見出しが 2 つある語) して、略語・正式名の順に並べる
const sorted = [...new Set(pairs.map((p) => p.join("\t")))]
  .sort()
  .map((s) => s.split("\t") as Pair);
// 略語の見出しに語義が 2 つ以上ある略語 (BS: 放送衛星・衛星放送、COD: 代金引換・化学的酸素要求量) は、
// 日本語でどの意味の略語か決められないので、どちらの向きも出さない。
// 1 つの略語に正式名が 2 つ以上ある向き (ADHD: 注意欠如多動症・注意欠陥多動性障害) と、
// 1 つの正式名に略語が 2 つ以上ある向き (性病: STD・VD) も、どれを添えるか決められないので出さない
const tally = (keys: string[]) => {
  const counts = new Map<string, number>();
  for (const k of keys) counts.set(k, (counts.get(k) ?? 0) + 1);
  return counts;
};
const namesOf = tally(sorted.map(([a]) => a));
const abbreviationsOf = tally(sorted.map(([, n]) => n));

// 読みは、変換で打てるひらがな (と ー) だけのもの。
// 読みは SHORTENED (ライブ変換で出さず、Space の候補の後ろにだけ出す。Mozc に渡さない) と RARE (日英の判定で重い語にし、読みで文節をまとめない) にする。
// 括弧を添えた形は、打った語の言い換えでなく補足なので、ライブ変換や最初の候補にはしない
const typeable = /^[ぁ-ゖー]+$/;
const line = (surface: string, readings: string[]) =>
  `${surface}\tCLASS PROPER_NOUN\t${readings.map((reading) => `READING ${reading} RARE SHORTENED`).join("\t")}`;
const words: string[] = [];
// 正式名に略語を添える向きは、正式名がよく使う語 (広報(PR)・人事(HR)) なら出さない。
// 括弧を添えた形は Space の候補の 2 番目に出るので、ふつうの語として打つ人に Mozc の 2 番目の候補 (公報) より前に出てしまう
for (const [abbreviation, name, reading, common] of sorted) {
  const a = abbreviations.get(abbreviation)!;
  if (a.senses !== 1) continue;
  const short = [...a.readings].filter((r) => typeable.test(r));
  if (namesOf.get(abbreviation) === 1 && short.length > 0)
    words.push(line(`${abbreviation}(${name})`, short));
  if (!common && abbreviationsOf.get(name) === 1 && typeable.test(reading))
    words.push(line(`${name}(${abbreviation})`, [reading]));
}
if (!words.includes(line("NATO(北大西洋条約機構)", ["なとー"])))
  throw new Error("NATO(北大西洋条約機構) がありません");

const root = join(dirname(fileURLToPath(import.meta.url)), "..");
const lines = [
  "# Meltype 語の辞書: 英字の略語と正式名 (略語に正式名を、正式名に略語を括弧で添えた語)",
  "# JMdict (Electronic Dictionary Research and Development Group) の英字の略語の見出しと、それを英訳に持つ正式名の見出しから tools/make-abbreviations.ts で作成。",
  "# JMdict は Creative Commons Attribution-ShareAlike 4.0 (CC BY-SA 4.0) で公開されている: https://www.edrdg.org/edrdg/licence.html",
  ...words,
];
writeFileSync(
  join(root, "dictionaries", "words", "abbreviations.txt"),
  lines.join("\n") + "\n",
);
console.log(
  `dictionaries/words/abbreviations.txt を作りました (${sorted.length} 組、${words.length} 語)`,
);
