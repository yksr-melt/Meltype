// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
// PR の作者が、本文の「Fixes #123」などで閉じる Issue の担当 (Assignees) に入っていなければ、PR を Draft にする (issue #1208)。
// 担当のいない Issue・関連 Issue の書かれていない PR はそのまま。メンテナー (OWNER / MEMBER / COLLABORATOR) の PR も対象にしない。
// 定期実行・手動の実行で、開いているすべての PR を確かめる。
// GitHub の本文はデータとして読むだけ。PR のコードは実行しない。
import { pathToFileURL } from "node:url";
import * as v from "valibot";

const Marker = "<!-- meltype-bot --><!-- assignee -->";
const Maintainers = new Set(["OWNER", "MEMBER", "COLLABORATOR"]);
const BotLogins = new Set(["github-actions[bot]", "meltype-helper[bot]"]);

// GitHub API の応答のうち、読むところだけ
const User = v.object({ login: v.string(), type: v.string() });
const Issue = v.object({
  number: v.number(),
  assignees: v.array(v.object({ login: v.string() })),
  pull_request: v.optional(v.unknown()),
});
export type Issue = v.InferOutput<typeof Issue>;
const Pull = v.object({
  number: v.number(),
  state: v.string(),
  draft: v.boolean(),
  node_id: v.string(),
  author_association: v.string(),
  user: User,
  body: v.nullable(v.string()),
});
export type Pull = v.InferOutput<typeof Pull>;
const Comment = v.object({
  id: v.number(),
  user: v.nullable(User),
  body: v.optional(v.string()),
});
type CheckResult = "skip" | "ok" | "draft";
export type Fetcher = (
  url: string,
  init: RequestInit,
) => Promise<{ ok: boolean; status: number; json(): Promise<unknown> }>;
export type GitHubApi = ReturnType<typeof githubApi>;

/**
 * 本文で閉じる Issue の番号 (重複なし)。テンプレートの説明の <!-- --> の中は読まない。
 * Fixes / Closes / Resolves のあとの #123 と、このリポジトリ (repository = owner/name) の Issue の URL・owner/name#123 を読む。
 */
export function linkedIssues(body: string | null, repository = ""): number[] {
  // <!-- を入れ子にした本文でも残らないよう、変わらなくなるまで取り除く
  let text = body ?? "",
    previous;
  do {
    previous = text;
    text = text.replace(/<!--[\s\S]*?-->/g, "");
  } while (text !== previous);
  const aliases =
    repository.toLowerCase() === "meltype/meltype"
      ? [repository, "yksr-melt/Meltype"] // 移管前の PR 本文にある Issue を引き続き読む
      : [repository];
  const repo = aliases
    .map((name) => name.replace(/[.*+?^${}()|[\]\\]/g, "\\$&"))
    .join("|");
  const target = repo
    ? `(?:https?://github\\.com/(?:${repo})/issues/|(?:${repo})#|#)`
    : "#";
  const pattern = new RegExp(
    `\\b(?:fix(?:e[sd])?|close[sd]?|resolve[sd]?)\\s*:?\\s+${target}(\\d+)\\b`,
    "gi",
  );
  const numbers = [...text.matchAll(pattern)].map((m) => Number(m[1]));
  return [...new Set(numbers)];
}

/** 担当がいて、その中に作者がいない Issue。 */
export function mismatched(author: string, issues: Issue[]): Issue[] {
  const login = author.toLowerCase();
  return issues.filter(
    (i) =>
      i.assignees.length > 0 &&
      !i.assignees.some((a) => a.login.toLowerCase() === login),
  );
}

