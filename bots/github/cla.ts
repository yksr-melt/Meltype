// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
//
// 貢献者ライセンス同意 (CLA) の bot (.github/workflows/cla.yml から呼ぶ)。
// 初めて Pull Request を出した人に CLA.md の全文を見せ、第2条第2項の同意文をコメントしてもらう。
// 同意した人は、別のブランチ (cla-signatures) の signatures.json に、見せた本文の版・SHA-256・固定のリンクと一緒に記録し、次からは聞かない
// (CLA 第2条第3項)。
// 過去の貢献者は、自分の Pull Request (クローズ済みでもよい) に同意文をコメントすれば記録される。
// Pull Request の head と、Merge Queue のマージグループで版付きの必須チェックを出す。
// Pull Request のイベントでは動かさない (pull_request_target を使わない)。Pull Request で必ず流れる core.yml が
// 終わったとき (workflow_run) に、その head を確かめる。書き込むイベントでは main のコードだけを動かす。
import crypto from "node:crypto";
import fs from "node:fs";
import * as v from "valibot";

const api = process.env.GITHUB_API_URL ?? "https://api.github.com";
const repo = process.env.GITHUB_REPOSITORY;
const token = process.env.GITHUB_TOKEN;

// GitHub の webhook・API のうち、読むところだけ
const User = v.object({ id: v.number(), login: v.string(), type: v.string() });
const Pull = v.object({
  number: v.number(),
  head: v.object({ sha: v.string() }),
  user: User,
});
type Pull = v.InferOutput<typeof Pull>;
const IssueComment = v.object({
  id: v.number(),
  user: v.nullable(v.object({ type: v.string() })),
  body: v.optional(v.string()),
});
const Signature = v.object({
  login: v.string(),
  id: v.number(),
  version: v.number(),
  pullRequest: v.number(),
  comment: v.string(),
  createdAt: v.string(),
  // v1 の記録には無い
  text: v.optional(v.object({ url: v.string(), sha256: v.string() })),
  // CLA 第11条の将来の適用の停止。通知を受けたメンテナーが手で書く。停止したあとに同意し直せば、新しい記録を足す
  stoppedAt: v.optional(v.string()),
});
const Signatures = v.object({ signed: v.array(Signature) });
type Signatures = v.InferOutput<typeof Signatures>;
const WorkflowRunEvent = v.object({
  workflow_run: v.object({ head_sha: v.string() }),
});
const Sha = v.pipe(v.string(), v.regex(/^[0-9a-f]{40}$/));
const MergeGroupEvent = v.object({
  merge_group: v.object({
    base_ref: v.pipe(v.string(), v.regex(/^refs\/heads\/.+$/)),
    base_sha: Sha,
    head_sha: Sha,
  }),
});
const MergeCommit = v.object({
  parents: v.strictTuple([v.object({ sha: Sha }), v.object({ sha: Sha })]),
});
const MergedPull = v.intersect([
  Pull,
  v.object({
    base: v.object({ ref: v.string() }),
    merged_at: v.nullable(v.string()),
    merge_commit_sha: v.nullable(v.string()),
  }),
]);
const CommentEvent = v.object({
  issue: v.object({
    number: v.number(),
    pull_request: v.optional(v.unknown()),
  }),
  comment: v.object({
    id: v.number(),
    body: v.nullable(v.string()),
    user: User,
    html_url: v.string(),
    created_at: v.string(),
  }),
});

// GITHUB_EVENT_PATH は Actions が必ず渡す
const event = v.parse(
  v.union([WorkflowRunEvent, MergeGroupEvent, CommentEvent]),
  JSON.parse(fs.readFileSync(process.env.GITHUB_EVENT_PATH!, "utf8")),
);

/** 同意の文面の版。1 つの版の本文は 1 つだけにし、CLA.md を変えたら誤字の修正でも上げて、同意文 (Agreements) と ClaSha256 も新しい版にする
 *  (CLA 第12条: 前の版への同意は新しい版への同意にならない)。本文が版で決まるので、同意時点のコミットを記録するだけで同意した本文を特定できる。 */
const ClaVersion = 2;
/** ClaVersion の本文の SHA-256。版を上げずに CLA.md を変えたら、bot は動かずに失敗する (cla.test.ts も失敗する)。 */
const ClaSha256 =
  "96e643edb2b392d3efff3af586169774e7168404f854e005673168cfc564e559";
