// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
import test from "node:test";
import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import crypto from "node:crypto";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";

const script = fileURLToPath(new URL("./cla.ts", import.meta.url));
const dir = fs.mkdtempSync(path.join(os.tmpdir(), "cla-test-"));
const preload = path.join(dir, "preload.mjs");
// fetch をインメモリの GitHub API に差し替え、書き込みを記録する
fs.writeFileSync(
  preload,
  `
import fs from 'node:fs';
const state = JSON.parse(process.env.CLA_TEST_STATE);
const json = body => ({ ok: true, status: 200, json: async () => body, text: async () => '' });
globalThis.fetch = async (url, init = {}) => {
  const u = new URL(url), route = u.pathname.replace('/repos/o/r', ''), method = init.method ?? 'GET';
  if (method !== 'GET') fs.appendFileSync(process.env.CLA_TEST_LOG, JSON.stringify({ method, route, body: JSON.parse(init.body ?? 'null') }) + '\\n');
  if (method !== 'GET') return json({});
  if (route === '/pulls') return json(state.pulls.slice((u.searchParams.get('page') - 1) * 100, u.searchParams.get('page') * 100));
  if (route.startsWith('/pulls/')) return json(state.pulls.find(p => p.number === Number(route.split('/')[2])));
  if (route === '/contents/signatures.json') {
    if (state.failSignatures) return { ok: false, status: 503, text: async () => 'Unavailable' };
    return json({ sha: 's', content: Buffer.from(JSON.stringify({ signed: state.signed })).toString('base64') });
  }
  if (route.startsWith('/git/commits/')) return json(state.commits?.[route.split('/').at(-1)]);
  if (route.startsWith('/commits/') && route.endsWith('/pulls')) return json(state.merged?.[route.split('/')[2]] ?? []);
  if (route.endsWith('/comments')) {
    const start = (Number(u.searchParams.get('page') ?? '1') - 1) * 100;
    return json((state.comments ?? []).slice(start, start + 100));
  }
  throw new Error('未対応: ' + method + ' ' + route);
};`,
);

const pull = (
  number: number,
  id: number,
  sha = "abc",
  association = "CONTRIBUTOR",
) => ({
  number,
  author_association: association,
  head: { sha },
  user: { id, login: `user${id}`, type: "User" },
});
const claSha256 = crypto
  .createHash("sha256")
  .update(fs.readFileSync(new URL("../../CLA.md", import.meta.url)))
  .digest("hex");
const signed = (id: number, version = 2) => ({
  login: `user${id}`,
  id,
  version,
  pullRequest: 1,
  comment: "u",
  createdAt: "2026-12-01T12:00:00Z",
  text: {
    url: "https://github.com/o/r/blob/0000000000000000000000000000000000000001/CLA.md",
    sha256: claSha256,
  },
});
const workflowRun = { workflow_run: { head_sha: "abc" } };
const groupHead = "0".repeat(39) + "1";
const firstMerge = "0".repeat(39) + "2";
const groupBase = "0".repeat(39) + "3";
const firstHead = "0".repeat(39) + "4";
const lastHead = "0".repeat(39) + "5";
const mergeGroup = {
  merge_group: {
    base_ref: "refs/heads/main",
    base_sha: groupBase,
    head_sha: groupHead,
  },
};
const groupCommits = {
  [groupHead]: { parents: [{ sha: firstMerge }, { sha: lastHead }] },
  [firstMerge]: { parents: [{ sha: groupBase }, { sha: firstHead }] },
};
const Agreement =
  "本契約で定める過去・現在・将来の貢献への適用を含め、Meltype CLA v2.0 の全文に同意します。";
const agree = (
  number: number,
  body = Agreement,
  created_at = "2026-12-01T12:00:00Z",
) => ({
  issue: { number, pull_request: {} },
  comment: {
    id: 99,
    body,
    user: { id: 5, login: "user5", type: "User" },
    html_url: "u",
    created_at,
  },
});

/** fetch の差し替えが記録した、API への書き込み。 */
type Write = {
  method: string;
  route: string;
  body: { state?: string; context?: string; content?: string };
};

