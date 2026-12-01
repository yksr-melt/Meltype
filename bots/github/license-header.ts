// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
//
// ソースファイルの先頭のライセンス・著作権の表記を確かめるチェック (.github/workflows/lint.yml の license-header から呼ぶ)。
//   - Pull Request で新しく足したソースファイルに `SPDX-License-Identifier` と `Copyright (C) <年> Meltype Contributors` があるか
//   - 既存のソースファイルに足した著作権の行が Meltype Contributors か
//     (名前は誰が書いても Meltype Contributors にそろえる。誰が書いたかは Git の履歴に残る)
// 見つけたらファイルに注釈 (annotation) を付け、Summary に直し方を出して、チェックを失敗にする。
//   node bots/github/license-header.ts <base> <head>  … git diff <base>...<head> で足された行を見る
import { execFileSync } from 'node:child_process';
import fs from 'node:fs';

/** 先頭に表記を書くソースファイル。辞書・文書・設定ファイル・画像は見ない。 */
const SourceFile = /\.(cs|swift|ps1|psm1|sh|py|cpp|c|h|hpp|m|mm|mjs|js|ts|lisp|iss)$/i;
/** 著作権の名前 */
const Holder = /\bMeltype Contributors\b/;
/** 先頭の何行の中に表記があればよいか (shebang やエンコーディングの行の後に書くこともあるので少し余裕を持たせる) */
const HeaderLines = 8;

/** 変わったファイル。新しく足したファイルは added、名前の変更を含むそれ以外は modified。 */
type ChangedFile = { filename: string; status: 'added' | 'modified'; patch: string };
type Finding = { file: string; problems: string[] };

const git = (...args: string[]) => execFileSync('git', args, { encoding: 'utf8', maxBuffer: 1 << 30 });

/** base...head で変わったファイル (消したファイルは除く)。 */
function changedFiles(base: string, head: string): ChangedFile[] {
  // -z の出力は「状態\0パス\0」。名前の変更 (R)・複製 (C) だけは「状態\0元のパス\0新しいパス\0」
  const fields = git('diff', '--name-status', '-z', `${base}...${head}`).split('\0');
  const files: ChangedFile[] = [];
  for (let i = 0; i < fields.length - 1;) {
    const status = fields[i++]!;
    if (/^[RC]/.test(status)) i++;
    const filename = fields[i++]!;
    if (status === 'D') continue;
    files.push({ filename, status: status === 'A' ? 'added' : 'modified', patch: git('diff', '-U0', `${base}...${head}`, '--', filename) });
  }
  return files;
}

/** patch の足された行 (先頭の + を外す)。 */
const addedLines = (patch: string) => patch.split('\n').filter(l => l.startsWith('+') && !l.startsWith('+++')).map(l => l.slice(1));

/** コードスパン。ファイル名・著作権の行は PR の作者が書けるので、バッククォートで抜けられないようにする (meltype-bot.ts と同じ)。 */
const code = (text: unknown) => '`' + String(text ?? '').replace(/`/g, 'ˋ') + '`';

// 行の頭 (コメントの記号の後ろ) が Copyright の行だけ。コードの中の文字列 (このファイルのテストの '// Copyright (C) 2026 ${name}') は見ない
const copyrightOf = (line: string) => /^[\s#/;*!<>-]*(rem\s+)?copyright\s*(\(c\)|©)?\s*\d{4}/i.test(line) ? line.replace(/^[\s#/;*!<>-]*(rem\s+)?/i, '').trim() : null;

function check(files: ChangedFile[]) {
  const findings: Finding[] = [];
  for (const file of files) {
    if (!SourceFile.test(file.filename)) continue;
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

function message(findings: Finding[]) {
  const list = findings.map(f => `- ${code(f.file)}\n${f.problems.map(p => `  - ${p}`).join('\n')}`).join('\n');
  return [
    'ソースファイルの先頭のライセンス・著作権の表記を確認させてください。',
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

function main(base: string | undefined, head: string | undefined) {
  if (!base || !head) throw new Error('使い方: node bots/github/license-header.ts <base> <head>');
  const findings = check(changedFiles(base, head));
  if (!findings.length) return;
  for (const f of findings) {
    for (const problem of f.problems) console.log(`::error file=${escapeProperty(f.file)},line=1::${escapeData(problem)}`);
  }
  fs.appendFileSync(process.env.GITHUB_STEP_SUMMARY ?? '/dev/stdout', message(findings) + '\n');
  process.exitCode = 1;
}

/** node bots/github/license-header.ts --self-test: 判定だけを確かめる (git は見ない)。 */
function selfTest() {
  const file = (filename: string, status: ChangedFile['status'], lines: string[]): ChangedFile => ({ filename, status, patch: lines.map(l => `+${l}`).join('\n') });
  const header = (name: string) => ['// SPDX-License-Identifier: GPL-3.0-or-later', `// Copyright (C) 2026 ${name}`];
  const cases: [string, ChangedFile[], number][] = [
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
else main(process.argv[2], process.argv[3]);
