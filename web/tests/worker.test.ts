/* SPDX-License-Identifier: GPL-3.0-or-later */
/* Copyright (C) 2026 Meltype Contributors */

import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { beforeEach, describe, it } from "node:test";

import type { Env as WorkerEnv } from "../src/env.ts";
import { ASSETS, FakeD1, FakeKV, FakeR2 } from "./fake.ts";

let rewritten: string[] = [];
Object.assign(globalThis, {
  HTMLRewriter: class {
    on(selector: string) {
      rewritten.push(selector);
      return this;
    }
    transform(response: Response) {
      return response;
    }
  },
});

const { default: worker } = await import("../src/worker.ts");
const { _resetAccessCache } = await import("../src/access.ts");
const { cleanup } = await import("../src/cleanup.ts");
const { _resetGithubCache } = await import("../src/github.ts");
const { collectPackageDownloads } = await import("../src/packages.ts");
const { looksLike } = await import("../src/reports.ts");
const { readJson } = await import("../src/http.ts");
const {
  FORMS,
  LIMITS,
  formById,
  issueBody,
  privateLabels,
  toMarkdown,
  validateFiles,
} = await import("../public/assets/js/report-schema.js");

const TEAM = "meltype-test.cloudflareaccess.com";
const AUD = "test-aud";
const PNG = new Uint8Array([
  0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 1, 2, 3, 4,
]);

const keyPair = await crypto.subtle.generateKey(
  {
    name: "RSASSA-PKCS1-v1_5",
    modulusLength: 2048,
    publicExponent: new Uint8Array([1, 0, 1]),
    hash: "SHA-256",
  },
  true,
  ["sign", "verify"],
);
const publicJwk = {
  ...(await crypto.subtle.exportKey("jwk", keyPair.publicKey)),
  kid: "k1",
  alg: "RS256",
};

const b64url = (bytes: Uint8Array) => Buffer.from(bytes).toString("base64url");

async function jwt(payload: object, kid = "k1") {
  const head = b64url(
    new TextEncoder().encode(JSON.stringify({ alg: "RS256", kid, typ: "JWT" })),
  );
  const body = b64url(new TextEncoder().encode(JSON.stringify(payload)));
  const signature = await crypto.subtle.sign(
    "RSASSA-PKCS1-v1_5",
    keyPair.privateKey,
    new TextEncoder().encode(`${head}.${body}`),
  );
  return `${head}.${body}.${b64url(new Uint8Array(signature))}`;
}

function goodClaims(extra: Record<string, unknown> = {}) {
  const at = Math.floor(Date.now() / 1000);
  return {
    aud: [AUD],
    iss: `https://${TEAM}`,
    exp: at + 600,
    iat: at,
    email: "owner@example.com",
    ...extra,
  };
}

const GITHUB: Record<string, () => unknown> = {
  "https://api.github.com/repos/meltype/Meltype": () => ({
    html_url: "https://github.com/meltype/Meltype",
    stargazers_count: github.stars,
    forks_count: 1,
    open_issues_count: 2,
  }),
  "https://api.github.com/repos/meltype/Meltype/releases?per_page=100": () => [
    {
      tag_name: "v1.0.0",
      name: "v1.0.0",
      draft: false,
      prerelease: false,
      published_at: "2026-10-01T00:00:00Z",
      html_url: "https://github.com/meltype/Meltype/releases/tag/v1.0.0",
      body: "",
      assets: [
        {
          name: "a.zip",
          size: 1,
          download_count: 5,
          browser_download_url: "https://example.com/a.zip",
        },
      ],
    },
  ],
  "https://api.github.com/repos/meltype/Meltype/contributors?per_page=100":
    () => [
      {
        login: "someone",
        type: "User",
        avatar_url: "",
        html_url: "",
        contributions: 1,
      },
    ],
};

let turnstileAnswer: Record<string, unknown>;
let turnstileRequests: { type: string | null; body: unknown }[];
let github: { calls: number; down: boolean; stars: number };
let githubApp: ((url: string, init: RequestInit) => Promise<Response>) | null;
// Cloudflare の Analytics (GraphQL) の応答。日 (YYYY-MM-DD) ごとに、パスと回数を返す
let analytics: {
  days: string[];
  rows: Record<string, Record<string, number>>;
  errors: { message: string }[] | null;
};
globalThis.fetch = async (
  input: string | URL | Request,
  init: RequestInit = {},
) => {
  const url = String(input instanceof Request ? input.url : input);
  if (url === `https://${TEAM}/cdn-cgi/access/certs`)
    return Response.json({ keys: [publicJwk] });
  if (url.startsWith("https://challenges.cloudflare.com/turnstile/")) {
    turnstileRequests.push({
      type: new Headers(init.headers).get("content-type"),
      body: JSON.parse(String(init.body)),
    });
    return Response.json(turnstileAnswer);
  }
  if (url === "https://api.cloudflare.com/client/v4/graphql") {
    const { variables } = JSON.parse(String(init.body));
    const day = String(variables.since).slice(0, 10);
    analytics.days.push(day);
    if (analytics.errors)
      return Response.json({ data: null, errors: analytics.errors });
    const rows = Object.entries(analytics.rows[day] ?? {}).map(
      ([path, count]) => ({ count, dimensions: { clientRequestPath: path } }),
    );
    return Response.json({
      data: { viewer: { zones: [{ httpRequestsAdaptiveGroups: rows }] } },
      errors: null,
    });
  }
  const githubResponse = GITHUB[url];
  if (githubResponse) {
    github.calls++;
    return github.down
      ? new Response("down", { status: 503 })
      : Response.json(githubResponse());
  }
  if (
    url === "https://raw.githubusercontent.com/meltype/Meltype/HEAD/README.md"
  )
    return new Response("");
  if (url.startsWith("https://api.github.com/") && githubApp)
    return githubApp(url, init);
  throw new Error(`テストで想定していない fetch: ${url} ${init.method}`);
};

// CACHE は書き込んだ内容を確かめるので fake の型にする
type Env = WorkerEnv & { CACHE: FakeKV };

// DOM の RequestInit の型に duplex が無い。Node.js は ReadableStream の本文を送るときに duplex: "half" を要求する
const HALF_DUPLEX = { duplex: "half" };

let env: Env;
// env から消したあとも中身を確かめるので、省略できる binding の fake は別に持つ
let typingDb: FakeD1;
let files: FakeR2;
let pending: Promise<unknown>[];
const ctx = { waitUntil: (promise: Promise<unknown>) => pending.push(promise) };

function cachedGithub() {
  return (
    env.CACHE.values.get("github") ?? assert.fail("KV に GitHub の情報が無い")
  );
}

