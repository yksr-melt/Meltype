// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
//
// node tools/make-mineral-words.mjs > dictionaries/english-minerals.txt
// 取得済みの同じ API 応答を使うときは JSON ファイルを引数に渡す。
import fs from 'node:fs';

const revision = 1383057146;
const article = `https://en.wikipedia.org/w/index.php?title=List_of_minerals&oldid=${revision}`;
const api = `https://en.wikipedia.org/w/api.php?action=parse&oldid=${revision}&prop=wikitext&format=json&formatversion=2`;
const payload = process.argv[2] ? JSON.parse(fs.readFileSync(process.argv[2], 'utf8')) : await fetch(api).then(response => {
  if (!response.ok) throw new Error(`Wikipedia API: ${response.status}`);
  return response.json();
});
const parsed = payload.parse;
if (parsed?.revid !== revision || typeof parsed.wikitext !== 'string') throw new Error('Wikipedia の記事の版が一致しません');

const sections = parsed.wikitext.split(/^==\s*([^=\n]+?)\s*==\s*$/m);
const curated = new Set(fs.readFileSync(new URL('../dictionaries/english.txt', import.meta.url), 'utf8')
  .split(/\r?\n/).filter(line => !line.trimStart().startsWith('#')).flatMap(line => line.trim().split(/\s+/)));
// 既存の #2017 の辞書にある、記事の見出し語に無い宝石の呼び名も維持する。
const words = new Set(['bloodstone', 'moonstone']);
for (let i = 1; i < sections.length; i += 2) {
  if (!/^[A-Z]$/.test(sections[i])) continue;
  for (const [, target, label] of sections[i + 1].matchAll(/^\*\s*\[\[([^|\]\n]+)(?:\|([^\]\n]+))?\]\]/gm)) {
    // リンクの名前だけを使う。後続の説明、複合名の一部、打鍵で照合できない名前は使わない。
    const name = (label ?? target.split('#')[0]).replace(/-?\s*\([^)]+\)$/, '').replace(/ group$/i, '').trim()
      .normalize('NFKD').replace(/\p{M}/gu, '').toLowerCase();
    if (/^[a-z]{3,}$/.test(name) && !curated.has(name)) words.add(name);
  }
}
if (words.size < 1000) throw new Error('鉱物名の一覧が欠けています');
process.stdout.write([
  '# Meltype 鉱物・天然石の英語名',
  '# Wikipedia contributors, List of minerals の名前から tools/make-mineral-words.mjs で作成。',
  `# ${article}`,
  '# CC BY-SA 4.0: https://creativecommons.org/licenses/by-sa/4.0/',
  '# 一語の名前と #2017 の宝石名を使用。english.txt の登録語、末尾の括弧、アクセントを除いた。',
  ...[...words].sort(),
].join('\n') + '\n');
console.error(`${words.size} 語`);
