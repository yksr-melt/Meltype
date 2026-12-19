/* SPDX-License-Identifier: GPL-3.0-or-later */
/* Copyright (C) 2026 Meltype Contributors */

import {
  LIMITS,
  formById,
  titleFor,
  validateFields,
  validateFiles,
} from "../public/assets/js/report-schema.js";
import type { D1Result } from "@cloudflare/workers-types/index.ts";
import type { Env } from "./env.ts";
import {
  error,
  isObject,
  json,
  now,
  randomToken,
  readJson,
  sha256Hex,
} from "./http.ts";
import { issueUrl } from "./triage.ts";

const DAY = 24 * 60 * 60;
// 回数制限は種類 (rate_events.kind) ごとに数える
export type RateRule = {
  kind: string;
  window: number;
  windowLimit: number;
  dayLimit: number;
  unit: string;
  verb: string;
};
export const REPORT_RATE: RateRule = {
  kind: "report",
  window: 10 * 60,
  windowLimit: 3,
  dayLimit: 10,
  unit: "件",
  verb: "送れる",
};
const UPLOAD_WINDOW = 60 * 60;
const MIN_FILL_MS = 3000;
const MAX_BODY = 200 * 1024;
const JST = 9 * 60 * 60;

function expandIpv6(ip: string): string[] {
  const [head, tail] = ip.split("::");
  const left = head ? head.split(":") : [];
  const right = tail !== undefined && tail ? tail.split(":") : [];
  const fill =
    tail === undefined
      ? []
      : Array(Math.max(0, 8 - left.length - right.length)).fill("0");
  return [...left, ...fill, ...right].map((part) =>
    part.padStart(4, "0").toLowerCase(),
  );
}

function rateKey(ip: string): string {
  if (!ip.includes(":")) return ip;
  return expandIpv6(ip.replace(/%.*/s, "")).slice(0, 4).join(":") + "::/64";
}

export async function hashIp(request: Request, env: Env): Promise<string> {
  const ip = request.headers.get("cf-connecting-ip") || "unknown";
  return sha256Hex(`${env.IP_HASH_SALT}\n${rateKey(ip)}`);
}

const TURNSTILE_VERIFY =
  "https://challenges.cloudflare.com/turnstile/v0/siteverify";

// siteverify の応答のうち、読むものだけ
type TurnstileResult = {
  success?: boolean;
  action?: string;
  hostname?: string;
};

export async function verifyTurnstile(
  request: Request,
  env: Env,
  token: unknown,
  action = "report",
): Promise<{ status: number; message: string } | null> {
  if (!env.TURNSTILE_SECRET) {
    console.error(
      "TURNSTILE_SECRET が設定されていないため、報告を受け付けていません",
    );
    return {
      status: 503,
      message:
        "いまは報告を受け付けられません。時間をおいてもう一度試してください",
    };
  }
  if (typeof token !== "string" || !token || token.length > 2048) {
    return {
      status: 400,
      message:
        "ロボットでないことの確認が済んでいません。チェックが終わってから送ってください",
    };
  }
  const payload: { secret: string; response: string; remoteip?: string } = {
    secret: env.TURNSTILE_SECRET,
    response: token,
  };
  const ip = request.headers.get("cf-connecting-ip");
  if (ip) payload.remoteip = ip;
  let result: TurnstileResult;
  try {
    const response = await fetch(TURNSTILE_VERIFY, {
      method: "POST",
      headers: { "content-type": "application/json" },
      body: JSON.stringify(payload),
    });
    result = await response.json();
  } catch (e) {
    console.error("Turnstile の確認に失敗しました", e);
    return {
      status: 503,
      message:
        "ロボットでないことの確認ができませんでした。時間をおいてもう一度試してください",
    };
  }
  if (!result.success)
    return {
      status: 400,
      message:
        "ロボットでないことの確認ができませんでした。ページを読み込み直してください",
    };
  if (result.action && result.action !== action)
    return {
      status: 400,
      message: "ロボットでないことの確認ができませんでした",
    };
  const hosts = String(env.TURNSTILE_HOSTNAMES || "")
    .split(",")
    .map((h) => h.trim())
    .filter(Boolean);
  if (
    hosts.length &&
    (result.hostname === undefined || !hosts.includes(result.hostname))
  )
    return {
      status: 400,
      message: "ロボットでないことの確認ができませんでした",
    };
  return null;
}