const ClaStatus = `CLA v${ClaVersion}.0`;
const Branch = "cla-signatures";
const File = "signatures.json";
const Marker = "<!-- meltype-bot --><!-- cla -->";
// CLA 第2条第2項の同意文と、その英訳。打ち間違いで同意が記録されないことを避けるため、全角半角・空白・大文字小文字・末尾の句読点の差は無視する
const Agreements = [
  "本契約で定める過去・現在・将来の貢献への適用を含め、Meltype CLA v2.0 の全文に同意します。",
  "I agree to the full text of Meltype CLA v2.0, including its application to past, present and future contributions.",
];
const normalize = (text: string) =>
  text
    .normalize("NFKC")
    .replace(/\s+/g, "")
    .replace(/[。.!]+$/, "")
    .toLowerCase();
const isAgreement = (text: string) =>
  Agreements.map(normalize).includes(normalize(text));
// cla.yml は workflow_run・issue_comment のイベント時点の main (GITHUB_SHA) をチェックアウトする
const claText = fs.readFileSync(
  new URL("../../CLA.md", import.meta.url),
  "utf8",
);
const claCommit = process.env.GITHUB_SHA;
if (crypto.createHash("sha256").update(claText).digest("hex") !== ClaSha256)
  throw new Error(
    `CLA.md が v${ClaVersion} の本文と違います。ClaVersion を上げてください`,
  );
if (!Agreements.every((a) => claText.includes(a)))
  throw new Error(
    `Agreements が CLA.md (v${ClaVersion}) 第2条第2項の同意文と違います`,
  );
const claRecord = {
  url: `https://github.com/${repo}/blob/${claCommit}/CLA.md`,
  sha256: ClaSha256,
};
// CLA 第1条の受領者。Organization 移管後のリポジトリ上の役割とは独立している。
const RecipientId = 182478812;

