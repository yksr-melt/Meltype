// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
//
// chemical-compounds.txt の各行の出典 (PubChem の CID か Wikidata の QID のページ) を確かめ、5 列目に書く。
//
//   node tools/verify-chemical-compounds.ts [--report ファイル] [--dry-run] [--strict] [--limit 行数] [--only 名前] [--names]
//
// --names を付けると、規則で名前を作った行 (アルケン・アルキン・シクロ化合物・エステル・エーテル) の
// 日本語名を、出典の名前 (PubChem の Title・IUPAC 名・別名、Wikidata の日本語ラベル) と照合する。
// 名前から規則で作った英語名と、出典の名前から同じ規則で作った英語名が一致すれば同じ物質とみなす。
// 化学式の組成だけでは、別の物質の名前を書いていても検出できないため。
//
// 日本語名から CID を引くのには Wikidata の日本語ラベル・別名を使う。Wikidata の化学式 (P274) は
// 誤りがある (塩素酸カリウムが KCIO3 になっている) ので、式の照合には使わず、PubChem の
// MolecularFormula と辞書の式の組成が一致した CID だけを出典にする。CID が引けない行は、
// Wikidata の英語ラベル・Wikipedia の記事名・化学名の規則 (エステル・エーテル・アルケン・
// アルキン・水和物・イオン) から英語名か SMILES を作り、PubChem で同じ組成の物質を探す。
//
// ネットワークを使うので CI では実行しない。辞書を作り直すときだけ動かす。
// 高分子・混合物など単一の物質でない行は、classItems に書いた Wikidata の項目を出典にする。
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const self = fileURLToPath(import.meta.url);
const dictionaryPath = path.join(path.dirname(self), '..', 'dictionaries', 'chemical-compounds.txt');

type Row = {
  lineIndex: number;
  reading: string;
  name: string;
  formula: string;
  kind: string;
  source: string;
};

type Item = {
  qid: string;
  cid?: string;
  formula?: string;
  smiles?: string;
  inchikey?: string;
  en?: string;
};

type Candidate = {
  kind: 'cid' | 'inchikey' | 'smiles' | 'name';
  value: string;
};

type Verified = {
  cid: string;
  formula: string;
  method: Candidate['kind'];
  value: string;
};

type Composition = Map<string, number>;

// --- 辞書を読む -------------------------------------------------------------------------------

function readRows(): { text: string; lines: string[]; rows: Row[] } {
  const text = fs.readFileSync(dictionaryPath, 'utf8');
  const lines = text.split('\n');
  const rows: Row[] = [];
  for (let lineIndex = 0; lineIndex < lines.length; lineIndex++) {
    const line = lines[lineIndex]!;
    if (line === '' || line.startsWith('#')) continue;
    const fields = line.split('\t');
    if (fields.length < 4) throw new Error(`${lineIndex + 1} 行目: タブ区切りの欄が ${fields.length} 個です。`);
    rows.push({
      lineIndex,
      reading: fields[0]!,
      name: fields[1]!,
      formula: fields[2]!,
      kind: fields[3]!,
      source: fields[4] ?? '',
    });
  }
  return { text, lines, rows };
}

// --- 化学式の組成を数える ---------------------------------------------------------------------

/**
 * 化学式を元素の数に分ける。添字 (₀〜₉)・電荷 (⁺⁻² など)・水和の・・括弧・½・小数に対応する。
 * 高分子の n・x・y や R、水溶液の (aq)、混合物の – は数えられないので null を返す。
 */
