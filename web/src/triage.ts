/* SPDX-License-Identifier: GPL-3.0-or-later */
/* Copyright (C) 2026 Meltype Contributors */

// 報告の振り分け (Issue にする・アーカイブ・受信箱に戻す)。Issue は bot の GitHub App (meltype-helper) で作る
import { formById, issueBody } from "../public/assets/js/report-schema.js";
import type { Env } from "./env.ts";
import { error, isObject, json, now, readJson } from "./http.ts";

const TITLE_MAX = 256;
const GITHUB_API = "https://api.github.com";

function base64Url(bytes: Uint8Array): string {
  return btoa(String.fromCharCode(...bytes))
    .replace(/\+/g, "-")
    .replace(/\//g, "_")
    .replace(/=+$/, "");
}

// WebCrypto は PKCS#8 しか読めない。GitHub が配る鍵 (BEGIN RSA PRIVATE KEY、PKCS#1) は README の手順で PKCS#8 に変換して入れる
async function appJwt(env: Env): Promise<string> {
  const pem = String(env.GITHUB_APP_PRIVATE_KEY);
  if (!pem.includes("BEGIN PRIVATE KEY"))
    throw new Error(
      "GITHUB_APP_PRIVATE_KEY が PKCS#8 (BEGIN PRIVATE KEY) ではありません",
    );
  const der = Uint8Array.from(
    atob(pem.replace(/-----[^-]+-----|\s/g, "")),
    (c) => c.charCodeAt(0),
  );
  const key = await crypto.subtle.importKey(
    "pkcs8",
    der,
    { name: "RSASSA-PKCS1-v1_5", hash: "SHA-256" },
    false,
    ["sign"],
  );
  const at = now();
  const encode = (value: unknown) =>
    base64Url(new TextEncoder().encode(JSON.stringify(value)));
  // iat を 60 秒戻すのは、GitHub との時計のずれで「未来の JWT」として断られないため (GitHub の推奨)
  const unsigned = `${encode({ alg: "RS256", typ: "JWT" })}.${encode({ iat: at - 60, exp: at + 540, iss: String(env.GITHUB_APP_ID) })}`;
  const signature = await crypto.subtle.sign(
    "RSASSA-PKCS1-v1_5",
    key,
    new TextEncoder().encode(unsigned),
  );
  return `${unsigned}.${base64Url(new Uint8Array(signature))}`;
}

async function github<T>(
  method: "GET" | "POST",
  path: string,
  token: string,
  body?: unknown,
): Promise<T> {
  const response = await fetch(`${GITHUB_API}${path}`, {
    method,
    headers: {
      "user-agent": "meltype-web",
      accept: "application/vnd.github+json",
      "x-github-api-version": "2022-11-28",
      authorization: `Bearer ${token}`,
      ...(body ? { "content-type": "application/json" } : {}),
    },
    body: body ? JSON.stringify(body) : undefined,
  });
  if (!response.ok)
    throw new Error(
      `GitHub ${method} ${path}: ${response.status} ${await response.text()}`,
    );
  return response.json();
}

async function installationToken(env: Env, repo: string): Promise<string> {
  const jwt = await appJwt(env);
  const installation = await github<{ id: number }>(
    "GET",
    `/repos/${repo}/installation`,
    jwt,
  );
  const { token } = await github<{ token: string }>(
    "POST",
    `/app/installations/${installation.id}/access_tokens`,
    jwt,
    {
      repositories: [repo.split("/")[1]],
      permissions: { issues: "write" },
    },
  );
  return token;
}

export function issueUrl(env: Env, issue: number | null): string | null {
  return issue ? `https://github.com/${env.GITHUB_REPO}/issues/${issue}` : null;
}

export async function createIssue(
  request: Request,
  env: Env,
  id: number,
): Promise<Response> {
  const { body, error: invalid } = await readJson(request, 4096);
  if (invalid) return invalid;
  const title =
    isObject(body) && typeof body.title === "string" ? body.title.trim() : "";
  if (!title || title.length > TITLE_MAX)
    return error(422, `タイトルは 1〜${TITLE_MAX} 字で書いてください`);
  if (!env.GITHUB_REPO || !env.GITHUB_APP_ID || !env.GITHUB_APP_PRIVATE_KEY) {
    console.error(
      "GITHUB_REPO・GITHUB_APP_ID・GITHUB_APP_PRIVATE_KEY が設定されていないため、Issue を作れません",
    );
    return error(
      503,
      "Issue を作る準備ができていません (GitHub App の設定がありません)",
    );
  }
  const report = await env.DB.prepare(
    "SELECT id, form, fields, created_at, issue FROM reports WHERE id = ?",
  )
    .bind(id)
    .first<{
      id: number;
      form: string;
      fields: string;
      created_at: number;
      issue: number | null;
    }>();
  if (!report) return error(404, "その報告は見つかりません");
  if (report.issue)
    return error(409, `この報告はもう #${report.issue} にしてあります`);
  const { results: attachments } = await env.DB.prepare(
    "SELECT name, size, uploaded_at FROM attachments WHERE report_id = ? ORDER BY idx",
  )
    .bind(id)
    .all<{ name: string; size: number; uploaded_at: number | null }>();
  const form = formById(report.form);

  let created: { number: number };
  try {
    if (!form) throw new Error(`報告の種類 ${report.form} がありません`);
    const token = await installationToken(env, env.GITHUB_REPO);
    created = await github<{ number: number }>(
      "POST",
      `/repos/${env.GITHUB_REPO}/issues`,
      token,
      {
        title,
        body: issueBody(
          form,
          { ...report, fields: JSON.parse(report.fields), attachments },
          env.SITE_ORIGIN || new URL(request.url).origin,
        ),
        labels: [form.githubLabel],
      },
    );
  } catch (e) {
    console.error("Issue を作れませんでした", e);
    return error(
      502,
      "GitHub で Issue を作れませんでした。時間をおいてもう一度試してください",
    );
  }
  await env.DB.prepare(
    "UPDATE reports SET issue = ?, archived_at = COALESCE(archived_at, ?) WHERE id = ?",
  )
    .bind(created.number, now(), id)
    .run();
  return json(
    { issue: created.number, issue_url: issueUrl(env, created.number) },
    { status: 201 },
  );
}

export async function archive(env: Env, id: number): Promise<Response> {
  const updated = await env.DB.prepare(
    "UPDATE reports SET archived_at = COALESCE(archived_at, ?) WHERE id = ? RETURNING archived_at",
  )
    .bind(now(), id)
    .first<{ archived_at: number }>();
  if (!updated) return error(404, "その報告は見つかりません");
  return json({ archived_at: updated.archived_at });
}

export async function unarchive(env: Env, id: number): Promise<Response> {
  const report = await env.DB.prepare("SELECT issue FROM reports WHERE id = ?")
    .bind(id)
    .first<{ issue: number | null }>();
  if (!report) return error(404, "その報告は見つかりません");
  if (report.issue)
    return error(
      409,
      `この報告は #${report.issue} にしたので、受信箱に戻せません`,
    );
  await env.DB.prepare("UPDATE reports SET archived_at = NULL WHERE id = ?")
    .bind(id)
    .run();
  return json({ archived_at: null });
}
