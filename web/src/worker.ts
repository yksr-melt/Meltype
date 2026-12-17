/* SPDX-License-Identifier: GPL-3.0-or-later */
/* Copyright (C) 2026 Meltype Contributors */

import type {
  Element,
  ExecutionContext,
  HTMLRewriterElementContentHandlers,
  ScheduledController,
} from "@cloudflare/workers-types/index.ts";
import { requireAccess } from "./access.ts";
import { cleanup } from "./cleanup.ts";
import type { Env } from "./env.ts";
import { githubSummary } from "./github.ts";
import { error } from "./http.ts";
import { collectPackageDownloads } from "./packages.ts";
import {
  createReport,
  getFile,
  getReport,
  listReports,
  stats,
  uploadFile,
} from "./reports.ts";
import { archive, createIssue, unarchive } from "./triage.ts";
import {
  addTrial,
  createSession,
  deleteFlagged,
  deleteSession,
  exportTrials,
  flaggedSessions,
  sentenceCounts,
} from "./typing.ts";

// Workers のランタイムのグローバル。workers-types の HTMLRewriter は workers-types の Response を受け取り、DOM の Response と型が合わないので、DOM の型で宣言する
declare class HTMLRewriter {
  on(
    selector: string,
    handlers: HTMLRewriterElementContentHandlers,
  ): HTMLRewriter;
  transform(response: Response): Response;
}

type Context = {
  request: Request;
  env: Env;
  ctx: Pick<ExecutionContext, "waitUntil">;
  url: URL;
  match: RegExpExecArray;
};

// ルートの正規表現のグループ。正規表現とハンドラーの番号がずれていたら 500 にする
function group(match: RegExpExecArray, index: number): string {
  const value = match[index];
  if (value === undefined)
    throw new Error(
      `${match.input} の正規表現に ${index} 番目のグループがありません`,
    );
  return value;
}

const routes: [
  method: string,
  pattern: RegExp,
  handler: (c: Context) => Promise<Response>,
][] = [
  ["POST", /^\/api\/reports$/, (c) => createReport(c.request, c.env)],
  [
    "PUT",
    /^\/api\/reports\/(\d+)\/files\/(\d+)$/,
    (c) =>
      uploadFile(
        c.request,
        c.env,
        Number(group(c.match, 1)),
        Number(group(c.match, 2)),
      ),
  ],
  ["POST", /^\/api\/typing\/sessions$/, (c) => createSession(c.request, c.env)],
  [
    "DELETE",
    /^\/api\/typing\/sessions$/,
    (c) => deleteSession(c.request, c.env),
  ],
  ["POST", /^\/api\/typing\/trials$/, (c) => addTrial(c.request, c.env)],
  [
    "GET",
    /^\/api\/dashboard\/typing\/sentences$/,
    (c) => sentenceCounts(c.env),
  ],
  [
    "GET",
    /^\/api\/dashboard\/typing\/trials$/,
    (c) => exportTrials(c.env, c.url),
  ],
  ["GET", /^\/api\/dashboard\/typing\/flagged$/, (c) => flaggedSessions(c.env)],
  [
    "DELETE",
    /^\/api\/dashboard\/typing\/sessions\/([A-Za-z0-9_-]+)\/flagged$/,
    (c) => deleteFlagged(c.env, group(c.match, 1)),
  ],
  ["GET", /^\/api\/github$/, (c) => githubSummary(c.env, c.ctx)],
  ["GET", /^\/api\/dashboard\/stats$/, (c) => stats(c.env)],
  ["GET", /^\/api\/dashboard\/reports$/, (c) => listReports(c.env, c.url)],
  [
    "GET",
    /^\/api\/dashboard\/reports\/(\d+)$/,
    (c) => getReport(c.env, Number(group(c.match, 1))),
  ],
  [
    "GET",
    /^\/api\/dashboard\/reports\/(\d+)\/files\/(\d+)$/,
    (c) =>
      getFile(
        c.env,
        c.request,
        Number(group(c.match, 1)),
        Number(group(c.match, 2)),
        c.url,
      ),
  ],
  [
    "POST",
    /^\/api\/dashboard\/reports\/(\d+)\/issue$/,
    (c) => createIssue(c.request, c.env, Number(group(c.match, 1))),
  ],
  [
    "PUT",
    /^\/api\/dashboard\/reports\/(\d+)\/archive$/,
    (c) => archive(c.env, Number(group(c.match, 1))),
  ],
  [
    "DELETE",
    /^\/api\/dashboard\/reports\/(\d+)\/archive$/,
    (c) => unarchive(c.env, Number(group(c.match, 1))),
  ],
];

