/* SPDX-License-Identifier: GPL-3.0-or-later */
/* Copyright (C) 2026 Meltype Contributors */

// https://pkg.meltype.moe (apt・dnf・pacman のリポジトリ。.github/workflows/packages.yml) から取られた回数。
// pkg.meltype.moe は R2 の custom domain で、パッケージは Cloudflare のエッジにキャッシュされない (cf-cache-status: DYNAMIC) ので、
// zone の Analytics の GET の数がそのまま R2 から取られた回数になる。
// Analytics は 31 日より前を読めないので、Cron で 1 日 (UTC) ずつ D1 に貯める。

import type { Env } from "./env.ts";
import { now } from "./http.ts";

const DAY = 24 * 60 * 60;
// Analytics に 1 日分が出そろうまで待つ時間
const SETTLE = 60 * 60;
// Analytics から読める日数 (31 日) より 1 日短くして、読み始めた途中で範囲から外れないようにする
const LOOKBACK_DAYS = 30;
// 1 回の Cron で読む日数。Worker の 1 回の実行で送れるリクエストの数に収める
const DAYS_PER_RUN = 7;
const LIMIT = 10000;

// パッケージ本体のパス。索引 (InRelease・repomd.xml・meltype.db) は更新の確認のたびに取られるので数えない。
// Flatpak は数えない。OSTree の object に分かれて取られ、パスは中身のハッシュなので、アドオンの commit と、
// flatpak build-update-repo が作る appstream のブランチの commit (更新のたびに取られる) をパスで区別できない
const PATHS = ["/apt/pool/%.deb", "/rpm/packages/%.rpm", "/arch/%.pkg.tar.zst"];

const QUERY = `query ($zone: string!, $since: Time!, $until: Time!) {
  viewer {
    zones(filter: { zoneTag: $zone }) {
      httpRequestsAdaptiveGroups(
        limit: ${LIMIT}
        filter: {
          datetime_geq: $since
          datetime_lt: $until
          clientRequestHTTPHost: "pkg.meltype.moe"
          clientRequestHTTPMethodName: "GET"
          edgeResponseStatus: 200
          OR: [${PATHS.map((p) => `{ clientRequestPath_like: ${JSON.stringify(p)} }`).join(", ")}]
        }
      ) {
        count
        dimensions { clientRequestPath }
      }
    }
  }
}`;

type Answer = {
  data?: {
    viewer: {
      zones: {
        httpRequestsAdaptiveGroups: {
          count: number;
          dimensions: { clientRequestPath: string };
        }[];
      }[];
    };
  } | null;
  errors?: { message: string }[] | null;
};

function isoDay(seconds: number): string {
  return new Date(seconds * 1000).toISOString().slice(0, 10);
}

async function readDay(
  zone: string,
  token: string,
  day: string,
): Promise<{ path: string; count: number }[]> {
  const since = `${day}T00:00:00Z`;
  const until = `${isoDay(Date.parse(since) / 1000 + DAY)}T00:00:00Z`;
  const response = await fetch("https://api.cloudflare.com/client/v4/graphql", {
    method: "POST",
    headers: {
      authorization: `Bearer ${token}`,
      "content-type": "application/json",
    },
    body: JSON.stringify({ query: QUERY, variables: { zone, since, until } }),
  });
  if (!response.ok)
    throw new Error(`Cloudflare の Analytics (${day}): ${response.status}`);
  const answer: Answer = await response.json();
  if (answer.errors?.length)
    throw new Error(
      `Cloudflare の Analytics (${day}): ${answer.errors.map((e) => e.message).join(" / ")}`,
    );
  const zones = answer.data?.viewer.zones;
  if (!zones || zones.length !== 1)
    throw new Error(
      `Cloudflare の Analytics (${day}): zone ${zone} を読めませんでした`,
    );
  const groups = zones[0]!.httpRequestsAdaptiveGroups;
  // 上限で切れていたら、その日の数が足りないまま貯まるので、貯めない
  if (groups.length >= LIMIT)
    throw new Error(
      `Cloudflare の Analytics (${day}): パスが ${LIMIT} 種類を超えました`,
    );
  return groups.map((g) => ({
    path: g.dimensions.clientRequestPath,
    count: g.count,
  }));
}

// 集計を終えていない日を、新しい日から DAYS_PER_RUN 日ずつ読んで貯める。読んだ日を返す
export async function collectPackageDownloads(
  env: Env,
  at = now(),
): Promise<string[]> {
  const zone = env.PKG_ZONE_ID;
  const token = env.CLOUDFLARE_ANALYTICS_TOKEN;
  if (!zone || !token)
    throw new Error(
      "PKG_ZONE_ID か CLOUDFLARE_ANALYTICS_TOKEN がありません (web/README.md)",
    );
  const today = Math.floor(at / DAY) * DAY;
  const days: string[] = [];
  for (let n = 1; n <= LOOKBACK_DAYS; n++) {
    const start = today - n * DAY;
    if (start + DAY + SETTLE <= at) days.push(isoDay(start));
  }
  const done = new Set(
    (
      await env.DB.prepare(
        "SELECT day FROM package_download_days WHERE day >= ?",
      )
        .bind(days.at(-1) ?? "")
        .all<{ day: string }>()
    ).results.map((row) => row.day),
  );
  const collected: string[] = [];
  for (const day of days.filter((d) => !done.has(d)).slice(0, DAYS_PER_RUN)) {
    const rows = await readDay(zone, token, day);
    await env.DB.batch([
      ...rows.map((row) =>
        env.DB.prepare(
          "INSERT OR REPLACE INTO package_downloads (day, path, count) VALUES (?, ?, ?)",
        ).bind(day, row.path, row.count),
      ),
      env.DB.prepare(
        "INSERT OR REPLACE INTO package_download_days (day) VALUES (?)",
      ).bind(day),
    ]);
    collected.push(day);
  }
  return collected;
}

// 入れた・更新した回数。fcitx5 のアドオン (meltype-fcitx5) は meltype と一緒に取られるので、二重に数えない
export async function packageDownloads(env: Env): Promise<number> {
  const row = await env.DB.prepare(
    "SELECT COALESCE(SUM(count), 0) AS total FROM package_downloads WHERE path NOT LIKE '%/meltype-fcitx5%'",
  ).first<{ total: number }>();
  return row?.total ?? 0;
}