function call(path: string, init: RequestInit = {}): Promise<Response> {
  return worker.fetch(
    new Request(`https://meltype.moe${path}`, init),
    env,
    ctx,
  );
}

function report(extra: Record<string, unknown> = {}, ip = "203.0.113.5") {
  return call("/api/reports", {
    method: "POST",
    headers: { "content-type": "application/json", "cf-connecting-ip": ip },
    body: JSON.stringify({
      form: "misdetection",
      fields: {
        typed: "しゃおみ",
        expected: "Xiaomi",
        contact: "Discord: someone",
      },
      files: [],
      website: "",
      elapsed: 5000,
      turnstile: "token",
      ...extra,
    }),
  });
}

beforeEach(() => {
  _resetAccessCache();
  _resetGithubCache();
  turnstileAnswer = {
    success: true,
    action: "report",
    hostname: "meltype.moe",
  };
  turnstileRequests = [];
  github = { calls: 0, down: false, stars: 100 };
  githubApp = null;
  analytics = { days: [], rows: {}, errors: null };
  pending = [];
  typingDb = new FakeD1("migrations-typing");
  files = new FakeR2();
  env = {
    DB: new FakeD1(),
    TYPING_DB: typingDb,
    FILES: files,
    CACHE: new FakeKV(),
    ASSETS,
    ACCESS_TEAM_DOMAIN: TEAM,
    ACCESS_AUD: AUD,
    TURNSTILE_SECRET: "secret",
    TURNSTILE_HOSTNAMES: "meltype.moe",
    IP_HASH_SALT: "salt",
    PKG_ZONE_ID: "zone",
    CLOUDFLARE_ANALYTICS_TOKEN: "token",
  };
});

describe("ダッシュボードの認証 (#1)", () => {
  it("JWT が無いと報告も添付もダッシュボードの HTML も読めない", async () => {
    assert.equal((await report()).status, 201);
    for (const path of [
      "/api/dashboard/reports/1",
      "/api/dashboard/reports",
      "/api/dashboard/stats",
      "/api/dashboard/reports/1/files/0",
      "/dashboard/",
      "/dashboard",
    ]) {
      assert.equal((await call(path)).status, 403, path);
    }
  });

  it("Access の設定が無ければ 503 で閉じる (fail-closed)", async () => {
    env.ACCESS_AUD = "";
    const token = await jwt(goodClaims());
    assert.equal(
      (
        await call("/api/dashboard/reports", {
          headers: { "cf-access-jwt-assertion": token },
        })
      ).status,
      503,
    );
  });

  it("正しい JWT のヘッダーなら読める", async () => {
    assert.equal((await report()).status, 201);
    const token = await jwt(goodClaims());
    const response = await call("/api/dashboard/reports/1", {
      headers: { "cf-access-jwt-assertion": token },
    });
    assert.equal(response.status, 200);
    assert.equal((await response.json()).fields.contact, "Discord: someone");
    assert.equal(
      (
        await call("/api/dashboard/stats", {
          headers: { "cf-access-jwt-assertion": token },
        })
      ).status,
      200,
    );
  });

  it("クッキーだけでは通さない (Access が付けるヘッダーだけを見る)", async () => {
    const token = await jwt(goodClaims());
    assert.equal(
      (
        await call("/api/dashboard/stats", {
          headers: { cookie: `CF_Authorization=${token}` },
        })
      ).status,
      403,
    );
  });

  it("DASHBOARD_DEV_BYPASS は localhost のときだけ効く", async () => {
    env.DASHBOARD_DEV_BYPASS = "1";
    assert.equal(
      (
        await worker.fetch(
          new Request("http://localhost:8787/api/dashboard/stats"),
          env,
          ctx,
        )
      ).status,
      200,
    );
    assert.equal((await call("/api/dashboard/stats")).status, 403);
  });

  it("AUD・発行元・期限・署名が違う JWT は通さない", async () => {
    const at = Math.floor(Date.now() / 1000);
    const bad = [
      await jwt(goodClaims({ aud: ["other"] })),
      await jwt(goodClaims({ iss: "https://evil.cloudflareaccess.com" })),
      await jwt(goodClaims({ exp: at - 3600 })),
      await jwt(goodClaims(), "unknown-kid"),
      (await jwt(goodClaims())).slice(0, -4) + "AAAA",
      "not.a.jwt",
    ];
    for (const token of bad) {
      assert.equal(
        (
          await call("/api/dashboard/reports", {
            headers: { "cf-access-jwt-assertion": token },
          })
        ).status,
        403,
      );
    }
  });

  it("公開の API (報告の送信・GitHub) には JWT は要らない", async () => {
    assert.equal((await report()).status, 201);
  });
});

describe("Turnstile (#2)", () => {
  it("トークンが無い・失敗・別のホストなら受け付けない", async () => {
    assert.equal((await report({ turnstile: "" })).status, 400);
    turnstileAnswer = {
      success: false,
      "error-codes": ["invalid-input-response"],
    };
    assert.equal((await report()).status, 400);
    turnstileAnswer = {
      success: true,
      action: "report",
      hostname: "evil.example",
    };
    assert.equal((await report()).status, 400);
  });

  it("IP_HASH_SALT が無ければ 503 (fail-closed)", async () => {
    delete env.IP_HASH_SALT;
    assert.equal((await report()).status, 503);
  });

  it("siteverify には JSON でシークレット・トークン・IP を送る", async () => {
    assert.equal((await report()).status, 201);
    assert.deepEqual(turnstileRequests, [
      {
        type: "application/json",
        body: { secret: "secret", response: "token", remoteip: "203.0.113.5" },
      },
    ]);
  });

  it("TURNSTILE_SECRET が無ければ 503 (fail-closed)", async () => {
    delete env.TURNSTILE_SECRET;
    assert.equal((await report()).status, 503);
  });
});

