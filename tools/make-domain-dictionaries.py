# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors
#
# 分野ごとの辞書 dictionaries/words/domain-*.txt を、外部の辞書から作る (#1650)。
# 出力は「読み<Tab>表記<Tab>CLASS[<Tab>SHORTENED]」の行で、tools/to-word-dictionary.ts で語の辞書にする。出典とライセンスはファイルの先頭のコメントに書く。
#
#   MELTYPE_MOZC=… python3 tools/make-domain-dictionaries.py medical JMED_DICT_mini_v1.1.2/ | node tools/to-word-dictionary.ts > dictionaries/words/domain-medical.txt
#   MELTYPE_MOZC=… python3 tools/make-domain-dictionaries.py it IDiME_for_Meltype.tsv | node tools/to-word-dictionary.ts > dictionaries/words/domain-it.txt
#   MELTYPE_MOZC=… python3 tools/make-domain-dictionaries.py skk SKK-JISYO.station | node tools/to-word-dictionary.ts > dictionaries/words/domain-stations.txt
#   MELTYPE_MOZC=… python3 tools/make-domain-dictionaries.py skk SKK-JISYO.propernoun | node tools/to-word-dictionary.ts > dictionaries/words/domain-propernouns.txt
#   MELTYPE_MOZC=… python3 tools/make-domain-dictionaries.py skk SKK-JISYO.jinmei SKK-JISYO.fullname | node tools/to-word-dictionary.ts > dictionaries/words/domain-names.txt
#   MELTYPE_MOZC=… python3 tools/make-domain-dictionaries.py laws <e-Gov の laws-*.json のフォルダー> | node tools/to-word-dictionary.ts > dictionaries/words/domain-laws.txt
#   MELTYPE_MOZC=… python3 tools/make-domain-dictionaries.py sudachi propernouns core_lex.csv | node tools/to-word-dictionary.ts > dictionaries/words/domain-propernouns-sudachi.txt
#   MELTYPE_MOZC=… python3 tools/make-domain-dictionaries.py sudachi words core_lex.csv | node tools/to-word-dictionary.ts > dictionaries/words/domain-words-sudachi.txt
#   MELTYPE_MOZC=… python3 tools/make-domain-dictionaries.py wikidata railways.tsv | node tools/to-word-dictionary.ts > dictionaries/words/domain-railways.txt
#
# どの辞書も、Mozc (環境変数 MELTYPE_MOZC の mozc_server) に読みを変換させ、Mozc が出せない語だけを入れる (DevTools の --mozc-convert)。
#
# 入手先:
#   JMED-DICT-mini: https://sociocom.naist.jp/jmed-dict/ (zip を展開したフォルダーを渡す)
#   IDiME: https://github.com/ssvp003/IDiME の src/IDiME_for_Meltype.tsv
#   SKK 辞書: https://github.com/skk-dev/dict
#   e-Gov 法令: https://laws.e-gov.go.jp/api/2/laws?limit=1000&offset=0 (offset を 1000 ずつ増やして全部)
#   SudachiDict: http://sudachi.s3-website-ap-northeast-1.amazonaws.com/sudachidict-raw/ の core_lex.zip
#   Wikidata: 次の SPARQL の結果を TSV で保存したもの (日本の鉄道路線・鉄道事業体・運転系統のうち、仮名表記 (P1814) のある項目)
#     curl -G https://query.wikidata.org/sparql -H 'Accept: text/tab-separated-values' --data-urlencode query@railways.rq > railways.tsv
#     railways.rq: SELECT DISTINCT ?item ?label ?kana WHERE { VALUES ?class { wd:Q728937 wd:Q249556 wd:Q15141321 }
#                  ?item wdt:P31/wdt:P279* ?class; wdt:P17 wd:Q17; wdt:P1814 ?kana; rdfs:label ?label. FILTER(LANG(?label) = "ja") }
# 標準ライブラリだけで動く (.xlsx は zip の中の XML を直接読む)。
import csv
import json
import os
import re
import subprocess
import sys
import threading
import zipfile
import xml.etree.ElementTree as ET
from pathlib import Path