class SetAttribute implements HTMLRewriterElementContentHandlers {
  readonly attribute: string;
  readonly value: string;

  constructor(attribute: string, value: string) {
    this.attribute = attribute;
    this.value = value;
  }

  element(element: Element) {
    element.setAttribute(this.attribute, this.value);
  }
}

class Hide implements HTMLRewriterElementContentHandlers {
  element(element: Element) {
    element.setAttribute("hidden", "");
  }
}

class AbsoluteUrl implements HTMLRewriterElementContentHandlers {
  readonly attribute: string;
  readonly origin: string;

  constructor(attribute: string, origin: string) {
    this.attribute = attribute;
    this.origin = origin;
  }

  element(element: Element) {
    const value = element.getAttribute(this.attribute);
    if (value && value.startsWith("/"))
      element.setAttribute(this.attribute, new URL(value, this.origin).href);
  }
}

async function page(request: Request, env: Env, url: URL): Promise<Response> {
  const response = await env.ASSETS.fetch(request);
  if (!(response.headers.get("content-type") || "").includes("text/html"))
    return response;
  const origin = env.SITE_ORIGIN || url.origin;
  let rewriter = new HTMLRewriter();
  // R2 (添付の置き場) が無いあいだは、添付の欄を出さない (報告の文章だけ受け付ける)
  if (!env.FILES)
    rewriter = rewriter
      .on("[data-attachments]", new Hide())
      .on("[data-report]", new SetAttribute("data-no-attachments", ""));
  return rewriter
    .on('meta[property="og:image"]', new AbsoluteUrl("content", origin))
    .on('meta[property="og:url"]', new AbsoluteUrl("content", origin))
    .on('link[rel="canonical"]', new AbsoluteUrl("href", origin))
    .on(
      "[data-turnstile]",
      new SetAttribute("data-sitekey", env.TURNSTILE_SITE_KEY || ""),
    )
    .transform(response);
}

function isAdminPath(pathname: string): boolean {
  return (
    pathname === "/dashboard" ||
    pathname.startsWith("/dashboard/") ||
    pathname.startsWith("/api/dashboard/")
  );
}

export default {
  async fetch(
    request: Request,
    env: Env,
    ctx: Pick<ExecutionContext, "waitUntil">,
  ): Promise<Response> {
    const url = new URL(request.url);
    if (isAdminPath(url.pathname)) {
      const denied = await requireAccess(request, env);
      if (denied) return denied;
      // Access の Cookie は別のサイトからの送信にも付くので、書き込みは同じオリジンのページからだけ受け付ける
      if (
        !["GET", "HEAD"].includes(request.method) &&
        request.headers.get("origin") !== url.origin
      )
        return error(403, "このページからは操作できません");
    }
    if (!url.pathname.startsWith("/api/")) return page(request, env, url);
    const matching = routes.flatMap(([method, pattern, handler]) => {
      const match = pattern.exec(url.pathname);
      return match ? [{ method, match, handler }] : [];
    });
    if (!matching.length) return error(404, "見つかりません");
    const route = matching.find(
      ({ method }) =>
        method === request.method ||
        (method === "GET" && request.method === "HEAD"),
    );
    if (!route) return error(405, "この方法では使えません");
    try {
      return await route.handler({
        request,
        env,
        ctx,
        url,
        match: route.match,
      });
    } catch (e) {
      console.error(e);
      return error(
        500,
        "サーバーで問題が起きました。時間をおいてもう一度試してください",
      );
    }
  },

  async scheduled(
    _controller: ScheduledController,
    env: Env,
    ctx: Pick<ExecutionContext, "waitUntil">,
  ): Promise<void> {
    ctx.waitUntil(
      cleanup(env)
        .then((result) => console.log("掃除しました", JSON.stringify(result)))
        .catch((e) => console.error("掃除に失敗しました", e)),
    );
    ctx.waitUntil(
      collectPackageDownloads(env)
        .then((days) =>
          console.log(
            "パッケージの取得回数を集計しました",
            JSON.stringify(days),
          ),
        )
        .catch((e) =>
          console.error("パッケージの取得回数を集計できませんでした", e),
        ),
    );
  },
};