describe("添付 (#2)", () => {
  async function withFile(name: string, size: number) {
    const response = await report({
      form: "idea",
      fields: { problem: "p", idea: "i", version: "1.4.0" },
      files: [{ name, size }],
    });
    assert.equal(response.status, 201);
    return response.json();
  }

  function put(
    created: { id: number; uploadToken: string },
    bytes: Uint8Array<ArrayBuffer>,
    index = 0,
  ) {
    return call(`/api/reports/${created.id}/files/${index}`, {
      method: "PUT",
      headers: {
        authorization: `Bearer ${created.uploadToken}`,
        "content-length": String(bytes.length),
        "content-type": "application/octet-stream",
      },
      body: bytes,
    });
  }

  it("拡張子と中身が違うと受け取らない", async () => {
    const html = new TextEncoder().encode("<html><script>alert(1)</script>");
    const created = await withFile("shot.png", html.length);
    assert.equal((await put(created, html)).status, 415);
  });

  it("届いた添付は既定でダウンロード、画像だけ ?inline=1 で inline", async () => {
    const created = await withFile("shot.png", PNG.length);
    assert.equal((await put(created, PNG)).status, 200);
    const headers = { "cf-access-jwt-assertion": await jwt(goodClaims()) };
    const download = await call(
      `/api/dashboard/reports/${created.id}/files/0`,
      { headers },
    );
    assert.equal(download.status, 200);
    assert.match(
      download.headers.get("content-disposition") ?? "",
      /^attachment;/,
    );
    assert.equal(download.headers.get("x-content-type-options"), "nosniff");
    const inline = await call(
      `/api/dashboard/reports/${created.id}/files/0?inline=1`,
      { headers },
    );
    assert.match(inline.headers.get("content-disposition") ?? "", /^inline;/);
  });

  it("テキストは ?inline=1 でもダウンロード", async () => {
    const text = new TextEncoder().encode("log line\n");
    const created = await withFile("a.log", text.length);
    assert.equal((await put(created, text)).status, 200);
    const headers = { "cf-access-jwt-assertion": await jwt(goodClaims()) };
    const response = await call(
      `/api/dashboard/reports/${created.id}/files/0?inline=1`,
      { headers },
    );
    assert.match(
      response.headers.get("content-disposition") ?? "",
      /^attachment;/,
    );
  });

  it("1 ファイルの上限を超えると送信の前に断る", () => {
    assert.ok(
      validateFiles([{ name: "big.mp4", size: LIMITS.maxFileBytes + 1 }]).error,
    );
    assert.ok(
      validateFiles([{ name: "ok.mp4", size: LIMITS.maxFileBytes }]).files,
    );
  });

  it("先頭のバイトで種類を見分ける", () => {
    assert.ok(looksLike("image/png", PNG));
    assert.ok(!looksLike("image/jpeg", PNG));
    assert.ok(
      looksLike("text/plain; charset=utf-8", new TextEncoder().encode("ok")),
    );
    assert.ok(
      !looksLike(
        "text/plain; charset=utf-8",
        new Uint8Array([0xff, 0xfe, 0x00]),
      ),
    );
  });
});

describe("R2 が無いとき", () => {
  beforeEach(() => {
    delete env.FILES;
  });

  it("報告の画面で添付の欄を隠す", async () => {
    rewritten = [];
    await call("/report/");
    assert.ok(rewritten.includes("[data-attachments]"));
    assert.ok(rewritten.includes("[data-report]"));
  });

  it("R2 があるときは隠さない", async () => {
    env.FILES = new FakeR2();
    rewritten = [];
    await call("/report/");
    assert.ok(!rewritten.includes("[data-attachments]"));
  });

  it("文章だけの報告は受け付ける", async () => {
    assert.equal((await report()).status, 201);
  });

  it("添付のある報告は断る", async () => {
    const response = await report({
      form: "idea",
      fields: { problem: "p", idea: "i", version: "1.4.0" },
      files: [{ name: "shot.png", size: PNG.length }],
    });
    assert.equal(response.status, 422);
  });

  it("掃除の Cron が R2 に触らずに動く", async () => {
    await cleanup(env);
  });
});

describe("本文の上限 (readJson)", () => {
  const MAX = 1024;
  // Content-Length の無い本文を、chunk ずつ流す Request。読んだバイト数を数える
  function streamed(
    chunkCount: number,
    chunkSize: number,
    headers: Record<string, string> = {},
  ) {
    const state = { pulled: 0, cancelled: false };
    const body = new ReadableStream({
      pull(controller) {
        if (state.pulled >= chunkCount) return controller.close();
        state.pulled++;
        controller.enqueue(new Uint8Array(chunkSize).fill(0x20));
      },
      cancel() {
        state.cancelled = true;
      },
    });
    const request = new Request("https://meltype.moe/api/reports", {
      method: "POST",
      headers: { "content-type": "application/json", ...headers },
      body,
      ...HALF_DUPLEX,
    });
    return { request, state };
  }

  it("Content-Length が無くても、上限を超えたら読むのをやめて 413 にする", async () => {
    const { request, state } = streamed(4096, 1024);
    const { error } = await readJson(request, MAX);
    assert.equal(error?.status, 413);
    assert.ok(
      state.pulled * 1024 < 64 * 1024,
      `上限の後も ${state.pulled} KiB 読んだ`,
    );
    assert.equal(state.cancelled, true);
  });

  it("Content-Length を小さく偽っても同じ", async () => {
    const { request } = streamed(4096, 1024, { "content-length": "10" });
    const { error } = await readJson(request, MAX);
    assert.equal(error?.status, 413);
  });

  it("ちょうど上限なら読める。1 バイト超えたら 413", async () => {
    const pad = (n: number) => `{"a":"${"x".repeat(n - 8)}"}`;
    const ok = new Request("https://meltype.moe/", {
      method: "POST",
      headers: { "content-type": "application/json" },
      body: pad(MAX),
    });
    assert.deepEqual((await readJson(ok, MAX)).body, {
      a: "x".repeat(MAX - 8),
    });
    const over = new Request("https://meltype.moe/", {
      method: "POST",
      headers: { "content-type": "application/json" },
      body: pad(MAX + 1),
    });
    assert.equal((await readJson(over, MAX)).error?.status, 413);
  });

  it("日本語を含む本文は、文字数ではなくバイト数で数え、チャンクの途中で切れても読める", async () => {
    const text = JSON.stringify({ a: "しゃおみ".repeat(50) });
    const bytes = new TextEncoder().encode(text);
    const body = new ReadableStream({
      start(controller) {
        controller.enqueue(bytes.slice(0, 7));
        controller.enqueue(bytes.slice(7));
        controller.close();
      },
    });
    const request = new Request("https://meltype.moe/", {
      method: "POST",
      headers: { "content-type": "application/json" },
      body,
      ...HALF_DUPLEX,
    });
    assert.deepEqual((await readJson(request, 4096)).body, {
      a: "しゃおみ".repeat(50),
    });
    const tooSmall = new Request("https://meltype.moe/", {
      method: "POST",
      headers: { "content-type": "application/json" },
      body: text,
    });
    assert.equal(
      (await readJson(tooSmall, bytes.length - 1)).error?.status,
      413,
    );
  });

  it("本文が無い・JSON でないときは 400。JSON 以外の形式は 415", async () => {
    const empty = new Request("https://meltype.moe/", {
      method: "POST",
      headers: { "content-type": "application/json" },
    });
    assert.equal((await readJson(empty, MAX)).error?.status, 400);
    const broken = new Request("https://meltype.moe/", {
      method: "POST",
      headers: { "content-type": "application/json" },
      body: "{",
    });
    assert.equal((await readJson(broken, MAX)).error?.status, 400);
    const text = new Request("https://meltype.moe/", {
      method: "POST",
      headers: { "content-type": "text/plain" },
      body: "{}",
    });
    assert.equal((await readJson(text, MAX)).error?.status, 415);
  });

  it("公開の報告 API でも、大きな本文は Turnstile の前に 413 になる", async () => {
    const res = await report({
      fields: { typed: "x".repeat(300 * 1024) },
    });
    assert.equal(res.status, 413);
    assert.equal(turnstileRequests.length, 0);
  });
});