HIRAGANA = re.compile(r'^[ぁ-ゖー]+$')
# 漢字を含む表記。大きな辞書では、英字だけの書き方 (あいしゃ → AISHA) や数字で始まる語 (1000本。数の変換で出る) を入れない
KANJI = re.compile(r'[\u3400-\u9fff々〆ヶ]')

# よく使う語の読み。この読みは変換エンジンの候補で足りていて、分野の語 (きょう → 京・恭) を足すと、ふだんの語の候補 (ひらがな) が後ろに押される。
# 分野の語は、よく使う語に無い読みだけにする。Core が日英の区切りでよく使う語として読むもの (WordDictionary.JudgingTexts の Common) と同じで、
# dictionaries/tables/readings.txt と、分野の辞書・絵文字の辞書でない語の辞書の、英字の表記でない語の RARE でないひらがなの読み
ROOT = Path(__file__).resolve().parent.parent


def common_readings():
    readings = set()
    for line in (ROOT / 'dictionaries' / 'tables' / 'readings.txt').read_text(encoding='utf-8').splitlines():
        if line and not line.startswith('#'):
            readings.add(line.split('\t')[0])
    for path in sorted((ROOT / 'dictionaries' / 'words').glob('*.txt')):
        if path.name.startswith(('domain-', 'emoji')):
            continue
        for line in path.read_text(encoding='utf-8').splitlines():
            if not line or line == '#' or line.startswith('# '):
                continue
            surface, *fields = line.split('\t')
            if re.search(r'[A-Za-z]', surface):
                continue
            for field in fields:
                reading, *flags = field.removeprefix('READING ').split(' ')
                if field.startswith('READING ') and 'RARE' not in flags and HIRAGANA.match(reading):
                    readings.add(reading)
    return readings


COMMON = common_readings()


def to_hiragana(text):
    return ''.join(chr(ord(c) - 0x60) if 'ァ' <= c <= 'ヶ' else c for c in text)


def add(entries, reading, word):
    """読みがひらがなだけの語を足す。かなで書く語 (読みと同じ・カタカナにしただけ) は、変換の候補に既にあるので入れない。"""
    reading = to_hiragana(reading.strip())
    # 全角の英数字・記号 (ＩＩＰ、Ｉ‐１３１) は、変換エンジンの候補や打った英字と同じ半角にする
    word = ''.join(chr(ord(c) - 0xFEE0) if '！' <= c <= '～' else c for c in word.strip()).replace('‐', '-')
    if not HIRAGANA.match(reading) or reading in COMMON or not word or to_hiragana(word) == reading:
        return
    # タブ・空白は欄の区切りと紛らわしいので入れない。括弧の付いた形 (あいおい損害保険(株)) は注釈を書いたもので、打ちたい語ではない
    if any(c in word for c in '\t 　#()（）'):
        return
    words = entries.setdefault(reading, [])
    if word not in words:
        words.append(word)


def known_to_mozc(entries, preserve=()):
    """Mozc が読みから出せる語を除く (1 つの文節の候補か、文節をつないだ最初の変換結果)。"""
    readings = sorted(entries)
    devtools = Path(__file__).resolve().parent.parent / 'src' / 'Meltype.Core.DevTools'
    mozc = subprocess.Popen(['dotnet', 'run', '-c', 'Release', '--project', str(devtools), '--', '--mozc-convert'],
                            stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True, encoding='utf-8')

    # 書き終わる前に読み始めないと、出力のパイプが詰まって止まる
    def feed():
        for reading in readings:
            mozc.stdin.write(f'{reading}\n')
        mozc.stdin.close()
    threading.Thread(target=feed, daemon=True).start()
    for reading, line in zip(readings, mozc.stdout):
        clauses = json.loads(line)
        known = {''.join(c[1] for c in clauses if len(c) > 1)}
        if len(clauses) == 1:
            known.update(clauses[0][1:])
        words = [w for w in entries[reading] if w not in known or w in preserve]
        if words:
            entries[reading] = words
        else:
            del entries[reading]
    if mozc.wait() != 0:
        raise RuntimeError('Mozc で変換できなかった')
    return entries