function limitMessage(
  rule: RateRule,
  times: number[],
  at: number,
): { retryAfter: number; message: string } {
  const recent = times.filter((time) => time > at - rule.window);
  // windowLimit 件以上あるときだけ値がある
  const windowOldest = recent[recent.length - rule.windowLimit];
  if (windowOldest !== undefined) {
    return {
      retryAfter: Math.max(1, windowOldest + rule.window - at),
      message: `同じ場所から${rule.verb}のは ${rule.window / 60} 分に ${rule.windowLimit} ${rule.unit}までです。少し待ってからもう一度試してください`,
    };
  }
  const dayOldest = times[times.length - rule.dayLimit];
  return {
    retryAfter: Math.max(
      1,
      (dayOldest !== undefined ? dayOldest + DAY : at + rule.window) - at,
    ),
    message: `同じ場所から${rule.verb}のは 1 日に ${rule.dayLimit} ${rule.unit}までです。時間をおいてからもう一度試してください`,
  };
}

export async function claimRate(
  env: Env,
  ipHash: string,
  at: number,
  rule = REPORT_RATE,
): Promise<{ retryAfter: number; message: string } | null> {
  const claimed = await env.DB.prepare(
    "INSERT INTO rate_events (kind, ip_hash, created_at) SELECT ?7, ?1, ?2 " +
      "WHERE (SELECT COUNT(*) FROM rate_events WHERE kind = ?7 AND ip_hash = ?1 AND created_at > ?2 - ?3) < ?4 " +
      "AND (SELECT COUNT(*) FROM rate_events WHERE kind = ?7 AND ip_hash = ?1 AND created_at > ?2 - ?5) < ?6 RETURNING rowid",
  )
    .bind(
      ipHash,
      at,
      rule.window,
      rule.windowLimit,
      DAY,
      rule.dayLimit,
      rule.kind,
    )
    .first();
  if (claimed) return null;
  const { results } = await env.DB.prepare(
    "SELECT created_at FROM rate_events WHERE kind = ? AND ip_hash = ? AND created_at > ? ORDER BY created_at",
  )
    .bind(rule.kind, ipHash, at - DAY)
    .all<{ created_at: number }>();
  return limitMessage(
    rule,
    results.map((row) => row.created_at),
    at,
  );
}

export async function createReport(
  request: Request,
  env: Env,
): Promise<Response> {
  const { body, error: invalid } = await readJson(request, MAX_BODY);
  if (invalid) return invalid;
  const form = isObject(body) ? formById(body.form) : null;
  if (!isObject(body) || !form) return error(400, "報告の種類を選んでください");
  if (form.id === "dictionary")
    return error(
      400,
      "辞書への追加要望は「変換・判定に関する報告」から送信してください",
    );
  if (body.website) return error(400, "送信できませんでした");
  if (!(Number(body.elapsed) >= MIN_FILL_MS))
    return error(
      400,
      "送信が速すぎます。内容を確かめてから、もう一度送ってください",
    );

  const { errors, fields } = validateFields(form, body.fields);
  if (Object.keys(errors).length)
    return error(422, "書いていない所か、直してほしい所があります", {
      fields: errors,
    });
  const checked = validateFiles(body.files);
  if (!checked.files)
    return error(422, checked.error, { files: checked.error });
  if (checked.files.length && !env.FILES)
    return error(
      422,
      "いまは添付を受け付けていません。文章だけで送ってください",
      { files: "いまは添付を受け付けていません" },
    );
  if (!env.IP_HASH_SALT) {
    console.error(
      "IP_HASH_SALT が設定されていないため、報告を受け付けていません",
    );
    return error(
      503,
      "いまは報告を受け付けられません。時間をおいてもう一度試してください",
    );
  }
  const human = await verifyTurnstile(request, env, body.turnstile);
  if (human) return error(human.status, human.message);

  const at = now();
  const ipHash = await hashIp(request, env);
  const limited = await claimRate(env, ipHash, at);
  if (limited)
    return error(429, limited.message, { retryAfter: limited.retryAfter });

  const files = checked.files;
  const token = files.length ? randomToken() : null;
  const title = titleFor(form, fields);
  const inserted = await env.DB.prepare(
    "INSERT INTO reports (form, title, fields, status, created_at, upload_token_hash, upload_expires_at) VALUES (?, ?, ?, ?, ?, ?, ?) RETURNING id",
  )
    .bind(
      form.id,
      title,
      JSON.stringify(fields),
      files.length ? "uploading" : "new",
      at,
      token ? await sha256Hex(token) : null,
      token ? at + UPLOAD_WINDOW : null,
    )
    .first<{ id: number }>();
  if (!inserted) throw new Error("報告の INSERT が行を返しませんでした");
  const id = inserted.id;

  const statements = files.map((file, index) =>
    env.DB.prepare(
      "INSERT INTO attachments (report_id, idx, name, mime, grp, size) VALUES (?, ?, ?, ?, ?, ?)",
    ).bind(id, index, file.name, file.mime, file.group, file.size),
  );
  if (statements.length) await env.DB.batch(statements);

  return json(
    {
      id,
      title,
      uploadToken: token,
      files: files.map((file, index) => ({
        index,
        name: file.name,
        size: file.size,
      })),
    },
    { status: 201 },
  );
}

