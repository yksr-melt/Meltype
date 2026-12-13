// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
//
// SCOWL (Spell Checker Oriented Word Lists、Kevin Atkinson) から、よく使う英単語の一覧 dictionaries/tables/english-words.txt を作る。
// 全 OS で、英単語 (meeting) を知るのに使う。
//   node tools/make-english-words.ts <SCOWL の final フォルダー> > dictionaries/tables/english-words.txt
// SCOWL は http://wordlist.aspell.net/ (scowl-2020.12.07.zip)。大きさ 35 まで (よく使う語) の english / american は全部使う。
// 大きさ 80 まで (あまり使わない語: interrobang) は、日本語を打つつもりで打つことがまず無い語だけを足す。
import fs from "node:fs";
import path from "node:path";

const dir = process.argv[2]!;

function read(size: number): string[] {
  const words: string[] = [];
  for (const kind of ["english-words", "american-words"]) {
    const file = path.join(dir, `${kind}.${size}`);
    if (!fs.existsSync(file)) continue;
    // SCOWL のファイルは Latin-1
    for (const line of fs.readFileSync(file, "latin1").split(/\r?\n/)) {
      const word = line.trim();
      // 小文字の英字だけ (固有名詞・所有格の 's・アクセント付きは除く)。1 文字は除く。
      if (/^[a-z]{2,}$/.test(word)) words.push(word);
    }
  }
  return words;
}

// ローマ字として最後まで読める綴りか (ん・っ も含む)。あまり使わない語のうち、読める語 (la・sake) は日本語を打ったときに英語に割れる
const vowels = "aeiou";
const syllables = new Set([
  ...vowels,
  ...[
    "",
    ..."kgsztdnhbpmyrwfjvlxqc",
    "ky",
    "gy",
    "sh",
    "sy",
    "ch",
    "cy",
    "ty",
    "dy",
    "ts",
    "ny",
    "hy",
    "by",
    "py",
    "my",
    "ry",
    "jy",
    "zy",
    "th",
    "dh",
    "fy",
    "vy",
    "wh",
    "xy",
    "ly",
    "xts",
    "lts",
    "tw",
    "dw",
    "kw",
    "gw",
    "qu",
  ].flatMap((c) => [...vowels].map((v) => c + v)),
]);
function readsAsRomaji(word: string): boolean {
  const reached = [true, ...Array<boolean>(word.length).fill(false)];
  for (let i = 0; i < word.length; i++) {
    if (!reached[i]) continue;
    for (let length = 1; length <= 4; length++)
      if (syllables.has(word.slice(i, i + length))) reached[i + length] = true;
    // ん (n の後ろが母音・y でない、nn)・っ (子音を 2 回)
    if (
      word[i] === "n" &&
      (i + 1 === word.length || !(vowels + "y").includes(word[i + 1]!))
    )
      reached[i + 1] = true;
    if (word.startsWith("nn", i)) reached[i + 2] = true;
    if (word[i] === word[i + 1] && !(vowels + "n").includes(word[i]!))
      reached[i + 1] = true;
  }
  return reached[word.length]!;
}

const words = new Set([10, 20, 35].flatMap(read));
// よく使う語の、前か後ろを欠いた綴り
const parts = new Set(
  [...words].flatMap((word) =>
    [...word].flatMap((_, i) =>
      i === 0 ? [] : [word.slice(i), word.slice(0, i)],
    ),
  ),
);
for (const word of [40, 50, 55, 60, 70, 80].flatMap(read)) {
  // 短い語 (6 文字まで) は日本語の綴りの一部と重なりやすい。よく使う語の前後を欠いた綴り (function の unction) は、
  // よく使う語を打ったときに区切りを誤らせる (かな入力の f は は なので は + unction に割れた)
  if (word.length >= 7 && !readsAsRomaji(word) && !parts.has(word))
    words.add(word);
}

const out = [
  "# Meltype よく使う英単語",
  "# SCOWL (Spell Checker Oriented Word Lists) の大きさ 80 までの english / american から tools/make-english-words.ts で作成 (大きさ 40 からは絞って足す)。",
  "# Copyright 2000-2018 by Kevin Atkinson",
  "#   Permission to use, copy, modify, distribute and sell these word lists, the associated scripts, the output created from the scripts,",
  "#   and its documentation for any purpose is hereby granted without fee, provided that the above copyright notice appears in all copies and",
  "#   that both that copyright notice and this permission notice appear in supporting documentation. Kevin Atkinson makes no representations",
  '#   about the suitability of this array for any purpose. It is provided "as is" without express or implied warranty.',
  "# 詳しくは THIRD-PARTY-NOTICES.md (SCOWL の Copyright ファイルの全文)。",
  ...[...words].sort(),
];
process.stdout.write(out.join("\n") + "\n");
console.error(`${words.size} 語`);