describe("レートリミット (#3)", () => {
  it("同時に 5 件送っても 10 分に 3 件しか通らない", async () => {
    const responses = await Promise.all(
      Array.from({ length: 5 }, () => report()),
    );
    const statuses = responses.map((r: Response) => r.status).sort();
    assert.deepEqual(statuses, [201, 201, 201, 429, 429]);
    const limited = responses.find((r: Response) => r.status === 429);
    assert.ok(Number(limited?.headers.get("retry-after")) > 0);
    assert.equal((await report({}, "198.51.100.7")).status, 201);
  });
});

describe("掃除の Cron (#4)", () => {
  it("受付時間が過ぎて届かなかった添付を消し、報告は本文だけ残す", async () => {
    const response = await report({
      form: "idea",
      fields: { problem: "p", idea: "i", version: "1.4.0" },
      files: [{ name: "a.png", size: 12 }],
    });
    const created = await response.json();
    await files.put(`reports/${created.id}/0`, PNG);
    const later = Math.floor(Date.now() / 1000) + 2 * 60 * 60;
    const result = await cleanup(env, later);
    assert.equal(result.staleFiles, 1);
    assert.equal(result.staleReports, 1);
    const row =
      (await env.DB.prepare(
        "SELECT status, upload_token_hash FROM reports WHERE id = ?",
      )
        .bind(created.id)
        .first<{ status: string; upload_token_hash: string | null }>()) ??
      assert.fail("報告が無い");
    assert.equal(row.status, "new");
    assert.equal(row.upload_token_hash, null);
    assert.equal(files.objects.size, 0);
  });

  it("古い添付・報告・レートリミットの記録を消す", async () => {
    const response = await report({
      form: "idea",
      fields: { problem: "p", idea: "i", version: "1.4.0" },
      files: [{ name: "a.png", size: PNG.length }],
    });
    const created = await response.json();
    await call(`/api/reports/${created.id}/files/0`, {
      method: "PUT",
      headers: {
        authorization: `Bearer ${created.uploadToken}`,
        "content-length": String(PNG.length),
      },
      body: PNG,
    });
    const day = 24 * 60 * 60;
    const at = Math.floor(Date.now() / 1000);
    const afterFiles = await cleanup(
      { ...env, FILE_RETENTION_DAYS: "30", REPORT_RETENTION_DAYS: "180" },
      at + 31 * day,
    );
    assert.equal(afterFiles.expiredFiles, 1);
    assert.equal(afterFiles.rateEvents, 1);
    assert.equal(files.objects.size, 0);
    const afterReports = await cleanup(
      { ...env, FILE_RETENTION_DAYS: "30", REPORT_RETENTION_DAYS: "180" },
      at + 181 * day,
    );
    assert.equal(afterReports.expiredReports, 1);
    assert.equal(
      (
        await env.DB.prepare("SELECT COUNT(*) AS n FROM reports").first<{
          n: number;
        }>()
      )?.n,
      0,
    );
  });
});

describe("Issue にする内容", () => {
  const bug = formById("bug") ?? assert.fail("bug のフォームが無い");
  const fields = {
    os: "Windows 11",
    version: "1.2.1",
    actual: "kyouha と打って Space を押しても変換されない",
    log: "secret log",
    environment: "OS: Windows 11 26200",
    contact: "Discord: someone",
  };

  it("連絡先・ログ・実行環境は載せない", () => {
    const markdown = toMarkdown(bug, fields);
    assert.match(markdown, /kyouha と打って Space/);
    for (const text of [
      "secret log",
      "OS: Windows 11 26200",
      "Discord: someone",
      "### ログ",
      "### 実行環境",
      "### 連絡先",
    ]) {
      assert.ok(!markdown.includes(text), text);
    }
  });

  it("フォームから外した欄も、保存済みの報告なら載せる", () => {
    assert.match(
      toMarkdown(bug, { ...fields, expected: "変換されてほしい" }),
      /### どうなってほしかったか\n\n変換されてほしい/,
    );
  });

  it("外した欄の名前を返す (書かれていない欄は返さない)", () => {
    assert.deepEqual(privateLabels(bug, fields), [
      "実行環境",
      "ログ",
      "連絡先",
    ]);
    const { environment: _environment, ...withoutEnvironment } = fields;
    assert.deepEqual(privateLabels(bug, { ...withoutEnvironment, log: "" }), [
      "連絡先",
    ]);
  });

  it("Issue の本文では、報告の番号を GitHub の Issue でなく報告ダッシュボードにリンクする", () => {
    const body = issueBody(
      bug,
      {
        id: 42,
        created_at: 0,
        fields,
        attachments: [{ name: "a.png", size: 10, uploaded_at: 1 }],
      },
      "https://meltype.moe",
    );
    const link =
      "[報告ダッシュボードの #42](https://meltype.moe/dashboard/?id=42)";
    assert.ok(body.includes(link), body);
    // リンクの外に素の #42 があると、GitHub が Issue #42 へのリンクにする
    assert.ok(!body.replaceAll(link, "").includes("#42"), body);
  });
});

