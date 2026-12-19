// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { test } from "node:test";

const bot = fileURLToPath(
  new URL("./meltype-bot.ts", import.meta.url),
);

function parseIssue(body: string, labels = ["誤判定"]) {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), "meltype-bot-"));
  const eventPath = path.join(dir, "event.json");
  const outputPath = path.join(dir, "output.txt");

  try {
    fs.writeFileSync(
      eventPath,
      JSON.stringify({
        action: "edited",
        issue: {
          number: 123,
          body,
          state: "open",
          labels: labels.map((name) => ({ name })),
        },
      }),
    );

    execFileSync(process.execPath, [bot, "parse"], {
      env: {
        ...process.env,
        GITHUB_EVENT_PATH: eventPath,
        GITHUB_OUTPUT: outputPath,
        GITHUB_API_URL: "http://127.0.0.1:1",
        GITHUB_REPOSITORY: "test/test",
        GITHUB_TOKEN: "",
        BOT_DISPATCH_TOKEN: "",
      },
    });

    const result: Record<string, string> = {};
    const output = fs.readFileSync(outputPath, "utf8");

    for (const match of output.matchAll(
      /^(\w+)<<(EOF_\w+)\r?\n([\s\S]*?)\r?\n\2\r?$/gm,
    )) {
      result[match[1]!] = match[3]!;
    }

    return result;
  } finally {
    fs.rmSync(dir, { recursive: true, force: true });
  }
}

test("新しい変換報告を再現できる", () => {
  const result = parseIssue(`
### 入力した文字列

nihongowohanasu

### 実際の変換結果

にほんgoを話す

### 期待する変換結果

日本語を話す

### 問題が発生したタイミング

Space (変換)
`);

  assert.equal(result.action, "repro");
  assert.equal(result.issue, "123");
  assert.deepEqual(JSON.parse(result.repros!), [
    { keys: "nihongowohanasu", last: "space" },
  ]);
  assert.equal(result.reported, "にほんgoを話す");
  assert.equal(result.expected, "日本語を話す");
});

test("旧テンプレートの誤判定報告も再現できる", () => {
  const result = parseIssue(`
### 打ったもの

nihongo

### 出たもの

にほんgo

### 期待した結果

日本語

### 最後に押したキー

Enter (確定)
`);

  assert.equal(result.action, "repro");
  assert.deepEqual(JSON.parse(result.repros!), [
    { keys: "nihongo", last: "enter" },
  ]);
  assert.equal(result.reported, "にほんgo");
  assert.equal(result.expected, "日本語");
});

test("入力中の誤判定は確定せずに再現する", () => {
  const result = parseIssue(`
### 入力した文字列

nihongo

### 実際の変換結果

にほんgo

### 期待する変換結果

日本語

### 問題が発生したタイミング

入力中
`);

  assert.equal(result.action, "repro");
  assert.deepEqual(JSON.parse(result.repros!), [
    { keys: "nihongo", last: "none" },
  ]);
});

test("かなで入力された辞書追加要望は自動再現しない", () => {
  const result = parseIssue(`
### 入力した文字列

しゃおみ

### 実際の変換結果

_No response_

### 期待する変換結果

Xiaomi
`);

  assert.equal(result.action, "none");
});
