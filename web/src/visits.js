/* SPDX-License-Identifier: GPL-3.0-or-later */
/* Copyright (C) 2026 Meltype Contributors */

import { error, json, now } from "./http.js";
import { claimRate, hashIp } from "./reports.js";

const DAY = 24 * 60 * 60;
// 同じ IP (IPv6 は /64) は 1 日に 1 回だけ数える。読み込み直しで増えないように、また連打で D1 の書き込みを使い切られて報告を受け付けられなくならないように
const VISIT_RATE = { kind: "visit", window: DAY, windowLimit: 1, dayLimit: 1 };

// トップページを開くたびに呼ぶ。数えたかどうかによらず、今の訪問者数を返す (読み込み直しでも数字を出せるように)
export async function countVisit(request, env) {
  if (!env.IP_HASH_SALT) {
    console.error("IP_HASH_SALT が設定されていないため、訪問者を数えていません");
    return error(503, "いまは訪問者を数えられません");
  }
  const limited = await claimRate(env, await hashIp(request, env), now(), VISIT_RATE);
  const row = limited
    ? await env.DB.prepare("SELECT count FROM visits").first()
    : await env.DB.prepare("UPDATE visits SET count = count + 1 RETURNING count").first();
  return json({ count: row.count });
}