/** 本物の cla.ts を動かし、終了コードと API の書き込みを返す。 */
function run(
  event: object,
  state: {
    pulls: ReturnType<typeof pull>[];
    signed: object[];
    comments?: object[];
    failSignatures?: boolean;
    commits?: Record<string, { parents: { sha: string }[] }>;
    merged?: Record<string, object[]>;
  },
  exitCode = 0,
) {
  const log = path.join(dir, `${crypto.randomUUID()}.log`),
    eventFile = `${log}.json`;
  fs.writeFileSync(log, "");
  fs.writeFileSync(eventFile, JSON.stringify(event));
  // --import の引数はモジュール指定子なので、Windows のドライブ文字も扱える file URL にする。
  const result = spawnSync(
    process.execPath,
    ["--import", pathToFileURL(preload).href, script],
    {
      encoding: "utf8",
      env: {
        ...process.env,
        GITHUB_REPOSITORY: "o/r",
        GITHUB_TOKEN: "job",
        GITHUB_SHA: "0000000000000000000000000000000000000001",
        GITHUB_EVENT_PATH: eventFile,
        CLA_TEST_STATE: JSON.stringify(state),
        CLA_TEST_LOG: log,
      },
    },
  );
  assert.ifError(result.error);
  assert.equal(result.status, exitCode, result.stderr);
  const writes = fs
    .readFileSync(log, "utf8")
    .trim()
    .split("\n")
    .filter(Boolean)
    .map((l): Write => JSON.parse(l));
  return writes;
}
const statuses = (writes: Write[]) =>
  writes
    .filter((w) => w.route.startsWith("/statuses/"))
    .map((w) => w.body.state);
const comments = (writes: Write[]) =>
  writes
    .filter((w) => /^\/issues\/\d+\/comments$/.test(w.route))
    .map((w) => w.route);

test("同じ SHA の Pull Request に同意がまだの作者がいれば、一覧の順番によらず失敗にし、その作者にだけお願いする", () => {
  for (const pulls of [
    [pull(7, 5), pull(8, 6)],
    [pull(8, 6), pull(7, 5)],
  ]) {
    const writes = run(workflowRun, { pulls, signed: [signed(6)] });
    assert.deepEqual(statuses(writes), ["failure"]);
    assert.deepEqual(comments(writes), ["/issues/7/comments"]);
  }
});

test("同じ SHA の作者に同意済みの人と受領者しかいなければ成功する。ほかの SHA の作者は見ない", () => {
  const pulls = [
    pull(7, 6),
    pull(8, 182478812, "abc", "MEMBER"),
    pull(9, 5, "other"),
  ];
  const writes = run(workflowRun, { pulls, signed: [signed(6)] });
  assert.deepEqual(statuses(writes), ["success"]);
  assert.deepEqual(comments(writes), []);
});

test("署名の取得に失敗したときは PR の状態をエラーにする", () => {
  const writes = run(
    workflowRun,
    { pulls: [pull(7, 5)], signed: [], failSignatures: true },
    1,
  );
  assert.deepEqual(statuses(writes), ["error"]);
});

test("マージグループの先行 PR の作者が未同意なら失敗する", () => {
  const state = {
    pulls: [pull(7, 5, firstHead), pull(8, 6, lastHead), pull(9, 7, "other")],
    signed: [signed(6)],
    commits: groupCommits,
  };
  assert.deepEqual(run(mergeGroup, state, 1), []);
  assert.deepEqual(
    run(mergeGroup, { ...state, signed: [signed(5), signed(6)] }),
    [],
  );
});

test("マージグループで署名・PR・親コミットを確認できなければ失敗する", () => {
  const state = {
    pulls: [pull(7, 5, firstHead), pull(8, 6, lastHead)],
    signed: [signed(5), signed(6)],
    commits: groupCommits,
  };
  for (const invalid of [
    { failSignatures: true },
    { pulls: state.pulls.slice(1) },
    { commits: { [groupHead]: { parents: [{ sha: firstMerge }] } } },
    {
      signed: [{ ...signed(5), stoppedAt: "2026-12-14T00:00:00Z" }, signed(6)],
    },
    {
      signed: [
        { ...signed(5), text: { url: "u", sha256: "other" } },
        signed(6),
      ],
    },
  ])
    assert.deepEqual(run(mergeGroup, { ...state, ...invalid }, 1), []);
});

test("既にマージされた先行 PR も、同じマージコミットの署名者と照合する", () => {
  const state = {
    pulls: [pull(8, 6, lastHead)],
    signed: [signed(5), signed(6)],
    commits: groupCommits,
    merged: {
      [firstMerge]: [
        {
          ...pull(7, 5, firstHead),
          base: { ref: "main" },
          merged_at: "2026-12-15T00:00:00Z",
          merge_commit_sha: firstMerge,
        },
      ],
    },
  };
  assert.deepEqual(run(mergeGroup, state), []);
  assert.deepEqual(run(mergeGroup, { ...state, signed: [signed(6)] }, 1), []);
});

test("MEMBER・COLLABORATOR でも同意がまだなら失敗にし、お願いする", () => {
  for (const association of ["MEMBER", "COLLABORATOR"]) {
    const writes = run(workflowRun, {
      pulls: [pull(7, 5, "abc", association)],
      signed: [],
    });
    assert.deepEqual(statuses(writes), ["failure"]);
    assert.deepEqual(comments(writes), ["/issues/7/comments"]);
  }
});

