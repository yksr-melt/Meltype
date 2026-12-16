/* SPDX-License-Identifier: GPL-3.0-or-later */
/* Copyright (C) 2026 Meltype Contributors */

import type { ExecutionContext } from "@cloudflare/workers-types/index.ts";
import type { Env } from "./env.ts";
import { error, now } from "./http.ts";

const FRESH = 60 * 60;
const KEEP = 24 * 60 * 60;
const RETRY = 60;
const CACHE_KEY = "github";
// 更新情報は通常版とプレビュー版を別のタブで出すので、それぞれ 3 件ずつ (#2618)
const RELEASES_SHOWN = 3;
const NOTES_LIMIT = 8000;
const AI_ACCOUNTS = new Set([
  "claude",
  "cursoragent",
  "copilot",
  "devin-ai-integration",
]);

// GitHub の REST API の応答のうち、読むものだけ
type Repo = {
  html_url: string;
  stargazers_count: number;
  forks_count: number;
  open_issues_count: number;
};
type Release = {
  draft: boolean;
  prerelease: boolean;
  tag_name: string;
  name: string | null;
  published_at: string | null;
  html_url: string;
  body: string | null;
  assets: {
    name: string;
    size: number;
    download_count: number;
    browser_download_url: string;
    digest?: string | null;
  }[];
};
type Contributor = {
  type: string;
  login: string;
  avatar_url: string;
  html_url: string;
  contributions: number;
};

async function api<T>(path: string, env: Env): Promise<T> {
  const headers: Record<string, string> = {
    "user-agent": "meltype-web",
    accept: "application/vnd.github+json",
    "x-github-api-version": "2022-11-28",
  };
  if (env.GITHUB_TOKEN) headers.authorization = `Bearer ${env.GITHUB_TOKEN}`;
  const url = `https://api.github.com${path}`;
  let response = await fetch(url, { headers });
  // 公開情報の取得専用のトークンは、リポジトリの移管や失効で使えなくなることがある。
  // 回数制限でなければ、認証なしでも取得できる。
  if (
    env.GITHUB_TOKEN &&
    (response.status === 401 ||
      response.status === 404 ||
      (response.status === 403 &&
        response.headers.get("x-ratelimit-remaining") !== "0" &&
        !response.headers.has("retry-after") &&
        !(await response.text()).toLowerCase().includes("rate limit")))
  ) {
    console.warn(`GitHub ${path}: ${response.status} (認証なしで再取得)`);
    if (!response.bodyUsed) await response.body?.cancel();
    delete headers.authorization;
    response = await fetch(url, { headers });
  }
  if (!response.ok) throw new Error(`GitHub ${path}: ${response.status}`);
  return response.json();
}

async function readme(repo: string): Promise<string> {
  const response = await fetch(
    `https://raw.githubusercontent.com/${repo}/HEAD/README.md`,
    { headers: { "user-agent": "meltype-web" } },
  );
  return response.ok ? response.text() : "";
}

export function parseSponsors(markdown: string): string[] {
  const start = markdown.indexOf("<!-- sponsors:start -->");
  const end = markdown.indexOf("<!-- sponsors:end -->");
  if (start < 0 || end < start) return [];
  const block = markdown.slice(start, end);
  const logins: string[] = [];
  for (const match of block.matchAll(
    /href="https:\/\/github\.com\/([A-Za-z0-9-]+)"/g,
  )) {
    const login = match[1];
    if (login !== undefined && !logins.includes(login)) logins.push(login);
  }
  return logins;
}

async function fetchSummary(env: Env) {
  const repo = env.GITHUB_REPO || "meltype/Meltype";
  const [info, releases, contributors, text] = await Promise.all([
    api<Repo>(`/repos/${repo}`, env),
    api<Release[]>(`/repos/${repo}/releases?per_page=100`, env),
    api<Contributor[]>(`/repos/${repo}/contributors?per_page=100`, env),
    readme(repo).catch(() => ""),
  ]);
  const published = releases.filter((release) => !release.draft);
  const totalDownloads = published.reduce(
    (sum, release) =>
      sum + release.assets.reduce((s, asset) => s + asset.download_count, 0),
    0,
  );
  return {
    repo,
    url: info.html_url,
    stars: info.stargazers_count,
    forks: info.forks_count,
    openIssues: info.open_issues_count,
    totalDownloads,
    releases: [
      ...published
        .filter((release) => !release.prerelease)
        .slice(0, RELEASES_SHOWN),
      ...published
        .filter((release) => release.prerelease)
        .slice(0, RELEASES_SHOWN),
    ].map((release) => ({
      tag: release.tag_name,
      name: release.name || release.tag_name,
      prerelease: release.prerelease,
      publishedAt: release.published_at,
      url: release.html_url,
      notes: (release.body || "").replace(/\r\n?/g, "\n").slice(0, NOTES_LIMIT),
      assets: release.assets.map((asset) => ({
        name: asset.name,
        size: asset.size,
        downloads: asset.download_count,
        url: asset.browser_download_url,
        digest: asset.digest || null,
      })),
    })),
    contributors: contributors
      .filter(
        (person) =>
          person.type === "User" &&
          !person.login.endsWith("[bot]") &&
          !AI_ACCOUNTS.has(person.login.toLowerCase()),
      )
      .map((person) => ({
        login: person.login,
        avatar: person.avatar_url,
        url: person.html_url,
        contributions: person.contributions,
      })),
    sponsors: parseSponsors(text),
    fetchedAt: new Date().toISOString(),
  };
}

let refreshStartedAt = 0;

async function refresh(env: Env): Promise<string> {
  const value = JSON.stringify(await fetchSummary(env));
  // KV に書けなくても、今取得できた情報は表示する。
  try {
    await env.CACHE.put(CACHE_KEY, value, {
      expirationTtl: KEEP,
      metadata: { fetchedAt: now() },
    });
  } catch (e) {
    console.error("GitHub の情報を KV に書けませんでした", e);
  }
  return value;
}

function respond(value: string, state: "hit" | "stale" | "miss"): Response {
  return new Response(value, {
    headers: {
      "content-type": "application/json; charset=utf-8",
      "cache-control": "public, max-age=300",
      "x-meltype-cache": state,
    },
  });
}

export async function githubSummary(
  env: Env,
  ctx: Pick<ExecutionContext, "waitUntil">,
): Promise<Response> {
  const cached = await env.CACHE.getWithMetadata<{ fetchedAt?: unknown }>(
    CACHE_KEY,
  );
  if (cached.value) {
    const fetchedAt = Number(cached.metadata && cached.metadata.fetchedAt) || 0;
    if (now() - fetchedAt >= FRESH) {
      if (now() - refreshStartedAt >= RETRY) {
        refreshStartedAt = now();
        ctx.waitUntil(
          refresh(env).catch((e) =>
            console.error("GitHub の情報を更新できませんでした", e),
          ),
        );
      }
      return respond(cached.value, "stale");
    }
    return respond(cached.value, "hit");
  }
  try {
    return respond(await refresh(env), "miss");
  } catch (e) {
    console.error("GitHub の情報を読めませんでした", e);
    return error(502, "GitHub の情報を読めませんでした");
  }
}

export function _resetGithubCache(): void {
  refreshStartedAt = 0;
}