describe("報告の振り分け", async () => {
  const appKeys = await crypto.subtle.generateKey(
    {
      name: "RSASSA-PKCS1-v1_5",
      modulusLength: 2048,
      publicExponent: new Uint8Array([1, 0, 1]),
      hash: "SHA-256",
    },
    true,
    ["sign", "verify"],
  );
  const pkcs8 = Buffer.from(
    await crypto.subtle.exportKey("pkcs8", appKeys.privateKey),
  ).toString("base64");
  const PEM = `-----BEGIN PRIVATE KEY-----\n${(pkcs8.match(/.{1,64}/g) ?? assert.fail("鍵が空")).join("\n")}\n-----END PRIVATE KEY-----\n`;
  let created: { title: string; labels: string[]; body: string }[] = [];

  // GitHub App の API。App の JWT で installation を引き、installation token で Issue を作る
  function fakeGithubApp({ fail = false } = {}) {
    created = [];
    githubApp = async (url, init) => {
      const auth = (
        new Headers(init.headers).get("authorization") ?? ""
      ).replace(/^Bearer /, "");
      if (
        url.endsWith("/repos/meltype/Meltype/installation") ||
        url.endsWith("/app/installations/42/access_tokens")
      ) {
        const [head, body, signature] = auth.split(".");
        const ok = await crypto.subtle.verify(
          "RSASSA-PKCS1-v1_5",
          appKeys.publicKey,
          Buffer.from(signature ?? "", "base64url"),
          new TextEncoder().encode(`${head}.${body}`),
        );
        assert.ok(ok, "App の JWT の署名");
        assert.equal(
          JSON.parse(Buffer.from(body ?? "", "base64url").toString()).iss,
          "123",
        );
        return url.endsWith("/installation")
          ? Response.json({ id: 42 })
          : Response.json({ token: "ghs_installation" }, { status: 201 });
      }
      if (
        url === "https://api.github.com/repos/meltype/Meltype/issues" &&
        init.method === "POST"
      ) {
        assert.equal(auth, "ghs_installation");
        if (fail) return new Response("boom", { status: 500 });
        created.push(JSON.parse(String(init.body)));
        return Response.json(
          { number: 3000 + created.length },
          { status: 201 },
        );
      }
      throw new Error(`テストで想定していない GitHub API: ${url}`);
    };
  }

  beforeEach(() => {
    Object.assign(env, {
      GITHUB_REPO: "meltype/Meltype",
      GITHUB_APP_ID: "123",
      GITHUB_APP_PRIVATE_KEY: PEM,
    });
  });

  async function headers(extra: Record<string, string> = {}) {
    return {
      "cf-access-jwt-assertion": await jwt(goodClaims()),
      origin: "https://meltype.moe",
      ...extra,
    };
  }

  async function box(name: string) {
    const { reports } = await (
      await call(`/api/dashboard/reports?box=${name}`, {
        headers: await headers(),
      })
    ).json();
    return reports.map((r: { id: number }) => r.id);
  }

  function makeIssue(
    id: number,
    title = "[変換] しゃおみ → Xiaomi",
    extra: Record<string, string> = {},
  ) {
    return headers(extra).then((h) =>
      call(`/api/dashboard/reports/${id}/issue`, {
        method: "POST",
        headers: { ...h, "content-type": "application/json" },
        body: JSON.stringify({ title }),
      }),
    );
  }

  it("旧辞書フォームからの新規報告は受け付けない", async () => {
    const response = await report({
      form: "dictionary",
      fields: {
        kind: "そのほか",
        words: "しゃおみ → Xiaomi",
      },
    });
    assert.equal(response.status, 400);
    assert.deepEqual(await box("inbox"), []);
  });

  it("実際の変換結果を省略した変換報告も Issue にできる", async () => {
    fakeGithubApp();
    const response = await report({
      fields: {
        typed: "しゃおみ",
        expected: "Xiaomi",
      },
    });
    assert.ok(response.ok);
    const { id } = await response.json();

    assert.equal((await makeIssue(id)).status, 201);
    assert.equal(created.length, 1);

    const issue = created[0] ?? assert.fail("Issue を作っていない");
    assert.deepEqual(issue.labels, ["誤判定"]);
    assert.match(issue.body, /### 入力した文字列\n\nしゃおみ/);
    assert.match(issue.body, /### 期待する変換結果\n\nXiaomi/);
    assert.ok(!issue.body.includes("### 実際の変換結果"));
  });

    it("保存済みの旧辞書報告も Issue にできる", async () => {
    fakeGithubApp();
    const response = await report();
    assert.ok(response.ok);
    const { id } = await response.json();

    await env.DB.prepare(
      "UPDATE reports SET form = ?, title = ?, fields = ? WHERE id = ?",
    )
      .bind(
        "dictionary",
        "[辞書] しゃおみ → Xiaomi",
        JSON.stringify({
          kind: "そのほか",
          words: "しゃおみ → Xiaomi",
          contact: "Discord: someone",
        }),
        id,
      )
      .run();

    assert.deepEqual(await box("inbox"), [id]);
    assert.equal(
      (await makeIssue(id, "[辞書] しゃおみ → Xiaomi")).status,
      201,
    );
    assert.equal(created.length, 1);

    const issue = created[0] ?? assert.fail("Issue を作っていない");
    assert.deepEqual(issue.labels, ["辞書"]);
    assert.match(issue.body, /### 種類\n\nそのほか/);
    assert.match(issue.body, /### 語\n\nしゃおみ → Xiaomi/);
    assert.ok(!issue.body.includes("Discord: someone"));
    assert.deepEqual(await box("inbox"), []);
    assert.deepEqual(await box("issue"), [id]);
  });

  it("アーカイブすると受信箱から外れ、戻すと受信箱に戻る", async () => {
    const { id } = await (await report()).json();
    assert.deepEqual(await box("inbox"), [id]);
    assert.equal(
      (
        await call(`/api/dashboard/reports/${id}/archive`, {
          method: "PUT",
          headers: await headers(),
        })
      ).status,
      200,
    );
    assert.deepEqual(await box("inbox"), []);
    assert.deepEqual(await box("archived"), [id]);
    const stats = await (
      await call("/api/dashboard/stats", { headers: await headers() })
    ).json();
    assert.equal(stats.inbox, 0);
    assert.equal(
      (
        await call(`/api/dashboard/reports/${id}/archive`, {
          method: "DELETE",
          headers: await headers(),
        })
      ).status,
      200,
    );
    assert.deepEqual(await box("inbox"), [id]);
    assert.equal(
      (
        await call("/api/dashboard/reports/999/archive", {
          method: "PUT",
          headers: await headers(),
        })
      ).status,
      404,
    );
  });

  it("書き込みは同じオリジンからだけ受け付ける", async () => {
    const { id } = await (await report()).json();
    for (const origin of ["https://evil.example", ""]) {
      assert.equal(
        (
          await call(`/api/dashboard/reports/${id}/archive`, {
            method: "PUT",
            headers: await headers({ origin }),
          })
        ).status,
        403,
        origin,
      );
    }
    fakeGithubApp();
    assert.equal(
      (await makeIssue(id, "t", { origin: "https://evil.example" })).status,
      403,
    );
    assert.deepEqual(created, []);
  });

  it("添付を送っている途中の報告は受信箱に出さない", async () => {
    const response = await report({
      form: "idea",
      fields: { problem: "p", idea: "i", version: "1.4.0" },
      files: [{ name: "a.png", size: PNG.length }],
    });
    assert.equal(response.status, 201);
    assert.deepEqual(await box("inbox"), []);
  });

  it("知らない箱は 400", async () => {
    assert.equal(
      (
        await call("/api/dashboard/reports?box=trash", {
          headers: await headers(),
        })
      ).status,
      400,
    );
  });

  it("meltype-helper で Issue を作り、Issue にした報告へ移す。連絡先は載せない", async () => {
    fakeGithubApp();
    const { id } = await (await report()).json();
    const response = await makeIssue(id, "  直したタイトル  ");
    assert.equal(response.status, 201);
    assert.deepEqual(await response.json(), {
      issue: 3001,
      issue_url: "https://github.com/meltype/Meltype/issues/3001",
    });
    assert.equal(created.length, 1);
    const issue = created[0] ?? assert.fail("Issue を作っていない");
    assert.equal(issue.title, "直したタイトル");
    assert.deepEqual(issue.labels, ["誤判定"]);
    assert.match(issue.body, /### 入力した文字列\n\nしゃおみ/);
    assert.match(issue.body, /### 期待する変換結果\n\nXiaomi/);
    assert.match(issue.body, /連絡先は公開しないため載せていません/);
    assert.ok(!issue.body.includes("Discord: someone"));
    assert.deepEqual(await box("inbox"), []);
    assert.deepEqual(await box("archived"), []);
    assert.deepEqual(await box("issue"), [id]);

    assert.equal((await makeIssue(id)).status, 409);
    assert.equal(created.length, 1);
    assert.equal(
      (
        await call(`/api/dashboard/reports/${id}/archive`, {
          method: "DELETE",
          headers: await headers(),
        })
      ).status,
      409,
    );
  });

  it("GitHub が失敗したら報告は受信箱に残す", async () => {
    fakeGithubApp({ fail: true });
    const { id } = await (await report()).json();
    assert.equal((await makeIssue(id)).status, 502);
    assert.deepEqual(await box("inbox"), [id]);
  });

  it("GitHub App の設定が無ければ 503 (GitHub には送らない)", async () => {
    fakeGithubApp();
    env.GITHUB_APP_PRIVATE_KEY = "";
    const { id } = await (await report()).json();
    assert.equal((await makeIssue(id)).status, 503);
    assert.deepEqual(created, []);
  });

  it("タイトルが空なら 422", async () => {
    fakeGithubApp();
    const { id } = await (await report()).json();
    assert.equal((await makeIssue(id, "   ")).status, 422);
    assert.deepEqual(created, []);
  });

  it("Issue のラベルは GitHub の Issue テンプレートのラベルと同じ", () => {
    for (const form of FORMS) {
      // 旧辞書報告の定義は後方互換性のために残している。
      if (form.id === "dictionary") continue;

      const template = readFileSync(
        new URL(
          `../../.github/ISSUE_TEMPLATE/${form.template}`,
          import.meta.url,
        ),
        "utf8",
      );
      assert.match(
        template,
        new RegExp(`^labels: \\["${form.githubLabel}"\\]$`, "m"),
        form.id,
      );
    }
  });
});

describe("GitHub の情報のキャッシュ (KV)", () => {
  it("KV に書けなくても取得できた GitHub の情報を返す", async () => {
    env.CACHE.put = async () => {
      throw new Error("KV write failed");
    };
    const response = await call("/api/github");
    assert.equal(response.status, 200);
    assert.equal((await response.json()).totalDownloads, 5);
  });

  it("KV に無ければ GitHub から読んで、expirationTtl つきで入れる", async () => {
    const response = await call("/api/github");
    assert.equal(response.status, 200);
    assert.equal(response.headers.get("x-meltype-cache"), "miss");
    assert.equal((await response.json()).stars, 100);
    assert.equal(env.CACHE.puts.length, 1);
    assert.equal(env.CACHE.puts[0]?.options.expirationTtl, 24 * 60 * 60);
    assert.equal(
      typeof env.CACHE.puts[0]?.options.metadata?.fetchedAt,
      "number",
    );
  });

  it("1 時間以内なら GitHub を読まずに KV の値を返す (JWT は要らない)", async () => {
    await call("/api/github");
    const calls = github.calls;
    const response = await call("/api/github");
    assert.equal(response.headers.get("x-meltype-cache"), "hit");
    assert.equal(github.calls, calls);
  });

  it("古くなったら古い値を返しつつ裏で取り直す", async () => {
    await call("/api/github");
    cachedGithub().metadata = {
      fetchedAt: Math.floor(Date.now() / 1000) - 2 * 60 * 60,
    };
    github.stars = 200;
    const response = await call("/api/github");
    assert.equal(response.headers.get("x-meltype-cache"), "stale");
    assert.equal((await response.json()).stars, 100);
    await Promise.all(pending);
    assert.equal(JSON.parse(cachedGithub().value).stars, 200);
  });

  it("取り直しは 1 分に 1 回まで", async () => {
    await call("/api/github");
    cachedGithub().metadata = { fetchedAt: 0 };
    github.down = true;
    const calls = github.calls;
    await call("/api/github");
    await call("/api/github");
    await Promise.all(pending);
    assert.equal(github.calls - calls, 3);
  });

  it("GitHub が落ちていても、KV に古い値があればそれを返す", async () => {
    await call("/api/github");
    cachedGithub().metadata = { fetchedAt: 0 };
    github.down = true;
    const response = await call("/api/github");
    assert.equal(response.status, 200);
    assert.equal(response.headers.get("x-meltype-cache"), "stale");
    assert.equal((await response.json()).stars, 100);
    await Promise.all(pending);
  });

  it("KV が空で GitHub も読めなければ 502", async () => {
    github.down = true;
    assert.equal((await call("/api/github")).status, 502);
  });
});

describe("pkg.meltype.moe から取られた回数", () => {
  // 2026-12-17 02:00 (UTC)。前日の 16 日は 0 時から 2 時間たっていて、集計できる
  const AT = Date.parse("2026-12-17T02:00:00Z") / 1000;

  it("新しい日から 7 日ずつ集計し、集計した日は読み直さない", async () => {
    assert.deepEqual(await collectPackageDownloads(env, AT), [
      "2026-12-16",
      "2026-12-15",
      "2026-12-14",
      "2026-12-13",
      "2026-12-12",
      "2026-12-11",
      "2026-12-10",
    ]);
    analytics.days = [];
    await collectPackageDownloads(env, AT);
    assert.equal(analytics.days[0], "2026-12-09");
    assert.equal(analytics.days.length, 7);
  });

  it("日が変わって 1 時間たつまでは、その前日を集計しない", async () => {
    await collectPackageDownloads(
      env,
      Date.parse("2026-12-17T00:30:00Z") / 1000,
    );
    assert.equal(analytics.days[0], "2026-12-15");
  });

  it("ダウンロード数に足し、fcitx5 のアドオンは数えない", async () => {
    analytics.rows["2026-12-16"] = {
      "/apt/pool/main/m/meltype/amd64/meltype_1.8.0_amd64.deb": 3,
      "/rpm/packages/meltype-1.8.0-1.x86_64.rpm": 2,
      "/rpm/packages/meltype-fcitx5-1.8.0-1.x86_64.rpm": 2,
    };
    analytics.rows["2026-12-15"] = {
      "/arch/x86_64/meltype-1.8.0-1-x86_64.pkg.tar.zst": 1,
    };
    await collectPackageDownloads(env, AT);
    const response = await call("/api/github");
    // GitHub のリリースの 5 回と、3 + 2 + 1 回
    assert.equal((await response.json()).totalDownloads, 11);
  });

  it("Analytics がエラーを返したら、その日を集計済みにしない", async () => {
    analytics.errors = [{ message: "authz" }];
    await assert.rejects(collectPackageDownloads(env, AT), /authz/);
    analytics.errors = null;
    analytics.days = [];
    await collectPackageDownloads(env, AT);
    assert.equal(analytics.days[0], "2026-12-16");
  });

  it("トークンが無ければ失敗する", async () => {
    delete env.CLOUDFLARE_ANALYTICS_TOKEN;
    await assert.rejects(
      collectPackageDownloads(env, AT),
      /CLOUDFLARE_ANALYTICS_TOKEN/,
    );
  });
});

describe("タイピング調査", async () => {
  const { SENTENCES } = await import("../public/assets/js/typing-sentences.js");
  const FIRST =
    SENTENCES.find(
      (sentence) => sentence.reading === "きょうはあさからあめがふっている。",
    ) ?? assert.fail("お手本に無い");
  // 打った文字から打鍵の並びを作る
  const CODES: Record<string, string> = {
    " ": "Space",
    ".": "Period",
    ",": "Comma",
    "-": "Minus",
  };
  const keysOf = (text: string) =>
    [...text].map((char, i) => [
      CODES[char] || `Key${char.toUpperCase()}`,
      char,
      i * 100,
      i * 100 + 50,
    ]);
  const KEYS = keysOf("kyo");

  async function start(
    extra: Record<string, unknown> = {},
    ip = "203.0.113.9",
  ) {
    turnstileAnswer = {
      success: true,
      action: "typing",
      hostname: "meltype.moe",
    };
    return call("/api/typing/sessions", {
      method: "POST",
      headers: { "content-type": "application/json", "cf-connecting-ip": ip },
      body: JSON.stringify({
        consent: true,
        turnstile: "token",
        profile: { touch: "yes", layout: "jis", os: "windows" },
        ...extra,
      }),
    });
  }

  const trialBody = (extra: Record<string, unknown> = {}) =>
    JSON.stringify({
      sentence: FIRST.id,
      keys: KEYS,
      duration: 400,
      version: 2,
      ...extra,
    });

  function trial(
    token: string,
    extra: Record<string, unknown> = {},
    init: RequestInit = {},
  ) {
    return call("/api/typing/trials", {
      method: "POST",
      headers: {
        "content-type": "application/json",
        authorization: `Bearer ${token}`,
      },
      body: trialBody(extra),
      ...init,
    });
  }

  const removeSession = (token: string) =>
    call("/api/typing/sessions", {
      method: "DELETE",
      headers: { authorization: `Bearer ${token}` },
    });
  const auth = async () => ({
    "cf-access-jwt-assertion": await jwt(goodClaims()),
  });

  it("同意が無い・報告用の Turnstile では始められない", async () => {
    assert.equal((await start({ consent: false })).status, 400);
    turnstileAnswer = {
      success: true,
      action: "report",
      hostname: "meltype.moe",
    };
    const response = await call("/api/typing/sessions", {
      method: "POST",
      headers: { "content-type": "application/json" },
      body: JSON.stringify({ consent: true, turnstile: "token" }),
    });
    assert.equal(response.status, 400);
  });

  it("打鍵を受け付け、ダッシュボードから書き出せる。IP と打った文字列は残らない", async () => {
    const { id, token } = await (await start()).json();
    assert.equal((await trial(token)).status, 201);
    assert.equal((await trial("wrong")).status, 401);

    assert.equal((await call("/api/dashboard/typing/trials")).status, 403);
    const exported = await (
      await call("/api/dashboard/typing/trials", { headers: await auth() })
    ).json();
    assert.equal(exported.trials.length, 1);
    const [row] = exported.trials;
    assert.equal(row.session, id);
    assert.equal(row.text, FIRST.text);
    assert.equal(row.reading, FIRST.reading);
    assert.deepEqual(row.keys, KEYS);
    assert.deepEqual(row.profile, {
      touch: "yes",
      layout: "jis",
      os: "windows",
    });
    assert.ok(!("typed" in row));
    assert.equal(row.version, 2);
    assert.ok(!JSON.stringify(row).includes("203.0.113.9"));
    // 打った文字・一致率・打鍵の数など、打鍵とお手本から計算できる値は保存しない
    const columns = (
      await typingDb
        .prepare("SELECT name FROM pragma_table_info('typing_trials')")
        .all()
    ).results.map((c) => c.name);
    assert.deepEqual(columns, [
      "id",
      "session_id",
      "sentence_id",
      "keys",
      "duration_ms",
      "created_at",
      "version",
    ]);
    const counts = await (
      await call("/api/dashboard/typing/sentences", { headers: await auth() })
    ).json();
    assert.equal(
      counts.sentences.find((s: { id: string }) => s.id === FIRST.id).count,
      1,
    );
    assert.equal(
      counts.sentences.filter((s: { count: number }) => s.count > 0).length,
      1,
    );
  });

  it("知らない文・おかしな打鍵は受け付けない", async () => {
    const { token } = await (await start()).json();
    assert.equal((await trial(token, { version: 1 })).status, 400);
    assert.equal((await trial(token, { sentence: "nope" })).status, 400);
    const retired =
      SENTENCES.find((sentence) => sentence.retired) ??
      assert.fail("出さないお手本が無い");
    assert.equal((await trial(token, { sentence: retired.id })).status, 400);
    assert.equal(
      (await trial(token, { keys: [["KeyK", "k", 100, 50]] })).status,
      400,
    );
    assert.equal(
      (
        await trial(token, {
          keys: [
            ["KeyK", "k", 100, null],
            ["KeyY", "y", 50, null],
          ],
        })
      ).status,
      400,
    );
    assert.equal((await trial(token, { keys: [] })).status, 400);
    assert.equal((await trial(token, { duration: 0 })).status, 400);
  });

  it("知らない答えは unknown にする", async () => {
    await start({ profile: { touch: "<script>", layout: 1 } });
    const row =
      (await typingDb
        .prepare("SELECT profile FROM typing_sessions")
        .first<{ profile: string }>()) ?? assert.fail("参加が無い");
    assert.deepEqual(JSON.parse(row.profile), {
      touch: "unknown",
      layout: "unknown",
      os: "other",
    });
  });

  it("回数制限は報告と別に数える", async () => {
    for (let i = 0; i < 3; i++) assert.equal((await report()).status, 201);
    assert.equal((await report()).status, 429);
    assert.equal((await start({}, "203.0.113.5")).status, 201);
    for (let i = 0; i < 2; i++)
      assert.equal((await start({}, "203.0.113.5")).status, 201);
    assert.equal((await start({}, "203.0.113.5")).status, 429);
  });

  it("お手本の長さに見合わない量の打鍵は受け付けない", async () => {
    const { token } = await (await start()).json();
    const many = Array.from({ length: 17 * 12 + 1 }, (_, i) => [
      "KeyA",
      "a",
      i,
      i,
    ]);
    assert.equal((await trial(token, { keys: many })).status, 400);
  });

  it("お手本と関係ない入力が続く文は受け付けない", async () => {
    const { token } = await (await start()).json();
    assert.equal(
      (
        await trial(token, {
          keys: keysOf("kyouhaasakaraamegafutteiru.yamadatarou"),
        })
      ).status,
      422,
    );
    assert.equal(
      (await trial(token, { keys: keysOf("kyouhaasakaramegafuteiru.") }))
        .status,
      201,
    );
  });

  it("お手本とかけ離れた送信をダッシュボードに出し、その文を消せる", async () => {
    const { token } = await (await start()).json();
    assert.equal(
      (await trial(token, { keys: keysOf("kyouhaasakaraamegafutteiru.") }))
        .status,
      201,
    );
    assert.equal((await trial(token, { keys: keysOf("kyouhaa") })).status, 201);
    const { sessions } = await (
      await call("/api/dashboard/typing/flagged", { headers: await auth() })
    ).json();
    assert.equal(sessions.length, 1);
    assert.equal(sessions[0].flagged, 1);
    assert.deepEqual(sessions[0].samples, ["kyouhaa"]);

    const remove = async (origin: string) =>
      call(`/api/dashboard/typing/sessions/${sessions[0].id}/flagged`, {
        method: "DELETE",
        headers: { ...(await auth()), origin },
      });
    assert.equal((await remove("https://evil.example")).status, 403);
    assert.deepEqual(await (await remove("https://meltype.moe")).json(), {
      deleted: 1,
    });
    const left = await typingDb.prepare("SELECT keys FROM typing_trials").all();
    assert.equal(left.results.length, 1);
  });

  it("参加者は自分のトークンで、送った記録を参加ごと消せる。同意文が変わる前の参加も消せる", async () => {
    const { id, token } = await (await start()).json();
    const other = await (await start()).json();
    // 削除方法の追加前に作った参加も、そのまま送れる
    await typingDb
      .prepare("UPDATE typing_sessions SET consent_version = 1 WHERE id = ?")
      .bind(id)
      .run();
    assert.equal((await trial(token)).status, 201);
    assert.equal((await trial(other.token)).status, 201);
    await typingDb
      .prepare("UPDATE typing_sessions SET consent_version = 0 WHERE id = ?")
      .bind(id)
      .run();
    assert.equal(
      (await call("/api/typing/sessions", { method: "DELETE" })).status,
      404,
    );
    assert.equal((await removeSession("wrong")).status, 404);
    assert.deepEqual(await (await removeSession(token)).json(), { deleted: 1 });
    assert.equal((await removeSession(token)).status, 404);
    assert.equal((await trial(token)).status, 401);
    const sessions = await typingDb
      .prepare("SELECT id FROM typing_sessions")
      .all();
    assert.deepEqual(
      sessions.results.map((session) => session.id),
      [other.id],
    );
    const exported = await (
      await call("/api/dashboard/typing/trials", { headers: await auth() })
    ).json();
    assert.deepEqual(
      exported.trials.map((entry: { session: string }) => entry.session),
      [other.id],
    );
  });

  it("送信中に参加が消されたら、その打鍵は受け付けない", {
    timeout: 3000,
  }, async () => {
    const { token } = await (await start()).json();
    const readingBody =
      Promise.withResolvers<ReadableStreamDefaultController<Uint8Array>>();
    // Worker がトークンを確認してから本文を読み始めるまで待つ
    const body = new ReadableStream(
      { pull: readingBody.resolve },
      { highWaterMark: 0 },
    );
    const sending = trial(token, {}, { body, ...HALF_DUPLEX });
    const controller = await readingBody.promise;
    try {
      assert.equal((await removeSession(token)).status, 200);
    } finally {
      controller.enqueue(new TextEncoder().encode(trialBody()));
      controller.close();
    }
    assert.equal((await sending).status, 401);
    assert.equal(
      (
        await typingDb
          .prepare("SELECT COUNT(*) AS n FROM typing_trials")
          .first<{ n: number }>()
      )?.n,
      0,
    );
  });

  it("英語が混ざった文も、お手本どおりならかけ離れた送信に出ない", async () => {
    const mixed =
      SENTENCES.find(
        (sentence) => sentence.reading === "きょうはgoogleでしらべた。",
      ) ?? assert.fail("お手本に無い");
    const { token } = await (await start()).json();
    assert.equal(
      (
        await trial(token, {
          sentence: mixed.id,
          keys: keysOf("kyouhagoogledeshirabeta."),
        })
      ).status,
      201,
    );
    const { sessions } = await (
      await call("/api/dashboard/typing/flagged", { headers: await auth() })
    ).json();
    assert.equal(sessions.length, 0);
  });

  it("タイピングのデータベースが無いときは受け付けない", async () => {
    delete env.TYPING_DB;
    assert.equal((await start()).status, 503);
  });

  it("参加に期限は無く、1 日に送れる数だけ決まっている。同意文が変わったら受け付けない", async () => {
    const { token } = await (await start()).json();
    await typingDb
      .prepare(
        "UPDATE typing_sessions SET created_at = created_at - 30 * 86400",
      )
      .run();
    assert.equal((await trial(token)).status, 201);
    const { id } =
      (await typingDb
        .prepare("SELECT id FROM typing_sessions")
        .first<{ id: string }>()) ?? assert.fail("参加が無い");
    const yesterday = Math.floor(Date.now() / 1000) - 2 * 86400;
    await typingDb.batch(
      Array.from({ length: 999 }, () =>
        typingDb
          .prepare(
            "INSERT INTO typing_trials (session_id, sentence_id, keys, duration_ms, created_at) VALUES (?, ?, '[]', 1, unixepoch())",
          )
          .bind(id, FIRST.id),
      ),
    );
    assert.equal((await trial(token)).status, 429);
    await typingDb
      .prepare("UPDATE typing_trials SET created_at = ?")
      .bind(yesterday)
      .run();
    assert.equal((await trial(token)).status, 201);
    await typingDb
      .prepare("UPDATE typing_sessions SET consent_version = 0")
      .run();
    assert.equal((await trial(token)).status, 410);
  });
});