function composition(formula: string): Composition | null {
  // 水和物の区切りは全角の中黒 (・) と半角の中黒 (·) の両方で書かれる。
  let text = formula.replaceAll('・', '·');
  // 電荷の上付き文字は組成に含めない。SO₄²⁻ の ² と ⁻ を落とす。
  text = text.replace(/[⁰¹²³⁴⁵⁶⁷⁸⁹⁺⁻]/g, '');
  // 水溶液は物質の組成を表さない。
  if (/\(aq\)/i.test(text)) return null;
  // 混合物の区切り (長石の – など) は数えられない。
  if (text.includes('–') || text.includes('—')) return null;
  // 添字を普通の数字にする。
  text = text.replace(/[₀₁₂₃₄₅₆₇₈₉]/g, (c) => String(c.charCodeAt(0) - 0x2080));

  const result: Composition = new Map();
  for (const section of text.split('·')) {
    // 成分の末尾の電荷 (O4S-2・H4N+・Zn+2) を落とす。内部の - は結合の記号。
    const charged = section.replace(/([+-])\d*$/, '');
    // 結合の記号を落とす。C6H5-C6H5・CH≡C- など。
    const plain = charged.replace(/[:\-=≡#\s]/g, '');
    if (plain === '') return null;
    const parsed = parseSection(plain);
    if (parsed === null) return null;
    for (const [symbol, count] of parsed) result.set(symbol, (result.get(symbol) ?? 0) + count);
  }
  return result.size === 0 ? null : result;
}

/** 1 つの成分 (水和の・で区切った前後) を数える。先頭の係数 (2PbCO3・5H2O) に対応する。 */
function parseSection(text: string): Composition | null {
  let pos = 0;
  let coefficient = 1;
  const first = readNumber(text, pos);
  if (first !== null) {
    coefficient = first[0];
    pos = first[1];
  }
  const parsed = parseUnits(text, pos);
  if (parsed === null || parsed.pos !== text.length) return null;
  const result: Composition = new Map();
  for (const [symbol, count] of parsed.composition) result.set(symbol, count * coefficient);
  return result.size === 0 ? null : result;
}

/** 係数 (整数・小数・½) を読む。数字が無ければ null。 */
function readNumber(text: string, pos: number): [number, number] | null {
  if (text[pos] === '½') return [0.5, pos + 1];
  const start = pos;
  while (text[pos] !== undefined && text[pos]! >= '0' && text[pos]! <= '9') pos++;
  if (pos === start) return null;
  return [Number(text.slice(start, pos)), pos];
}

/** 元素と括弧の並びを数える。stop は閉じ括弧。読めない文字があれば null。 */
function parseUnits(text: string, pos: number, stop?: string): { composition: Composition; pos: number } | null {
  const result: Composition = new Map();
  let units = 0;
  while (pos < text.length && (stop === undefined || text[pos] !== stop)) {
    if (text[pos] === '(' || text[pos] === '[') {
      const close = text[pos] === '(' ? ')' : ']';
      const inner = parseUnits(text, pos + 1, close);
      if (inner === null || text[inner.pos] !== close) return null;
      pos = inner.pos + 1;
      const number = readNumber(text, pos);
      const times = number === null ? 1 : number[0];
      pos = number === null ? pos : number[1];
      if (!(times > 0)) return null;
      for (const [symbol, count] of inner.composition) result.set(symbol, (result.get(symbol) ?? 0) + count * times);
      units++;
      continue;
    }
    if (!(text[pos]! >= 'A' && text[pos]! <= 'Z')) return null;
    const start = pos;
    pos++;
    while (text[pos] !== undefined && text[pos]! >= 'a' && text[pos]! <= 'z') pos++;
    const symbol = text.slice(start, pos);
    const number = readNumber(text, pos);
    const count = number === null ? 1 : number[0];
    pos = number === null ? pos : number[1];
    if (!(count > 0)) return null;
    result.set(symbol, (result.get(symbol) ?? 0) + count);
    units++;
  }
  return units === 0 ? null : { composition: result, pos };
}

/**
 * 2 つの式が同じ組成かを比べる。メタンハイドレート (CH4・5.75H2O) と PubChem の
 * C4H62O23 のように、同じ比で書かれた式も同じ物質として扱う。
 */
function sameComposition(a: string, b: string): boolean {
  const ca = composition(a);
  const cb = composition(b);
  if (ca === null || cb === null) return false;
  const keys = [...new Set([...ca.keys(), ...cb.keys()])].sort();
  if (keys.length === 0) return false;
  const base = keys[0]!;
  const ra = ca.get(base) ?? 0;
  const rb = cb.get(base) ?? 0;
  if (ra <= 0 || rb <= 0) return false;
  const ratio = ra / rb;
  return keys.every((key) => Math.abs((ca.get(key) ?? 0) - (cb.get(key) ?? 0) * ratio) < 1e-9);
}

// --- ネットワーク -----------------------------------------------------------------------------

const sleep = (ms: number): Promise<void> => new Promise((resolve) => setTimeout(resolve, ms));
const userAgent = 'Meltype-source-check/1.0 (https://github.com/yksr-melt/Meltype)';

let lastPubChem = 0;
async function pubChem(pathname: string): Promise<unknown | null> {
  // PubChem は 1 秒に 5 回まで。間隔を空ける。
  const wait = 220 - (Date.now() - lastPubChem);
  if (wait > 0) await sleep(wait);
  lastPubChem = Date.now();
  for (let attempt = 0; attempt < 3; attempt++) {
    try {
      const response = await fetch(`https://pubchem.ncbi.nlm.nih.gov/rest/pug/${pathname}`, {
        headers: { 'User-Agent': userAgent },
        signal: AbortSignal.timeout(30000),
      });
      if (response.status === 404) return null;
      if (response.ok) return await response.json() as unknown;
      if (response.status !== 429 && response.status < 500) return null;
    } catch {
      // 通信の失敗はやり直す。
    }
    await sleep(1000 * (attempt + 1));
  }
  return null;
}

async function wikidata(query: string): Promise<unknown | null> {
  for (let attempt = 0; attempt < 3; attempt++) {
    try {
      const response = await fetch(`https://query.wikidata.org/sparql?format=json&query=${encodeURIComponent(query)}`, {
        headers: { 'User-Agent': userAgent, Accept: 'application/sparql-results+json' },
        signal: AbortSignal.timeout(60000),
      });
      if (response.ok) return await response.json() as unknown;
    } catch {
      // 通信の失敗はやり直す。
    }
    await sleep(1000 * (attempt + 1));
  }
  return null;
}

type Binding = { [key: string]: { value: string } | undefined };
type SparqlResult = { results?: { bindings?: Binding[] } };

function labelsQuery(names: string[]): string {
  const values = names.map((name) => `${JSON.stringify(name)}@ja`).join(' ');
  return `SELECT ?label ?item ?formula ?cid ?smiles ?inkey ?en WHERE {
  VALUES ?label { ${values} }
  { ?item rdfs:label ?label } UNION { ?item skos:altLabel ?label }
  OPTIONAL { ?item wdt:P274 ?formula. }
  OPTIONAL { ?item wdt:P662 ?cid. }
  OPTIONAL { ?item wdt:P233 ?smiles. }
  OPTIONAL { ?item wdt:P235 ?inkey. }
  OPTIONAL { ?item rdfs:label ?en. FILTER(LANG(?en)="en") }
}`;
}

function wikipediaQuery(names: string[]): string {
  const values = names.map((name) => `${JSON.stringify(name)}@ja`).join(' ');
  return `SELECT ?name ?item ?formula ?cid ?smiles ?inkey ?en WHERE {
  VALUES ?name { ${values} }
  ?article schema:about ?item; schema:isPartOf <https://ja.wikipedia.org/>; schema:name ?name .
  OPTIONAL { ?item wdt:P274 ?formula. }
  OPTIONAL { ?item wdt:P662 ?cid. }
  OPTIONAL { ?item wdt:P233 ?smiles. }
  OPTIONAL { ?item wdt:P235 ?inkey. }
  OPTIONAL { ?item rdfs:label ?en. FILTER(LANG(?en)="en") }
}`;
}

function addItem(map: Map<string, Item[]>, key: string, item: Item): void {
  let items = map.get(key);
  if (items === undefined) map.set(key, items = []);
  const found = items.find((x) => x.qid === item.qid);
  if (found === undefined) {
    items.push(item);
    return;
  }
  found.cid ??= item.cid;
  found.formula ??= item.formula;
  found.smiles ??= item.smiles;
  found.inchikey ??= item.inchikey;
  found.en ??= item.en;
}

/** Wikidata の項目の URI (http://www.wikidata.org/entity/Q2270) から QID を取り出す。 */
function qidOf(uri: string): string {
  return uri.slice(uri.lastIndexOf('/') + 1);
}

async function lookupItems(names: string[]): Promise<Map<string, Item[]>> {
  const result = new Map<string, Item[]>();
  const batches: string[][] = [];
  for (let i = 0; i < names.length; i += 50) batches.push(names.slice(i, i + 50));

  for (const batch of batches) {
    const data = await wikidata(labelsQuery(batch)) as SparqlResult | null;
    for (const binding of data?.results?.bindings ?? []) {
      const label = binding.label?.value;
      const qid = binding.item === undefined ? undefined : qidOf(binding.item.value);
      if (label === undefined || qid === undefined) continue;
      addItem(result, label, {
        qid,
        cid: binding.cid?.value,
        formula: binding.formula?.value,
        smiles: binding.smiles?.value,
        inchikey: binding.inkey?.value,
        en: binding.en?.value,
      });
    }
    await sleep(350);
  }
  return result;
}

/** Wikidata に項目が無い名前を、日本語版 Wikipedia の記事名から引く。 */
async function lookupWikipedia(names: string[]): Promise<Map<string, Item[]>> {
  const result = new Map<string, Item[]>();
  const batches: string[][] = [];
  for (let i = 0; i < names.length; i += 50) batches.push(names.slice(i, i + 50));

  for (const batch of batches) {
    const data = await wikidata(wikipediaQuery(batch)) as SparqlResult | null;
    for (const binding of data?.results?.bindings ?? []) {
      const name = binding.name?.value;
      const qid = binding.item === undefined ? undefined : qidOf(binding.item.value);
      if (name === undefined || qid === undefined) continue;
      addItem(result, name, {
        qid,
        cid: binding.cid?.value,
        formula: binding.formula?.value,
        smiles: binding.smiles?.value,
        inchikey: binding.inkey?.value,
        en: binding.en?.value,
      });
    }
    await sleep(350);
  }
  return result;
}

/** QID を直接指定して Wikidata の項目を引く。 */
async function lookupQids(qids: string[]): Promise<Map<string, Item>> {
  const result = new Map<string, Item>();
  if (qids.length === 0) return result;
  const values = qids.map((qid) => `wd:${qid}`).join(' ');
  const query = `SELECT ?item ?formula ?cid ?smiles ?inkey ?en WHERE {
  VALUES ?item { ${values} }
  OPTIONAL { ?item wdt:P274 ?formula. }
  OPTIONAL { ?item wdt:P662 ?cid. }
  OPTIONAL { ?item wdt:P233 ?smiles. }
  OPTIONAL { ?item wdt:P235 ?inkey. }
  OPTIONAL { ?item rdfs:label ?en. FILTER(LANG(?en)="en") }
}`;
  const data = await wikidata(query) as SparqlResult | null;
  for (const binding of data?.results?.bindings ?? []) {
    const qid = binding.item === undefined ? undefined : qidOf(binding.item.value);
    if (qid === undefined) continue;
    result.set(qid, {
      qid,
      cid: binding.cid?.value,
      formula: binding.formula?.value,
      smiles: binding.smiles?.value,
      inchikey: binding.inkey?.value,
      en: binding.en?.value,
    });
  }
  return result;
}

type PubChemProperty = { CID?: number; MolecularFormula?: string; MolecularWeight?: number; Title?: string; IUPACName?: string };
type PubChemSynonym = { CID?: number; Synonym?: string[] };

function properties(data: unknown): PubChemProperty[] {
  return ((data as { PropertyTable?: { Properties?: PubChemProperty[] } } | null)?.PropertyTable?.Properties) ?? [];
}

/** CID をまとめて引き、CID -> 式 の表にする。 */
async function fetchCidFormulas(cids: string[]): Promise<Map<string, string>> {
  const result = new Map<string, string>();
  for (let i = 0; i < cids.length; i += 80) {
    const batch = cids.slice(i, i + 80);
    const data = await pubChem(`compound/cid/${batch.join(',')}/property/MolecularFormula/JSON`);
    for (const property of properties(data)) {
      if (property.CID !== undefined && property.MolecularFormula !== undefined) result.set(String(property.CID), property.MolecularFormula);
    }
  }
  return result;
}

async function fetchCandidate(candidate: Candidate): Promise<PubChemProperty[]> {
  const encoded = encodeURIComponent(candidate.value);
  switch (candidate.kind) {
    case 'cid': return properties(await pubChem(`compound/cid/${encoded}/property/MolecularFormula/JSON`));
    case 'inchikey': return properties(await pubChem(`compound/inchikey/${encoded}/property/MolecularFormula/JSON`));
    case 'smiles': return properties(await pubChem(`compound/smiles/${encoded}/property/MolecularFormula/JSON`));
    case 'name': return properties(await pubChem(`compound/name/${encoded}/property/MolecularFormula/JSON`));
  }
}

// --- 名前の照合 -------------------------------------------------------------------------------

type NameInfo = { ja: Set<string>; en: Set<string> };

function cidOfSource(source: string): string | undefined {
  return /^https:\/\/pubchem\.ncbi\.nlm\.nih\.gov\/compound\/(\d+)$/.exec(source)?.[1];
}

function qidOfSource(source: string): string | undefined {
  return /^https:\/\/www\.wikidata\.org\/wiki\/(Q\d+)$/.exec(source)?.[1];
}

function nameInfoOf(map: Map<string, NameInfo>, key: string): NameInfo {
  let info = map.get(key);
  if (info === undefined) map.set(key, info = { ja: new Set(), en: new Set() });
  return info;
}

function addName(info: NameInfo, language: 'ja' | 'en', value: string | undefined): void {
  if (value !== undefined && value !== '') info[language].add(value);
}

/** CID ごとに、Wikidata の日本語・英語のラベルと別名、PubChem の Title・IUPAC 名・別名を集める。 */
async function lookupNamesByCids(cids: string[]): Promise<Map<string, NameInfo>> {
  const result = new Map<string, NameInfo>();
  for (let i = 0; i < cids.length; i += 50) {
    const batch = cids.slice(i, i + 50);
    const values = batch.map((cid) => `"${cid}"`).join(' ');
    const query = `SELECT ?cid ?item ?jaLabel ?jaAlias ?enLabel ?enAlias WHERE {
  VALUES ?cid { ${values} }
  ?item wdt:P662 ?cid .
  OPTIONAL { ?item rdfs:label ?jaLabel. FILTER(LANG(?jaLabel)="ja") }
  OPTIONAL { ?item skos:altLabel ?jaAlias. FILTER(LANG(?jaAlias)="ja") }
  OPTIONAL { ?item rdfs:label ?enLabel. FILTER(LANG(?enLabel)="en") }
  OPTIONAL { ?item skos:altLabel ?enAlias. FILTER(LANG(?enAlias)="en") }
}`;
    const data = await wikidata(query) as SparqlResult | null;
    for (const binding of data?.results?.bindings ?? []) {
      const cid = binding.cid?.value;
      if (cid === undefined) continue;
      const info = nameInfoOf(result, cid);
      addName(info, 'ja', binding.jaLabel?.value);
      addName(info, 'ja', binding.jaAlias?.value);
      addName(info, 'en', binding.enLabel?.value);
      addName(info, 'en', binding.enAlias?.value);
    }
    await sleep(350);
  }

  for (let i = 0; i < cids.length; i += 40) {
    const batch = cids.slice(i, i + 40);
    for (const property of properties(await pubChem(`compound/cid/${batch.join(',')}/property/Title,IUPACName/JSON`))) {
      if (property.CID === undefined) continue;
      const info = nameInfoOf(result, String(property.CID));
      addName(info, 'en', property.Title);
      addName(info, 'en', property.IUPACName);
    }
    const synonymData = await pubChem(`compound/cid/${batch.join(',')}/synonyms/JSON`);
    const information = (synonymData as { InformationList?: { Information?: PubChemSynonym[] | PubChemSynonym } } | null)?.InformationList?.Information;
    const entries = information === undefined ? [] : Array.isArray(information) ? information : [information];
    for (const entry of entries) {
      if (entry.CID === undefined) continue;
      const info = nameInfoOf(result, String(entry.CID));
      for (const synonym of entry.Synonym ?? []) addName(info, 'en', synonym);
    }
  }
  return result;
}

/** QID ごとに、Wikidata の日本語・英語のラベルと別名を集める。 */
async function lookupNamesByQids(qids: string[]): Promise<Map<string, NameInfo>> {
  const result = new Map<string, NameInfo>();
  for (let i = 0; i < qids.length; i += 50) {
    const batch = qids.slice(i, i + 50);
    const values = batch.map((qid) => `wd:${qid}`).join(' ');
    const query = `SELECT ?item ?jaLabel ?jaAlias ?enLabel ?enAlias WHERE {
  VALUES ?item { ${values} }
  OPTIONAL { ?item rdfs:label ?jaLabel. FILTER(LANG(?jaLabel)="ja") }
  OPTIONAL { ?item skos:altLabel ?jaAlias. FILTER(LANG(?jaAlias)="ja") }
  OPTIONAL { ?item rdfs:label ?enLabel. FILTER(LANG(?enLabel)="en") }
  OPTIONAL { ?item skos:altLabel ?enAlias. FILTER(LANG(?enAlias)="en") }
}`;
    const data = await wikidata(query) as SparqlResult | null;
    for (const binding of data?.results?.bindings ?? []) {
      const item = binding.item?.value;
      if (item === undefined) continue;
      const info = nameInfoOf(result, qidOf(item));
      addName(info, 'ja', binding.jaLabel?.value);
      addName(info, 'ja', binding.jaAlias?.value);
      addName(info, 'en', binding.enLabel?.value);
      addName(info, 'en', binding.enAlias?.value);
    }
    await sleep(350);
  }
  return result;
}

function normalizeEnglish(text: string): string {
  return text.normalize('NFKC').toLowerCase().replace(/[\s\-‐−–—,()[\]{}·・]/g, '');
}

function normalizeJapanese(text: string): string {
  return text.normalize('NFKC').replace(/[\s\-‐−–—·・]/g, '');
}

/** 名前から規則で作れる英語名 (エステル・エーテル・アルケンなど)。 */
function ruleEnglishNames(name: string): string[] {
  return ruleCandidates(name).filter((candidate) => candidate.kind === 'name').map((candidate) => normalizeEnglish(candidate.value));
}

/** 名前が規則で作った行 (アルケン・アルキン・シクロ化合物・エステル・エーテル) か。 */
function isRuleName(name: string): boolean {
  // 位置番号を持つ名前はすべて照合する。表に無い鎖名 (誤った名前) でも、
  // 位置番号で始まるなら出典の名前と照合して誤りを見つけられるようにする。
  if (/^\d+-/.test(name)) return true;
  if (/^(シス|トランス)-/.test(name)) return true;
  if (/^シクロ/.test(name)) return true;
  if (/エーテル$/.test(name)) return true;
  return /酸(メチル|エチル|プロピル|ブチル|ペンチル|ヘキシル|ヘプチル|オクチル|ノニル|デシル|ウンデシル|ドデシル)$/.test(name);
}

/**
 * 名前が資料の名前と一致するか。日本語のラベル・別名が一致するか、
 * 名前から規則で作った英語名が PubChem などの英語名と一致すればよい。
 * 出典を規則で作った候補 (SMILES・英語名・CID) から確認できていれば、その名前も正しい。
 */
function matchesName(name: string, info: NameInfo | undefined, verified: Verified | undefined): boolean {
  const candidates = ruleCandidates(name);
  if (verified !== undefined && candidates.some((candidate) => candidate.kind === verified.method && candidate.value === verified.value)) return true;
  if (info === undefined) return false;
  const japanese = normalizeJapanese(name);
  if ([...info.ja].some((label) => normalizeJapanese(label) === japanese)) return true;
  const english = candidates.filter((candidate) => candidate.kind === 'name').map((candidate) => normalizeEnglish(candidate.value));
  if (english.length === 0) return false;
  if ([...info.en].some((label) => english.includes(normalizeEnglish(label)))) return true;
  // 資料の日本語名が共通名 (酢酸エチル) でも、規則で作った英語名が一致すれば同じ物質。
  for (const label of info.ja) {
    if (ruleEnglishNames(label).some((name) => english.includes(name))) return true;
  }
  return false;
}

// --- 化学名から英語名・SMILES を作る ----------------------------------------------------------

const alkylGroups: Record<string, { en: string; carbons: number }> = {
  メチル: { en: 'methyl', carbons: 1 },
  エチル: { en: 'ethyl', carbons: 2 },
  プロピル: { en: 'propyl', carbons: 3 },
  ブチル: { en: 'butyl', carbons: 4 },
  ペンチル: { en: 'pentyl', carbons: 5 },
  ヘキシル: { en: 'hexyl', carbons: 6 },
  ヘプチル: { en: 'heptyl', carbons: 7 },
  オクチル: { en: 'octyl', carbons: 8 },
  ノニル: { en: 'nonyl', carbons: 9 },
  デシル: { en: 'decyl', carbons: 10 },
  ウンデシル: { en: 'undecyl', carbons: 11 },
  ドデシル: { en: 'dodecyl', carbons: 12 },
};

const acidGroups: Record<string, { names: string[]; carbons: number }> = {
  ギ: { names: ['formate', 'methanoate'], carbons: 1 },
  メタン: { names: ['formate', 'methanoate'], carbons: 1 },
  酢: { names: ['acetate', 'ethanoate'], carbons: 2 },
  エタン: { names: ['acetate', 'ethanoate'], carbons: 2 },
  プロピオン: { names: ['propanoate'], carbons: 3 },
  プロパン: { names: ['propanoate'], carbons: 3 },
  酪: { names: ['butanoate'], carbons: 4 },
  ブタン: { names: ['butanoate'], carbons: 4 },
  吉草: { names: ['pentanoate', 'valerate'], carbons: 5 },
  ペンタン: { names: ['pentanoate'], carbons: 5 },
  カプロン: { names: ['hexanoate', 'caproate'], carbons: 6 },
  ヘキサン: { names: ['hexanoate'], carbons: 6 },
  エナント: { names: ['heptanoate', 'enanthate'], carbons: 7 },
  ヘプタン: { names: ['heptanoate'], carbons: 7 },
  カプリル: { names: ['octanoate', 'caprylate'], carbons: 8 },
  オクタン: { names: ['octanoate'], carbons: 8 },
  ペラルゴン: { names: ['nonanoate', 'pelargonate'], carbons: 9 },
  ノナン: { names: ['nonanoate'], carbons: 9 },
  カプリン: { names: ['decanoate', 'caprate'], carbons: 10 },
  デカン: { names: ['decanoate'], carbons: 10 },
  ドデカン: { names: ['dodecanoate', 'laurate'], carbons: 12 },
  フタル: { names: ['phthalate'], carbons: 8 },
};

const alkeneGroups: Record<string, { en: string; carbons: number; kind: 'ene' | 'yne' }> = {
  ブチン: { en: 'butyne', carbons: 4, kind: 'yne' },
  ブテン: { en: 'butene', carbons: 4, kind: 'ene' },
  ペンチン: { en: 'pentyne', carbons: 5, kind: 'yne' },
  ペンテン: { en: 'pentene', carbons: 5, kind: 'ene' },
  ヘキシン: { en: 'hexyne', carbons: 6, kind: 'yne' },
  ヘキセン: { en: 'hexene', carbons: 6, kind: 'ene' },
  ヘプチン: { en: 'heptyne', carbons: 7, kind: 'yne' },
  ヘプテン: { en: 'heptene', carbons: 7, kind: 'ene' },
  オクチン: { en: 'octyne', carbons: 8, kind: 'yne' },
  オクテン: { en: 'octene', carbons: 8, kind: 'ene' },
  ノニン: { en: 'nonyne', carbons: 9, kind: 'yne' },
  ノネン: { en: 'nonene', carbons: 9, kind: 'ene' },
  デシン: { en: 'decyne', carbons: 10, kind: 'yne' },
  デセン: { en: 'decene', carbons: 10, kind: 'ene' },
  ドデシン: { en: 'dodecyne', carbons: 12, kind: 'yne' },
  ドデセン: { en: 'dodecene', carbons: 12, kind: 'ene' },
};

const cycloGroups: Record<string, { en: string; carbons: number; kind: 'ene' | 'yne' }> = {
  ブテン: { en: 'cyclobutene', carbons: 4, kind: 'ene' },
  ペンテン: { en: 'cyclopentene', carbons: 5, kind: 'ene' },
  ヘキセン: { en: 'cyclohexene', carbons: 6, kind: 'ene' },
  ヘプテン: { en: 'cycloheptene', carbons: 7, kind: 'ene' },
  オクテン: { en: 'cyclooctene', carbons: 8, kind: 'ene' },
  ノネン: { en: 'cyclononene', carbons: 9, kind: 'ene' },
  デセン: { en: 'cyclodecene', carbons: 10, kind: 'ene' },
  オクチン: { en: 'cyclooctyne', carbons: 8, kind: 'yne' },
  ノニン: { en: 'cyclononyne', carbons: 9, kind: 'yne' },
  デシン: { en: 'cyclodecyne', carbons: 10, kind: 'yne' },
};

const hydrateNumbers: Record<string, { en: string; count: number }> = {
  一: { en: 'monohydrate', count: 1 },
  二: { en: 'dihydrate', count: 2 },
  三: { en: 'trihydrate', count: 3 },
  四: { en: 'tetrahydrate', count: 4 },
  五: { en: 'pentahydrate', count: 5 },
  六: { en: 'hexahydrate', count: 6 },
  七: { en: 'heptahydrate', count: 7 },
  八: { en: 'octahydrate', count: 8 },
  九: { en: 'nonahydrate', count: 9 },
  十: { en: 'decahydrate', count: 10 },
};

type Extra = { names?: string[]; smiles?: string[]; cids?: string[] };

const hydrateBases: Record<string, Extra> = {
  炭酸ナトリウム: { names: ['sodium carbonate'], smiles: ['[Na+].[Na+].[O-]C([O-])=O'] },
  シュウ酸: { names: ['oxalic acid'], smiles: ['OC(=O)C(=O)O'] },
  シュウ酸カルシウム: { names: ['calcium oxalate'], smiles: ['[Ca+2].[O-]C(=O)C([O-])=O'] },
  チオ硫酸ナトリウム: { names: ['sodium thiosulfate'], smiles: ['[Na+].[Na+].[O-]S(=O)(=O)[S-]'] },
  チオシアン酸カリウム: { names: ['potassium thiocyanate'], smiles: ['[K+].[S-]C#N'] },
  '硫酸鉄(II)': { names: ['iron(2+) sulfate', 'iron(II) sulfate', 'ferrous sulfate'], smiles: ['[Fe+2].[O-]S(=O)(=O)[O-]'] },
  '硫酸銅(II)': { names: ['copper(2+) sulfate', 'copper(II) sulfate', 'cupric sulfate'], smiles: ['[Cu+2].[O-]S(=O)(=O)[O-]'] },
  硫酸銅: { names: ['copper(2+) sulfate', 'copper(II) sulfate', 'cupric sulfate'], smiles: ['[Cu+2].[O-]S(=O)(=O)[O-]'] },
  セッコウ: { names: ['calcium sulfate'], smiles: ['[Ca+2].[O-]S(=O)(=O)[O-]'] },
  ミョウバン: { names: ['potassium alum', 'potassium aluminum sulfate'], smiles: ['[K+].[Al+3].[O-]S(=O)(=O)[O-].[O-]S(=O)(=O)[O-]'] },
  'ヘキサシアノ鉄(II)酸カリウム': { names: ['potassium ferrocyanide'], smiles: ['[K+].[K+].[K+].[K+].[Fe+2].[C-]#N.[C-]#N.[C-]#N.[C-]#N.[C-]#N.[C-]#N'] },
};

const elementIons: Record<string, { en: string; symbol: string; charges: number[] }> = {
  亜鉛: { en: 'zinc', symbol: 'Zn', charges: [2] },
  アルミニウム: { en: 'aluminum', symbol: 'Al', charges: [3] },
  カリウム: { en: 'potassium', symbol: 'K', charges: [1] },
  カルシウム: { en: 'calcium', symbol: 'Ca', charges: [2] },
  金: { en: 'gold', symbol: 'Au', charges: [1, 3] },
  銀: { en: 'silver', symbol: 'Ag', charges: [1] },
  クロム: { en: 'chromium', symbol: 'Cr', charges: [2, 3] },
  コバルト: { en: 'cobalt', symbol: 'Co', charges: [2, 3] },
  水銀: { en: 'mercury', symbol: 'Hg', charges: [1, 2] },
  スズ: { en: 'tin', symbol: 'Sn', charges: [2, 4] },
  鉄: { en: 'iron', symbol: 'Fe', charges: [2, 3] },
  銅: { en: 'copper', symbol: 'Cu', charges: [1, 2] },
  ナトリウム: { en: 'sodium', symbol: 'Na', charges: [1] },
  鉛: { en: 'lead', symbol: 'Pb', charges: [2] },
  ニッケル: { en: 'nickel', symbol: 'Ni', charges: [2] },
  バリウム: { en: 'barium', symbol: 'Ba', charges: [2] },
  マグネシウム: { en: 'magnesium', symbol: 'Mg', charges: [2] },
  マンガン: { en: 'manganese', symbol: 'Mn', charges: [2, 4] },
  リチウム: { en: 'lithium', symbol: 'Li', charges: [1] },
};

const ionTable: Record<string, Extra> = {
  亜塩素酸イオン: { names: ['chlorite'], smiles: ['[O-]Cl=O'] },
  亜硝酸イオン: { names: ['nitrite'], smiles: ['[O-]N=O'] },
  亜硫酸イオン: { names: ['sulfite'], smiles: ['[O-]S(=O)[O-]'] },
  アンモニウムイオン: { names: ['ammonium'], smiles: ['[NH4+]'] },
  塩化物イオン: { names: ['chloride'], smiles: ['[Cl-]'] },
  塩素酸イオン: { names: ['chlorate'], smiles: ['[O-]Cl(=O)=O'] },
  オキソニウムイオン: { names: ['oxonium', 'hydronium'], smiles: ['[OH3+]'] },
  過塩素酸イオン: { names: ['perchlorate'], smiles: ['[O-]Cl(=O)(=O)=O'] },
  過酸化物イオン: { names: ['peroxide'], smiles: ['[O-][O-]'], cids: ['14774'] },
  過マンガン酸イオン: { names: ['permanganate'], smiles: ['[O-][Mn](=O)(=O)=O'] },
  クロム酸イオン: { names: ['chromate'], smiles: ['[O-][Cr](=O)(=O)[O-]'] },
  酢酸イオン: { names: ['acetate'], smiles: ['CC(=O)[O-]'] },
  酸化物イオン: { names: ['oxide'], smiles: ['[O-2]'] },
  シアン化物イオン: { names: ['cyanide'], smiles: ['[C-]#N'] },
  臭化物イオン: { names: ['bromide'], smiles: ['[Br-]'] },
  シュウ酸イオン: { names: ['oxalate'], smiles: ['[O-]C(=O)C([O-])=O'] },
  硝酸イオン: { names: ['nitrate'], smiles: ['[O-][N+](=O)[O-]'] },
  次亜塩素酸イオン: { names: ['hypochlorite'], smiles: ['[O-]Cl'] },
  二クロム酸イオン: { names: ['dichromate'], smiles: ['[O-][Cr](=O)(=O)O[Cr](=O)(=O)[O-]'] },
  水酸化物イオン: { names: ['hydroxide'], smiles: ['[OH-]'] },
  水素イオン: { names: ['hydrogen ion', 'proton'], smiles: ['[H+]'] },
  水素化物イオン: { names: ['hydride'], smiles: ['[H-]'] },
  炭酸イオン: { names: ['carbonate'], smiles: ['[O-]C([O-])=O'] },
  炭酸水素イオン: { names: ['bicarbonate', 'hydrogen carbonate'], smiles: ['[O-]C(=O)O'] },
  チオシアン酸イオン: { names: ['thiocyanate'], smiles: ['[S-]C#N'] },
  チオ硫酸イオン: { names: ['thiosulfate'], smiles: ['[O-]S(=O)(=O)[S-]'] },
  窒化物イオン: { names: ['nitride'], smiles: ['[N-3]'] },
  フェノキシドイオン: { names: ['phenoxide', 'phenolate'], smiles: ['[O-]c1ccccc1'] },
  フェノラートイオン: { names: ['phenoxide', 'phenolate'], smiles: ['[O-]c1ccccc1'] },
  フッ化物イオン: { names: ['fluoride'], smiles: ['[F-]'] },
  硫化物イオン: { names: ['sulfide'], smiles: ['[S-2]'] },
  硫酸イオン: { names: ['sulfate'], smiles: ['[O-]S(=O)(=O)[O-]'] },
  硫酸水素イオン: { names: ['hydrogen sulfate', 'bisulfate'], smiles: ['[O-]S(=O)(=O)O'] },
  リン化物イオン: { names: ['phosphide'], smiles: ['[P-3]'] },
  リン酸イオン: { names: ['phosphate'], smiles: ['[O-]P(=O)([O-])[O-]'] },
  リン酸水素イオン: { names: ['hydrogen phosphate'], smiles: ['[O-]P(=O)(O)[O-]'] },
  リン酸二水素イオン: { names: ['dihydrogen phosphate'], smiles: ['OP(=O)(O)[O-]'] },
  ヨウ化物イオン: { names: ['iodide'], smiles: ['[I-]'] },
  "ジアンミン銀(I)イオン": { names: ['diamminesilver(1+)', 'diamminesilver(I)'], smiles: ['[Ag+].N.N'] },
  "ジクロロ銀(I)酸イオン": { names: ['dichloroargentate(1-)'], smiles: ['[Ag+].[Cl-].[Cl-]'] },
  "ジシアノ銀(I)酸イオン": { names: ['dicyanoargentate(1-)'], smiles: ['[Ag+].[C-]#N.[C-]#N'] },
  "テトラアンミン亜鉛(II)イオン": { names: ['tetraamminezinc(2+)'], smiles: ['[Zn+2].N.N.N.N'] },
  "テトラアンミンジクロロコバルト(III)イオン": { names: ['tetraamminedichlorocobalt(3+)'], smiles: ['[Co+3].N.N.N.N.[Cl-].[Cl-]'] },
  "テトラアンミン銅(II)イオン": { names: ['tetraamminecopper(2+)'], smiles: ['[Cu+2].N.N.N.N'] },
  "テトラクロロ亜鉛(II)酸イオン": { names: ['tetrachlorozincate(2-)'], smiles: ['[Zn+2].[Cl-].[Cl-].[Cl-].[Cl-]'] },
  "テトラクロロアルミニウム(III)酸イオン": { names: ['tetrachloroaluminate(1-)'], smiles: ['[Al+3].[Cl-].[Cl-].[Cl-].[Cl-]'] },
  "テトラクロロコバルト(II)酸イオン": { names: ['tetrachlorocobaltate(2-)'], smiles: ['[Co+2].[Cl-].[Cl-].[Cl-].[Cl-]'] },
  "テトラクロロ鉄(III)酸イオン": { names: ['tetrachloroferrate(1-)'], smiles: ['[Fe+3].[Cl-].[Cl-].[Cl-].[Cl-]'] },
  "テトラクロロ銅(II)酸イオン": { names: ['tetrachlorocuprate(2-)'], smiles: ['[Cu+2].[Cl-].[Cl-].[Cl-].[Cl-]'] },
  "テトラクロロニッケル(II)酸イオン": { names: ['tetrachloronickelate(2-)'], smiles: ['[Ni+2].[Cl-].[Cl-].[Cl-].[Cl-]'] },
  "テトラシアノ亜鉛(II)酸イオン": { names: ['tetracyanozincate(2-)'], smiles: ['[Zn+2].[C-]#N.[C-]#N.[C-]#N.[C-]#N'] },
  "テトラシアノ銅(I)酸イオン": { names: ['tetracyanocuprate(3-)'], smiles: ['[Cu+].[C-]#N.[C-]#N.[C-]#N.[C-]#N'] },
  "テトラシアノニッケル(II)酸イオン": { names: ['tetracyanonickelate(2-)'], smiles: ['[Ni+2].[C-]#N.[C-]#N.[C-]#N.[C-]#N'] },
  "テトラヒドロキシド亜鉛(II)酸イオン": { names: ['tetrahydroxozincate(2-)'], smiles: ['[Zn+2].[OH-].[OH-].[OH-].[OH-]'] },
  テトラヒドロキシドアルミン酸イオン: { names: ['tetrahydroxoaluminate(1-)'], smiles: ['[Al+3].[OH-].[OH-].[OH-].[OH-]'] },
  "ヘキサアクア亜鉛(II)イオン": { names: ['hexaaquizinc(2+)', 'hexaaquazinc(2+)'], smiles: ['[Zn+2].O.O.O.O.O.O'] },
  "ヘキサアクアアルミニウム(III)イオン": { names: ['hexaaqualuminum(3+)', 'hexaaquaaluminum(3+)'], smiles: ['[Al+3].O.O.O.O.O.O'] },
  "ヘキサアクアコバルト(II)イオン": { names: ['hexaaquacobalt(2+)'], smiles: ['[Co+2].O.O.O.O.O.O'] },
  "ヘキサアクアコバルト(III)イオン": { names: ['hexaaquacobalt(3+)'], smiles: ['[Co+3].O.O.O.O.O.O'] },
  "ヘキサアクア鉄(II)イオン": { names: ['hexaaquairon(2+)'], smiles: ['[Fe+2].O.O.O.O.O.O'] },
  "ヘキサアクア鉄(III)イオン": { names: ['hexaaquairon(3+)'], smiles: ['[Fe+3].O.O.O.O.O.O'] },
  "ヘキサアクア銅(II)イオン": { names: ['hexaaquacopper(2+)'], smiles: ['[Cu+2].O.O.O.O.O.O'] },
  "ヘキサアクアニッケル(II)イオン": { names: ['hexaaquanickel(2+)'], smiles: ['[Ni+2].O.O.O.O.O.O'] },
  "ヘキサアンミンコバルト(III)イオン": { names: ['hexaamminecobalt(3+)'], smiles: ['[Co+3].N.N.N.N.N.N'] },
  "ヘキサアンミンニッケル(II)イオン": { names: ['hexaamminenickel(2+)'], smiles: ['[Ni+2].N.N.N.N.N.N'] },
  "ヘキサシアノコバルト(III)酸イオン": { names: ['hexacyanocobaltate(3-)'], smiles: ['[Co+3].[C-]#N.[C-]#N.[C-]#N.[C-]#N.[C-]#N.[C-]#N'] },
  "ヘキサシアノ鉄(II)酸イオン": { names: ['ferrocyanide', 'hexacyanoferrate(4-)'], smiles: ['[Fe+2].[C-]#N.[C-]#N.[C-]#N.[C-]#N.[C-]#N.[C-]#N'] },
  "ヘキサシアノ鉄(III)酸イオン": { names: ['ferricyanide', 'hexacyanoferrate(3-)'], smiles: ['[Fe+3].[C-]#N.[C-]#N.[C-]#N.[C-]#N.[C-]#N.[C-]#N'] },
  "ペンタアンミンクロロコバルト(III)イオン": { names: ['pentaamminechlorocobalt(3+)'], smiles: ['[Co+3].N.N.N.N.N.[Cl-]'] },
};

const moleculeTable: Record<string, Extra> = {
  塩素分子: { names: ['chlorine'], smiles: ['ClCl'] },
  酸素分子: { names: ['oxygen'], smiles: ['O=O'] },
  水素分子: { names: ['hydrogen'], smiles: ['[H][H]'] },
  窒素分子: { names: ['nitrogen'], smiles: ['N#N'] },
  臭素分子: { names: ['bromine'], smiles: ['BrBr'] },
  フッ素分子: { names: ['fluorine'], smiles: ['FF'] },
  ヨウ素分子: { names: ['iodine'], smiles: ['II'] },
  リン分子: { names: ['phosphorus'], smiles: [] },
};

const compoundTable: Record<string, Extra> = {
  アクリル酸ナトリウム: { names: ['sodium acrylate'], smiles: ['C=CC(=O)[O-].[Na+]'] },
  亜硫酸水素アンモニウム: { names: ['ammonium bisulfite', 'ammonium hydrogen sulfite'], smiles: ['[NH4+].[O-]S(=O)O'] },
  'α-グルコース': { names: ['alpha-D-glucose', 'α-D-glucose'], smiles: ['OC[C@H]1O[C@@H](O)[C@H](O)[C@@H](O)[C@@H]1O'] },
  'β-グルコース': { names: ['beta-D-glucose', 'β-D-glucose'], smiles: ['OC[C@H]1O[C@H](O)[C@H](O)[C@@H](O)[C@@H]1O'] },
  アロイソロイシン: { names: ['allo-isoleucine', 'L-allo-isoleucine'] },
  イソプロピルベンゼン: { names: ['isopropylbenzene', 'cumene'], smiles: ['CC(C)c1ccccc1'] },
  エチルメチルケトン: { names: ['2-butanone', 'ethyl methyl ketone'], smiles: ['CCC(C)=O'] },
  '塩化鉛(II)': { names: ['lead(II) chloride', 'lead dichloride'], smiles: ['[Pb+2].[Cl-].[Cl-]'] },
  塩化ビニリデン: { names: ['vinylidene chloride', '1,1-dichloroethene'], smiles: ['C=C(Cl)Cl'] },
  塩化ビニル: { names: ['vinyl chloride', 'chloroethene'], smiles: ['C=CCl'] },
  オレンジII: { names: ['orange II', 'acid orange 7'] },
  カーバイド: { names: ['calcium carbide'], cids: ['6352'] },
  高圧型BN: { names: ['boron nitride'], smiles: ['B#N'] },
  サリチル酸二ナトリウム: { names: ['disodium salicylate'], smiles: ['[Na+].[Na+].[O-]C(=O)c1ccccc1[O-]'] },
  酸化銀: { names: ['silver oxide', 'silver(I) oxide'], smiles: ['[Ag+].[Ag+].[O-2]'] },
  酸化ジルコニウム: { names: ['zirconium dioxide', 'zirconium(IV) oxide'], smiles: ['[O-2].[O-2].[Zr+4]'] },
  '酸化鉛(IV)': { names: ['lead dioxide', 'lead(IV) oxide'], smiles: ['[O-2].[O-2].[Pb+4]'] },
  四フッ化硫黄: { names: ['sulfur tetrafluoride'], smiles: ['FS(F)(F)F'] },
  十酸化四リン: { names: ['phosphorus pentoxide', 'tetraphosphorus decaoxide', 'diphosphorus pentoxide'], smiles: ['O=P12OP3(=O)OP(=O)(O1)OP(=O)(O2)O3'] },
  酒石酸ナトリウムカリウム: { names: ['potassium sodium tartrate'], smiles: ['[K+].[Na+].[O-]C(=O)[C@H](O)[C@@H](O)C([O-])=O'] },
  ジブロモインジゴ: { names: ["6,6'-dibromoindigo", 'dibromoindigo'] },
  '水酸化スズ(IV)': { names: ['tin(IV) hydroxide', 'stannic hydroxide'], smiles: ['[Sn+4].[OH-].[OH-].[OH-].[OH-]'] },
  '水酸化鉄(II)': { names: ['iron(II) hydroxide', 'ferrous hydroxide'], smiles: ['[Fe+2].[OH-].[OH-]'] },
  スルファアミド: { names: ['sulfamide', 'sulfuric diamide'], smiles: ['NS(=O)(=O)N'] },
  ソルビトース: { names: ['sorbose'] },
  炭酸水素マグネシウム: { names: ['magnesium bicarbonate'], smiles: ['[Mg+2].[O-]C(=O)O.[O-]C(=O)O'] },
  チオシアン酸カリウム一水和物: { names: ['potassium thiocyanate monohydrate'], smiles: ['[K+].[S-]C#N.O'] },
  'テトラアンミン銅(II)水酸化物': { names: ['tetraamminecopper(II) hydroxide'], smiles: ['[Cu+2].N.N.N.N.[OH-].[OH-]'] },
  トリニトロフェノール: { names: ['picric acid', '2,4,6-trinitrophenol'], smiles: ['Oc1c([N+](=O)[O-])cc([N+](=O)[O-])cc1[N+](=O)[O-]'] },
  ドデカノール: { names: ['1-dodecanol', 'dodecan-1-ol'], smiles: ['CCCCCCCCCCCCO'] },
  パラジビニルベンゼン: { names: ['1,4-divinylbenzene', 'p-divinylbenzene'], smiles: ['C=Cc1ccc(C=C)cc1'] },
  パラフェニルアゾフェノール: { names: ['4-phenylazophenol'], smiles: ['Oc1ccc(/N=N/c2ccccc2)cc1'] },
  ヒドロキシアパタイト: { names: ['hydroxyapatite'], smiles: ['[Ca+2].[Ca+2].[Ca+2].[Ca+2].[Ca+2].[O-]P(=O)([O-])[O-].[O-]P(=O)([O-])[O-].[O-]P(=O)([O-])[O-].[OH-].[OH-]'] },
  フッ素ゴム: { names: [] },
  プロパントリオール: { names: ['glycerol', 'propane-1,2,3-triol'], smiles: ['OCC(O)CO'] },
  マンガン酸カリウム: { names: ['potassium manganate'], smiles: ['[K+].[O-][Mn](=O)(=O)[O-]'] },
  ミョウバン: { names: ['potassium aluminum sulfate dodecahydrate', 'potassium alum dodecahydrate'], smiles: ['[K+].[Al+3].[O-]S(=O)(=O)[O-].[O-]S(=O)(=O)[O-].O.O.O.O.O.O.O.O.O.O.O.O'] },
  '硫化水銀(II)': { names: ['mercury(II) sulfide', 'mercuric sulfide'], smiles: ['[Hg+2].[S-2]'] },
  '硫化銅(I)': { names: ['copper(I) sulfide', 'cuprous sulfide'], smiles: ['[Cu+].[Cu+].[S-2]'] },
  '硫酸銅(II)無水物': { names: ['copper(II) sulfate', 'copper sulfate'], smiles: ['[Cu+2].[O-]S(=O)(=O)[O-]'] },
  リン酸カリウム: { names: ['tripotassium phosphate', 'potassium phosphate tribasic'], smiles: ['[K+].[K+].[K+].[O-]P(=O)([O-])[O-]'] },
  リン酸水素アンモニウム: { names: ['ammonium hydrogen phosphate', 'diammonium hydrogen phosphate'], smiles: ['[NH4+].[NH4+].[O-]P(=O)(O)[O-]'] },
  リン酸水素カリウム: { names: ['potassium hydrogen phosphate', 'dipotassium hydrogen phosphate'], smiles: ['[K+].[K+].[O-]P(=O)(O)[O-]'] },
  リン酸水素ナトリウム: { names: ['sodium hydrogen phosphate', 'disodium hydrogen phosphate'], smiles: ['[Na+].[Na+].[O-]P(=O)(O)[O-]'] },
  '緑青（塩基性炭酸銅）': { names: ['basic copper carbonate'], smiles: ['[Cu+2].[Cu+2].[O-]C(=O)[O-].[OH-].[OH-]'] },
  鉛白: { names: ['basic lead carbonate', 'lead white'], smiles: ['[Pb+2].[Pb+2].[Pb+2].[O-]C(=O)[O-].[O-]C(=O)[O-].[OH-].[OH-]'] },
  セッコウ: { names: ['calcium sulfate dihydrate', 'gypsum'], smiles: ['[Ca+2].[O-]S(=O)(=O)[O-].O.O'] },
  焼セッコウ: { names: ['calcium sulfate hemihydrate', 'plaster of paris'], smiles: [] },
  'ヘキサシアノ鉄(II)酸カリウム三水和物': { names: ['potassium ferrocyanide trihydrate'], smiles: ['[K+].[K+].[K+].[K+].[Fe+2].[C-]#N.[C-]#N.[C-]#N.[C-]#N.[C-]#N.[C-]#N.O.O.O'] },
  メタンハイドレート: { names: ['methane hydrate', 'methane clathrate'] },
  クレゾール: { names: ['cresol', 'm-cresol', 'p-cresol', 'o-cresol'] },
  トルイジン: { names: ['toluidine', 'p-toluidine', 'o-toluidine', 'm-toluidine'] },
  ニトロアニリン: { names: ['nitroaniline', 'p-nitroaniline', 'o-nitroaniline', 'm-nitroaniline'] },
  '水酸化鉄(III)': { names: ['ferric hydroxide', 'iron(III) hydroxide'], smiles: ['[Fe+3].[OH-].[OH-].[OH-]'] },
  '水酸化クロム(III)': { names: ['chromium(III) hydroxide', 'chromic hydroxide'], cids: ['166720'] },
  '硫化銅(II)': { names: ['copper(II) sulfide', 'cupric sulfide'], smiles: ['[Cu+2].[S-2]'] },
  過ヨウ素酸: { names: ['metaperiodic acid', 'periodic acid'], smiles: ['OI(=O)(=O)=O'] },
};

/** 日本語名では Wikidata の項目を引けない名前。項目の QID を直接指定する。 */
const directItems: Record<string, string> = {
  高度さらし粉: 'Q407300',
  窒化物イオン: 'Q27109979',
};

/**
 * 単一の物質でない (高分子・混合物・溶液・異性体の総称) 名前の Wikidata の項目。
 * PubChem に単一の CID が無いので、物質の種類を表す項目を出典にする。
 * 日本語のラベルが名前と一致しない項目 (テフロン・ナイロン66 など) もここで指定する。
 * 項目は Wikidata の日本語・英語のラベルと日本語版 Wikipedia の記事名で確認した。
 */
const classItems: Record<string, string> = {
  'アクリロニトリル・ブタジエンゴム': 'Q145246',
  アミノ酸: 'Q8066',
  アミロース: 'Q207466',
  アミロペクチン: 'Q271643',
  アルキルベンゼンスルホン酸ナトリウム: 'Q25997897',
  キチン: 'Q161219',
  キトサン: 'Q408510',
  グリコーゲン: 'Q174936',
  クレゾール: 'Q413524',
  さらし粉: 'Q4498264',
  シアノアクリレート: 'Q427161',
  'スチレン・ブタジエンゴム': 'Q146429',
  セファロスポリン: 'Q271021',
  セルロース: 'Q80294',
  長石: 'Q170258',
  テフロン: 'Q143252',
  天然ゴム: 'Q131877',
  デンプン: 'Q41534',
  トルイジン: 'Q312373',
  ナイロン6: 'Q109454',
  ナイロン66: 'Q7071155',
  ニトロアニリン: 'Q4321630',
  パラホルムアルデヒド: 'Q418566',
  'ビスフェノールA系ポリカーボネート': 'Q110254858',
  フェノール樹脂: 'Q145897',
  フッ素ゴム: 'Q4493247',
  ホルマリン: 'Q2362625',
  ポビドンヨード: 'Q241516',
  ポリアクリル酸ナトリウム: 'Q737169',
  ポリアクリロニトリル: 'Q145421',
  ポリエチレン: 'Q143429',
  ポリエチレンテレフタラート: 'Q145863',
  ポリ塩化ビニル: 'Q146368',
  ポリクロロプレン: 'Q143937',
  ポリ酢酸ビニル: 'Q146354',
  ポリスチレン: 'Q146243',
  ポリ乳酸: 'Q413769',
  ポリビニルアルコール: 'Q146339',
  ポリブタジエン: 'Q143668',
  ポリプロピレン: 'Q146174',
  ポリメタクリル酸メチル: 'Q146123',
  ボーキサイト: 'Q102078',
  水ガラス: 'Q1636041',
  メタンハイドレート: 'Q389036',
};

/** 単一の物質でない名前。式の照合をせず、classItems の項目を出典にする。 */
const nonSingleNames = new Set([
  'アクリロニトリル・ブタジエンゴム', 'アミノ酸', 'アミロース', 'アミロペクチン',
  'アルキルベンゼンスルホン酸ナトリウム', 'キチン', 'キトサン', 'グリコーゲン', 'クレゾール',
  'さらし粉', 'シアノアクリレート', 'スチレン・ブタジエンゴム', 'セファロスポリン',
  'セルロース', '長石', 'テフロン', '天然ゴム', 'デンプン', 'トルイジン', 'ナイロン6', 'ナイロン66',
  'ニトロアニリン', 'パラホルムアルデヒド', 'ビスフェノールA系ポリカーボネート', 'フェノール樹脂',
  'フッ素ゴム', 'ホルマリン', 'ポビドンヨード', 'ポリアクリル酸ナトリウム', 'ポリアクリロニトリル',
  'ポリエチレン', 'ポリエチレンテレフタラート', 'ポリ塩化ビニル', 'ポリクロロプレン', 'ポリ酢酸ビニル',
  'ポリスチレン', 'ポリ乳酸', 'ポリビニルアルコール', 'ポリブタジエン', 'ポリプロピレン',
  'ポリメタクリル酸メチル', 'ボーキサイト', '水ガラス', 'メタンハイドレート',
]);

/** 化学名の規則から英語名と SMILES の候補を作る。PubChem で組成を確かめてから使う。 */
function ruleCandidates(name: string): Candidate[] {
  const result: Candidate[] = [];
  const seen = new Set<string>();
  const add = (kind: Candidate['kind'], value: string): void => {
    const key = `${kind}:${value}`;
    if (value !== '' && !seen.has(key)) {
      seen.add(key);
      result.push({ kind, value });
    }
  };
  const addExtra = (extra: Extra | undefined): void => {
    for (const candidate of extra?.names ?? []) add('name', candidate);
    for (const candidate of extra?.smiles ?? []) add('smiles', candidate);
    for (const candidate of extra?.cids ?? []) add('cid', candidate);
  };

  // エステル: エタン酸エチル -> ethyl acetate / ethyl ethanoate
  const ester = /^(.*?)酸(メチル|エチル|プロピル|ブチル|ペンチル|ヘキシル|ヘプチル|オクチル|ノニル|デシル|ウンデシル|ドデシル)$/.exec(name);
  if (ester !== null) {
    const acid = acidGroups[ester[1]!];
    const alkyl = alkylGroups[ester[2]!];
    if (acid !== undefined && alkyl !== undefined) {
      for (const acidName of acid.names) {
        add('name', `${alkyl.en} ${acidName}`);
        add('name', `${acidName} ${alkyl.en}`);
      }
      if (acid.carbons === 1) add('smiles', `O=CO${'C'.repeat(alkyl.carbons)}`);
      else add('smiles', `${'C'.repeat(acid.carbons - 1)}C(=O)O${'C'.repeat(alkyl.carbons)}`);
    }
    return result;
  }

  // エーテル: エチルオクチルエーテル -> ethyl octyl ether / SMILES
  const ether = /^(メチル|エチル|プロピル|ブチル|ペンチル|ヘキシル|ヘプチル|オクチル|ノニル|デシル|ウンデシル|ドデシル)(メチル|エチル|プロピル|ブチル|ペンチル|ヘキシル|ヘプチル|オクチル|ノニル|デシル|ウンデシル|ドデシル)エーテル$/.exec(name);
  if (ether !== null) {
    const a = alkylGroups[ether[1]!];
    const b = alkylGroups[ether[2]!];
    if (a !== undefined && b !== undefined) {
      add('name', `${a.en} ${b.en} ether`);
      add('name', `${b.en} ${a.en} ether`);
      add('smiles', `${'C'.repeat(a.carbons)}O${'C'.repeat(b.carbons)}`);
    }
    return result;
  }

  // 対称エーテル: ジオクチルエーテル -> dioctyl ether
  const diether = /^ジ(メチル|エチル|プロピル|ブチル|ペンチル|ヘキシル|ヘプチル|オクチル|ノニル|デシル|ウンデシル|ドデシル)エーテル$/.exec(name);
  if (diether !== null) {
    const group = alkylGroups[diether[1]!];
    if (group !== undefined) {
      add('name', `di${group.en} ether`);
      add('smiles', `${'C'.repeat(group.carbons)}O${'C'.repeat(group.carbons)}`);
    }
    return result;
  }

  // アルコキシド: ナトリウムブトキシド -> sodium butoxide / [Na+].CCCC[O-]
  const alkoxide = /^ナトリウム(ブト|プロポ|ペンチル|ヘキシル|ヘプチル|オクチル|ノニル|デシル)(?:オ)?キシド$/.exec(name);
  if (alkoxide !== null) {
    const groups: Record<string, { en: string; carbons: number }> = {
      ブト: { en: 'butyl', carbons: 4 },
      プロポ: { en: 'propyl', carbons: 3 },
      ペンチル: { en: 'pentyl', carbons: 5 },
      ヘキシル: { en: 'hexyl', carbons: 6 },
      ヘプチル: { en: 'heptyl', carbons: 7 },
      オクチル: { en: 'octyl', carbons: 8 },
      ノニル: { en: 'nonyl', carbons: 9 },
      デシル: { en: 'decyl', carbons: 10 },
    };
    const group = groups[alkoxide[1]!];
    if (group !== undefined) {
      add('name', `sodium ${group.en}oxide`);
      add('name', `sodium ${group.en} alcoholate`);
      add('smiles', `[Na+].${'C'.repeat(group.carbons)}[O-]`);
    }
    return result;
  }

  // シス・トランス異性体: シス-2-ブテン -> cis-2-butene
  const stereo = /^(シス|トランス)-(\d+)-(.+)$/.exec(name);
  if (stereo !== null) {
    const group = alkeneGroups[stereo[3]!];
    if (group !== undefined) {
      const en = stereo[1] === 'シス' ? 'cis' : 'trans';
      add('name', `${en}-${stereo[2]}-${group.en}`);
      if (group.carbons === 4 && group.kind === 'ene') {
        add('smiles', stereo[1] === 'シス' ? 'C/C=C\\C' : 'C/C=C/C');
      }
    }
    return result;
  }

  // アルケン・アルキン: 1-オクチン -> 1-octyne
  const chain = /^(\d+)-?(.+)$/.exec(name);
  if (chain !== null) {
    const group = alkeneGroups[chain[2]!];
    if (group !== undefined) {
      add('name', `${chain[1]}-${group.en}`);
      add('smiles', `${group.kind === 'ene' ? 'C=C' : 'C#C'}${'C'.repeat(group.carbons - 2)}`);
    }
    return result;
  }

  // シクロアルケン・シクロアルキン: シクロヘキセン -> cyclohexene
  const cyclo = /^シクロ(.+)$/.exec(name);
  if (cyclo !== null) {
    const group = cycloGroups[cyclo[1]!];
    if (group !== undefined) {
      add('name', group.en);
      add('smiles', group.kind === 'ene'
        ? `C1=C${'C'.repeat(group.carbons - 3)}C1`
        : `C1#C${'C'.repeat(group.carbons - 3)}C1`);
    }
    return result;
  }

  // 水和物: 炭酸ナトリウム十水和物 -> sodium carbonate decahydrate
  const hydrate = /^(.+?)([一二三四五六七八九十])水和物$/.exec(name);
  if (hydrate !== null) {
    const base = hydrateBases[hydrate[1]!];
    const number = hydrateNumbers[hydrate[2]!];
    if (base !== undefined && number !== undefined) {
      for (const baseName of base.names ?? []) add('name', `${baseName} ${number.en}`);
      for (const smiles of base.smiles ?? []) add('smiles', `${smiles}${'.O'.repeat(number.count)}`);
    }
    return result;
  }

  // 単原子イオン: 亜鉛イオン -> zinc(2+) / [Zn+2]
  const ion = /^(.+?)(?:\((I|II|III|IV|V|VI|VII|VIII|IX|X)\))?イオン$/.exec(name);
  if (ion !== null) {
    const element = elementIons[ion[1]!];
    if (element !== undefined) {
      const requested = ion[2];
      const charges = requested === undefined
        ? element.charges
        : [['I', 1], ['II', 2], ['III', 3], ['IV', 4], ['V', 5], ['VI', 6], ['VII', 7], ['VIII', 8], ['IX', 9], ['X', 10]]
          .filter(([roman]) => roman === requested).map(([, charge]) => charge as number);
      for (const charge of charges) {
        add('name', `${element.en}(${charge}+)`);
        add('smiles', `[${element.symbol}${charge === 1 ? '+' : `+${charge}`}]`);
      }
      add('name', `${element.en} ion`);
      return result;
    }
  }

  addExtra(ionTable[name]);
  addExtra(moleculeTable[name]);
  addExtra(compoundTable[name]);
  return result;
}

// --- 1 行の出典を決める -----------------------------------------------------------------------

type RowResult = {
  row: Row;
  verified?: Verified;
  wikidataOnly?: string;
  mismatch: { candidate: Candidate; formula: string }[];
  tried: Candidate[];
};

async function resolveRow(row: Row, items: Item[], cidFormulas: Map<string, string>): Promise<RowResult> {
  const tried: Candidate[] = [];
  const mismatch: { candidate: Candidate; formula: string }[] = [];

  if (nonSingleNames.has(row.name) || composition(row.formula) === null) {
    // 高分子・混合物などは PubChem に単一の CID が無い。Wikidata の項目を出典にする。
    const qid = classItems[row.name];
    return qid === undefined ? { row, mismatch, tried } : { row, wikidataOnly: qid, mismatch, tried };
  }

  // 1. Wikidata の CID をまとめて引いた結果を使う。
  for (const item of items) {
    if (item.cid === undefined) continue;
    const candidate: Candidate = { kind: 'cid', value: item.cid };
    tried.push(candidate);
    const formula = cidFormulas.get(item.cid);
    if (formula !== undefined) {
      if (sameComposition(row.formula, formula)) {
        return { row, verified: { cid: item.cid, formula, method: 'cid', value: item.cid }, mismatch, tried };
      }
      mismatch.push({ candidate, formula });
    }
  }

  // 2. Wikidata の InChIKey・SMILES・英語ラベル。
  for (const item of items) {
    if (item.inchikey !== undefined) tried.push({ kind: 'inchikey', value: item.inchikey });
    if (item.smiles !== undefined) tried.push({ kind: 'smiles', value: item.smiles });
    if (item.en !== undefined) tried.push({ kind: 'name', value: item.en });
  }

  // 3. 規則から作った英語名・SMILES。
  tried.push(...ruleCandidates(row.name));

  const seen = new Set<string>();
  for (const candidate of tried) {
    const key = `${candidate.kind}:${candidate.value}`;
    if (seen.has(key)) continue;
    seen.add(key);
    // Wikidata の CID は 1 でまとめて引いた結果を使う。規則で指定した CID だけここで引く。
    if (candidate.kind === 'cid') {
      const known = cidFormulas.get(candidate.value);
      if (known !== undefined) {
        if (sameComposition(row.formula, known)) {
          return { row, verified: { cid: candidate.value, formula: known, method: 'cid', value: candidate.value }, mismatch, tried };
        }
        continue;
      }
    }
    const found = await fetchCandidate(candidate);
    if (found.length === 0) continue;
    const hit = found.find((property) => property.MolecularFormula !== undefined && sameComposition(row.formula, property.MolecularFormula));
    if (hit?.CID !== undefined && hit.MolecularFormula !== undefined) {
      return { row, verified: { cid: String(hit.CID), formula: hit.MolecularFormula, method: candidate.kind, value: candidate.value }, mismatch, tried };
    }
    const first = found.find((property) => property.MolecularFormula !== undefined);
    if (first?.MolecularFormula !== undefined) mismatch.push({ candidate, formula: first.MolecularFormula });
  }

  // 4. PubChem に CID が無くても、Wikidata の式が辞書の式と同じなら Wikidata を出典にする。
  for (const item of items) {
    if (item.formula !== undefined && sameComposition(row.formula, item.formula)) {
      return { row, wikidataOnly: item.qid, mismatch, tried };
    }
  }

  return { row, mismatch, tried };
}

// --- 書き出し ---------------------------------------------------------------------------------

type NameMismatch = { row: Row; source: string };

type Report = {
  verified: RowResult[];
  wikidataOnly: RowResult[];
  unresolved: RowResult[];
  nonSingle: RowResult[];
  mismatched: RowResult[];
  nameMismatches: NameMismatch[];
};

function writeReport(report: Report, file: string): void {
  const lines: string[] = [];
  const source = (result: RowResult): string => result.verified !== undefined
    ? `https://pubchem.ncbi.nlm.nih.gov/compound/${result.verified.cid}`
    : result.wikidataOnly !== undefined
      ? `https://www.wikidata.org/wiki/${result.wikidataOnly}`
      : '';
  lines.push('# 出典を確認できた行 (PubChem)');
  for (const result of report.verified) {
    lines.push(`${result.row.name}\t${result.row.formula}\t${result.row.kind}\t${source(result)}\t${result.verified!.method}:${result.verified!.value}`);
  }
  lines.push('', '# 出典を確認できた行 (Wikidata のみ。PubChem に CID が無い)');
  const nonSingleLines = new Set(report.nonSingle.map((result) => result.row.lineIndex));
  for (const result of report.wikidataOnly) {
    if (nonSingleLines.has(result.row.lineIndex)) continue;
    lines.push(`${result.row.name}\t${result.row.formula}\t${result.row.kind}\t${source(result)}`);
  }
  lines.push('', '# 出典を確認できなかった行');
  for (const result of report.unresolved) {
    lines.push(`${result.row.name}\t${result.row.formula}\t${result.row.kind}\t${result.tried.map((c) => `${c.kind}:${c.value}`).join(' | ')}`);
  }
  lines.push('', '# 単一の物質でない行 (高分子・混合物・溶液・異性体の総称)');
  for (const result of report.nonSingle) {
    const url = source(result);
    lines.push(`${result.row.name}\t${result.row.formula}\t${result.row.kind}\t${url === '' ? '出典なし' : url}`);
  }
  lines.push('', '# 式が合わなかった行 (PubChem/Wikidata が返した式)');
  for (const result of report.mismatched) {
    lines.push(`${result.row.name}\t${result.row.formula}\t${result.row.kind}\t${result.mismatch.map((m) => `${m.candidate.kind}:${m.candidate.value} => ${m.formula}`).join(' | ')}`);
  }
  lines.push('', '# 名前を出典の名前と照合できなかった行');
  for (const result of report.nameMismatches) {
    lines.push(`${result.row.name}\t${result.row.formula}\t${result.row.kind}\t${result.source}`);
  }
  fs.writeFileSync(file, `${lines.join('\n')}\n`);
}

function writeDictionary(lines: string[], results: Map<number, RowResult>): void {
  for (const [lineIndex, result] of results) {
    const line = lines[lineIndex]!;
    const fields = line.split('\t');
    const existing = fields[4] ?? '';
    const verified = result.verified !== undefined
      ? `https://pubchem.ncbi.nlm.nih.gov/compound/${result.verified.cid}`
      : result.wikidataOnly !== undefined
        ? `https://www.wikidata.org/wiki/${result.wikidataOnly}`
        : existing === '' ? '-' : existing;
    lines[lineIndex] = [fields[0]!, fields[1]!, fields[2]!, fields[3]!, verified].join('\t');
  }
  fs.writeFileSync(dictionaryPath, lines.join('\n'));
}

// --- 入口 -------------------------------------------------------------------------------------

function argument(name: string): string | undefined {
  const index = process.argv.indexOf(name);
  return index >= 0 ? process.argv[index + 1] : undefined;
}

async function main(): Promise<void> {
  const { lines, rows } = readRows();
  const reportPath = argument('--report');
  const dryRun = process.argv.includes('--dry-run');
  const strict = process.argv.includes('--strict');
  const checkNames = process.argv.includes('--names');
  const limitText = argument('--limit');
  const limit = limitText === undefined ? rows.length : Number(limitText);
  const only = argument('--only');

  const target = rows
    .filter((row) => only === undefined || row.name.includes(only) || row.reading.includes(only))
    .slice(0, limit);
  const names = [...new Set(target.map((row) => row.name))];
  console.error(`Wikidata を引いています (${names.length} 名)…`);
  const items = await lookupItems(names);

  const missing = names.filter((name) => (items.get(name) ?? []).length === 0);
  if (missing.length > 0) {
    console.error(`Wikidata に項目が無い ${missing.length} 名を日本語版 Wikipedia から引いています…`);
    const fromWikipedia = await lookupWikipedia(missing);
    for (const [name, found] of fromWikipedia) for (const item of found) addItem(items, name, item);
  }

  // 日本語名では引けない項目を QID から補う。
  const direct = Object.entries(directItems).filter(([name]) => (items.get(name) ?? []).length === 0);
  if (direct.length > 0) {
    const byQid = await lookupQids(direct.map(([, qid]) => qid));
    for (const [name, qid] of direct) {
      const item = byQid.get(qid);
      if (item !== undefined) addItem(items, name, item);
    }
  }

  // Wikidata の CID をまとめて引く。
  const allCids = [...new Set([...items.values()].flat().map((item) => item.cid).filter((cid): cid is string => cid !== undefined))];
  console.error(`PubChem の CID を引いています (${allCids.length} 件)…`);
  const cidFormulas = await fetchCidFormulas(allCids);

  const results = new Map<number, RowResult>();
  const report: Report = { verified: [], wikidataOnly: [], unresolved: [], nonSingle: [], mismatched: [], nameMismatches: [] };
  let done = 0;
  for (const row of target) {
    const result = await resolveRow(row, items.get(row.name) ?? [], cidFormulas);
    results.set(row.lineIndex, result);
    const nonSingle = nonSingleNames.has(row.name) || composition(row.formula) === null;
    if (result.verified !== undefined) report.verified.push(result);
    else if (result.wikidataOnly !== undefined) report.wikidataOnly.push(result);
    else if (nonSingle) report.nonSingle.push(result);
    else report.unresolved.push(result);
    if (nonSingle && result.wikidataOnly !== undefined) report.nonSingle.push(result);
    if (result.mismatch.length > 0) report.mismatched.push(result);
    done++;
    if (done % 50 === 0) console.error(`${done}/${target.length}`);
  }

  if (checkNames) {
    const nameTargets = [...results.values()].filter((result) => isRuleName(result.row.name));
    const cids = [...new Set(nameTargets.map((result) => result.verified?.cid ?? cidOfSource(result.row.source)).filter((cid): cid is string => cid !== undefined))];
    const qids = [...new Set(nameTargets.map((result) => result.wikidataOnly ?? qidOfSource(result.row.source)).filter((qid): qid is string => qid !== undefined))];
    console.error(`名前を照合しています (PubChem ${cids.length} 件、Wikidata ${qids.length} 件)…`);
    const [namesByCid, namesByQid] = await Promise.all([lookupNamesByCids(cids), lookupNamesByQids(qids)]);
    for (const result of nameTargets) {
      const cid = result.verified?.cid ?? cidOfSource(result.row.source);
      const qid = result.wikidataOnly ?? qidOfSource(result.row.source);
      const info = (cid === undefined ? undefined : namesByCid.get(cid)) ?? (qid === undefined ? undefined : namesByQid.get(qid));
      if (!matchesName(result.row.name, info, result.verified)) {
        const source = cid !== undefined ? `https://pubchem.ncbi.nlm.nih.gov/compound/${cid}` : qid !== undefined ? `https://www.wikidata.org/wiki/${qid}` : result.row.source;
        report.nameMismatches.push({ row: result.row, source });
      }
    }
  }

  if (!dryRun) writeDictionary(lines, results);
  if (reportPath !== undefined) writeReport(report, reportPath);

  const sourced = report.verified.length + report.wikidataOnly.length;
  console.error('');
  console.error(`出典あり: ${sourced} / ${target.length}`);
  console.error(`  PubChem: ${report.verified.length}`);
  console.error(`  Wikidata のみ: ${report.wikidataOnly.length}`);
  console.error(`単一物質でない: ${report.nonSingle.length}`);
  console.error(`出典なし: ${report.unresolved.length}`);
  console.error(`式が合わない候補があった行: ${report.mismatched.length}`);
  if (checkNames) console.error(`名前が合わない行: ${report.nameMismatches.length}`);
  if (reportPath !== undefined) console.error(`報告: ${reportPath}`);
  if (strict && (report.unresolved.length > 0 || report.nameMismatches.length > 0)) process.exitCode = 1;
}

await main();
