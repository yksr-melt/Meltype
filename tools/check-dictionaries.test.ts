// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { test } from "node:test";
import { fileURLToPath, pathToFileURL } from "node:url";
import { type Issue, checkDictionary } from "./check-dictionaries.ts";

const messages = (problems: Issue[]): string[] =>
  problems.map((p) => `${p.line}: ${p.message}`);

test("english-readable: 複数の語を置いた行でも、語ごとに重複を見る", () => {
  const { errors, warnings } = checkDictionary(
    "english-readable.txt",
    "open close\nopen # 注記\nclosed\n",
  );
  assert.deepEqual(errors, []);
  assert.deepEqual(messages(warnings), ["2: 「open」が 1 行目と重複"]);
});

test("english-readable: 同じ行を 2 度置くと語ごとに警告", () => {
  const { warnings } = checkDictionary(
    "english-readable.txt",
    "feature\nfeature\n",
  );
  assert.deepEqual(messages(warnings), ["2: 1 行目と同じ行"]);
});

test("ふつうの辞書は行全体で重複を見て、行末の # はコメント", () => {
  const { errors, warnings } = checkDictionary(
    "english.txt",
    "hello world # 注記\nhello world\nhello\n",
  );
  assert.deepEqual(errors, []);
  assert.deepEqual(messages(warnings), ["2: 1 行目と同じ行"]);
});

test("空白を含むパスに置いても辞書を検査する", () => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), "check dictionaries "));
  try {
    fs.mkdirSync(path.join(dir, "tools"));
    fs.mkdirSync(path.join(dir, "dictionaries", "tables"), { recursive: true });
    fs.copyFileSync(
      fileURLToPath(new URL("./check-dictionaries.ts", import.meta.url)),
      path.join(dir, "tools", "check-dictionaries.ts"),
    );
    fs.writeFileSync(
      path.join(dir, "dictionaries", "tables", "english-readable.txt"),
      "ab\n",
    );
    const run = spawnSync(
      process.execPath,
      [path.join(dir, "tools", "check-dictionaries.ts")],
      { encoding: "utf8" },
    );
    assert.equal(run.status, 1, run.stdout + run.stderr);
    assert.match(run.stdout, /辞書の形式: 1 ファイル、エラー 1、/);
  } finally {
    fs.rmSync(dir, { recursive: true, force: true });
  }
});

test("シンボリックリンク経由で起動しても辞書を検査する", () => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), "check-dictionaries-"));
  try {
    fs.mkdirSync(path.join(dir, "tools"));
    fs.mkdirSync(path.join(dir, "dictionaries", "tables"), { recursive: true });
    fs.copyFileSync(
      fileURLToPath(new URL("./check-dictionaries.ts", import.meta.url)),
      path.join(dir, "tools", "check-dictionaries.ts"),
    );
    fs.writeFileSync(
      path.join(dir, "dictionaries", "tables", "english-readable.txt"),
      "ab\n",
    );
    fs.symlinkSync(
      path.join(dir, "tools", "check-dictionaries.ts"),
      path.join(dir, "link.ts"),
    );
    const run = spawnSync(process.execPath, [path.join(dir, "link.ts")], {
      encoding: "utf8",
    });
    assert.equal(run.status, 1, run.stdout + run.stderr);
    assert.match(run.stdout, /辞書の形式: 1 ファイル、エラー 1、/);
  } finally {
    fs.rmSync(dir, { recursive: true, force: true });
  }
});

test("english: 日本語由来の節では行末のコメント・タブ・大文字はエラー (Core は # 以降も語として読み、空白でだけ区切り、小文字にしない)", () => {
  const { errors } = checkDictionary(
    "english.txt",
    "# --- 日本語由来の語 ---\nsushi ramen # 注記\n# 節の中のコメント行\ntofu\tmiso\nSake\n\nhello # 注記\nworld\tWide\n",
  );
  assert.deepEqual(messages(errors), [
    "2: 日本語由来の節では行末にコメントを書けない (Core は # 以降も日本語由来の語として読む)",
    "4: 日本語由来の節では語をタブ・全角空白・, で区切れない (Core は半角空白でだけ区切る)",
    "5: 日本語由来の節では大文字を使えない (Core は小文字にせずに読むので、小文字で引いても見つからない)",
  ]);
});

