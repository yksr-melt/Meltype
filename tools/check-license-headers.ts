// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
//
// git が追跡しているソースファイルの、ライセンス・著作権の表記を確かめる (.github/workflows/lint.yml の license-header で使う)。
//   node tools/check-license-headers.ts
//   先頭に `SPDX-License-Identifier` と `Copyright (C) <年> Meltype Contributors` があるか
//   (名前は誰が書いても Meltype Contributors にそろえる。誰が書いたかは Git の履歴に残る)
// 違反があれば終了コード 1。
import { execFileSync } from 'node:child_process';
import fs from 'node:fs';

/**
 * 先頭に表記を書くソースファイル。辞書・文書・設定ファイル・画像は見ない。
 * Mozc から取ってきた .proto (Google の著作権) と、Mozc に組み込む .cc (SPDX の行が無く、どのライセンスにするか決めていない) は見ない。
 */
const SourceFile = /\.(cs|swift|kt|kts|ps1|psm1|sh|py|cpp|c|h|hpp|m|mm|mjs|js|ts|lisp|iss)$/i;
/** 著作権の名前 */
const Holder = /\bMeltype Contributors\b/;
/** 先頭の何行の中に表記があればよいか (shebang やエンコーディングの行の後に書くこともあるので少し余裕を持たせる) */
const HeaderLines = 8;

// 行の頭 (コメントの記号の後ろ) が Copyright の行だけ。コードの中の文字列 ('// Copyright (C) 2026 ${name}' など) は見ない
const copyrightOf = (line: string) => /^[\s#/;*!<>-]*(rem\s+)?copyright\s*(\(c\)|©)?\s*\d{4}/i.test(line) ? line.replace(/^[\s#/;*!<>-]*(rem\s+)?/i, '').trim() : null;
// コメントの行の SPDX の識別子。値は GPL-3.0-or-later だけを通す。行末の */ はブロックコメントの閉じ。先頭の ﻿ は BOM (.ps1)
const license = /^﻿?[\s#/;*!<>-]*(rem\s+)?SPDX-License-Identifier:\s*GPL-3\.0-or-later\s*(\*\/)?\s*$/i;

function check(text: string) {
  const head = text.split('\n').slice(0, HeaderLines);
  const problems: string[] = [];
  if (!head.some(l => license.test(l))) problems.push('先頭に `SPDX-License-Identifier: GPL-3.0-or-later` がありません');
  const copyrights = head.map(copyrightOf).filter(c => c !== null);
  if (!copyrights.length) problems.push('先頭に `Copyright (C) <年> Meltype Contributors` がありません');
  for (const copyright of copyrights.filter(c => !Holder.test(c))) problems.push(`著作権の名前を Meltype Contributors にしてください (${copyright})`);
  return problems;
}

const files = execFileSync('git', ['ls-files', '-z'], { encoding: 'utf8' }).split('\0').filter(f => SourceFile.test(f));
let failed = 0;
for (const file of files) {
  for (const problem of check(fs.readFileSync(file, 'utf8'))) {
    failed++;
    console.log(process.env.GITHUB_ACTIONS ? `::error file=${file},line=1::${problem}` : `${file}: ${problem}`);
  }
}
if (failed) {
  console.log([
    '',
    'ソースファイルの先頭には、次の 2 行を入れてください (コメントの記号はファイルに合わせてください)。',
    '// SPDX-License-Identifier: GPL-3.0-or-later',
    '// Copyright (C) 2026 Meltype Contributors',
  ].join('\n'));
  process.exitCode = 1;
}
