# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors
"""Run from the Meltype repository root. Reads source.tsv beside this script."""
import argparse
from collections import defaultdict
import csv
from contextlib import nullcontext
from pathlib import Path
import re

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--audit', type=Path, help='Directory for cases.tsv and sources.csv')
audit = parser.parse_args().audit
if audit:
    audit.mkdir(parents=True, exist_ok=True)

here = Path(__file__).resolve().parent
folder = Path('dictionaries/words')
assert (folder / 'domain-works-hsr.txt').is_file()
prefix = 'domain-works2-'
with (here / 'source.tsv').open(encoding='utf-8') as source:
    rows = list(csv.DictReader(source, delimiter='\t'))
needed = {(row['surface'], row['reading']) for row in rows}
owner = {}
for path in sorted(folder.glob('*.txt')):
    if path.name.startswith(prefix):
        continue
    for line in path.read_text(encoding='utf-8').splitlines():
        if line.startswith('#'):
            continue
        surface = line.partition('\t')[0]
        for reading in re.findall(r'\tREADING ([^ \t]+)', line):
            if (surface, reading) in needed:
                owner.setdefault((surface, reading), path.name)

groups = defaultdict(lambda: defaultdict(list))
refs = defaultdict(set)
titles = {}
for row in rows:
    key, title, surface, reading, note, urls = row.values()
    assert re.fullmatch('[a-z-]+', key) and re.fullmatch('[ぁ-ゖー]+', reading)
    target = prefix + key + '.txt'
    row['file'] = owner.setdefault((surface, reading), target)
    row['status'] = '登録' if row['file'] == target else '他ファイルに収録'
    if row['file'] != target:
        continue
    titles[key] = title
    refs[key].update(urls.split())
    groups[key][surface].append((reading, note == '通称'))

with ((audit / 'cases.tsv').open('w', encoding='utf-8', newline='\n') if audit else nullcontext()) as checks:
    for key, words in groups.items():
        booth = key == 'vrchat'
        license_id = 'GPL-3.0-or-later' if booth else 'CC BY-SA 4.0'
        lines = [f'# Meltype 分野の辞書: {titles[key]} ({license_id})',
                 '# Copyright (C) 2026 Meltype Contributors',
                 '# 既存の domain-works-*.txt より後に読み込む。重複する読みと表記は他の辞書に残す。']
        if booth:
            lines.append('# 対応商品でアバター名を照合。')
        else:
            lines += ['# Wikipedia 各記事の投稿者によるデータを選別し、読みの補記・表記の整理・並べ替えを行った。',
                      '# https://creativecommons.org/licenses/by-sa/4.0/']
        lines += ['# ' + u for u in sorted(refs[key])]
        for surface in sorted(words, key=lambda w: (min((short, r) for r, short in words[w]), w)):
            fields = [surface, 'CLASS PROPER_NOUN']
            for reading, short in sorted(words[surface], key=lambda x: (x[1], x[0])):
                if checks:
                    checks.write(f'{reading}\t{surface}\n')
                fields.append('READING ' + reading + (' SHORTENED' if short else ''))
            lines.append('\t'.join(fields))
        (folder / (prefix + key + '.txt')).write_text('\n'.join(lines)+'\n', encoding='utf-8', newline='\n')
if audit:
    with (audit / 'sources.csv').open('w', encoding='utf-8-sig', newline='') as out:
        writer = csv.writer(out)
        writer.writerow(['識別子','作品','表記','読み','確認方法','参照先','収録ファイル','処理'])
        writer.writerows(row.values() for row in rows)
print(len(groups), sum(map(len,groups.values())), sum(len(v) for g in groups.values() for v in g.values()))