async function gh(
  method: string,
  url: string,
  body?: unknown,
): Promise<unknown> {
  const response = await fetch(`${api}/repos/${repo}${url}`, {
    method,
    headers: {
      Authorization: `Bearer ${token}`,
      Accept: "application/vnd.github+json",
      "User-Agent": "meltype-bot",
    },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  if (!response.ok)
    throw new Error(
      `${method} ${url}: ${response.status} ${await response.text()}`,
    );
  return response.status === 204 ? null : response.json();
}

const get = async <T extends v.GenericSchema>(schema: T, url: string) =>
  v.parse(schema, await gh("GET", url));

/** 同意の記録。sha は書き込むときに要る。 */
async function readSignatures(): Promise<{
  signatures: Signatures;
  sha: string;
}> {
  const file = await get(
    v.object({ content: v.string(), sha: v.string() }),
    `/contents/${File}?ref=${Branch}`,
  );
  return {
    signatures: v.parse(
      Signatures,
      JSON.parse(Buffer.from(file.content, "base64").toString("utf8")),
    ),
    sha: file.sha,
  };
}

const hasSigned = (signatures: Signatures, userId: number) =>
  signatures.signed.some(
    (s) =>
      s.id === userId &&
      s.version === ClaVersion &&
      s.text?.sha256 === ClaSha256 &&
      !s.stoppedAt,
  );

/** 古い版の成功が再同意の証拠に見えないよう、版付きの status を出す。 */
async function setStatus(
  sha: string,
  state: "success" | "failure" | "error",
  description: string,
) {
  await gh("POST", `/statuses/${sha}`, {
    state,
    context: ClaStatus,
    description: description.slice(0, 140),
  });
}

/** 開いているすべての Pull Request。 */
async function openPulls(base?: string) {
  const pulls: Pull[] = [];
  const filter = base === undefined ? "" : `&base=${encodeURIComponent(base)}`;
  for (let page = 1; ; page++) {
    const batch = await get(
      v.array(Pull),
      `/pulls?state=open&per_page=100&page=${page}${filter}`,
    );
    pulls.push(...batch);
    if (batch.length < 100) return pulls;
  }
}

/** 開いている Pull Request のうち、head が sha のもの。status は SHA ごとに 1 つなので、ブランチやフォークが違っても全部見る。 */
const pullsAt = async (sha: string) =>
  (await openPulls()).filter((p) => p.head.sha === sha);

/** sha の CLA status を出す。sha を head にする Pull Request の作者が全員同意済みなら成功。同意がまだの Pull Request を返す。
 *  signatures を渡さなければ、cla-signatures ブランチから読む。 */
async function checkHead(sha: string, pulls: Pull[], signatures?: Signatures) {
  signatures ??= (await readSignatures()).signatures;
  const unsigned = unsignedPulls(pulls, signatures);
  const logins = [...new Set(unsigned.map((p) => p.user.login))];
  await setStatus(
    sha,
    unsigned.length ? "failure" : "success",
    unsigned.length
      ? `${logins.join("・")} さんの ${ClaStatus} への同意が必要です (bot のコメントの同意文をコメント)`
      : `${ClaStatus} に同意済みです`,
  );
  return unsigned;
}

const unsignedPulls = (pulls: Pull[], signatures: Signatures) =>
  pulls.filter(
    ({ user }) =>
      user.id !== RecipientId &&
      user.type !== "Bot" &&
      !hasSigned(signatures, user.id),
  );

/** MERGE 方式のマージコミットを第1親でたどり、第2親の SHA に対応する PR をすべて確かめる。 */
async function onMergeGroup({
  merge_group: group,
}: v.InferOutput<typeof MergeGroupEvent>) {
  if (group.head_sha !== claCommit || group.head_sha === group.base_sha)
    throw new Error("マージグループの SHA が不正です");
  const base = group.base_ref.slice("refs/heads/".length);
  const [{ signatures }, open] = await Promise.all([
    readSignatures(),
    openPulls(base),
  ]);
  const pulls: Pull[] = [];
  let sha = group.head_sha;
  // GitHub のマージグループの上限。想定外の履歴や方式は成功扱いにしない。
  for (let depth = 0; depth < 100 && sha !== group.base_sha; depth++) {
    const {
      parents: [previous, head],
    } = await get(MergeCommit, `/git/commits/${sha}`);
    let matches = open.filter((pull) => pull.head.sha === head.sha);
    if (!matches.length) {
      // 実行開始前に先行の PR が既にマージされた場合は、そのマージコミットで照合する。
      const merged = await get(
        v.array(MergedPull),
        `/commits/${sha}/pulls?per_page=100`,
      );
      if (merged.length === 100)
        throw new Error(`コミット ${sha} に関連する PR が多すぎます`);
      matches = merged.filter(
        (pull) =>
          pull.base.ref === base &&
          pull.head.sha === head.sha &&
          pull.merged_at !== null &&
          pull.merge_commit_sha === sha,
      );
    }
    if (!matches.length)
      throw new Error(`マージコミット ${sha} の PR を特定できません`);
    pulls.push(...matches);
    sha = previous.sha;
  }
  if (sha !== group.base_sha)
    throw new Error("マージグループの起点に到達できませんでした");
  const unsigned = unsignedPulls(pulls, signatures);
  if (unsigned.length)
    throw new Error(
      `${ClaStatus} に同意していない PR: ${unsigned.map((p) => `#${p.number} (@${p.user.login})`).join(", ")}`,
    );
  console.log(`${ClaStatus}: ${pulls.map((p) => `#${p.number}`).join(", ")}`);
}

/** bot の CLA のコメント (同意のお願い)。 */
async function claComment(issue: number) {
  for (let page = 1; ; page++) {
    const comments = await get(
      v.array(IssueComment),
      `/issues/${issue}/comments?per_page=100&page=${page}`,
    );
    const found = comments.find(
      (c) =>
        c.user?.type === "Bot" &&
        c.body?.startsWith(Marker) &&
        c.body.includes(ClaStatus),
    );
    if (found || comments.length < 100) return found;
  }
}

async function postComment(issue: number, body: string) {
  await gh("POST", `/issues/${issue}/comments`, { body: `${Marker}\n${body}` });
}

/** 同意のお願いのコメント。 */
const greeting = (login: string) =>
  [
    `@${login} さん、Pull Request ありがとうございます！`,
    "",
    `Meltype は GNU GPL v3 で公開していますが、GPL v3 の条件で使えない方には作者が個別に利用を認めることがあります。これを続けられるように、貢献者ライセンス契約 (CLA) v2.0 への同意をお願いしています ([詳しく](https://github.com/${repo}/blob/main/CONTRIBUTING.md))。前の版 (v1) に同意した方にも、改めてお願いしています。`,
    "",
    "- 貢献の著作権はあなたに残ります。作者への許諾は非独占的です。",
    "- 作者は、貢献を GPL 以外の条件でも (有償・ソースを公開しない製品を含む) 利用・配布・再許諾できます。",
    "- 過去の貢献にも、同意した時から適用されます。今後の貢献への適用は、通知すれば止められます。",
    "",
    `<details><summary>${ClaStatus} の全文 (<a href="${claRecord.url}">固定のリンク</a>・SHA-256 <code>${ClaSha256}</code>)</summary>`,
    "",
    claText,
    "",
    "</details>",
    "",
    "全文を読んで同意していただける場合は、この Pull Request に次の 1 行だけをコメントしてください (一度同意すれば、次の Pull Request からは不要です)。",
    "",
    "```",
    Agreements[0],
    "```",
    "",
    `<sub>英語なら \`${Agreements[1]}\` でも大丈夫です。</sub>`,
  ].join("\n");

/** Pull Request の core.yml が終わった: その head の CLA status を出し、同意がまだならお願いのコメントを出す。 */
async function onWorkflowRun({
  workflow_run: run,
}: v.InferOutput<typeof WorkflowRunEvent>) {
  let unsigned: Pull[];
  try {
    const pulls = await pullsAt(run.head_sha);
    if (!pulls.length) {
      console.log(
        `${run.head_sha} を head にする、開いている Pull Request がありません`,
      );
      return;
    }
    unsigned = await checkHead(run.head_sha, pulls);
  } catch (error) {
    await setStatus(
      run.head_sha,
      "error",
      `${ClaStatus} の同意を確認できませんでした`,
    );
    throw error;
  }
  for (const pr of unsigned) {
    // CI が流れるたびにお願いを重ねない
    if (!(await claComment(pr.number)))
      await postComment(pr.number, greeting(pr.user.login));
  }
}

/** コメント: Pull Request を出した本人が同意の 1 行を書いたら記録する。 */
async function onComment({
  issue,
  comment,
}: v.InferOutput<typeof CommentEvent>) {
  if (!issue.pull_request || !isAgreement(comment.body ?? "")) return;
  const pr = await get(Pull, `/pulls/${issue.number}`);
  const user = comment.user;
  if (user.id !== pr.user.id) return; // 本人以外の同意は受け付けない
  const { signatures, sha } = await readSignatures();
  // 適用停止前の同意イベントを再実行しても、停止後の新規同意にはならない
  if (
    signatures.signed.some(
      (s) =>
        s.id === user.id &&
        s.stoppedAt &&
        !(Date.parse(comment.created_at) > Date.parse(s.stoppedAt)),
    )
  )
    return;
  if (!hasSigned(signatures, user.id)) {
    signatures.signed.push({
      login: user.login,
      id: user.id,
      version: ClaVersion,
      pullRequest: pr.number,
      comment: comment.html_url,
      createdAt: comment.created_at,
      text: claRecord,
    });
    await gh("PUT", `/contents/${File}`, {
      message: `CLA: ${user.login} さんが同意 (#${pr.number})`,
      content: Buffer.from(JSON.stringify(signatures, null, 2) + "\n").toString(
        "base64",
      ),
      branch: Branch,
      sha,
    });
  }
  await gh("POST", `/issues/comments/${comment.id}/reactions`, {
    content: "heart",
  }).catch(() => {});
  const pulls = await pullsAt(pr.head.sha);
  await checkHead(
    pr.head.sha,
    pulls.some((p) => p.number === pr.number) ? pulls : [...pulls, pr],
    signatures,
  );
  const thanks = `✅ @${user.login} さん、${ClaStatus} への同意ありがとうございます。記録しました ([コメント](${comment.html_url}))。次の Pull Request からは不要です。`;
  const request = await claComment(pr.number);
  if (request)
    await gh("PATCH", `/issues/comments/${request.id}`, {
      body: `${request.body}\n\n---\n\n${thanks}`,
    });
  else await postComment(pr.number, thanks);
}

try {
  if ("workflow_run" in event) await onWorkflowRun(event);
  else if ("merge_group" in event) await onMergeGroup(event);
  else await onComment(event);
} catch (error) {
  console.error(error);
  process.exitCode = 1;
}