def readings_from_mozc(texts):
    """Mozc の逆変換結果から、入力ごとの読みを返す。"""
    devtools = Path(__file__).resolve().parent.parent / 'src' / 'Meltype.Core.DevTools'
    # 中点は読みの区切りとして無視する。全角英数字は Mozc が読み残すことがあるため半角にして渡す。
    mozc_texts = [
        re.sub(
            '[Ａ-Ｚａ-ｚ０-９]',
            lambda m: chr(ord(m[0]) - 0xFEE0),
            text.replace('・', ''),
        )
        for text in texts
    ]
    mozc = subprocess.Popen(['dotnet', 'run', '-c', 'Release', '--project', str(devtools), '--', '--mozc-convert', '--reverse'],
                            stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True, encoding='utf-8')

    def feed():
        for text in mozc_texts:
            mozc.stdin.write(f'{text}\n')
        mozc.stdin.close()
    threading.Thread(target=feed, daemon=True).start()
    result = {}
    raw_readings = {}
    processed = set()
    errors = []
    for text, line in zip(texts, mozc.stdout):
        processed.add(text)
        try:
            clauses = json.loads(line)
            reading = ''.join(c[0] for c in clauses)
        except (json.JSONDecodeError, IndexError, TypeError):
            raw_readings[text] = ''
            errors.append(f'{text} ({line.rstrip()})')
            continue
        raw_readings[text] = reading
        if HIRAGANA.fullmatch(reading):
            result[text] = reading
        else:
            errors.append(f'{text} ({reading})')
    if mozc.wait() != 0:
        raise RuntimeError('Mozc で変換できなかった')
    for text in texts:
        if text not in processed:
            raw_readings[text] = ''
            errors.append(f'{text} (応答なし)')
    for error in errors:
        print(f'Mozc で略称の読みを生成できません: {error}', file=sys.stderr)
    return result, raw_readings


def law_abbreviation_reading_exceptions():
    """Mozc の逆変換で正しい読みを得られない法令略称の読み。"""
    path = Path(__file__).resolve().parent / 'laws' / 'abbreviation-reading-exceptions.tsv'
    exceptions = {}
    for number, line in enumerate(path.read_text(encoding='utf-8').splitlines(), 1):
        if not line or line.startswith('#'):
            continue
        fields = line.split('\t')
        if len(fields) != 2 or not fields[0] or not HIRAGANA.fullmatch(fields[1]):
            raise ValueError(f'{path}:{number}: 略称とひらがなの読みの2列でない行: {line}')
        abbrev, reading = fields
        if abbrev in exceptions:
            raise ValueError(f'{path}:{number}: 略称が重複している: {abbrev}')
        exceptions[abbrev] = reading
    return exceptions


def record_skipped_law_abbreviations(errors):
    """未確認の Mozc 読みを、例外表で確認しやすいコメントとして残す。"""
    path = Path(__file__).resolve().parent / 'laws' / 'abbreviation-reading-exceptions.tsv'
    original = path.read_text(encoding='utf-8')
    old_lines = original.splitlines()
    existing_candidates = {
        line[2:].split('\t', 1)[0]
        for line in old_lines
        if line.startswith('# ') and '\t' in line
    }
    new_candidates = [
        f'# {abbrev}\t{reading}'
        for abbrev, reading in errors
        if abbrev not in existing_candidates
    ]
    if new_candidates:
        lines = old_lines + new_candidates
        updated = '\n'.join(lines) + '\n'
        path.write_text(updated, encoding='utf-8', newline='\n')
    print(
        f'{path.relative_to(Path(__file__).resolve().parent.parent)}: '
        f'読み候補 {len(new_candidates)} 件追加、'
        f'既存の読み候補 {len(existing_candidates)} 件を保持',
        file=sys.stderr,
    )