type Attachment = {
  name: string;
  mime: string;
  size: number;
  uploaded_at: number | null;
};

function startsWith(
  bytes: Uint8Array,
  signature: number[],
  offset = 0,
): boolean {
  return signature.every((byte, i) => bytes[offset + i] === byte);
}

const ascii = (text: string) => [...text].map((c) => c.charCodeAt(0));

export function looksLike(mime: string, bytes: Uint8Array): boolean {
  switch (mime.split(";")[0]) {
    case "image/png":
      return startsWith(
        bytes,
        [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a],
      );
    case "image/jpeg":
      return startsWith(bytes, [0xff, 0xd8, 0xff]);
    case "image/gif":
      return (
        startsWith(bytes, ascii("GIF87a")) || startsWith(bytes, ascii("GIF89a"))
      );
    case "image/webp":
      return (
        startsWith(bytes, ascii("RIFF")) && startsWith(bytes, ascii("WEBP"), 8)
      );
    case "video/mp4":
      return startsWith(bytes, ascii("ftyp"), 4);
    case "video/webm":
      return startsWith(bytes, [0x1a, 0x45, 0xdf, 0xa3]);
    case "text/plain":
    case "application/json":
      if (bytes.includes(0)) return false;
      try {
        new TextDecoder("utf-8", { fatal: true }).decode(bytes);
        return true;
      } catch {
        return false;
      }
    default:
      return false;
  }
}

export async function uploadFile(
  request: Request,
  env: Env,
  id: number,
  index: number,
): Promise<Response> {
  const auth = request.headers.get("authorization") || "";
  const token = auth.startsWith("Bearer ") ? auth.slice(7).trim() : "";
  if (!token) return error(401, "添付の受付番号がありません");

  const report = await env.DB.prepare(
    "SELECT upload_token_hash, upload_expires_at FROM reports WHERE id = ?",
  )
    .bind(id)
    .first<{
      upload_token_hash: string | null;
      upload_expires_at: number | null;
    }>();
  if (
    !report ||
    !report.upload_token_hash ||
    report.upload_token_hash !== (await sha256Hex(token))
  ) {
    return error(403, "この報告には添付できません");
  }
  const at = now();
  // upload_token_hash と同時に書くので、ここでは null にならない
  if (report.upload_expires_at === null || report.upload_expires_at < at)
    return error(410, "添付の受付時間 (1 時間) が過ぎました");

  if (!env.FILES) return error(503, "いまは添付を受け付けていません");
  const file = await env.DB.prepare(
    "SELECT name, mime, size, uploaded_at FROM attachments WHERE report_id = ? AND idx = ?",
  )
    .bind(id, index)
    .first<Attachment>();
  if (!file) return error(404, "そのファイルは報告に含まれていません");
  if (file.uploaded_at) return error(409, "このファイルはもう届いています");
  if (
    Number(request.headers.get("content-length")) !== file.size ||
    !request.body ||
    file.size > LIMITS.maxFileBytes
  ) {
    return error(400, "ファイルの大きさが送信前と違います");
  }
  const bytes = new Uint8Array(await request.arrayBuffer());
  if (bytes.length !== file.size)
    return error(400, "ファイルの大きさが送信前と違います");
  if (!looksLike(file.mime, bytes))
    return error(415, "ファイルの中身が拡張子と合いません");

  await env.FILES.put(`reports/${id}/${index}`, bytes, {
    httpMetadata: { contentType: file.mime },
    customMetadata: { name: encodeURIComponent(file.name) },
  });
  await env.DB.batch([
    env.DB.prepare(
      "UPDATE attachments SET uploaded_at = ? WHERE report_id = ? AND idx = ?",
    ).bind(at, id, index),
    env.DB.prepare(
      "UPDATE reports SET status = 'new', upload_token_hash = NULL, upload_expires_at = NULL WHERE id = ? AND NOT EXISTS (SELECT 1 FROM attachments WHERE report_id = ? AND uploaded_at IS NULL)",
    ).bind(id, id),
  ]);
  return json({ ok: true });
}

