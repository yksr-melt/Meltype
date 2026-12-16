// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

const oneLine = (text: unknown): string =>
  String(text ?? "").replace(/\r\n|[\r\n]/g, " ");

// 書いたとおりの文字で表示する (| で表のセルが切れず、記号が Markdown の構文にならない)。\ 自体もエスケープする。
// @ の後ろに幅の無い空白を入れて、bot のコメントからメンションの通知を出さない。
export const cell = (text: unknown): string =>
  oneLine(text)
    .replace(/[!-/:-?[-`{-~]/g, "\\$&")
    .replace(/@/g, "@\u200b");

// コードスパン内では \ のエスケープが効かないため、表のコードは HTML の文字参照で表す。
// ASCII の記号をすべて文字参照にし、元の \ や | を表示したまま Markdown の構文を作らせない。
export const codeCell = (text: unknown): string =>
  "<code>" +
  oneLine(text).replace(/[!-/:-@[-`{-~]/g, (c) => `&#${c.codePointAt(0)};`) +
  "</code>";