def xlsx_rows(path):
    """.xlsx の最初のシートの行 (列の名前 → 値)。"""
    ns = {'m': 'http://schemas.openxmlformats.org/spreadsheetml/2006/main'}
    with zipfile.ZipFile(path) as z:
        # 文字列を共有の表に置かず、セルに直接書いた .xlsx もある (JMED-DICT-mini)
        names = z.namelist()
        shared = [''.join(t.text or '' for t in si.iter(f'{{{ns["m"]}}}t'))
                  for si in ET.fromstring(z.read('xl/sharedStrings.xml')).findall('m:si', ns)] if 'xl/sharedStrings.xml' in names else []
        sheet = ET.fromstring(z.read('xl/worksheets/sheet1.xml'))
    header = None
    for row in sheet.iter(f'{{{ns["m"]}}}row'):
        values = {}
        for c in row.findall('m:c', ns):
            column = re.match(r'[A-Z]+', c.get('r')).group()
            v = c.find('m:v', ns)
            if v is None:
                inline = c.find('m:is', ns)
                text = ''.join(t.text or '' for t in inline.iter(f'{{{ns["m"]}}}t')) if inline is not None else ''
            else:
                text = shared[int(v.text)] if c.get('t') == 's' else v.text
            values[column] = text
        if header is None:
            header = values
            continue
        yield {header[k]: v for k, v in values.items() if k in header}


def medical(folder):
    entries = {}
    # JMED-DICT-mini は、頻度の上位 10,000 行までが人手で確かめられている (README)。それより下は入れない
    for name in ('DISEASE_mini.xlsx', 'MEDICATION_mini.xlsx', 'BODY_mini.xlsx'):
        for i, row in enumerate(xlsx_rows(Path(folder) / name)):
            if i >= 10000:
                break
            add(entries, row.get('出現形よみ', ''), row.get('出現形', ''))
    header = [
        '# Meltype 分野の辞書: 医療 (病名・症状・医薬品・体の部位)',
        '# 元データ: JMED-DICT-mini ver 1.1.2 (奈良先端科学技術大学院大学 ソーシャル・コンピューティング研究室) https://sociocom.naist.jp/jmed-dict/',
        '# ライセンス: CC BY 4.0 (https://creativecommons.org/licenses/by/4.0/)。',
        '# 加工: 病名・医薬品・部位の各データの上位 10,000 行から、出現形と出現形よみを取り出し、表記で 1 行にまとめた。かなだけで書く語と、よく使う語の読み (readings.txt) は除いた。',
    ]
    return header, entries, []


def it(path):
    entries = {}
    for line in Path(path).read_text(encoding='utf-8-sig').splitlines():
        fields = line.split('\t')
        if len(fields) >= 2:
            add(entries, fields[0], fields[1])
    header = [
        '# Meltype 分野の辞書: 情報 (高等学校の情報科の用語)',
        '# 元データ: IDiME (https://github.com/ssvp003/IDiME)。情報処理学会 情報入試委員会「情報科全教科書用語リスト 第2版」をもとにしたもの',
        '# ライセンス: CC BY-SA 4.0 (https://creativecommons.org/licenses/by-sa/4.0/)。この派生データも CC BY-SA 4.0。',
        '# 加工: 読みがひらがなだけの行を、表記で 1 行にまとめた。かなだけで書く語と、よく使う語の読み (readings.txt) は除いた。',
    ]
    return header, entries, []


def skk(*paths):
    entries = {}
    notices = []
    for path in paths:
        text = Path(path).read_bytes().decode('euc_jis_2004', errors='replace')
        # 先頭の著作権表示を写す (Copyright の行と、それに続く「;;    名前 <メール>」の行)
        notices += [line[2:].strip() for line in text.splitlines()[:20]
                    if line.startswith(';;') and ('Copyright' in line or (line.startswith(';;   ') and '<' in line))]
        for line in text.splitlines():
            if line.startswith(';') or ' /' not in line:
                continue
            reading, candidates = line.split(' /', 1)
            # 送り仮名のある語 (かk) は活用するので入れない
            for candidate in candidates.strip('/').split('/'):
                word = candidate.split(';')[0]  # ; の後ろは注釈
                if word.startswith('('):
                    continue  # (concat …) などの式
                # ワークアラウンド: 上流の SKK-JISYO.fullname・SKK-JISYO.jinmei には、字が落ちて ? になった候補がある
                # (細川護?? → 細川護熙、内田百?? → 内田百閒。参照: https://github.com/skk-dev/dict/issues/65)。上流で直ったら消す
                if '?' in word:
                    continue
                add(entries, reading, word)
    names = ' '.join(Path(p).name for p in paths)
    header = [
        f'# Meltype 分野の辞書 (SKK 辞書 {names} から作成)',
        '# 元データ: SKK 辞書 https://github.com/skk-dev/dict',
        *[f'# {n}' for n in dict.fromkeys(notices)],
        '# ライセンス: GPL-2.0-or-later (各ファイルの先頭の「version 2, or (at your option) any later version」)。Meltype では GPL-3.0-or-later で使う。',
        '# 加工: 送り仮名の無い語の候補から注釈と式を除き、読みがひらがなだけの語を取り出した。かなだけで書く語と、よく使う語の読み (readings.txt) は除いた。',
    ]
    return header, entries, []


