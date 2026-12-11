-- SPDX-License-Identifier: GPL-3.0-or-later
-- Copyright (C) 2026 Meltype Contributors

-- トップページの訪問者数 (ビジターカウンター)。1 行だけ持つ。同じ IP は 1 日に 1 回だけ数える (rate_events.kind = 'visit')
CREATE TABLE visits (count INTEGER NOT NULL);
INSERT INTO visits (count) VALUES (0);
