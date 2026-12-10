// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
//
// dictionaries/*.txt の形式を確かめる (Pull Request のチェック「辞書の形式」で使う)。
//   node tools/check-dictionaries.ts [ファイル …]   … 省略するとすべての辞書
// 読み込めない行 (エラー) があれば終了コード 1。直した方がよい行 (警告) は表示だけ。
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const self = fileURLToPath(import.meta.url);
const root = path.join(path.dirname(self), '..', 'dictionaries');
const hiragana = /^[ぁ-ゖー゛゜ゔ]+$/;
const kana = /^[ぁ-ゖァ-ヺー・ゔヴ]+$/;
const ascii = /^[\x21-\x7e]+$/;
// Mozc の品詞名 (src/data/rules/user_pos.def の 1 列目)
const mozcPos = new Set(['品詞なし', '名詞', '短縮よみ', 'サジェストのみ', '固有名詞', '人名', '姓', '名', '組織', '地名', '名詞サ変', '名詞形動', '数',
  'アルファベット', '記号', '顔文字', '副詞', '連体詞', '接続詞', '感動詞', '接頭語', '助数詞', '接尾一般', '接尾人名', '接尾地名',
  '動詞ワ行五段', '動詞カ行五段', '動詞サ行五段', '動詞タ行五段', '動詞ナ行五段', '動詞マ行五段', '動詞ラ行五段', '動詞ガ行五段', '動詞バ行五段',
  '動詞ハ行四段', '動詞一段', '動詞カ変', '動詞サ変', '動詞ザ変', '動詞ラ変', '形容詞', '終助詞', '句読点', '独立語', '抑制単語']);
// Core (WordList.ParseWords・ProperNouns.AddText) の語の区切り。全角空白は区切りでない (含むトークンは語にならず捨てられる)
const coreTokens = (line: string): string[] => line.split(/[ \t\r,]+/).filter(Boolean);

type Problem = string | null;
type Format = (line: string) => Problem[];

/**
 * カタカナだけで書いた名前の読み。名前がカタカナ・数字・ハイフン・中黒だけのとき、
 * カタカナをひらがなにしてハイフンと中黒を除いたものを返す。それ以外の名前は null。
 * 数字の位置や長音まで名前から決まるので、読みが名前と食い違っていれば打っても引けない。
 */
function kanaReadingOf(name: string): string | null {
  if (!/^[ァ-ヺー・0-9-]+$/.test(name)) return null;
  return name.replace(/[ァ-ヺ]/g, c => String.fromCharCode(c.charCodeAt(0) - 0x60)).replace(/[・-]/g, '');
}
interface Config {
  format: Format;
  commentAt?: (line: string) => number;
  untrimmed?: boolean;
  keysOf?: (line: string) => [string, string][];
  allowRepeats?: boolean;
  sections?: () => (line: string) => string[];
}
/** 問題の場所と内容。line は無いこともある */
export interface Issue { line?: number; message: string }

/**
 * 辞書ごとの扱い。各辞書には既定 (checkDictionary) と違う項目だけを書く。
 *   format    … # 以降を除いた行を渡すと、エラーの並び (null は問題なし) を返す。必須
 *   commentAt … コメントの始まり (無ければ -1)。Core の読み方に合わせる。既定は # から行末まで
 *   untrimmed … 前後の空白を除かずに format に渡すか。既定は除く
 *   keysOf    … 重複を見る単位 ([キー, 中身] の並び)。既定は行全体。
 *               キーが同じで中身が違えば、後の行が前の行を上書きするか、どちらが効くか決まらないのでエラー。中身まで同じなら警告
 *   allowRepeats … 中身まで同じ重複を警告しないか。既定は警告する
 *   sections  … 節で決まりが変わる辞書の検査を作る関数。作った検査に 1 行ずつ (\r を除いた行全体) 渡すとエラーの並びを返す。既定は無し
 */