def kana_in_order(title, reading):
    """題名のかなの並び (における・かつ …) が、読みの中に順に現れるか。"""
    at = 0
    for run in re.findall('[ぁ-ゖァ-ヶー]+', title):
        at = reading.find(to_hiragana(run), at)
        if at < 0:
            return False
        at += len(run)
    return True


def abbreviation_reading_in_order(reading, official_reading):
    # かなを一字ずつ別の並びにして、正式読みの間に別のかながあっても順序を確認する。
    separated = '･'.join(reading)
    if kana_in_order(separated, official_reading):
        return True
    return 'っ' in reading and kana_in_order(
        '･'.join(reading.replace('っ', 'つ')),
        official_reading,
    )


def laws(folder):
    entries = {}
    abbrevs = {}
    paths = sorted(Path(folder).glob('laws-*.json'))
    if not paths:
        raise SystemExit(f'{folder} に laws-*.json がありません')
    for path in paths:
        for law in json.loads(path.read_text(encoding='utf-8'))['laws']:
            info = law['revision_info']
            title = info['law_title']
            # 打つのは今ある法律の名前。改正・施行・経過措置の法令の名前は長い文で、続けて打つことはない
            if info['law_type'] != 'Act' or info['repeal_status'] != 'None' or re.search('改正|施行|経過措置|廃止', title):
                continue
            reading = info['law_title_kana']
            # 読みが改題前の題名のままの法律がある (…駐留軍用地跡地の有効かつ適切な… の読みが、旧題 …の返還に伴う… のもの)。
            # 題名のかなが読みに順に現れない法律は、読みが今の題名と食い違うので入れない
            if not kana_in_order(title, reading):
                continue
            add(entries, reading, title)
            # 題名のカタカナの大きい ツ (あん摩マツサージ) は促音。ふだん打つ読み (まっさーじ) でも引けるようにする
            for run in re.findall('[ァ-ヶー]*ツ[ァ-ヶー]*', title):
                add(entries, reading.replace(to_hiragana(run), to_hiragana(run).replace('つ', 'っ'), 1), title)
            for abbrev in (info.get('abbrev') or '').split(','):
                abbrev = abbrev.strip()
                if abbrev and not re.search('抄', abbrev):
                    abbrevs.setdefault(abbrev, []).append((title, reading))
    abbrevs = {
        abbrev: list(dict.fromkeys(laws))
        for abbrev, laws in abbrevs.items()
    }
    # 複数の法律を指す略称は、個別の法令名として使わない。
    unique_abbrevs = {
        abbrev: laws
        for abbrev, laws in abbrevs.items()
        if len(laws) == 1
    }
    exceptions = law_abbreviation_reading_exceptions()
    mozc_abbrevs = [abbrev for abbrev in unique_abbrevs if abbrev not in exceptions]
    mozc_readings, mozc_raw_readings = readings_from_mozc(mozc_abbrevs) if mozc_abbrevs else ({}, {})
    readings = dict(exceptions)
    errors = []
    for abbrev in mozc_abbrevs:
        reading = mozc_readings.get(abbrev)
        if reading is None:
            errors.append((abbrev, mozc_raw_readings.get(abbrev, '')))
            continue
        unmatched = [
            f'{title} ({official_reading})'
            for title, official_reading in unique_abbrevs[abbrev]
            if not abbreviation_reading_in_order(reading, official_reading)
        ]
        if unmatched:
            errors.append((abbrev, mozc_raw_readings.get(abbrev, reading)))
        else:
            readings[abbrev] = reading
    record_skipped_law_abbreviations(errors)
    # 例外表は API が返した略称の読みだけを補い、略称自体は追加しない。
    shortened = [
        (readings[abbrev], title)
        for abbrev, laws in unique_abbrevs.items()
        if abbrev in readings
        for title, _ in laws
    ]
    header = [
        '# Meltype 分野の辞書: 法令名 (今ある法律の名前)',
        '# 元データ: e-Gov 法令検索 法令 API (https://laws.e-gov.go.jp/)。デジタル庁',
        '# ライセンス: 公共データ利用規約 (第1.0版) (https://www.digital.go.jp/resources/open_data/public_data_license_v1.0)。CC BY 4.0 と互換。',
        '# 加工: 廃止されていない法律の題名と読み (law_title_kana) を取り出した。改正・施行・経過措置・廃止の法律と、読みが今の題名と食い違う法律 (改題前の読み) は除いた。題名の大きい ツ (マツサージ) は っ にした読みも足した。略称は API から取得し、Mozc の読みが正式読みに順番どおり含まれることを確認した。例外表の読みはそのまま使った。',
    ]
    return header, entries, shortened


