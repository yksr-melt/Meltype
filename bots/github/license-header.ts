// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
//
// ソースファイルの先頭のライセンス・著作権の表記を確かめるチェック (.github/workflows/lint.yml の license-header から呼ぶ)。
//   - Pull Request で新しく足したソースファイルに `SPDX-License-Identifier` と `Copyright (C) <年> Meltype Contributors` があるか
//   - 既存のソースファイルに足した著作権の行が Meltype Contributors か
//     (名前は誰が書いても Meltype Contributors にそろえる。誰が書いたかは Git の履歴に残る)
// 見つけたらファイルに注釈 (annotation) を付け、Summary に直し方を出して、チェックを失敗にする。
// GitHub の API で、変更 (patch) の足された行を文字列として読むだけ (書き込みの権限は要らない)。
import fs from 'node:fs';

const api = process.env.GITHUB_API_URL ?? 'https://api.github.com';
const repo = process.env.GITHUB_REPOSITORY;
const token = process.env.GITHUB_TOKEN;

/** 先頭に表記を書くソースファイル。辞書・文書・設定ファイル・画像は見ない。 */
const SourceFile = /\.(cs|swift|ps1|psm1|sh|py|cpp|c|h|hpp|m|mm|mjs|js|ts|lisp|iss)$/i;
/** 著作権の名前 */
const Holder = /\bMeltype Contributors\b/;
/** 先頭の何行の中に表記があればよいか (shebang やエンコーディングの行の後に書くこともあるので少し余裕を持たせる) */
const HeaderLines = 8;

/** Pull Request の変わったファイル (GitHub の API の応答のうち読むもの)。 */
type PrFile = { filename: string; status: string; patch?: string };
type Finding = { file: string; problems: string[] };
type PullRequestEvent = { pull_request: { number: number; user: { login: string } } };