const dictionaries: Record<string, Config> = {
  // 読み 候補 候補 … (空白区切り)。読みは打ったときの読みと完全一致で引くので、キーを打って作れる文字列だけを通す。
  // 記号の行 (/ @ . ,) は読みが記号。ローマ字入力で全角になる記号 (-> の読みは ー＞) も通す。全角の英数字は打っても出てこない
  'candidates.txt': {
    format: spaced((reading, rest) => [
      hiragana.test(reading) || /^[\x21-\x7e]+$/.test(reading) || /^[ー！-／：-＠［-｀｛-～]+$/.test(reading) ? null : `読み「${reading}」がひらがなでも記号でもない`,
      rest.length === 0 ? '候補が無い' : null,
    ]),
  },
  'brands.txt': {
    format: spaced((reading, rest) => [
      hiragana.test(reading) ? null : `読み「${reading}」がひらがなでない`,
      rest.length === 0 ? '候補が無い' : null,
      ...rest.filter(w => !ascii.test(w.replace(/[ÈÉÊËÀÂÔÛÙ'’&-]/g, 'x'))).map(w => `「${w}」が英字でない`),
    ]),
  },
  'loanwords.txt': {
    format: spaced((reading, rest) => [hiragana.test(reading) ? null : `読み「${reading}」がひらがなでない`, rest.length === 0 ? '候補が無い' : null]),
  },
  // 英単語 カタカナ カタカナ …。Core は打った英字を小文字にして引く
  'katakana-spellings.txt': {
    format: spaced((word, rest) => [
      /^[a-z]+$/.test(word) ? null : `「${word}」が小文字の英単語でない`,
      rest.length === 0 ? '候補が無い' : null,
      ...rest.filter(w => !/^[ァ-ヺー]+$/.test(w)).map(w => `「${w}」がカタカナでない`),
    ]),
  },
  'propernouns.txt': {
    // Core (ProperNouns) は空白・タブ・, で区切った語のうち、ASCII の図形文字だけの語を登録し、それ以外は黙って捨てる。
    // 英字を含まない語は、判定で固有名詞として区切らない
    format: words(w => /^[!-~]*[A-Za-z][!-~]*$/.test(w) ? null : `「${w}」が英字を含む ASCII の図形文字だけの語でない (Core は登録しない)`),
    // Core は行を trim せず半角空白・タブ・, で区切るので、行頭・行末の全角空白は隣の語に付いたまま残り、その語は登録されない
    untrimmed: true,
    // Core は小文字で引き、先に出た綴りを正規形として表示する。小文字で同じ語に違う綴りがあると、後の綴りは使われない
    keysOf: line => coreTokens(line).map(w => [w.toLowerCase(), w]),
    // 分類ごとに同じ語を置いてよい (同じ綴りなら正規形は変わらない)
    allowRepeats: true,
  },
  // Core は小文字にして読むので、大文字を含んでも同じ語 (日本語由来の節は sections で見る)
  'english.txt': {
    format: words(w => /^[A-Za-z][A-Za-z0-9_'-]*$/.test(w) ? null : `「${w}」が英字の語でない`),
    // Core は小文字にして読む
    keysOf: line => [[line.trim().toLowerCase(), line.trim().toLowerCase()]],
    sections: japaneseOriginSection,
  },
  'english-words.txt': {
    format: words(w => /^[a-z]{2,}$/.test(w) ? null : `「${w}」が小文字の英字の語でない`),
  },
  // ファイル冒頭の決まりどおり 4 文字以上だけ。Core (DictionarySource.ParseWords) は英小文字以外を含む語を捨てる
  'english-prefixes.txt': {
    format: words(w => /^[a-z]{4,}$/.test(w) ? null : `「${w}」が 4 文字以上の小文字の英字の語でない`),
    keysOf: line => coreTokens(line).map(w => [w, w]),
  },
  // ローマ字として最後まで読めても英語にする語。ファイル冒頭の決まりどおり 3 文字以上だけ。Core は小文字にして読む
  'english-readable.txt': {
    format: words(w => /^[A-Za-z]{3,}$/.test(w) ? null : `「${w}」が 3 文字以上の英字の語でない`),
    // 1 行に複数の語を置けるので、語ごとに見る。Core は小文字にして読むので、大文字小文字だけ違う語は同じ語
    keysOf: line => coreTokens(line).map(w => [w.toLowerCase(), w.toLowerCase()]),
  },
  'japanese.txt': {
    format: words(w => /^[a-z]+$/.test(w) ? null : `「${w}」が小文字のローマ字でない`),
  },
  'chemical-elements.txt': {
    format: tabbed(3, 3, ([reading, symbol, weight]) => [
      hiragana.test(reading) ? null : `読み「${reading}」がひらがなでない`,
      /^[A-Z][a-z]?$/.test(symbol) ? null : `「${symbol}」が元素記号でない`,
      /^(?:-|[0-9]+(?:\.[0-9]+)?)$/.test(weight) ? null : `「${weight}」が原子量の書式でない`,
    ]),
    keysOf: line => { const fields = line.split('\t'); return [[fields[0]!, line], [fields[1]!, line]]; },
  },
  // 読み 候補 : 手がかり …。Core (ConversionPreferences) は最初の : で分け、前後を空白・タブ・全角空白で区切る (: の前後の空白は問わない)
  'contexts.txt': {
    format: line => {
      const colon = line.indexOf(':');
      if (colon < 0) return ['「読み 候補 : 手がかり …」の形でない'];
      const [reading, word, extra] = line.slice(0, colon).split(/[ \t　]+/).filter(Boolean);
      const cues = line.slice(colon + 1).split(/[ \t　]+/).filter(Boolean);
      return [
        reading === undefined || hiragana.test(reading) ? null : `読み「${reading}」がひらがなでない`,
        reading === undefined ? '読みが無い' : word ? null : '候補が無い',
        extra ? '候補は 1 つだけ' : null,
        cues.length > 0 ? null : '手がかりが無い',
      ];
    },
  },
  // 綴り<Tab>かな (組み込みのローマ字の表)。綴りは英小文字だけ (RomajiDetector.ParseCustomTable と同じ決まり)
  'romaji-azik.txt': {
    format: tabbed(2, 2, ([spelling, kana]) => [
      /^[a-z]+$/.test(spelling) ? null : `綴り「${spelling}」が英小文字だけでない`,
      hiragana.test(kana) ? null : `かな「${kana}」がひらがなでない`,
    ]),
    keysOf: line => [[line.split('\t')[0]!, line]],
  },
  // 配列<Tab>打つキー<Tab>かな (かな配列の表)。打つキーは刻印の 1 文字・L・R を空白 (並び) か + (同時) でつなぐ
  'kana-layouts.txt': {
    format: tabbed(3, 3, ([layout, keys, kana]) => [
      /^[A-Z][A-Za-z]+$/.test(layout) ? null : `配列「${layout}」が KanaLayout の名前でない`,
      /^([1-90\-^\\a-z@[;:\],./_LR])([ +][1-90\-^\\a-z@[;:\],./_LR])*$/.test(keys) ? null : `打つキー「${keys}」の書き方が違う`,
      kana.length > 0 ? null : 'かなが空',
    ]),
    keysOf: line => { const [layout, keys] = line.split('\t'); return [[`${layout}\t${keys}`, line]]; },
  },
  // 読み<Tab>語句[<Tab>品詞]。Mozc (mozc_server) は知らない品詞名を名詞にするので、品詞名は Mozc の user_pos.def の名前に限る
  'phrases.txt': {
    format: tabbed(2, 3, ([reading, , pos]) => [
      hiragana.test(reading) ? null : `読み「${reading}」がひらがなでない`,
      pos === undefined || mozcPos.has(pos) ? null : `品詞「${pos}」が Mozc の品詞名でない`,
    ]),
  },
  // 読み<Tab>語句<Tab>出し始める読み (予測変換の定型句)。出し始める読みは、読みの打ちかけ
  'greetings.txt': {
    format: tabbed(3, 3, ([reading, , start]) => [
      hiragana.test(reading) ? null : `読み「${reading}」がひらがなでない`,
      reading.startsWith(start) && start.length < reading.length ? null : `出し始める読み「${start}」が、読み「${reading}」の打ちかけでない`,
    ]),
  },
  'misspellings.txt': {
    format: tabbed(1, 2, fields => fields.map(f => kana.test(f) ? null : `「${f}」がかなでない`)),
  },
  'translations.txt': {
    format: tabbed(3, 3, ([, kind]) => [['n', 'na', 'i', 'v', 'adv'].includes(kind) ? null : `品詞「${kind}」が n / na / i / v / adv でない`]),
  },
  'meanings.txt': {
    format: tabbed(3, 3, ([, reading]) => [reading === '' || hiragana.test(reading) ? null : `読み「${reading}」がひらがなでない`]),
  },
  'readings.txt': {
    format: tabbed(1, 2, ([reading]) => [hiragana.test(reading) ? null : `読み「${reading}」がひらがなでない`]),
  },
  'readings-rare.txt': {
    format: tabbed(1, 2, ([reading]) => [
      hiragana.test(reading) ? null : `読み「${reading}」がひらがなでない`,
      [...reading].length >= 3 ? null : `読み「${reading}」が 3 文字より短い`,
    ]),
  },
  'readings-extra.txt': {
    format: tabbed(1, 2, ([reading]) => [
      hiragana.test(reading) ? null : `読み「${reading}」がひらがなでない`,
      [...reading].length >= 2 ? null : `読み「${reading}」が 2 文字より短い`,
    ]),
  },
  // 通貨コード<Tab>1 ユーロあたりのレート (tools/make-exchange-rates.ts で作る。日付は「# 日付:」の行)
  'exchange-rates.txt': {
    format: tabbed(2, 2, ([code, rate]) => [
      /^[A-Z]{3}$/.test(code) ? null : `通貨コード「${code}」が英大文字 3 文字でない`,
      /^[0-9]+(\.[0-9]+)?$/.test(rate) && Number(rate) > 0 ? null : `レート「${rate}」が正の数でない`,
    ]),
  },
  'katakana.txt': {
    format: tabbed(1, 1, ([reading]) => [hiragana.test(reading) ? null : `読み「${reading}」がひらがなでない`]),
  },
  'counters.txt': {
    format: tabbed(1, 1, ([reading]) => [hiragana.test(reading) ? null : `読み「${reading}」がひらがなでない`]),
  },
  'names.txt': {
    format: tabbed(1, 1, ([reading]) => [hiragana.test(reading) ? null : `読み「${reading}」がひらがなでない`]),
  },
  'chemical-compounds.txt': {
    format: tabbed(5, 5, ([reading, name, formula, kind, source]) => {
      const kanaReading = kanaReadingOf(name);
      return [
        /^[ぁ-ゖー゛゜ゔ0-9A-Za-z]+$/.test(reading) ? null : `物質名の読み「${reading}」がひらがな・数字・英字でない`,
        name.length > 0 ? null : '日本語名が無い',
        formula.length > 0 ? null : '化学式が無い',
        ['MW', 'FW', '-'].includes(kind) ? null : `質量種別「${kind}」が MW・FW・- でない`,
        source === '-' || /^https:\/\/(pubchem\.ncbi\.nlm\.nih\.gov\/compound\/\d+|www\.wikidata\.org\/wiki\/Q\d+)$/.test(source) ? null : `出典「${source}」が PubChem の CID か Wikidata の QID の URL でも - でもない`,
        kanaReading === null || kanaReading === reading ? null : `名前「${name}」の読みは「${kanaReading}」`,
      ];
    }),
    commentAt: line => line.startsWith('#') ? 0 : -1,
    keysOf: line => {
      const [reading, , formula] = line.split('\t');
      return [[reading!, formula!]];
    },
  },
  // 顔文字に # が入るので、行頭の # だけがコメント。空白も中身なので前後の空白を除かない
  'emoji.txt': {
    format: tabbed(2, 99, () => []),
    commentAt: line => line.trimStart().startsWith('#') ? 0 : -1,
    untrimmed: true,
  },
  // 漢字<Tab>要素 要素 … (tools/make-kanji-parts.ts で作る)
  'kanji-parts.txt': {
    format: tabbed(2, 2, ([kanji, parts]) => [
      [...kanji].length === 1 ? null : `「${kanji}」が 1 文字でない`,
      parts.split(' ').every(p => [...p].length === 1) ? null : `要素「${parts}」が 1 文字ずつの空白区切りでない`,
    ]),
    commentAt: line => line.startsWith('#') ? 0 : -1,
    keysOf: line => [[line.split('\t')[0]!, line]],
  },
  // 部首の呼び名<Tab>要素 (手で書く)。Core は読み全体を呼び名で区切るので、読みはひらがな、要素は 1 文字
  'radicals.txt': {
    format: tabbed(2, 2, ([name, part]) => [
      hiragana.test(name) ? null : `呼び名「${name}」がひらがなでない`,
      [...part].length === 1 ? null : `要素「${part}」が 1 文字でない`,
    ]),
    commentAt: line => line.startsWith('#') ? 0 : -1,
    keysOf: line => [[line.split('\t')[0]!, line]],
  },
  'emoji-cldr.txt': {
    format: tabbed(2, 99, () => []),
    commentAt: line => line.trimStart().startsWith('#') ? 0 : -1,
    untrimmed: true,
  },
  // リアルタイム敬語変換の語彙・表現辞書 (# [セクション名] の後にタブ区切り)
  'keigo.txt': {
    format: () => [],
    commentAt: line => line.trimStart().startsWith('#') ? 0 : -1,
    keysOf: () => [],
    sections: keigoSection,
  },
};
// 国名の語 (tools/make-countries.ts で作る)。Core は propernouns.txt と同じく読む
dictionaries['countries.txt'] = dictionaries['propernouns.txt']!;

/**
 * 分野の辞書 (dictionaries/domain-*.txt。tools/make-domain-dictionaries.py で作る)。読み<Tab>表記<Tab>表記 …。
 * Core (CandidateDictionary.AddDomainText) は行頭の # だけをコメントとし、タブだけで区切る。読みは打ったかなと完全一致で引く
 */
const domain: Config = {
  format: tabbed(2, Infinity, ([reading, ...words]) => [
    hiragana.test(reading) ? null : `読み「${reading}」がひらがなでない`,
    ...words.filter(w => w === '').map(() => '空の表記がある'),
  ]),
  commentAt: line => line.startsWith('#') ? 0 : -1,
  keysOf: line => [[line.split('\t')[0]!, line]],
};
const configOf = (file: string): Config | undefined => dictionaries[file] ?? (/^domain-[a-z-]+\.txt$/.test(file) ? domain : undefined);

function spaced(check: (reading: string, rest: string[]) => Problem[]): Format {
  return line => {
    const [reading, ...rest] = line.split(/[ \t　]+/).filter(Boolean);
    // checkDictionary は空白だけの行を渡さないので、最初の語はある
    return check(reading!, rest);
  };
}

/** Core と同じ区切りで分けた語ごとに確かめる。 */
function words(check: (word: string) => Problem): Format {
  return line => coreTokens(line).map(check);
}

/** 最初の min 個の欄があるタブ区切りの欄 */
type Fields<Min extends 1 | 2 | 3 | 4 | 5> = Min extends 1 ? [string, ...string[]] : Min extends 2 ? [string, string, ...string[]] : Min extends 3 ? [string, string, string, ...string[]] : Min extends 4 ? [string, string, string, string, ...string[]] : [string, string, string, string, string, ...string[]];

function tabbed<Min extends 1 | 2 | 3 | 4 | 5>(min: Min, max: number, check: (fields: Fields<Min>) => Problem[]): Format {
  return line => {
    const fields = line.split('\t');
    if (fields.length < min || fields.length > max) return [`タブ区切りの欄が ${fields.length} 個 (${min === max ? min : `${min}〜${max}`} 個のはず)`];
    if (fields.some(f => f !== f.trim())) return ['欄の前後に空白がある'];
    return check(fields as Fields<Min>);
  };
}

/**
 * english.txt の日本語由来の節の検査を作る。
 * Core (CompositionDetector.JapaneseOriginWords) は「# ---」で始まる行を節の見出しとし、「日本語由来」を含む節では
 * 空行までの # で始まらない行を、# 以降も含めて半角空白だけで区切り、小文字にせずに日本語由来の語とする
 */
function japaneseOriginSection(): (line: string) => string[] {
  let inSection = false;
  return line => {
    if (line.startsWith('# ---')) { inSection = line.includes('日本語由来'); return []; }
    if (!inSection || line.startsWith('#')) return [];
    if (line.trim() === '') { inSection = false; return []; }
    return [
      line.includes('#') ? '日本語由来の節では行末にコメントを書けない (Core は # 以降も日本語由来の語として読む)' : null,
      // Core と同じく半角空白で分けて前後の空白を除いた語に、タブ・全角空白・, が残れば、その語は日本語由来の語にならない
      line.split(' ').some(w => /[\t\u3000,]/.test(w.trim())) ? '日本語由来の節では語をタブ・全角空白・, で区切れない (Core は半角空白でだけ区切る)' : null,
      /[A-Z]/.test(line) ? '日本語由来の節では大文字を使えない (Core は小文字にせずに読むので、小文字で引いても見つからない)' : null,
    ].filter((p): p is string => Boolean(p));
  };
}

/**
 * keigo.txt のセクション形式の検査を作る。
 * Core (KeigoConverter) は「# [セクション名]」でセクションを切り替え、各行をタブ区切りで読む。
 */
function keigoSection(): (line: string) => string[] {
  const columns: Record<string, number | [number, number]> = {
    already_keigo: 1,
    already_polite: 1,
    particles: 1,
    other_subjects: 1,
    self_subjects: 1,
    gratitude_following: 1,
    polite_adjectives: 1,
    non_request_te: 1,
    reading_words: 2,
    respectful_readings: 2,
    respectful_suffixes: 2,
    question_readings: 2,
    question_suffixes: 2,
    tail_readings: 2,
    mid_clause_suffixes: 2,
    respectful_mid_clause_suffixes: 2,
    tekurete_verbs: 2,
    tail_text_suffixes: 2,
    reading_prefixes: [3, 3],
    in_text_replacements: [3, 3],
    suru_or_godan_suffixes: [2, 3],
  };
  let section: string | null = null;
  let seen: Map<string, string> | null = null;
  return line => {
    const trimmed = line.trim();
    if (trimmed === '') return [];
    const header = /^#\s*\[([a-z_]+)\]$/.exec(trimmed);
    if (header) {
      if (!(header[1]! in columns)) return [`知らないセクション名「${header[1]}」`];
      section = header[1]!;
      seen = new Map();
      return [];
    }
    if (trimmed.startsWith('#')) return [];
    if (!section) return ['セクション見出し (# [...]) より前にデータ行がある'];
    const fields = line.split('\t');
    // 見出しで columns にある名前だけを section にする
    const count = columns[section]!;
    const [minCols, maxCols] = Array.isArray(count) ? count : [count, count];
    if (fields.length < minCols || fields.length > maxCols) {
      return [`[${section}] のタブ区切りの欄が ${fields.length} 個 (${minCols === maxCols ? minCols : `${minCols}〜${maxCols}`} 個のはず)`];
    }
    if (fields.some(f => f !== f.trim())) return ['欄の前後に空白がある'];
    if (fields[0] === '') return ['1 列目が空'];
    if (fields.length >= 2 && fields[1] === '') return ['2 列目が空'];
    if (fields.length === 3 && fields[2] === '') return ['3 列目が空'];
    if ((section === 'reading_prefixes' || section === 'in_text_replacements') && fields[2] !== '0' && fields[2] !== '1') {
      return [`[${section}] の 3 列目は 0 または 1 のはず (「${fields[2]}」)`];
    }
    const key = fields[0]!;
    const value = fields.slice(1).join('\t');
    // seen は section と一緒に作る
    const prev = seen!.get(key);
    if (prev) return [`[${section}] で「${key}」が重複 (${prev === value ? '同じ内容' : `「${prev}」と「${value}」`})`];
    seen!.set(key, value);
    return [];
  };
}

/** 辞書 file の本文 text を確かめ、{ errors, warnings } (どちらも { line, message } の並び。line は無いこともある) を返す。 */
export function checkDictionary(file: string, text: string): { errors: Issue[]; warnings: Issue[] } {
  const errors: Issue[] = [], warnings: Issue[] = [];
  if (text.charCodeAt(0) === 0xfeff) warnings.push({ message: '先頭に BOM がある' });
  const config = configOf(file);
  if (!config) { warnings.push({ message: '形式を確かめる決まりが無い辞書 (tools/check-dictionaries.ts に足してください)' }); return { errors, warnings }; }
  const {
    format,
    commentAt = line => line.indexOf('#'),
    untrimmed = false,
    keysOf = line => [[line.trim(), line.trim()]],
    allowRepeats = false,
    sections,
  } = config;
  const sectionCheck = sections?.();
  const seen = new Map<string, { lineNo: number; value: string; text: string }>();
  text.split('\n').forEach((raw, i) => {
    const lineNo = i + 1;
    let line = raw.replace(/\r$/, '');
    for (const problem of sectionCheck?.(line) ?? []) errors.push({ line: lineNo, message: problem });
    const hash = commentAt(line);
    if (hash >= 0) line = line.slice(0, hash);
    if (line.trim() === '') return;
    if (/[ \t]$/.test(raw.replace(/\r$/, '')) && hash < 0) warnings.push({ line: lineNo, message: '行の終わりに空白がある' });
    const problems = format(untrimmed ? line : line.trim()).filter((p): p is string => Boolean(p));
    for (const problem of problems) errors.push({ line: lineNo, message: problem });
    if (problems.length > 0) return; // 読めない行は重複を見ない
    for (const [key, value] of keysOf(line.trim())) {
      const first = seen.get(key);
      if (!first) seen.set(key, { lineNo, value, text: line.trim() });
      else if (first.value !== value) errors.push({ line: lineNo, message: `「${key}」が ${first.lineNo} 行目と食い違う (「${first.value}」と「${value}」)` });
      else if (!allowRepeats) warnings.push({ line: lineNo, message: first.text === line.trim() ? `${first.lineNo} 行目と同じ行` : `「${key}」が ${first.lineNo} 行目と重複` });
    }
  });
  return { errors, warnings };
}

/**
 * node で直接起動されたか。シンボリックリンク経由でも、実体のパスで比べる。
 * 実体のパスを調べられないときは、検査しないまま終了コード 0 で終わらないよう、エラーで終わる。
 */
function isMain(): boolean {
  if (!process.argv[1]) return false;
  try {
    return fs.realpathSync(process.argv[1]) === fs.realpathSync(self);
  } catch (e) {
    console.error(`起動したファイル ${process.argv[1]} の実体のパスを調べられないので、辞書を検査できない: ${(e as Error).message}`);
    process.exit(1);
  }
}

if (isMain()) {
  const files = process.argv.slice(2).length > 0
    ? process.argv.slice(2).map(f => path.basename(f)).filter(f => f.endsWith('.txt'))
    : fs.readdirSync(root).filter(f => f.endsWith('.txt'));
  let errors = 0, warnings = 0;
  const report = [];
  for (const file of files) {
    const full = path.join(root, file);
    if (!fs.existsSync(full)) continue; // 消した辞書
    const result = checkDictionary(file, fs.readFileSync(full, 'utf8'));
    const where = (p: Issue): string => `file=dictionaries/${file}${p.line ? `,line=${p.line}` : ''}`;
    for (const p of result.errors) report.push(`::error ${where(p)}::${p.message}`);
    for (const p of result.warnings) report.push(`::warning ${where(p)}::${p.message}`);
    errors += result.errors.length;
    warnings += result.warnings.length;
  }
  console.log(report.join('\n'));
  console.log(`辞書の形式: ${files.length} ファイル、エラー ${errors}、警告 ${warnings}`);
  process.exitCode = errors > 0 ? 1 : 0;
}