# Wikidata の仮名表記が表記と食い違う項目 (2026-12 に確かめた)。おおぞら = すーぱーおおぞら、西鉄北九州線 = きたきゅうしゅうせん (略称)、
# 京津線 = けいはんけいしんせん (事業者の名前が付いている)、阪急神戸高速線 = …こそくせん (こうそく の誤り)。Wikidata で直ったら消す
WIKIDATA_WRONG_KANA = {'Q7642981', 'Q11629895', 'Q2679167', 'Q11656795'}


def wikidata(path):
    entries = {}
    for line in Path(path).read_text(encoding='utf-8').splitlines()[1:]:
        # 欄は ?item ?label ?kana。項目は <http://www.wikidata.org/entity/Q…>、ラベルは "表記"@ja、仮名表記は "読み" の形
        item, label, kana = line.split('\t')[:3]
        if item.rstrip('>').rsplit('/', 1)[-1] in WIKIDATA_WRONG_KANA:
            continue
        title = label.rsplit('@', 1)[0].strip('"')
        reading = to_hiragana(kana.strip('"').replace(' ', '').replace('・', ''))
        # 歴史的仮名遣いの読み (ふくをかしかうつうきよく) は打つ読みでない
        if re.search('[ゐゑを]', reading):
            continue
        # 漢字 1 字あたり 1.5 字に満たない読みは、事業者の名前などを省いた略称の読み (広島電鉄皆実線 = ひろでんひじやません、伊予鉄道郡中線 = ぐんちゅうせん)。
        # 漢字の少ない名前 (多摩都市モノレール) も落ちるので、それは domain-railways-terms.txt に手で書く。表記のかなが読みに順に現れないものも、読みが表記と食い違う
        kanji = len(KANJI.findall(title))
        if len(reading) < len(title) - kanji + 1.5 * kanji or not kana_in_order(title, reading):
            continue
        add(entries, reading, title)
    header = [
        '# Meltype 分野の辞書: 鉄道 (日本の鉄道路線・鉄道事業体・運転系統の名前)',
        '# 元データ: Wikidata (https://www.wikidata.org/)。鉄道路線 (Q728937)・鉄道事業体 (Q249556)・鉄道の運転系統 (Q15141321) のうち、国 (P17) が日本で仮名表記 (P1814) のある項目',
        '# ライセンス: CC0 1.0 (https://creativecommons.org/publicdomain/zero/1.0/)。',
        '# 加工: 日本語のラベルと仮名表記を取り出した。歴史的仮名遣いの読み・漢字 1 字あたり 1.5 字に満たない読み (略称の読み)・表記のかなが順に現れない読みと、かなだけで書く語・よく使う語の読み (readings.txt) は除いた。',
        '# 駅名は domain-stations.txt (SKK 辞書)。手で書いた鉄道の用語は domain-railways-terms.txt',
    ]
    return header, entries, []


