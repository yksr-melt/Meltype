// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
//
// Pull Request のチェック (.github/workflows/core.yml・pr-expectations.yml) の補助。結果は GitHub の「Summary」に表で出す。
//   node pr-checks.ts cases <出力ファイル>        … Pull Request の「期待する打鍵と変換」から、確かめる例を集める
//   node pr-checks.ts expect <結果の JSON>        … 例の結果を表にし、外れがあれば失敗
//   node pr-checks.ts compare <main の JSON> <Pull Request の JSON> [変わった例の出力]  … 精度の例 (--accuracy) を比べ、新しく外れた例があれば失敗。
//                                                                                     結果が変わった例も出す (期待の無い例が変わっても失敗にはしない)
import fs from "node:fs";
import * as v from "valibot";
import { cell, codeCell as code } from "./markdown.ts";

const PullRequestEvent = v.object({
  pull_request: v.optional(
    v.object({ body: v.optional(v.nullable(v.string())) }),
  ),
});
/** --expect の結果の JSON の 1 件。 */
const ExpectResult = v.object({
  ok: v.boolean(),
  typed: v.string(),
  expected: v.string(),
  actual: v.string(),
  kind: v.string(),
});
/** --accuracy の結果の JSON の 1 件。ok は期待のある例だけが持つ (期待の無い例は null)。 */
const AccuracyCase = v.object({
  key: v.string(),
  kind: v.picklist(["quality", "report", "word"]),
  typed: v.nullable(v.string()),
  expected: v.nullable(v.string()),
  actual: v.string(),
  ok: v.nullable(v.boolean()),
  detail: v.string(),
});
type AccuracyCase = v.InferOutput<typeof AccuracyCase>;
const AccuracyResult = v.object({
  pass: v.number(),
  total: v.number(),
  cases: v.array(AccuracyCase),
});
type AccuracyResult = v.InferOutput<typeof AccuracyResult>;

const summary = (text: string) =>
  fs.appendFileSync(
    process.env.GITHUB_STEP_SUMMARY ?? "/dev/stdout",
    text + "\n",
  );