test("english: 日本語由来を含まない見出しの節は、ふつうの語として見る", () => {
  const { errors, warnings } = checkDictionary(
    "english.txt",
    "# --- 日本語辞書 (v2) の語と先頭が重なる英単語 ---\nhello # 注記\n# --- 技術用語 ---\nworld\tWide\n",
  );
  assert.deepEqual(errors, []);
  assert.deepEqual(warnings, []);
});

test("english-readable / english: 大文字小文字だけ違う語は、Core と同じく同じ語の重複として警告", () => {
  assert.deepEqual(checkDictionary("english-readable.txt", "open\nOpen\n"), {
    errors: [],
    warnings: [{ line: 2, message: "「open」が 1 行目と重複" }],
  });
  assert.deepEqual(checkDictionary("english.txt", "hello\nHello\n"), {
    errors: [],
    warnings: [{ line: 2, message: "「hello」が 1 行目と重複" }],
  });
});

test("contexts: : の前後の空白は問わない (Core は最初の : で分ける)", () => {
  const { errors } = checkDictionary(
    "contexts.txt",
    "あつい 暑い :気温\nあつい 暑い: 天気\nあつい 暑い:夏\nあつい　暑い\t:\t季節\n",
  );
  assert.deepEqual(errors, []);
});

test("contexts: 読み・候補・手がかりが揃わない行はエラー", () => {
  const { errors } = checkDictionary(
    "contexts.txt",
    "あつい 暑い 気温\nあつい : 気温\nあつい 暑い 熱い : 気温\nあつい 暑い :\n",
  );
  assert.deepEqual(messages(errors), [
    "1: 「読み 候補 : 手がかり …」の形でない",
    "2: 候補が無い",
    "3: 候補は 1 つだけ",
    "4: 手がかりが無い",
  ]);
});

test("propernouns: 大文字小文字だけ違う綴りはエラー (Core は先に出た綴りを正規形として表示する)", () => {
  const { errors } = checkDictionary(
    "propernouns-even-if-romaji.txt",
    "Uber Paypal Stripe\nPayPal\nIkea IKEA\n",
  );
  assert.deepEqual(messages(errors), [
    "2: 「paypal」が 1 行目と食い違う (「Paypal」と「PayPal」)",
    "3: 「ikea」が 3 行目と食い違う (「Ikea」と「IKEA」)",
  ]);
});

test("propernouns: 同じ綴りを繰り返すのは通す (Core の正規形は変わらない)", () => {
  const { errors, warnings } = checkDictionary(
    "propernouns-even-if-romaji.txt",
    "Chrome Firefox\nPayPal Chrome # 注記\nPayPal\n",
  );
  assert.deepEqual(errors, []);
  assert.deepEqual(warnings, []);
});

test("propernouns: ASCII の記号を含む語 (C++・.NET) は通し、Core が捨てる語 (全角空白で繋がる・英字を含まない) はエラー、, は Core と同じく区切り", () => {
  const { errors } = checkDictionary(
    "propernouns-even-if-romaji.txt",
    "Foo,Bar\nC++ .NET Notion+\nPayPal　Stripe ++\nGitHub, GitLab\n",
  );
  assert.deepEqual(messages(errors), [
    "3: 「PayPal　Stripe」が英字を含む ASCII の図形文字だけの語でない (Core は登録しない)",
    "3: 「++」が英字を含む ASCII の図形文字だけの語でない (Core は登録しない)",
  ]);
});

test("propernouns: 行頭・行末の全角空白はエラー (Core は全角空白で区切らず、その語を登録しない)。半角空白・タブは区切りなので通す", () => {
  const { errors } = checkDictionary(
    "propernouns-even-if-romaji.txt",
    "　ExampleBrand\nExampleOther　\n \tGitHub\tGitLab\n",
  );
  assert.deepEqual(messages(errors), [
    "1: 「　ExampleBrand」が英字を含む ASCII の図形文字だけの語でない (Core は登録しない)",
    "2: 「ExampleOther　」が英字を含む ASCII の図形文字だけの語でない (Core は登録しない)",
  ]);
});