# SudachiDict の分類 (品詞の 2〜4 番目) → 分野
SUDACHI = {
    # 人名 (固有名詞,人名) は入れない。まれな字の組み合わせ (粥多朗) が多く、名前として確かめられない
    'propernouns': lambda pos: pos[0] == '固有名詞' and pos[1] == '一般',
    'words': lambda pos: pos[0] == '普通名詞',
}


def sudachi(kind, path):
    entries = {}
    with open(path, encoding='utf-8', newline='') as f:
        for row in csv.reader(f):
            # 見出し, 左id, 右id, コスト, 表記, 品詞 1〜6, 読み, 正規化表記, …。地名 (固有名詞,地名) は町名・字名がほとんどで、郵便番号の変換 (#343) で扱う
            # 正規化表記 (13 列目) と違う表記は異表記 (洗ひざらし・いとま乞ひ)。Mozc で絞ると異表記ばかり残るので、正規化表記と同じ表記だけ
            if len(row) < 13 or row[5] != '名詞' or not SUDACHI[kind](row[6:9]) or not KANJI.search(row[4]) or row[4][0].isdigit() or row[4] != row[12]:
                continue
            add(entries, row[11], row[4])
    header = [
        f'# Meltype 分野の辞書: {dict(propernouns="固有名詞", words="一般の語")[kind]} (SudachiDict core から作成)',
        '# 元データ: SudachiDict (株式会社ワークスアプリケーションズ) https://github.com/WorksApplications/SudachiDict',
        '# ライセンス: Apache License 2.0。SudachiDict は UniDic の一部 (BSD-3-Clause、Copyright (c) 2011-2013, The UniDic Consortium) を含む。全文は THIRD-PARTY-NOTICES.md。',
        '# 加工: 漢字を含む名詞のうち正規化表記と同じ表記と、読みを取り出し、かなだけで書く語・よく使う語の読み (readings.txt) を除いた。',
    ]
    return header, entries, []


def main():
    kind, *args = sys.argv[1:]
    generated = {'medical': medical, 'it': it, 'skk': skk, 'laws': laws, 'sudachi': sudachi, 'wikidata': wikidata}[kind](*args)
    header, entries, shortened = generated
    out = sys.stdout
    out.reconfigure(encoding='utf-8', newline='\n')
    # どの辞書も、Mozc が読みから出せる語は入れない。変換エンジンの候補と同じ語を足しても、読み込みの時間とメモリが増えるだけ
    # 略称を追加する法令名は、正式名称の読みも分野辞書に残す。
    preserve = {word for _, word in shortened}
    entries = known_to_mozc(entries, preserve)
    for line in header:
        print(line)
    print('# 正式名称の読みは Mozc が出せる語を除き、略称の読みは Mozc の逆変換または例外表で生成した。')
    print(f'# 作り直し: MELTYPE_MOZC=… python3 tools/make-domain-dictionaries.py {" ".join([kind, *args[:1]]) if kind == "sudachi" else kind} … | node tools/to-word-dictionary.ts')
    print('# 形式: 語の辞書 (表記<Tab>CLASS 品詞<Tab>READING 読み …)。SHORTENED は略称の読み。')
    word_class = CLASSES[kind] if kind != 'sudachi' else CLASSES[f'sudachi {args[0]}']
    for reading in sorted(entries):
        for word in entries[reading]:
            print(f'{reading}\t{word}\t{word_class}')
    for reading, word in shortened:
        print(f'{reading}\t{word}\t{word_class}\tSHORTENED')


# 分野ごとの語の品詞。元データの品詞は使わず、分野で決める (SKK 辞書の station・propernoun・jinmei は固有名詞)
CLASSES = {'medical': 'NOUN', 'it': 'NOUN', 'skk': 'PROPER_NOUN', 'laws': 'PROPER_NOUN',
           'sudachi propernouns': 'PROPER_NOUN', 'sudachi words': 'NOUN', 'wikidata': 'PROPER_NOUN'}


main()
