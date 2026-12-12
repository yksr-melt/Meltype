/* SPDX-License-Identifier: GPL-3.0-or-later */
/* Copyright (C) 2026 Meltype Contributors */

import {
  errorMessage,
  escapeHtml,
  formatDate,
  formatNumber,
  getJson,
  initHeader,
  requireElement,
  toast,
} from "./common.js";

// 応答の形は web/src/typing.ts。時刻は UNIX 秒
/** @typedef {{ kind: string, id: string, text: string, reading: string, retired?: boolean, count: number }} SentenceCount */
/** @typedef {{ id: string, flagged: number, samples: string[], last: number }} FlaggedSession */

// タイピング調査のデータは、1 行に 1 文の JSON Lines で書き出す (src/typing.ts の exportTrials を next が null になるまで読む)
// どれだけ集まったかを、お手本の種類ごとの合計と、文ごとに打たれた数で見る
async function loadTypingCounts() {
  const box = requireElement("[data-typing-counts]", HTMLElement);
  try {
    /** @type {{ kinds: { id: string, label: string }[], sentences: SentenceCount[] }} */
    const { kinds: labels, sentences } = await getJson(
      "/api/dashboard/typing/sentences",
    );
    /** @param {string} id */
    const label = (id) =>
      (labels.find((kind) => kind.id === id) || { label: id }).label;
    /** @type {Map<string, SentenceCount[]>} */
    const kinds = new Map();
    for (const sentence of sentences) {
      const kind = kinds.get(sentence.kind) || [];
      kind.push(sentence);
      kinds.set(sentence.kind, kind);
    }
    box.innerHTML = [...kinds]
      .map(([kind, list]) => {
        const total = list.reduce((sum, s) => sum + s.count, 0);
        const rows = [...list]
          .sort((a, b) => a.count - b.count)
          .map(
            (s) =>
              `<tr${s.retired ? ' class="is-retired"' : ""}><td>${formatNumber(s.count)}</td><td>${escapeHtml(s.text)}${s.retired ? " (出さない)" : ""}</td></tr>`,
          )
          .join("");
        return `<details><summary>${escapeHtml(label(kind))}: ${formatNumber(list.length)} 文・${formatNumber(total)} 回</summary><table><tbody>${rows}</tbody></table></details>`;
      })
      .join("");
  } catch (e) {
    console.error(e);
  }
}

const exportButton = requireElement("[data-typing-export]", HTMLButtonElement);
exportButton.addEventListener("click", async () => {
  const button = exportButton;
  button.disabled = true;
  try {
    const lines = [];
    let after = 0;
    for (;;) {
      /** @type {{ trials: unknown[], next: number | null }} */
      const page = await getJson(
        `/api/dashboard/typing/trials?after=${after}&limit=1000`,
      );
      for (const trial of page.trials) lines.push(JSON.stringify(trial));
      if (page.next === null) break;
      after = page.next;
    }
    const link = document.createElement("a");
    link.href = URL.createObjectURL(
      new Blob([lines.join("\n") + "\n"], { type: "application/x-ndjson" }),
    );
    link.download = `meltype-typing-${new Date().toISOString().slice(0, 10)}.jsonl`;
    link.click();
    URL.revokeObjectURL(link.href);
    toast(`${formatNumber(lines.length)} 文を書き出しました`);
  } catch (e) {
    toast(errorMessage(e));
  } finally {
    button.disabled = false;
  }
});

// お手本とかけ離れた文を送った参加。名前など関係ない入力が残っていれば、その文を消す
async function loadFlagged() {
  const box = requireElement("[data-typing-flagged]", HTMLElement);
  try {
    /** @type {{ threshold: number, scanned: number, sessions: FlaggedSession[] }} */
    const { threshold, scanned, sessions } = await getJson(
      "/api/dashboard/typing/flagged",
    );
    if (!sessions.length) {
      box.innerHTML = "";
      return;
    }
    box.innerHTML = `<h4>お手本とかけ離れた送信 (新しい ${formatNumber(scanned)} 文のうち、一致率 ${Math.round(threshold * 100)}% 未満)</h4><ul>${sessions
      .map(
        (s) =>
          `<li><span><b>${formatNumber(s.flagged)}</b> 文・${escapeHtml(formatDate(s.last * 1000, true))}</span>` +
          `<code>${s.samples.map(escapeHtml).join(" / ")}</code>` +
          `<button class="btn btn-ghost btn-small" type="button" data-delete-flagged="${escapeHtml(s.id)}">かけ離れた文を消す</button></li>`,
      )
      .join("")}</ul>`;
  } catch (e) {
    console.error(e);
  }
}

requireElement("[data-typing-flagged]", HTMLElement).addEventListener(
  "click",
  async (event) => {
    const remove =
      event.target instanceof Element &&
      event.target.closest("[data-delete-flagged]");
    if (!(remove instanceof HTMLButtonElement)) return;
    if (
      !confirm(
        "この参加の、お手本とかけ離れた文の記録を消します。元に戻せません。よろしいですか？",
      )
    )
      return;
    remove.disabled = true;
    try {
      /** @type {{ deleted: number }} */
      const { deleted } = await getJson(
        `/api/dashboard/typing/sessions/${encodeURIComponent(remove.dataset.deleteFlagged ?? "")}/flagged`,
        { method: "DELETE" },
      );
      toast(`${formatNumber(deleted)} 文を消しました`);
      await Promise.all([loadFlagged(), loadTypingCounts()]);
    } catch (e) {
      toast(errorMessage(e));
      remove.disabled = false;
    }
  },
);

loadTypingCounts();
loadFlagged();
initHeader();
