/* SPDX-License-Identifier: GPL-3.0-or-later */
/* Copyright (C) 2026 Meltype Contributors */

// sentences/*.txt (タイピングのお手本) から public/assets/js/typing-sentences.js を作る。
// お手本は txt だけを直す (typing-sentences.js は作るたびに書き直すので、コミットしない)。
// ファイル名は「並び順-種類の id.txt」。中身は「種類: 表示名」の行と、1 行に 1 文の「表示する文|読み」。# で始まる行と空行は読まない。
// 文の id は文と読みから作る。文や読みを直すと別の文になり、直す前に集めたデータが直した後の文を指すことはない。
// 決まり: 一度出したお手本の行は消さない (集めたデータは id でお手本を指すため)。出すのをやめるときは、行の頭に「出さない:」を付ける。
import { createHash } from "node:crypto";
import { readdirSync, readFileSync, writeFileSync } from "node:fs";
import { fileURLToPath } from "node:url";

import { finalKana, toRomaji } from "../public/assets/js/romaji.js";

// 読みはひらがなと「ー、。！？〜「」（）」と「...」。日本語と英語が混ざった文は、英語の部分を英小文字・数字・「-」・空白で書く
const READING = /^([ぁ-ゖー、。！？〜「」（）a-z0-9 -]|\.\.\.)+$/;
// 長い文は打つのに疲れ、1 文の打鍵の上限 (src/typing.ts) も大きくなる
const MAX_KANA = 40;

type Sha256Slice = string & { __brand_sha256_slice: never };
type Name = string;
type Content = string;
export type Files = [Name, Content][];
// 文の種類 (ふつう/ネットの文 など)
export type KindLabel = string & { __brand_kind_label: never };
export type KindId = string & { __brand_kind_id: never };
type Kind = {
  id: KindId;
  label: KindLabel;
};
type SentenceData = {
  id: Sha256Slice;
  text: string;
  reading: string;
  retired: boolean;
};
type WhereString = `${string}:${number}`;
type Sentence = SentenceData & { kind: KindId };
type JavaScriptString = string & { __brand_javascript_string: never };

function error(text: string): { type: "error"; error: string } {
  return { type: "error", error: text };
}
function errors(texts: string[]): { type: "error"; errors: string[] } {
  return { type: "error", errors: texts };
}

export function sentenceId(text: string, reading: string): Sha256Slice {
  return createHash("sha256")
    .update(`${text}\n${reading}`)
    .digest("hex")
    .slice(0, 12) satisfies string as Sha256Slice;
}

// txt を読み、文の並びにする。間違いはファイル名と行番号を付けて集め、まとめて投げる
export function parse(
  files: Files,
):
  | { type: "ok"; kinds: Kind[]; sentences: Sentence[] }
  | { type: "error"; errors: string[] } {
  const kinds: Kind[] = [];
  const sentences: Sentence[] = [];
  const errors: string[] = [];
  const ctx = {
    seen: new Map<string, WhereString>(),
  };
  for (const [filename, content] of files) {
    const parsed = parseFile(ctx, filename, content);
    switch (parsed.type) {
      case "error":
        errors.push(...parsed.errors);
        break;
      case "ok":
        sentences.push(...parsed.sentences);
        kinds.push(parsed.kind);
        break;
      default:
        parsed satisfies never;
    }
  }

  if (errors.length) return { type: "error", errors };
  return { type: "ok", kinds, sentences };
}

export function parseFile(
  ctx: { seen: Map<string, WhereString> },
  filename: string,
  content: string,
):
  | { type: "error"; errors: string[] }
  | { type: "ok"; kind: Kind; sentences: Sentence[] } {
  const kindFromFilename = /^\d+-([a-z]+)\.txt$/.exec(filename);
  if (!kindFromFilename || !kindFromFilename[1]) {
    return errors([
      `${filename}: ファイル名は「並び順-種類の id.txt」にしてください (例: 1-plain.txt)`,
    ]);
  }
  let kind: Kind | undefined;
  const err: string[] = [];
  const sentences: SentenceData[] = [];
  for (const [idx, line] of content.split(/\r?\n/).entries()) {
    const where: WhereString = `${filename}:${idx + 1}`;
    const parsed = parseLine(line.trim());
    switch (parsed.type) {
      case "error":
        err.push(`${where}: ${parsed.error}`);
        break;
      case "comment":
        break;
      case "sentence":
        const found = ctx.seen.get(parsed.sentence.reading);
        if (found) {
          err.push(`${where}: 同じ読みの文が ${found} にあります`);
        } else {
          ctx.seen.set(parsed.sentence.reading, where);
          sentences.push(parsed.sentence);
        }
        break;
      case "kind":
        if (kind) {
          err.push(`${where}: 種類が 2 回以上指定されています`);
          break;
        }
        kind = {
          id: kindFromFilename[1] satisfies string as KindId,
          label: parsed.label,
        };
        break;
      default:
        parsed satisfies never;
    }
  }

  if (!kind) {
    err.push(`${filename}: 「種類: 表示名」の行を書いてください`);
  }
  if (sentences.filter((s) => !s.retired).length === 0) {
    err.push(`${filename}: 出す文が 1 つもありません`);
  }
  if (!kind) err.push("文の種類が指定されていません");
  if (
    err.length > 0 ||
    !kind /* TS doesn't know that err.length >= 1 when !kind */
  )
    return errors(err);
  return {
    type: "ok",
    kind: kind,
    sentences: sentences.map((s) => ({ ...s, kind: kind.id })),
  };
}