test("開いている Pull Request の 2 ページ目も見る", () => {
  const fillers = Array.from({ length: 100 }, (_, i) =>
    pull(100 + i, 6, "other"),
  );
  const writes = run(workflowRun, {
    pulls: [...fillers, pull(7, 5)],
    signed: [],
  });
  assert.deepEqual(statuses(writes), ["failure"]);
});

test("同意しても、同じ SHA にほかの同意がまだの作者がいれば失敗のままにする", () => {
  const writes = run(agree(7), { pulls: [pull(7, 5), pull(8, 6)], signed: [] });
  assert.deepEqual(statuses(writes), ["failure"]);
});

test("同意のコメントで記録し、status を成功にする", () => {
  const writes = run(agree(7), { pulls: [pull(7, 5)], signed: [] });
  assert.ok(
    writes.some(
      (w) => w.method === "PUT" && w.route === "/contents/signatures.json",
    ),
  );
  assert.deepEqual(statuses(writes), ["success"]);
  assert.deepEqual(
    writes
      .filter((w) => w.route.startsWith("/statuses/"))
      .map((w) => w.body.context),
    ["CLA v2.0"],
  );
});

test("前の版 (v1) に同意した人・将来の適用を停止した人には、もう一度お願いする", () => {
  for (const record of [
    signed(5, 1),
    { ...signed(5), stoppedAt: "2026-12-02T12:00:00Z" },
  ]) {
    const writes = run(workflowRun, { pulls: [pull(7, 5)], signed: [record] });
    assert.deepEqual(statuses(writes), ["failure"]);
    assert.deepEqual(comments(writes), ["/issues/7/comments"]);
  }
});

test("適用停止前の同意コメントを再実行しても、停止後の新規同意として記録しない", () => {
  const state = {
    pulls: [pull(7, 5)],
    signed: [{ ...signed(5), stoppedAt: "2026-12-02T12:00:00Z" }],
  };
  assert.deepEqual(run(agree(7), state), []);
  const writes = run(agree(7, Agreement, "2026-12-03T12:00:00Z"), state);
  assert.ok(
    writes.some(
      (w) => w.method === "PUT" && w.route === "/contents/signatures.json",
    ),
  );
  assert.deepEqual(statuses(writes), ["success"]);
});

test("同意文は全角半角・空白・句読点の差を許し、v1 の同意文や別の文は受け付けない", () => {
  for (const body of [
    Agreement,
    ` ${Agreement.replace("CLA v2.0", "ＣＬＡ　ｖ２．０").replace("。", "")}\n`,
    "I agree to the full text of Meltype CLA v2.0, including its application to past, present and future contributions.",
  ]) {
    const writes = run(agree(7, body), { pulls: [pull(7, 5)], signed: [] });
    assert.deepEqual(statuses(writes), ["success"], body);
  }
  for (const body of [
    "CLA に同意します",
    "I agree to the CLA",
    `${Agreement} ただし辞書は除く`,
  ]) {
    const writes = run(agree(7, body), { pulls: [pull(7, 5)], signed: [] });
    assert.deepEqual(writes, [], body);
  }
});

test("同意した本文を特定できるように、固定のリンクと SHA-256 を記録する", () => {
  const writes = run(agree(7), { pulls: [pull(7, 5)], signed: [] });
  const put = writes.find((w) => w.method === "PUT")!;
  const record = JSON.parse(
    Buffer.from(put.body.content!, "base64").toString("utf8"),
  ).signed[0];
  assert.deepEqual(record.text, signed(5).text);
});

const request = {
  id: 4,
  user: { type: "Bot" },
  body: "<!-- meltype-bot --><!-- cla -->\n<details><summary>CLA v2.0 の全文</summary>",
};

test("同じ版のお願いがあれば、CI が流れても重ねて書かない (100 件より後にあっても)", () => {
  const others = Array.from({ length: 100 }, (_, id) => ({
    id: id + 100,
    user: { type: "User" },
    body: "x",
  }));
  const writes = run(workflowRun, {
    pulls: [pull(7, 5)],
    signed: [],
    comments: [...others, request],
  });
  assert.deepEqual(statuses(writes), ["failure"]);
  assert.deepEqual(
    writes.filter((w) => w.route.includes("/comments")),
    [],
  );
});

test("同意したら、同意時点のコミットに固定したリンクと本文の SHA-256 を記録する", () => {
  const writes = run(agree(7), {
    pulls: [pull(7, 5)],
    signed: [],
    comments: [request],
  });
  const save = writes.find(
    (w) => w.method === "PUT" && w.route === "/contents/signatures.json",
  );
  assert.ok(save?.body.content);
  const entry = JSON.parse(
    Buffer.from(save.body.content, "base64").toString("utf8"),
  ).signed[0];
  assert.deepEqual(entry.text, {
    url: `https://github.com/o/r/blob/0000000000000000000000000000000000000001/CLA.md`,
    sha256: claSha256,
  });
});
