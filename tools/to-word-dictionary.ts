// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
//
// 「読み<Tab>表記<Tab>CLASS」の行を、語の辞書 (表記<Tab>CLASS 品詞<Tab>SPELLING 綴り<Tab>READING 読み …) にする。
// 辞書を作るスクリプト (make-loanwords.ts・make-domain-dictionaries.py・Windows.DevTools の --gen-emoji) の出力を通す。
//   python3 tools/make-domain-dictionaries.py … | node tools/to-word-dictionary.ts > dictionaries/words/domain-….txt
// コメント (# だけの行・「# 」で始まる行) と空行は、入力で直後にあった語の前に残す。
import fs from "node:fs";
import { fileURLToPath } from "node:url";

interface Word {
  surface: string;
  wordClass: string;
  readings: { text: string; shortened: boolean }[];
  first: number;
  after: Set<Word>;
}

/** first の小さいものから取り出すヒープ。 */
class MinHeap<T extends { first: number }> {
  private readonly a: T[] = [];

  push(x: T): void {
    const a = this.a;
    a.push(x);
    for (let i = a.length - 1; i > 0; ) {
      const p = (i - 1) >> 1;
      if (a[p]!.first <= a[i]!.first) break;
      [a[p], a[i]] = [a[i]!, a[p]!];
      i = p;
    }
  }

  pop(): T | undefined {
    const a = this.a;
    const top = a[0];
    const last = a.pop();
    if (a.length > 0 && last) {
      a[0] = last;
      for (let i = 0; ; ) {
        const l = 2 * i + 1,
          r = l + 1;
        let m = i;
        if (l < a.length && a[l]!.first < a[m]!.first) m = l;
        if (r < a.length && a[r]!.first < a[m]!.first) m = r;
        if (m === i) break;
        [a[m], a[i]] = [a[i]!, a[m]!];
        i = m;
      }
    }
    return top;
  }
}

const isComment = (line: string): boolean =>
  line === "" || line === "#" || line.startsWith("# ");

/** 英字の語 (IIP・HERMÈS) の打つ綴り。アクセント記号を除いた小文字。英字の語でなければ null。 */
export function spellingOf(surface: string): string | null {
  const plain = surface.normalize("NFD").replace(/[̀-ͯ]/g, "");
  return /^[ -~]+$/.test(plain) && /[A-Za-z]/.test(plain)
    ? plain.toLowerCase()
    : null;
}

/** 「a は b より前」の辺で結んだ語を、強連結成分 (順が循環する語の組) に分ける (Tarjan の方法)。 */
function stronglyConnected(words: Word[]): Word[][] {
  const index = new Map<Word, number>(),
    low = new Map<Word, number>(),
    onStack = new Set<Word>();
  const stack: Word[] = [],
    groups: Word[][] = [];
  for (const root of words) {
    if (index.has(root)) continue;
    // 再帰の代わりに、辿っている語と、その次に見る辺の位置を積む
    const path: [Word, Iterator<Word>][] = [];
    const visit = (w: Word): void => {
      index.set(w, index.size);
      low.set(w, index.get(w)!);
      stack.push(w);
      onStack.add(w);
      path.push([w, w.after[Symbol.iterator]()]);
    };
    visit(root);
    while (path.length > 0) {
      const [w, edges] = path[path.length - 1]!;
      const next = edges.next();
      if (!next.done) {
        const b = next.value;
        if (!index.has(b)) visit(b);
        else if (onStack.has(b))
          low.set(w, Math.min(low.get(w)!, index.get(b)!));
        continue;
      }
      path.pop();
      if (path.length > 0) {
        const parent = path[path.length - 1]![0];
        low.set(parent, Math.min(low.get(parent)!, low.get(w)!));
      }
      if (low.get(w) === index.get(w)) {
        const group: Word[] = [];
        let x: Word;
        do {
          x = stack.pop()!;
          onStack.delete(x);
          group.push(x);
        } while (x !== w);
        groups.push(group);
      }
    }
  }
  return groups;
}

/**
 * 語は表記と CLASS の組で 1 行にまとめる。同じ読みの表記は、Core が行の順に並べて候補にするので、
 * 入力で読みごとに並んでいた順を保つよう行を並べる (トポロジカルソート。同点は、入力で語が最初に出た順)。
 * 読みによって順が逆になる語の組 (順の循環) は、候補の先頭に近い順を優先して保ち、保てない順を捨てる。
 */
