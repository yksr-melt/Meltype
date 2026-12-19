// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
//
// PR のコンフリクトを知らせる bot (.github/workflows/conflicts.yml から動かす)。開いている PR を全部調べて、次の 2 つをする。
// - main とコンフリクトしている PR に「コンフリクト」のラベルを付け、解消したら外す。
//   コメントは、コンフリクトするようになったとき (ラベルを付けたとき) だけ書く
// - その PR をマージすると、ほかのどの PR がコンフリクトするようになるかをコメントする (マージの順番を決めるため)
//
// コンフリクトは git merge-tree で調べる。git の中だけで計算し、作業ツリーには書かない。
// PR のコードは取ってくるだけで、ビルドもスクリプトの実行もしない。
import { execFileSync } from "node:child_process";
import * as v from "valibot";
import { cell, codeCell } from "./markdown.ts";

const api = process.env.GITHUB_API_URL ?? "https://api.github.com";
const repo = process.env.GITHUB_REPOSITORY;
const ForecastMarker = "<!-- meltype-bot --><!-- conflict-forecast -->";
const ConflictMarker = "<!-- meltype-bot --><!-- conflict -->";
const ConflictLabel = "コンフリクト";
const MaxFiles = 20;

// GitHub API の応答から、使う項目だけを読む
const Pull = v.object({
  number: v.number(),
  title: v.string(),
  user: v.object({ login: v.string() }),
  base: v.object({ ref: v.string() }),
  labels: v.array(v.object({ name: v.string() })),
});
type Pull = v.InferOutput<typeof Pull>;
const IssueComment = v.object({
  id: v.number(),
  user: v.nullable(v.object({ type: v.string() })),
  body: v.optional(v.string()),
});
type Hit = { other: Pull; files: string[] };
/** execFileSync が投げるエラーから、使う項目だけを読む */
type ExecError = { stdout?: string | Buffer; status: number | null };

async function gh(
  method: string,
  url: string,
  body?: unknown,
): Promise<unknown> {
  const response = await fetch(`${api}/repos/${repo}${url}`, {
    method,
    headers: {
      Authorization: `Bearer ${process.env.GITHUB_TOKEN}`,
      Accept: "application/vnd.github+json",
      "User-Agent": "meltype-bot",
      ...(body ? { "Content-Type": "application/json" } : {}),
    },
    body: body ? JSON.stringify(body) : undefined,
  });
  if (response.status === 204) return null;
  if (!response.ok)
    throw new Error(
      `${method} ${url}: ${response.status} ${await response.text()}`,
    );
  return response.json();
}

async function paged(url: string): Promise<unknown[]> {
  const all: unknown[] = [];
  for (let page = 1; page <= 10; page++) {
    const items = v.parse(
      v.array(v.unknown()),
      await gh(
        "GET",
        `${url}${url.includes("?") ? "&" : "?"}per_page=100&page=${page}`,
      ),
    );
    all.push(...items);
    if (items.length < 100) break;
  }
  return all;
}

// ---- git (手元の git だけを使い、push はしない) ----

function git(args: string[], { allowFail = false } = {}) {
  try {
    return {
      ok: true,
      out: execFileSync("git", args, {
        encoding: "utf8",
        stdio: ["ignore", "pipe", "pipe"],
        maxBuffer: 64 << 20,
      }),
    };
  } catch (e) {
    if (!allowFail) throw e;
    return {
      ok: false,
      out: (e as ExecError).stdout?.toString() ?? "",
      status: (e as ExecError).status,
    };
  }
}

const ref = (number: number) => `refs/meltype-pr/${number}`;

/** 開いている PR の head を取ってくる。取れた PR の番号を返す。 */
function fetchHeads(numbers: number[]) {
  const fetched = new Set<number>();
  for (let i = 0; i < numbers.length; i += 50) {
    const chunk = numbers.slice(i, i + 50);
    const specs = chunk.map((n) => `+refs/pull/${n}/head:${ref(n)}`);
    if (
      git(["fetch", "--quiet", "--no-tags", "origin", ...specs], {
        allowFail: true,
      }).ok
    ) {
      chunk.forEach((n) => fetched.add(n));
    } else {
      // まとめて取れなかったときは 1 つずつ取り、取れないもの (消された fork など) は飛ばす
      for (const n of chunk)
        if (
          git(
            [
              "fetch",
              "--quiet",
              "--no-tags",
              "origin",
              `+refs/pull/${n}/head:${ref(n)}`,
            ],
            { allowFail: true },
          ).ok
        )
          fetched.add(n);
    }
  }
  return fetched;
}

/** 2 つの commit をマージしたときにコンフリクトするファイル。コンフリクトしなければ空の配列。 */
function conflictFiles(a: string, b: string): string[] {
  const result = git(
    ["merge-tree", "--write-tree", "--name-only", "--no-messages", a, b],
    { allowFail: true },
  );
  if (result.ok) return [];
  if (result.status !== 1)
    throw new Error(`merge-tree ${a} ${b} に失敗しました`);
  return result.out
    .split("\n")
    .slice(1)
    .map((s) => s.trim())
    .filter(Boolean);
}

/** main に PR をマージした commit を手元だけで作る。コンフリクトするなら null。 */
function mergedCommit(base: string, head: string) {
  const result = git(
    ["merge-tree", "--write-tree", "--no-messages", base, head],
    { allowFail: true },
  );
  if (!result.ok) return null;
  const tree = result.out.split("\n")[0]!.trim();
  return git([
    "commit-tree",
    tree,
    "-p",
    base,
    "-p",
    head,
    "-m",
    "forecast",
  ]).out.trim();
}