test("propernouns: , 区切りでも大文字小文字だけ違う綴りはエラー", () => {
  const { errors } = checkDictionary(
    "propernouns-even-if-romaji.txt",
    "Paypal,Stripe\nPayPal\n",
  );
  assert.deepEqual(messages(errors), [
    "2: 「paypal」が 1 行目と食い違う (「Paypal」と「PayPal」)",
  ]);
});

test("english / english-readable / japanese: 全角空白は区切りでない (Core は全角空白で繋がった語を捨てる)", () => {
  assert.deepEqual(
    messages(checkDictionary("english.txt", "hello　world\n").errors),
    ["1: 「hello　world」が英字の語でない"],
  );
  assert.deepEqual(
    messages(checkDictionary("english-readable.txt", "open　close\n").errors),
    ["1: 「open　close」が 3 文字以上の英字の語でない"],
  );
  assert.deepEqual(
    messages(checkDictionary("japanese.txt", "kyou　ashita\n").errors),
    ["1: 「kyou　ashita」が小文字のローマ字でない"],
  );
});

test("english-readable: , は Core と同じく区切りで、語ごとに重複を見る", () => {
  const { errors, warnings } = checkDictionary(
    "english-readable.txt",
    "open,close\nclose\n",
  );
  assert.deepEqual(errors, []);
  assert.deepEqual(messages(warnings), ["2: 「close」が 1 行目と重複"]);
});

test("english: 日本語由来の節で全角空白・, で区切った語はエラー (Core は半角空白でだけ区切る)。行の前後の空白は問わない", () => {
  const { errors } = checkDictionary(
    "english.txt",
    "# --- 日本語由来の語 ---\nsushi,ramen\ntofu miso\u3000\nkana \tsake\n",
  );
  assert.deepEqual(messages(errors), [
    "2: 日本語由来の節では語をタブ・全角空白・, で区切れない (Core は半角空白でだけ区切る)",
  ]);
  const fullWidth = checkDictionary(
    "english.txt",
    "# --- 日本語由来の語 ---\nsushi\u3000ramen\n",
  );
  assert.ok(
    messages(fullWidth.errors).includes(
      "2: 日本語由来の節では語をタブ・全角空白・, で区切れない (Core は半角空白でだけ区切る)",
    ),
  );
});

test("起動したファイルの実体のパスを調べられないときは、検査せずにエラーで終わる", () => {
  // process.argv[1] を存在しないパスにして読み込み、起動判定ができない状況を作る
  const script = fileURLToPath(
    new URL("./check-dictionaries.ts", import.meta.url),
  );
  const missing = path.join(
    os.tmpdir(),
    "check-dictionaries-missing",
    "check-dictionaries.ts",
  );
  const code = `process.argv[1] = ${JSON.stringify(missing)}; await import(${JSON.stringify(pathToFileURL(script).href)});`;
  const run = spawnSync(process.execPath, ["--input-type=module", "-e", code], {
    encoding: "utf8",
  });
  assert.equal(run.status, 1, run.stdout + run.stderr);
  assert.match(run.stderr, /起動したファイル .* の実体のパスを調べられない/);
});

test("chemical-compounds: カタカナだけの名前は読みと一致させる (食い違っていると打っても引けない)", () => {
  const line = (reading: string, name: string): string =>
    `${reading}\t${name}\tC6H12\tMW\thttps://pubchem.ncbi.nlm.nih.gov/compound/8078\n`;
  assert.deepEqual(
    checkDictionary(
      "chemical-compounds.txt",
      line("しくろへきせん", "シクロヘキセン"),
    ),
    { errors: [], warnings: [] },
  );
  assert.deepEqual(
    messages(
      checkDictionary("chemical-compounds.txt", line("1へきてん", "1-ヘキセン"))
        .errors,
    ),
    ["1: 名前「1-ヘキセン」の読みは「1へきせん」"],
  );
  // 漢字を含む名前は、読みを機械的に作れないので検査しない。
  assert.deepEqual(
    checkDictionary(
      "chemical-compounds.txt",
      line("ふたるさんじめちる", "フタル酸ジメチル"),
    ),
    { errors: [], warnings: [] },
  );
});