async function gh<T>(method: string, url: string, body?: unknown): Promise<T | null> {
  const response = await fetch(url.startsWith('http') ? url : `${api}/repos/${repo}${url}`, {
    method,
    headers: { Authorization: `Bearer ${token}`, Accept: 'application/vnd.github+json', 'User-Agent': 'meltype-bot' },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  if (response.status === 404) return null;
  if (!response.ok) throw new Error(`${method} ${url}: ${response.status} ${await response.text()}`);
  return response.status === 204 ? null : response.json() as Promise<T>;
}

/** Pull Request で変わったファイル (patch つき)。 */
async function changedFiles(number: number) {
  const files: PrFile[] = [];
  for (let page = 1; page <= 30; page++) {
    const batch = await gh<PrFile[]>('GET', `/pulls/${number}/files?per_page=100&page=${page}`) ?? [];
    files.push(...batch);
    if (batch.length < 100) break;
  }
  return files;
}

/** patch の足された行 (先頭の + を外す)。 */
const addedLines = (patch: string | undefined) => (patch ?? '').split('\n').filter(l => l.startsWith('+') && !l.startsWith('+++')).map(l => l.slice(1));

/** コードスパン。ファイル名・著作権の行は PR の作者が書けるので、バッククォートで抜けられないようにする (meltype-bot.ts と同じ)。 */
const code = (text: unknown) => '`' + String(text ?? '').replace(/`/g, 'ˋ') + '`';

// 行の頭 (コメントの記号の後ろ) が Copyright の行だけ。コードの中の文字列 (このファイルのテストの '// Copyright (C) 2026 ${name}') は見ない
const copyrightOf = (line: string) => /^[\s#/;*!<>-]*(rem\s+)?copyright\s*(\(c\)|©)?\s*\d{4}/i.test(line) ? line.replace(/^[\s#/;*!<>-]*(rem\s+)?/i, '').trim() : null;

function check(files: PrFile[]) {
  const findings: Finding[] = [];
  for (const file of files) {
    // patch が大きすぎると GitHub は patch を返さない。そのときは見ない
    if (!SourceFile.test(file.filename) || !file.patch) continue;
    const added = addedLines(file.patch);
    if (file.status !== 'added') {
      // 既存のファイルに足した著作権の行も Meltype Contributors にする (並行する Pull Request が個人の名前の行を持ち込まないように)
      const copyright = added.map(copyrightOf).find(c => c && !Holder.test(c));
      if (copyright) findings.push({ file: file.filename, problems: [`著作権の名前を Meltype Contributors にしてください (${code(copyright)})`] });
      continue;
    }
    const head = added.slice(0, HeaderLines);
    const problems: string[] = [];
    if (!head.some(l => l.includes('SPDX-License-Identifier'))) problems.push('`SPDX-License-Identifier: GPL-3.0-or-later` がありません');
    const copyright = head.map(copyrightOf).find(c => c);
    if (!copyright) problems.push('`Copyright (C) <年> Meltype Contributors` がありません');
    else if (!Holder.test(copyright)) problems.push(`著作権の名前を Meltype Contributors にしてください (${code(copyright)})`);
    if (problems.length) findings.push({ file: file.filename, problems });
  }
  return findings;
}

function message(findings: Finding[], author: string) {
  const list = findings.map(f => `- ${code(f.file)}\n${f.problems.map(p => `  - ${p}`).join('\n')}`).join('\n');
  return [
    `@${author} さん、ソースファイルの先頭のライセンス・著作権の表記を確認させてください。`,
    '',
    list,
    '',
    '新しく作ったソースファイルの先頭には、次の 2 行を入れてください (コメントの記号はファイルに合わせてください)。',
    '名前は誰が書いても `Meltype Contributors` にします。著作権は書いた人に残り ([CLA](https://github.com/yksr-melt/Meltype/blob/main/CONTRIBUTING.md) の 3)、誰が書いたかは Git の履歴に残ります。',
    '',
    '```',
    '// SPDX-License-Identifier: GPL-3.0-or-later',
    '// Copyright (C) 2026 Meltype Contributors',
    '```',
    '',
    '直して push すると、このチェックが通ります。',
  ].join('\n');
}

/** ワークフローのコマンドの値・プロパティに入れられるようにする (https://github.com/actions/toolkit/blob/main/packages/core/src/command.ts)。 */
const escapeData = (text: string) => text.replace(/%/g, '%25').replace(/\r/g, '%0D').replace(/\n/g, '%0A');
const escapeProperty = (text: string) => escapeData(text).replace(/:/g, '%3A').replace(/,/g, '%2C');

async function main() {
  // GITHUB_EVENT_PATH は Actions が必ず設定する。無ければ readFileSync が例外を投げる
  const event: PullRequestEvent = JSON.parse(fs.readFileSync(process.env.GITHUB_EVENT_PATH as string, 'utf8'));
  const pr = event.pull_request;
  const author = pr.user.login;
  const findings = check(await changedFiles(pr.number));
  if (!findings.length) return;
  for (const f of findings) {
    for (const problem of f.problems) console.log(`::error file=${escapeProperty(f.file)},line=1::${escapeData(problem)}`);
  }
  fs.appendFileSync(process.env.GITHUB_STEP_SUMMARY ?? '/dev/stdout', message(findings, author) + '\n');
  process.exitCode = 1;
}

/** node bots/github/license-header.ts --self-test: 判定だけを確かめる (GitHub には何も書かない)。 */
function selfTest() {
  const file = (filename: string, status: string, lines: string[]): PrFile => ({ filename, status, patch: lines.map(l => `+${l}`).join('\n') });
  const header = (name: string) => ['// SPDX-License-Identifier: GPL-3.0-or-later', `// Copyright (C) 2026 ${name}`];
  const cases: [string, PrFile[], number][] = [
    ['Meltype Contributors', [file('a.cs', 'added', header('Meltype Contributors'))], 0],
    ['個人の名前', [file('a.cs', 'added', header('someone'))], 1],
    ['表記が無い', [file('b.sh', 'added', ['#!/bin/bash', 'echo hi'])], 1],
    ['shebang の後に表記', [file('b.sh', 'added', ['#!/bin/bash', '# SPDX-License-Identifier: GPL-3.0-or-later', '# Copyright (C) 2026 Meltype Contributors'])], 0],
    ['ソースでないファイル', [file('docs/a.md', 'added', ['# title'])], 0],
    ['既存のファイルに個人の名前を足した', [file('c.ps1', 'modified', ['# Copyright (C) 2026 someone'])], 1],
    ['既存のファイルの著作権の行以外', [file('c.ps1', 'modified', ['Write-Host hi'])], 0],
    ['コードの中の著作権の文字列', [file('d.ts', 'modified', ["const line = '// Copyright (C) 2026 someone';"])], 0],
  ];
  let failed = 0;
  for (const [name, files, expected] of cases) {
    const actual = check(files).length;
    const ok = actual === expected;
    if (!ok) failed++;
    console.log(`${ok ? 'PASS' : 'FAIL'}  ${name} (指摘 ${actual} 件、期待 ${expected} 件)`);
  }
  if (failed) process.exit(1);
}

if (process.argv[2] === '--self-test') selfTest();
else await main();
