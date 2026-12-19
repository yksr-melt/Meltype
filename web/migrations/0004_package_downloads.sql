-- SPDX-License-Identifier: GPL-3.0-or-later
-- Copyright (C) 2026 Meltype Contributors

-- https://pkg.meltype.moe から 1 日 (UTC) に取られた回数を、パスごとに貯める (src/packages.ts)。
-- Cloudflare の Analytics は 31 日より前を読めないので、ここにしか残らない
CREATE TABLE package_downloads (
  day TEXT NOT NULL,
  path TEXT NOT NULL,
  count INTEGER NOT NULL,
  PRIMARY KEY (day, path)
);

-- 集計を終えた日。取られた回数が 0 の日も入る
CREATE TABLE package_download_days (
  day TEXT PRIMARY KEY
);
