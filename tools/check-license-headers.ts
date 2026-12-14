// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
//
// git が追跡しているソースファイルの、ライセンス・著作権の表記を確かめる (.github/workflows/lint.yml の license-header で使う)。
//   node tools/check-license-headers.ts
//   ファイルの先頭の 2 行が、そのファイルのコメントで書いた次の 2 行か
//     SPDX-License-Identifier: GPL-3.0-or-later
//     Copyright (C) <年> MeltypeSKK Contributors
//   (名前は誰が書いてもそろえる。誰が書いたかは Git の履歴に残る)
//   このフォーク (Meltype SKK) で足したファイルは MeltypeSKK Contributors にする。
//   上流 (yksr-melt/Meltype) から来たファイルは上流の著作権のまま Meltype Contributors で残し (上流のマージで食い違わないように)、どちらの名前も通す。
// 違反があれば終了コード 1。
import { execFileSync } from "node:child_process";
import fs from "node:fs";
import path from "node:path";

/**
 * 先頭に表記を書くソースファイルの拡張子と、表記を書く行コメントの記号。辞書・文書・設定ファイル・画像は見ない。
 * Mozc から取ってきた .proto (Google の著作権) と、Mozc に組み込む .cc (SPDX の行が無く、どのライセンスにするか決めていない) は見ない。
 */
const Comments = new Map(
  Object.entries({
    cs: "//|/\\*",
    swift: "//|/\\*",
    kt: "//|/\\*",
    kts: "//|/\\*",
    cpp: "//|/\\*",
    c: "//|/\\*",
    h: "//|/\\*",
    hpp: "//|/\\*",
    m: "//|/\\*",
    mm: "//|/\\*",
    mjs: "//|/\\*",
    js: "//|/\\*",
    ts: "//|/\\*",
    rs: "//|/\\*",
    ps1: "#",
    psm1: "#",
    sh: "#",
    py: "#",
    lisp: ";",
    iss: ";",
  }),
);

/** 表記の前に置いてよい 1 行 (ほかのものより先に書く決まりの行): shebang と Package.swift の swift-tools-version */
const Preamble = /^(#!|\/\/ swift-tools-version:)/;

/** comment で始まる行の本文 (/* … *\/ の閉じは除く)。違えば null */
function commentBody(line: string, comment: string) {
  const match = new RegExp(`^(?:${comment})\\s*(.*?)\\s*(?:\\*/)?\\s*$`).exec(
    line,
  );
  return match ? match[1]! : null;
}

function check(comment: string, text: string) {
  // 先頭の BOM (.ps1) と、CRLF の \r は除く
  const lines = text
    .replace(/^﻿/, "")
    .split("\n")
    .map((l) => l.replace(/\r$/, ""));
  if (Preamble.test(lines[0] ?? "")) lines.shift();
  const problems: string[] = [];
  if (
    commentBody(lines[0] ?? "", comment) !==
    "SPDX-License-Identifier: GPL-3.0-or-later"
  ) {
    problems.push(
      "1 行目 (shebang の後) が `SPDX-License-Identifier: GPL-3.0-or-later` のコメントでありません",
    );
  }
  const copyright = commentBody(lines[1] ?? "", comment);
  if (!copyright || !/^Copyright \(C\) \d{4} /.test(copyright))
    problems.push(
      "2 行目 (shebang の後) が `Copyright (C) <年> MeltypeSKK Contributors` のコメントでありません",
    );
  else if (!/ Meltype(SKK)? Contributors$/.test(copyright))
    problems.push(
      `著作権の名前を MeltypeSKK Contributors にしてください (${copyright})`,
    );
  return problems;
}

let failed = 0;
for (const file of execFileSync("git", ["ls-files", "-z"], {
  encoding: "utf8",
}).split("\0")) {
  const comment = Comments.get(path.extname(file).slice(1).toLowerCase());
  if (comment === undefined) continue;
  for (const problem of check(comment, fs.readFileSync(file, "utf8"))) {
    failed++;
    console.log(
      process.env.GITHUB_ACTIONS
        ? `::error file=${file},line=1::${problem}`
        : `${file}: ${problem}`,
    );
  }
}
if (failed) {
  console.log(
    [
      "",
      "ソースファイルの先頭には、次の 2 行を入れてください (コメントの記号はファイルに合わせてください)。",
      "// SPDX-License-Identifier: GPL-3.0-or-later",
      "// Copyright (C) 2026 MeltypeSKK Contributors",
    ].join("\n"),
  );
  process.exitCode = 1;
}