// 添付を送っている途中の報告は、全部届くか受付時間が過ぎる (cleanup.ts) まで受信箱に出さない
const INBOX = "r.archived_at IS NULL AND r.status = 'new'";
const BOXES: Record<string, string> = {
  inbox: INBOX,
  issue: "r.issue IS NOT NULL",
  archived: "r.archived_at IS NOT NULL AND r.issue IS NULL",
};

function likePattern(text: string): string {
  return "%" + text.replace(/[\\%_]/g, (c) => "\\" + c) + "%";
}

export async function listReports(env: Env, url: URL): Promise<Response> {
  const where: string[] = [];
  const binds: (string | number)[] = [];
  const form = url.searchParams.get("form");
  if (form && formById(form)) {
    where.push("r.form = ?");
    binds.push(form);
  }
  const box = BOXES[url.searchParams.get("box") || "inbox"];
  if (!box) return error(400, "box は inbox・issue・archived のどれかです");
  where.push(box);
  const q = (url.searchParams.get("q") || "").trim().slice(0, 100);
  if (q) {
    where.push("(r.title LIKE ? ESCAPE '\\' OR r.fields LIKE ? ESCAPE '\\')");
    binds.push(likePattern(q), likePattern(JSON.stringify(q).slice(1, -1)));
  }
  const before = Number(url.searchParams.get("before"));
  if (Number.isSafeInteger(before) && before > 0) {
    where.push("r.id < ?");
    binds.push(before);
  }
  const limit = Math.min(
    50,
    Math.max(1, Number(url.searchParams.get("limit")) || 30),
  );
  const sql =
    "SELECT r.id, r.form, r.title, r.created_at, r.issue, r.archived_at, COUNT(a.idx) AS files, COALESCE(SUM(a.uploaded_at IS NOT NULL), 0) AS uploaded, " +
    "COALESCE(GROUP_CONCAT(DISTINCT a.grp), '') AS groups FROM reports r LEFT JOIN attachments a ON a.report_id = r.id" +
    (where.length ? " WHERE " + where.join(" AND ") : "") +
    " GROUP BY r.id ORDER BY r.id DESC LIMIT ?";
  const { results } = await env.DB.prepare(sql)
    .bind(...binds, limit + 1)
    .all<{
      id: number;
      form: string;
      title: string;
      created_at: number;
      issue: number | null;
      archived_at: number | null;
      files: number;
      uploaded: number;
      groups: string;
    }>();
  const more = results.length > limit;
  const reports = results.slice(0, limit).map((row) => ({
    ...row,
    issue_url: issueUrl(env, row.issue),
    groups: row.groups ? row.groups.split(",") : [],
  }));
  const last = reports[reports.length - 1];
  return json({ reports, next: more && last ? last.id : null });
}

export async function getReport(env: Env, id: number): Promise<Response> {
  const report = await env.DB.prepare(
    "SELECT id, form, title, fields, status, created_at, issue, archived_at FROM reports WHERE id = ?",
  )
    .bind(id)
    .first<{ fields: string; issue: number | null }>();
  if (!report) return error(404, "その報告は見つかりません");
  const { results } = await env.DB.prepare(
    "SELECT idx, name, mime, grp, size, uploaded_at FROM attachments WHERE report_id = ? ORDER BY idx",
  )
    .bind(id)
    .all();
  return json({
    ...report,
    issue_url: issueUrl(env, report.issue),
    fields: JSON.parse(report.fields),
    attachments: results,
  });
}

