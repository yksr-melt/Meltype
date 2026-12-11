-- SPDX-License-Identifier: GPL-3.0-or-later
-- Copyright (C) 2026 Meltype Contributors

-- トップページの訪問者数 (ビジターカウンター)。1 行だけ持つ。同じ IP は 1 日に 1 回だけ数える (rate_events.kind = 'visit')
CREATE TABLE visits (count INTEGER NOT NULL);
INSERT INTO visits (count) VALUES (0);

-- 回数の記録とカウンターの加算を同じ文で確定する。加算に失敗したときは同じ IP で再試行できる。
CREATE TRIGGER increment_visits AFTER INSERT ON rate_events
WHEN NEW.kind = 'visit'
BEGIN
  UPDATE visits SET count = count + 1;
END;