export function toWordDictionary(text: string): string {
  const words = new Map<string, Word>();
  const comments: { at: number; line: string }[] = [];
  const byReading = new Map<string, Word[]>();
  for (const line of text.replace(/\n$/, "").split("\n")) {
    if (isComment(line)) {
      comments.push({ at: words.size, line });
      continue;
    }
    const fields = line.split("\t");
    if (
      (fields.length !== 3 && fields.length !== 4) ||
      fields.some((f) => f === "")
    )
      throw new Error(
        `「読み<Tab>表記<Tab>CLASS[<Tab>SHORTENED]」でない行: ${line}`,
      );
    const [reading, surface, wordClass, flag] = fields as [
      string,
      string,
      string,
      string?,
    ];
    if (flag !== undefined && flag !== "SHORTENED")
      throw new Error(`読みの印が分かりません: ${line}`);
    const key = `${surface}\t${wordClass}`;
    let word = words.get(key);
    if (!word)
      words.set(
        key,
        (word = {
          surface,
          wordClass,
          readings: [],
          first: words.size,
          after: new Set(),
        }),
      );
    const existing = word.readings.find((r) => r.text === reading);
    if (existing) existing.shortened &&= flag === "SHORTENED";
    else word.readings.push({ text: reading, shortened: flag === "SHORTENED" });
    const list = byReading.get(reading) ?? [];
    if (!list.includes(word)) list.push(word);
    byReading.set(reading, list);
  }
  // 辺 (a は b より前)。at は読みの中の b の位置で、小さいほど候補の先頭に近い
  const edges: { a: Word; b: Word; at: number }[] = [];
  for (const list of byReading.values()) {
    for (let i = 1; i < list.length; i++) {
      list[i - 1]!.after.add(list[i]!);
      edges.push({ a: list[i - 1]!, b: list[i]!, at: i });
    }
  }

  // 順が循環する語の組 (強連結成分) の中の辺は、候補の先頭に近い辺から、循環を作らないものだけ残す
  const groupOf = new Map<Word, number>();
  stronglyConnected([...words.values()]).forEach((members, i) => {
    for (const w of members) groupOf.set(w, i);
  });
  for (const w of words.values())
    w.after = new Set(
      [...w.after].filter((b) => groupOf.get(b) !== groupOf.get(w)),
    );
  const reaches = (from: Word, to: Word): boolean => {
    const seen = new Set<Word>([from]),
      stack = [from];
    for (let w = stack.pop(); w; w = stack.pop()) {
      if (w === to) return true;
      for (const b of w.after)
        if (groupOf.get(b) === groupOf.get(from) && !seen.has(b)) {
          seen.add(b);
          stack.push(b);
        }
    }
    return false;
  };
  for (const { a, b } of edges
    .filter((e) => groupOf.get(e.a) === groupOf.get(e.b))
    .sort((x, y) => x.at - y.at)) {
    if (!a.after.has(b) && !reaches(b, a)) a.after.add(b);
  }
  const before = new Map<Word, number>([...words.values()].map((w) => [w, 0]));
  for (const w of words.values())
    for (const b of w.after) before.set(b, before.get(b)! + 1);
  const ready = new MinHeap<Word>();
  for (const w of words.values()) if (before.get(w) === 0) ready.push(w);
  const order: Word[] = [];
  for (let w = ready.pop(); w; w = ready.pop()) {
    order.push(w);
    for (const b of w.after) {
      before.set(b, before.get(b)! - 1);
      if (before.get(b) === 0) ready.push(b);
    }
  }

  const out: string[] = [];
  let c = 0;
  for (const w of order) {
    while (c < comments.length && comments[c]!.at <= w.first)
      out.push(comments[c++]!.line);
    // 記号 (顔文字の (-_-)zzz・＠) は英字で打つ語でない
    const spelling = w.wordClass === "SYMBOL" ? null : spellingOf(w.surface);
    out.push(
      [
        w.surface,
        `CLASS ${w.wordClass}`,
        ...(spelling ? [`SPELLING ${spelling}`] : []),
        ...w.readings.map(
          ({ text: reading, shortened }) =>
            `READING ${reading}${shortened ? " SHORTENED" : ""}`,
        ),
      ].join("\t"),
    );
  }
  while (c < comments.length) out.push(comments[c++]!.line);
  return out.join("\n") + "\n";
}

if (
  process.argv[1] &&
  fs.realpathSync(process.argv[1]) === fileURLToPath(import.meta.url)
) {
  process.stdout.write(toWordDictionary(fs.readFileSync(0, "utf8")));
}
