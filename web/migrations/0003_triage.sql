-- SPDX-License-Identifier: GPL-3.0-or-later
-- Copyright (C) 2026 Meltype Contributors

-- 報告の振り分け。archived_at が NULL なら受信箱、issue があれば Issue にした報告 (archived_at も入る)、archived_at だけならアーカイブ
ALTER TABLE reports ADD COLUMN issue INTEGER;
ALTER TABLE reports ADD COLUMN archived_at INTEGER;