function parseRange(
  header: string | null,
  size: number,
):
  | { invalid: true; start?: never; end?: never }
  | { start: number; end: number; invalid?: never }
  | null {
  const match = /^bytes=(\d*)-(\d*)$/.exec(header || "");
  if (!match || (match[1] === "" && match[2] === "")) return null;
  let start;
  let end;
  if (match[1] === "") {
    const suffix = Number(match[2]);
    start = Math.max(0, size - suffix);
    end = size - 1;
  } else {
    start = Number(match[1]);
    end = match[2] === "" ? size - 1 : Math.min(Number(match[2]), size - 1);
  }
  if (start > end || start >= size) return { invalid: true };
  return { start, end };
}

export async function getFile(
  env: Env,
  request: Request,
  id: number,
  index: number,
  url: URL,
): Promise<Response> {
  if (!env.FILES) return error(404, "そのファイルは見つかりません");
  const file = await env.DB.prepare(
    "SELECT name, mime, size, uploaded_at FROM attachments WHERE report_id = ? AND idx = ?",
  )
    .bind(id, index)
    .first<Attachment>();
  if (!file || !file.uploaded_at)
    return error(404, "そのファイルは見つかりません");
  const range = parseRange(request.headers.get("range"), file.size);
  if (range && range.invalid) {
    return new Response(null, {
      status: 416,
      headers: { "content-range": `bytes */${file.size}` },
    });
  }
  const object = await env.FILES.get(
    `reports/${id}/${index}`,
    range
      ? { range: { offset: range.start, length: range.end - range.start + 1 } }
      : undefined,
  );
  if (!object) return error(404, "そのファイルは見つかりません");
  // ワークアラウンド: workers-types の ReadableStream は DOM の型と read() の戻り値の型が違う (実体は同じ ReadableStream)
  const body = object.body as unknown as ReadableStream<Uint8Array>;
  const inline =
    url.searchParams.get("inline") === "1" &&
    (file.mime.startsWith("image/") || file.mime.startsWith("video/"));
  const disposition = inline ? "inline" : "attachment";
  const headers = new Headers({
    "content-type": file.mime,
    "content-disposition": `${disposition}; filename*=UTF-8''${encodeURIComponent(file.name)}`,
    "x-content-type-options": "nosniff",
    "content-security-policy":
      "default-src 'none'; img-src 'self'; media-src 'self'; style-src 'unsafe-inline'; sandbox",
    "cross-origin-resource-policy": "same-origin",
    "cache-control": "private, no-store",
    "accept-ranges": "bytes",
  });
  if (range) {
    headers.set(
      "content-range",
      `bytes ${range.start}-${range.end}/${file.size}`,
    );
    headers.set("content-length", String(range.end - range.start + 1));
    return new Response(body, { status: 206, headers });
  }
  headers.set("content-length", String(file.size));
  return new Response(body, { headers });
}

function dayLabel(day: number): string {
  return new Date(day * DAY * 1000).toISOString().slice(0, 10);
}

export async function stats(env: Env): Promise<Response> {
  const at = now();
  const today = Math.floor((at + JST) / DAY);
  // D1 の batch は文ごとの行の型を持てない
  const [byForm, daily, inbox] = (await env.DB.batch([
    env.DB.prepare("SELECT form, COUNT(*) AS count FROM reports GROUP BY form"),
    env.DB.prepare(
      "SELECT CAST((created_at + ?) / ? AS INTEGER) AS day, COUNT(*) AS count FROM reports WHERE created_at >= ? GROUP BY day",
    ).bind(JST, DAY, (today - 29) * DAY - JST),
    env.DB.prepare(`SELECT COUNT(*) AS count FROM reports r WHERE ${INBOX}`),
  ])) as [
    D1Result<{ form: string; count: number }>,
    D1Result<{ day: number; count: number }>,
    D1Result<{ count: number }>,
  ];
  const [inboxRow] = inbox.results;
  if (!inboxRow) throw new Error("COUNT(*) が行を返しませんでした");
  const counts = new Map(daily.results.map((row) => [row.day, row.count]));
  const days: { day: string; count: number }[] = [];
  for (let day = today - 29; day <= today; day++)
    days.push({ day: dayLabel(day), count: counts.get(day) || 0 });
  return json({
    inbox: inboxRow.count,
    byForm: Object.fromEntries(
      byForm.results.map((row) => [row.form, row.count]),
    ),
    days,
  });
}
