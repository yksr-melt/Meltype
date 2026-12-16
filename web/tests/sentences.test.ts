/* SPDX-License-Identifier: GPL-3.0-or-later */
/* Copyright (C) 2026 Meltype Contributors */

import assert from "node:assert/strict";
import { describe, it } from "node:test";

import {
  parse,
  type Files,
  readFiles,
  relativePath,
  renderToJS,
  sentenceId,
} from "../scripts/make-sentences.ts";

describe("お手本の txt", () => {
  it("今のお手本は読める", () => {
    const dir = relativePath("../sentences/");
    const files = readFiles(dir);
    const result = parse(files);
    assert.equal(result.type, "ok");
    assert.deepEqual(
      result.kinds.map((kind) => kind.id),
      ["plain", "formal", "chat", "mixed"],
    );
    assert.ok(result.sentences.length > 0);
  });

  it("文と読みから id を作るので、直すと別の文になる", () => {
    const [a] = parseShouldSucceed("種類: ふつう\nあめ。|あめ。\n").sentences;
    const [b] = parseShouldSucceed("種類: ふつう\n雨。|あめ。\n").sentences;
    assert.equal(a?.id, sentenceId("あめ。", "あめ。"));
    assert.notEqual(a?.id, b?.id);
  });
  it("打てない読みは拒否する", () => {
    parseShouldFail(" 雨|雨");
  });

  it("「！？〜...」を読みに書ける", () => {
    const parsed = parseShouldSucceed(
      "種類: x\nまじ！？|まじ！？\n 出さない:まあいいか…|まあいいか…\nまあいいか...|まあいいか...\nえ〜、ほんとに？|えー、ほんとに？\n",
    );
    assert.equal(parsed.sentences.length, 4);
    for (const sentence of [
      "まあいいか…",
      "まあいいか。。。",
      "え~",
      "ほんとに?",
    ])
      parseShouldFail(`種類: x\n${sentence}|${sentence}`);
  });

  it("「出さない:」を付けた文も id を引けるように残す", async () => {
    const parsed = parse([
      ["1-plain.txt", "種類: ふつう\n出さない:雨。|あめ。\n雪。|ゆき。\n"],
    ]);
    assert.equal(parsed.type, "ok");
    assert.deepEqual(
      parsed.sentences.map((s) => [s.text, s.retired]),
      [
        ["雨。", true],
        ["雪。", false],
      ],
    );
    // 集めたデータの書き出しと検査 (src/typing.js) は、出さない文も id で引く
    const generated = await import(
      `data:text/javascript,${encodeURIComponent(renderToJS(parsed))}`
    );
    assert.deepEqual(generated.sentenceById(sentenceId("雨。", "あめ。")), {
      kind: "plain",
      id: sentenceId("雨。", "あめ。"),
      text: "雨。",
      reading: "あめ。",
      retired: true,
    });
    assert.match(
      parseShouldFail("種類: ふつう\n出さない:雨。|あめ。\n").errors.join("\n"),
      /出す文が 1 つもありません/,
    );
  });

  it("間違いは行番号付きでまとめて知らせる", () => {
    assert.deepStrictEqual(
      parseShouldFail(
        "種類: ふつう\n# コメント\n雨。|あめ\n雨|Ame\n雨\n雨。|あめ。\n雪。|あめ。\n",
      ).errors,
      [
        "1-plain.txt:3: 文と読みで「。」の数が違います",
        "1-plain.txt:4: 読みは、ひらがなと「ー、。！？〜...「」（）」(英語の部分は英小文字・数字・「-」・空白) だけで書いてください",
        "1-plain.txt:5: 「表示する文|読み」の形にしてください",
        "1-plain.txt:7: 同じ読みの文が 1-plain.txt:6 にあります",
      ],
    );
    const shouldFailForFilename = parse([
      ["plain.txt", "種類: ふつう\nあ|読めない文字\n"],
    ]);
    assert.equal(shouldFailForFilename.type, "error");
    assert.ok(
      shouldFailForFilename.errors.some((e) => e.includes("ファイル名")),
    );
    assert.match(parseShouldFail("あ|あ\n").errors.join("\n"), /種類: 表示名/);
  });
});

function parseResult(content: string) {
  const files: Files = [["1-plain.txt", content]];
  return parse(files);
}
function parseShouldSucceed(content: string) {
  const parsed = parseResult(content);
  assert.equal(parsed.type, "ok");
  return parsed;
}
function parseShouldFail(content: string) {
  const parsed = parseResult(content);
  assert.equal(parsed.type, "error");
  return parsed;
}
