// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync, spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';

const script = new URL('./check-license-headers.ts', import.meta.url).pathname;
const header = ['// SPDX-License-Identifier: GPL-3.0-or-later', '// Copyright (C) 2026 Meltype Contributors'];

/** files を git に追跡させた一時リポジトリで検査し、通ったか (終了コード 0) を返す */
function passes(files: Record<string, string>) {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'license-headers-test-'));
  for (const [name, text] of Object.entries(files)) fs.writeFileSync(path.join(dir, name), text);
  execFileSync('git', ['init', '-q'], { cwd: dir });
  execFileSync('git', ['add', '-A'], { cwd: dir });
  const result = spawnSync(process.execPath, [script], { cwd: dir, encoding: 'utf8', env: { ...process.env, GITHUB_ACTIONS: '' } });
  fs.rmSync(dir, { recursive: true });
  return result.status === 0;
}

test('ファイルの言語のコメントで書いた表記は通る', () => {
  assert.ok(passes({ 'a.ts': [...header, 'export {};'].join('\n') }));
  assert.ok(passes({ 'a.sh': ['#!/bin/bash', '# SPDX-License-Identifier: GPL-3.0-or-later', '# Copyright (C) 2026 Meltype Contributors'].join('\n') }));
  assert.ok(passes({ 'a.js': '/* SPDX-License-Identifier: GPL-3.0-or-later */\n/* Copyright (C) 2026 Meltype Contributors */\n' }));
});

test('BOM と CRLF の付いた表記は通る', () => {
  assert.ok(passes({ 'a.ps1': '﻿# SPDX-License-Identifier: GPL-3.0-or-later\r\n# Copyright (C) 2026 Meltype Contributors\r\n' }));
});

test('表記が無い・識別子が空・別のライセンスは通らない', () => {
  assert.ok(!passes({ 'a.ts': 'export {};\n' }));
  assert.ok(!passes({ 'a.ts': '// SPDX-License-Identifier:\n// Copyright (C) 2026 Meltype Contributors\n' }));
  assert.ok(!passes({ 'a.ts': '// SPDX-License-Identifier: MIT\n// Copyright (C) 2026 Meltype Contributors\n' }));
});

test('著作権の名前が Meltype Contributors でなければ通らない', () => {
  assert.ok(!passes({ 'a.ts': '// SPDX-License-Identifier: GPL-3.0-or-later\n// Copyright (C) 2026 someone\n' }));
});

test('文字列の中の表記は通らない', () => {
  assert.ok(!passes({ 'a.ts': ['const header = `', ...header, '`;'].join('\n') }));
  assert.ok(!passes({ 'a.ts': ['const header = `', 'SPDX-License-Identifier: GPL-3.0-or-later', 'Copyright (C) 2026 Meltype Contributors', '`;'].join('\n') }));
});

test('ほかの言語のコメントの記号で書いた表記は通らない', () => {
  assert.ok(!passes({ 'a.sh': [...header, 'echo hi'].join('\n') }));
});