function changedFiles(base: string, head: string) {
  const result = git(["diff", "--name-only", `${base}...${head}`], {
    allowFail: true,
  });
  return new Set(result.ok ? result.out.split("\n").filter(Boolean) : []);
}

// ---- コメント ----

async function findComment(number: number, marker: string) {
  const comments = v.parse(
    v.array(IssueComment),
    await paged(`/issues/${number}/comments`),
  );
  return (
    comments.find((c) => c.user?.type === "Bot" && c.body?.includes(marker)) ??
    null
  );
}

async function upsert(
  number: number,
  marker: string,
  text: string,
  { onlyUpdate = false } = {},
) {
  const body = `${marker}\n${text}`;
  const mine = await findComment(number, marker);
  if (mine) {
    if (mine.body !== body)
      await gh("PATCH", `/issues/comments/${mine.id}`, { body });
  } else if (!onlyUpdate) {
    await gh("POST", `/issues/${number}/comments`, { body });
  }
}

function fileList(files: string[]) {
  const lines = files.slice(0, MaxFiles).map((f) => `  - ${codeCell(f)}`);
  if (files.length > MaxFiles)
    lines.push(`  - ほか ${files.length - MaxFiles} 件`);
  return lines;
}

// ---- main とのコンフリクト ----

/** コンフリクトするようになったか・解消したかは、ラベルが付いているかで見分ける。 */
async function reportConflict(pr: Pull, conflicting: boolean) {
  const labeled = pr.labels.some((l) => l.name === ConflictLabel);
  if (conflicting && !labeled) {
    await gh("POST", `/issues/${pr.number}/labels`, {
      labels: [ConflictLabel],
    });
    await gh("POST", `/issues/${pr.number}/comments`, {
      body: [
        ConflictMarker,
        `@${pr.user.login} この Pull Request は、main とコンフリクトしています。`,
        "",
        "直せるときは main に追従して解消してください。直し方が分からないときや、メンテナー側の変更で起きたときは、この Pull Request のコメントでメンテナーに直すよう頼んでください ([CONTRIBUTING.md](../blob/main/CONTRIBUTING.md))。解消されると「コンフリクト」のラベルは自動で外れます。",
      ].join("\n"),
    });
    console.log(`#${pr.number}: コンフリクトのラベルを付けました`);
  } else if (!conflicting && labeled) {
    await gh(
      "DELETE",
      `/issues/${pr.number}/labels/${encodeURIComponent(ConflictLabel)}`,
    );
    console.log(`#${pr.number}: コンフリクトのラベルを外しました`);
  }
}

// ---- 予告 ----

/** pr をマージしたあと、いま main とコンフリクトしていない others のうち、どれがコンフリクトするようになるか。 */
function forecast(
  main: string,
  pr: Pull,
  others: Pull[],
  changed: Map<number, Set<string>>,
): Hit[] | null {
  const merged = mergedCommit(main, ref(pr.number));
  if (!merged) return null; // いま main とコンフリクトしている PR は予告しない
  // changed には prs が全部入っている。pr も others も prs に含まれる
  const mine = changed.get(pr.number)!;
  const hits: Hit[] = [];
  for (const other of others) {
    if (other.number === pr.number) continue;
    const theirs = changed.get(other.number)!;
    if (![...mine].some((f) => theirs.has(f))) continue; // 同じファイルを変えていなければコンフリクトしない
    const files = conflictFiles(merged, ref(other.number));
    if (files.length) hits.push({ other, files });
  }
  return hits;
}

async function reportForecast(pr: Pull, hits: Hit[] | null) {
  if (hits === null) return;
  if (!hits.length) {
    // 前に予告したことがあるときだけ書き換える (何もないときに毎回コメントしないため)
    await upsert(
      pr.number,
      ForecastMarker,
      "🔮 いまは、この Pull Request をマージしてもコンフリクトする Pull Request はありません。",
      { onlyUpdate: true },
    );
    return;
  }
  const lines = [
    "🔮 この Pull Request をマージすると、次の Pull Request が main とコンフリクトするようになります。",
    "",
  ];
  for (const { other, files } of hits) {
    lines.push(
      `- #${other.number} ${cell(other.title)} (${cell(`@${other.user.login}`)})`,
      ...fileList(files),
    );
  }
  lines.push(
    "",
    "マージの順番を決めるときの参考にしてください。先にマージした方が、もう片方がコンフリクトします (作者が直すか、作者がコメントで頼めばメンテナーが直します)。",
  );
  await upsert(pr.number, ForecastMarker, lines.join("\n"));
  console.log(
    `#${pr.number}: マージ後に ${hits.length} 件コンフリクトする予告を出しました`,
  );
}

// ---- 本体 ----

git([
  "fetch",
  "--quiet",
  "--no-tags",
  "origin",
  "+refs/heads/main:refs/remotes/origin/main",
]);
const main = git(["rev-parse", "refs/remotes/origin/main"]).out.trim();

const open = v
  .parse(v.array(Pull), await paged("/pulls?state=open"))
  .filter((p) => p.base.ref === "main");
const fetched = fetchHeads(open.map((p) => p.number));
const prs = open.filter((p) => fetched.has(p.number));

const changed = new Map(
  prs.map((pr) => [pr.number, changedFiles(main, ref(pr.number))]),
); // PR の番号 → main から変えたファイル
const clean = prs.filter((pr) => !conflictFiles(main, ref(pr.number)).length);

for (const pr of prs) {
  try {
    await reportConflict(pr, !clean.includes(pr));
    await reportForecast(pr, forecast(main, pr, clean, changed));
  } catch (e) {
    console.log(`#${pr.number}: ${(e as Error).message}`);
  }
}