export function parseLine(
  line: string,
):
  | { type: "kind"; label: KindLabel }
  | { type: "error"; error: string }
  | { type: "comment" }
  | { type: "sentence"; sentence: SentenceData } {
  if (!line || line.startsWith("#")) return { type: "comment" };
  const label = /^種類:\s*(.+)$/.exec(line);
  if (label) {
    if (!label[1]) return error("種類の中身を書いてください");
    return { type: "kind", label: label[1] satisfies string as KindLabel };
  }
  const retired = line.startsWith("出さない:");
  const parts = (retired ? line.slice("出さない:".length) : line).split("|");

  if (parts.length !== 2) return error(`「表示する文|読み」の形にしてください`);
  const [text, reading] = parts.map((part) => part.trim());
  if (!text || !reading) return error(`文と読みの両方を書いてください`);
  // only run non-necessary format checks for active lines, because these checks update but retired lines don't
  if (!retired) {
    if (!READING.test(reading))
      return error(
        "読みは、ひらがなと「ー、。！？〜...「」（）」(英語の部分は英小文字・数字・「-」・空白) だけで書いてください",
      );
    if ([...reading].length > MAX_KANA)
      return error(`読みは ${MAX_KANA} 字までにしてください`);
    for (const mark of ["、", "。"]) {
      if (text.split(mark).length !== reading.split(mark).length)
        return error(`文と読みで「${mark}」の数が違います`);
    }
    // 日本語の部分が、ローマ字で打ってそのかなになるか
    const kana = reading.split(/[a-z0-9 -]+/).filter(Boolean);
    if (kana.some((part) => finalKana(toRomaji(part)) !== part))
      return error("ローマ字で打てない読みです");
  }

  const sentence: SentenceData = {
    id: sentenceId(text, reading),
    text,
    reading,
    retired,
  };
  return {
    type: "sentence",
    sentence,
  };
}

export function readFiles(dir: string): Files {
  return readdirSync(dir)
    .filter((name) => name.endsWith(".txt"))
    .sort((a, b) => parseInt(a, 10) - parseInt(b, 10))
    .map((name) => [name, readFileSync(dir + name, "utf8")]);
}

function renderToJS({
  kinds,
  sentences,
}: {
  kinds: Kind[];
  sentences: Sentence[];
}): JavaScriptString {
  return `/* SPDX-License-Identifier: GPL-3.0-or-later */
/* Copyright (C) 2026 Meltype Contributors */

// scripts/make-sentences.ts が sentences/*.txt から作る。手で直さない。
/** @type {{ id: string, label: string }[]} */
export const KINDS = ${JSON.stringify(kinds, null, 2)};

/** @type {{ kind: string, id: string, text: string, reading: string }[]} */
export const SENTENCES = [
${sentences
  .filter((s) => !s.retired)
  .map(
    (s) =>
      `  ${JSON.stringify({
        kind: s.kind,
        id: s.id,
        text: s.text,
        reading: s.reading,
      })},`,
  )
  .join("\n")}
];

const byId = new Map(SENTENCES.map((sentence) => [sentence.id, sentence]));

/** @param {unknown} id */
export function sentenceById(id) {
  return (typeof id === "string" && byId.get(id)) || null;
}
` satisfies string as JavaScriptString;
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  try {
    const dir = relativePath("../sentences/");
    const files = readFiles(dir);
    const result = parse(files);
    if (result.type === "error") {
      throw new Error(
        `お手本 (sentences/*.txt) に間違いがあります: \n\n${result.errors.join("\n")}`,
      );
    }

    const out = relativePath("../public/assets/js/typing-sentences.js");
    writeFileSync(out, renderToJS(result));
    console.log(
      `お手本 ${result.sentences.length} 文 (${result.kinds.map((k) => k.label).join("・")}) を書き出しました`,
    );
  } catch (err) {
    console.error(err);
    process.exit(1);
  }
}

export function relativePath(relativePath: string): string {
  return fileURLToPath(new URL(relativePath, import.meta.url));
}
