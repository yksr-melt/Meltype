// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

import assert from "node:assert/strict";
import { test } from "node:test";
import { toWordDictionary } from "./to-word-dictionary.ts";

test("表記と CLASS の組で 1 行にまとめ、英字の語には SPELLING を付ける", () => {
  assert.equal(
    toWordDictionary(
      "# 見出し\nあまぞん\tAmazon\tPROPER_NOUN\nあまぞん\tアマゾン\tNOUN\nあまぞーん\tAmazon\tPROPER_NOUN\nあし\t足\tNOUN\nたり\t足\tPROPER_NOUN\n",
    ),
    [
      "# 見出し",
      "Amazon\tCLASS PROPER_NOUN\tSPELLING amazon\tREADING あまぞん\tREADING あまぞーん",
      "アマゾン\tCLASS NOUN\tREADING あまぞん",
      "足\tCLASS NOUN\tREADING あし",
      "足\tCLASS PROPER_NOUN\tREADING たり",
      "",
    ].join("\n"),
  );
});

test("記号には SPELLING を付けない", () => {
  assert.equal(
    toWordDictionary("ねむい\t(-_-)zzz\tSYMBOL\n"),
    "(-_-)zzz\tCLASS SYMBOL\tREADING ねむい\n",
  );
});

test("同じ読みの表記の順を保つよう行を並べ、コメントは直後にあった語の前に残す", () => {
  // くる の 来る を いらっしゃる より前にするため、いらっしゃる の行を 来る の後ろに動かす
  assert.equal(
    toWordDictionary(
      "# 敬語\nいく\t行く\tVERB_IKU\nいく\tいらっしゃる\tVERB_GOZARU\n# 来る\nくる\t来る\tVERB_KURU\nくる\tいらっしゃる\tVERB_GOZARU\n",
    ),
    [
      "# 敬語",
      "行く\tCLASS VERB_IKU\tREADING いく",
      "# 来る",
      "来る\tCLASS VERB_KURU\tREADING くる",
      "いらっしゃる\tCLASS VERB_GOZARU\tREADING いく\tREADING くる",
      "",
    ].join("\n"),
  );
});

test("読みによって順が逆になる語は、最初に出た順に並べる", () => {
  assert.equal(
    toWordDictionary(
      "なみだ\t😢\tSYMBOL\nなみだ\t😭\tSYMBOL\nなき\t😭\tSYMBOL\nなき\t😢\tSYMBOL\n",
    ),
    "😢\tCLASS SYMBOL\tREADING なみだ\tREADING なき\n😭\tCLASS SYMBOL\tREADING なみだ\tREADING なき\n",
  );
});

test("正式名称に略称の読みを付け、通常読みとの重複では SHORTENED を外す", () => {
  const formalReading =
    "えきかせきゆがすほう\t液化石油ガスの保安の確保及び取引の適正化に関する法律\tPROPER_NOUN";
  const shortenedReading =
    "えきせきほう\t液化石油ガスの保安の確保及び取引の適正化に関する法律\tPROPER_NOUN\tSHORTENED";
  const ordinaryReading =
    "えきせきほう\t液化石油ガスの保安の確保及び取引の適正化に関する法律\tPROPER_NOUN";
  const expected =
    "液化石油ガスの保安の確保及び取引の適正化に関する法律\tCLASS PROPER_NOUN\tREADING えきかせきゆがすほう\tREADING えきせきほう\n";

  assert.equal(
    toWordDictionary(
      [formalReading, shortenedReading, ordinaryReading, ""].join("\n"),
    ),
    expected,
  );
  assert.equal(
    toWordDictionary(
      [formalReading, ordinaryReading, shortenedReading, ""].join("\n"),
    ),
    expected,
  );
});

test("「読み<Tab>表記<Tab>CLASS」でない行はエラー", () => {
  assert.throws(
    () => toWordDictionary("あし\t足\n"),
    /読み<Tab>表記<Tab>CLASS/,
  );
});
