/* SPDX-License-Identifier: GPL-3.0-or-later */
/* Copyright (C) 2026 Meltype Contributors */

import type {
  D1Database,
  KVNamespace,
  R2Bucket,
} from "@cloudflare/workers-types/index.ts";

// バインディングと vars は wrangler.jsonc、secret は README.md。
// コードが無いときの扱いを持つもの (vars・secret・TYPING_DB・FILES) は省略可能にする
export type Env = {
  DB: D1Database;
  TYPING_DB?: D1Database;
  FILES?: R2Bucket;
  CACHE: KVNamespace;
  // workers-types の Fetcher は workers-types の Request・Response を使い、DOM の型と合わないので、DOM の型で書く
  ASSETS: { fetch(request: Request): Promise<Response> };

  GITHUB_REPO?: string;
  GITHUB_APP_ID?: string;
  SITE_ORIGIN?: string;
  ACCESS_TEAM_DOMAIN?: string;
  ACCESS_AUD?: string;
  TURNSTILE_SITE_KEY?: string;
  TURNSTILE_HOSTNAMES?: string;
  FILE_RETENTION_DAYS?: string;
  REPORT_RETENTION_DAYS?: string;
  PKG_ZONE_ID?: string;

  IP_HASH_SALT?: string;
  TURNSTILE_SECRET?: string;
  GITHUB_APP_PRIVATE_KEY?: string;
  GITHUB_TOKEN?: string;
  CLOUDFLARE_ANALYTICS_TOKEN?: string;
  // 手元 (.dev.vars) だけで使う
  DASHBOARD_DEV_BYPASS?: string;
};
