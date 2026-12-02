// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

import assert from 'node:assert/strict';
import fs from 'node:fs';
import { test } from 'node:test';
import { expectationCases } from './pr-checks.ts';

const template = fs.readFileSync(new URL('../../.github/PULL_REQUEST_TEMPLATE.md', import.meta.url), 'utf8');

test('テンプレートの HTML コメントの中の例は読まず、コメントの後に書いた例を読む', () => {
  const body = template.replace('## 変更のある環境', '- tesuto → テスト\n- `kyouhagoogle` -> 今日はgoogle\n\n## 変更のある環境');
  assert.deepEqual(expectationCases(template), []);
  assert.deepEqual(expectationCases(body), [
    { typed: 'tesuto', expected: 'テスト' },
    { typed: 'kyouhagoogle', expected: '今日はgoogle' },
  ]);
});

test('コードフェンスの中の <!-- の後に書いた例も読む', () => {
  const body = '## 期待する打鍵と変換\n\n```html\n<!-- a\n```\n\n- tesuto → テスト\n\n## 次の節\n\n- sonota → その他\n';
  assert.deepEqual(expectationCases(body), [{ typed: 'tesuto', expected: 'テスト' }]);
});