function cases(output: string) {
  // GITHUB_EVENT_PATH は Actions が必ず設定する。無ければ readFileSync が例外を投げる
  const event = v.parse(
    PullRequestEvent,
    JSON.parse(
      fs.readFileSync(process.env.GITHUB_EVENT_PATH as string, "utf8"),
    ),
  );
  const body = event.pull_request?.body ?? "";
  const list: { typed: string; expected: string }[] = [];

  // 「## 期待する打鍵と変換」の下の「入力 → 期待」の行
  // 「## 確かめること」は改名前の見出し (#2165)。改名前に開いた PR の本文がこの見出しのままなので、
  // 読まないと例が 0 個になり、確かめずに成功する。開いている PR の本文を書き換え終えたら消す
  const section =
    body
      .split(/^##\s*(?:期待する打鍵と変換|確かめること)\s*$/m)[1]
      ?.split(/^##\s/m)[0] ?? "";
  for (const line of section.split("\n")) {
    const match = line
      .replace(/^\s*[-*]\s*/, "")
      .match(/^(.+?)\s*(?:→|->)\s*(.+)$/);
    if (!match || line.trim().startsWith("<!--")) continue;
    // 正規表現の 2 つのグループは、一致したときは必ず値がある
    list.push({
      typed: match[1]!.replace(/`/g, "").trim(),
      expected: match[2]!.replace(/`/g, "").trim(),
    });
  }

  fs.writeFileSync(
    output,
    list.map((c) => `${c.typed}\t${c.expected}`).join("\n") + "\n",
  );
  fs.appendFileSync(
    process.env.GITHUB_OUTPUT ?? "/dev/null",
    `count=${list.length}\n`,
  );
  console.log(`確かめる例: ${list.length} 個`);
}

function expect(resultFile: string) {
  const results = v.parse(
    v.array(ExpectResult),
    JSON.parse(fs.readFileSync(resultFile, "utf8")),
  );
  const failed = results.filter((r) => !r.ok).length;
  summary(`## 期待する打鍵と変換の再現 ${failed === 0 ? "✅" : "❌"}\n`);
  summary(
    "| | 入力 | 期待 | Pull Request の結果 | 比べ方 |\n|---|---|---|---|---|",
  );
  results.forEach((r) =>
    summary(
      `| ${r.ok ? "✅" : "❌"} | ${code(r.typed)} | ${cell(r.expected)} | ${cell(r.actual)} | ${cell(r.kind)} |`,
    ),
  );
  if (failed > 0) {
    // 本文由来の値を含むので、行頭を ❌ にして改行を消し、ワークフローコマンド (::…) として読まれないようにする
    const line = (text: unknown) =>
      String(text ?? "").replace(/\r\n|[\r\n]/g, " ");
    for (const r of results.filter((r) => !r.ok)) {
      console.error(
        line(
          `❌ ${r.typed} → 期待: ${r.expected} / 結果: ${r.actual} (${r.kind})`,
        ),
      );
    }
    console.error(`${failed} 個の例が期待どおりになりませんでした`);
    process.exitCode = 1;
  }
}

function compare(
  baseFile: string,
  prFile: string,
  changesFile: string | undefined,
) {
  const pr = v.parse(
    AccuracyResult,
    JSON.parse(fs.readFileSync(prFile, "utf8")),
  );
  // ファイルが無いのは main をビルドできなかったときだけ (core.yml)。壊れた JSON などは失敗にする (#1842)
  const baseText = readIfExists(baseFile);
  const base =
    baseText === null ? null : v.parse(AccuracyResult, JSON.parse(baseText));
  const baseCases = new Map(
    (base?.cases ?? []).map((c): [string, AccuracyCase] => [c.key, c]),
  );
  const broken = pr.cases.filter(
    (c) => c.ok === false && baseCases.get(c.key)?.ok === true,
  );
  const fixed = pr.cases.filter(
    (c) => c.ok === true && baseCases.get(c.key)?.ok === false,
  );
  const added = base
    ? pr.cases.filter((c) => c.ok !== null && !baseCases.has(c.key))
    : [];
  const addedFailing = added.filter((c) => c.ok === false);
  const rate = (r: AccuracyResult) =>
    `${r.pass}/${r.total} (${((r.pass / r.total) * 100).toFixed(1)}%)`;

  summary(
    `## 精度の比較 ${broken.length + addedFailing.length === 0 ? "✅" : "❌"}\n`,
  );
  summary(
    `| | 正解した例 |\n|---|---|\n| main | ${base ? rate(base) : "(比べられません)"} |\n| Pull Request | ${rate(pr)} |\n`,
  );
  const list = (title: string, items: AccuracyCase[]) => {
    if (items.length === 0) return;
    summary(`### ${title} (${items.length})\n`);
    for (const c of items.slice(0, 50)) summary(`- ${cell(c.detail)}`);
    if (items.length > 50) summary(`- …ほか ${items.length - 50} 個`);
    summary("");
  };
  list("❌ 新しく外れた例", broken);
  list("❌ 新しく足した例で外れたもの", addedFailing);
  list("✅ 直った例", fixed);
  list(
    "➕ 新しく足した例",
    added.filter((c) => c.ok === true),
  );
  if (base) changes(baseCases, pr, changesFile);
  if (broken.length + addedFailing.length > 0) {
    console.error(
      `新しく外れた例が ${broken.length + addedFailing.length} 個あります`,
    );
    process.exitCode = 1;
  }
}

/** 両方にある例のうち、正解・不正解は変わらずに結果が変わったもの (参考)。 */
function changes(
  baseCases: Map<string, AccuracyCase>,
  pr: AccuracyResult,
  changesFile: string | undefined,
) {
  const changed = pr.cases
    .flatMap((c) => {
      const before = baseCases.get(c.key);
      return before && before.ok === c.ok && before.actual !== c.actual
        ? [{ key: c.key, before: before.actual, now: c.actual }]
        : [];
    })
    .sort((x, y) => x.key.localeCompare(y.key));
  summary("### 結果が変わった例 (参考)\n");
  summary(
    "よく使う語の読み (ローマ字)・英単語・日本語の文の中に英単語を入れた入力 (期待は無く、判定だけで確定した見え方) などの例を、main と比べました。" +
      "**変わった例が間違いとは限りません。** 直したかった例のほかに、意図しない例が変わっていないか確かめてください (失敗にはしません)。\n",
  );
  if (changed.length === 0) {
    summary("結果が変わった例はありません。");
    return;
  }
  summary("| 例 | main | Pull Request |\n|---|---|---|");
  for (const c of changed.slice(0, 200))
    summary(`| ${code(c.key)} | ${cell(c.before)} | ${cell(c.now)} |`);
  if (changed.length > 200)
    summary(
      `\n…ほか ${changed.length - 200} 個 (全件はログと、成果物の accuracy の changes.tsv にあります)`,
    );
  // Summary に出しきれない分も見られるように、全件をログと TSV に出す
  const lines = changed.map((c) => `${c.key}\t${c.before}\t${c.now}`);
  if (changesFile)
    fs.writeFileSync(
      changesFile,
      ["例\tmain\tPull Request", ...lines].join("\n") + "\n",
    );
  console.log(`結果が変わった例: ${changed.length} 個\n${lines.join("\n")}`);
}

/** ファイルを読む。無いときだけ null (ほかの読めない理由は例外のまま気付けるようにする)。 */
function readIfExists(file: string): string | null {
  try {
    return fs.readFileSync(file, "utf8");
  } catch (e) {
    // fs の例外は code を持つ
    if ((e as NodeJS.ErrnoException).code === "ENOENT") return null;
    throw e;
  }
}

// 引数が足りないときは fs が例外を投げる
const [mode, a, b, c] = process.argv.slice(2) as [
  string,
  string,
  string,
  string | undefined,
];
if (mode === "cases") cases(a);
else if (mode === "expect") expect(a);
else if (mode === "compare") compare(a, b, c);
// 知らないモードを何もせずに成功にしない (#1842)
else throw new Error(`知らないモードです: ${mode}`);
