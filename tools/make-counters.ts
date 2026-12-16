// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
//
// Mozc の辞書 (src/data/dictionary_oss。IPAdic を含む) から、助数詞の読みの一覧 dictionaries/tables/counters.txt を作る。
// 日英の区切り (ReadingLattice.cs) で、数字の直後の読みを日本語の語にするのに使う。
//   node tools/make-counters.ts <mozc>/src/data/dictionary_oss > dictionaries/tables/counters.txt
// <mozc> は native/mozc/MOZC_COMMIT の版の Mozc。
// 数字の後ろで連濁・半濁音化した読み (3ぷん・1ぽん・1ぴき) は、JMdict にも readings.txt にも無い。
// 1 文字の読み (ぱ = 羽・ぴ = 匹) は英字の綴りとぶつかる (2pa・1pi) ので入れない。
// 表記に漢字を含む語だけを入れる。カタカナで書く単位 (ビット・ドル) は英字で打つと英単語 (8bit・100dollar) なので入れない。
import fs from "node:fs";
import path from "node:path";

const dir = process.argv[2]!;
const ids = new Set(
  fs
    .readFileSync(path.join(dir, "id.def"), "utf8")
    .split("\n")
    .filter((line) => line.includes("名詞,接尾,助数詞,"))
    .map((line) => line.split(" ")[0]!),
);
const readings = new Set<string>();
for (const file of fs
  .readdirSync(dir)
  .filter((f) => /^dictionary\d+\.txt$/.test(f))
  .sort()) {
  for (const line of fs
    .readFileSync(path.join(dir, file), "utf8")
    .split("\n")) {
    const [reading, left, , , surface] = line.split("\t");
    if (
      reading &&
      surface &&
      ids.has(left!) &&
      /^[ぁ-ゖー]{2,}$/.test(reading) &&
      /\p{Script=Han}/u.test(surface)
    )
      readings.add(reading);
  }
}

const out = [
  "# Meltype 助数詞の読みの一覧",
  "# 日英の区切りで、数字の直後の読みを日本語の語にする (30pungo の ぷん・1ponn の ぽん)。",
  "# Mozc の辞書 (src/data/dictionary_oss) の、品詞が助数詞で表記に漢字を含む語から tools/make-counters.ts で作成。",
  "# Mozc の辞書は IPAdic (mecab-ipadic-2.7.0-20070801) を含む。ライセンスは Mozc の src/data/dictionary_oss/README.txt にある。",
  ...[...readings].sort(),
];
process.stdout.write(out.join("\n") + "\n");