export function render(author: string, issues: Issue[]): string {
  return (
    `${Marker}\n` +
    `この PR が閉じる Issue の担当 (Assignees) に、作成者の \`${author}\` が入っていないため、Draft にしました。同じ Issue の作業が重ならないようにするためです。\n\n` +
    issues
      .map(
        (i) =>
          `- #${i.number} の担当: ${i.assignees.map((a) => `\`${a.login}\``).join(", ")}`,
      )
      .join("\n") +
    "\n\n対応したい場合は、その Issue のコメントで担当を相談してください。担当に入ったら「Ready for review」で戻せます (戻したときにもう一度確かめます)。"
  );
}

export function githubApi({
  token,
  repository,
  api = "https://api.github.com",
  fetcher = fetch,
}: {
  token: string | undefined;
  repository: string | undefined;
  api?: string;
  fetcher?: Fetcher;
}) {
  const headers = {
    Authorization: `Bearer ${token}`,
    Accept: "application/vnd.github+json",
    "User-Agent": "meltype-bot",
  };
  const request = async (
    method: string,
    path: string,
    body?: { body: string },
  ): Promise<unknown> => {
    const response = await fetcher(`${api}/repos/${repository}${path}`, {
      method,
      headers,
      body: body === undefined ? undefined : JSON.stringify(body),
    });
    if (method === "GET" && response.status === 404) return null;
    if (!response.ok) throw new Error(`${method} ${path}: ${response.status}`);
    return response.status === 204 ? null : response.json();
  };
  const graphql = async (
    query: string,
    variables: Record<string, unknown>,
  ): Promise<unknown> => {
    const response = await fetcher(`${api}/graphql`, {
      method: "POST",
      headers,
      body: JSON.stringify({ query, variables }),
    });
    if (!response.ok) throw new Error(`POST /graphql: ${response.status}`);
    const result = v.parse(
      v.object({
        data: v.optional(v.unknown()),
        errors: v.optional(v.array(v.object({ message: v.string() }))),
      }),
      await response.json(),
    );
    if (result.errors?.length)
      throw new Error(
        `GraphQL: ${result.errors.map((e) => e.message).join(", ")}`,
      );
    return result.data;
  };
  // 一覧の全ページを読む (1 ページは 100 件まで)。上限に達したら、欠けた一覧で判断せずに止める
  const list = async (path: string): Promise<unknown[]> => {
    const result: unknown[] = [];
    for (let page = 1; page <= 100; page++) {
      const batch = await request(
        "GET",
        `${path}${path.includes("?") ? "&" : "?"}per_page=100&page=${page}`,
      );
      if (!Array.isArray(batch)) throw new Error(`一覧ではありません: ${path}`);
      result.push(...batch);
      if (batch.length < 100) return result;
    }
    throw new Error(`一覧が大きすぎるため中止: ${path}`);
  };
  return { request, graphql, list };
}

/**
 * 1 つの PR を確かめ、担当でなければ Draft にして理由をコメントする (前のコメントがあれば書き換える)。
 */
async function checkPull(
  api: GitHubApi,
  pr: Pull,
  repository: string,
): Promise<CheckResult> {
  if (pr.state !== "open" || pr.draft) return "skip";
  if (Maintainers.has(pr.author_association) || pr.user.type === "Bot")
    return "skip";
  const issues = [];
  for (const number of linkedIssues(pr.body, repository)) {
    const issue = v.parse(
      v.nullable(Issue),
      await api.request("GET", `/issues/${number}`),
    );
    // 消えた Issue・PR を指す番号は数えない
    if (issue && !issue.pull_request) issues.push(issue);
  }
  const wrong = mismatched(pr.user.login, issues);
  if (wrong.length === 0) return "ok";
  await api.graphql(
    "mutation($id: ID!) { convertPullRequestToDraft(input: { pullRequestId: $id }) { pullRequest { isDraft } } }",
    { id: pr.node_id },
  );
  const comments = v.parse(
    v.array(Comment),
    await api.request("GET", `/issues/${pr.number}/comments?per_page=100`),
  );
  const previous = comments.find(
    (c) =>
      c.user?.type === "Bot" &&
      BotLogins.has(c.user.login) &&
      c.body?.startsWith(Marker),
  );
  const body = render(pr.user.login, wrong);
  if (previous)
    await api.request("PATCH", `/issues/comments/${previous.id}`, { body });
  else await api.request("POST", `/issues/${pr.number}/comments`, { body });
  return "draft";
}

/** 開いているすべての PR を確かめる。結果は PR 番号ごとの 'skip' / 'ok' / 'draft'。 */
export async function runAssigneeCheck(
  api: GitHubApi,
  repository = "",
): Promise<Record<number, CheckResult>> {
  const results: Record<number, CheckResult> = {};
  for (const pr of v.parse(v.array(Pull), await api.list("/pulls?state=open")))
    results[pr.number] = await checkPull(api, pr, repository);
  return results;
}

if (
  process.argv[1] &&
  import.meta.url === pathToFileURL(process.argv[1]).href
) {
  const repository = process.env.GITHUB_REPOSITORY;
  console.log(
    await runAssigneeCheck(
      githubApi({ token: process.env.GITHUB_TOKEN, repository }),
      repository,
    ),
  );
}
