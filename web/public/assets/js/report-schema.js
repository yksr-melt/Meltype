/* SPDX-License-Identifier: GPL-3.0-or-later */
/* Copyright (C) 2026 Meltype Contributors */

/** @typedef {"image" | "video" | "text" | "json"} FileGroup */
/** @typedef {{ mime: string, group: FileGroup }} FileType */

/**
 * @typedef {object} FieldBase
 * @property {string} id
 * @property {string} label
 * @property {string} [placeholder]
 * @property {string} [hint]
 * @property {number} [max] 文字数の上限。無ければ type ごとの LIMITS
 */
/**
 * フォームに出す欄
 * @typedef {FieldBase & ({ type: "text" | "textarea" | "code" } | { type: "select" | "checks", options: string[] })} Field
 */
/**
 * フォームから外した欄。保存済みの報告の表示だけに使う
 * @typedef {{ id: string, label: string, type: Field["type"] }} RetiredField
 */
/**
 * @typedef {object} Form
 * @property {string} id
 * @property {string} label
 * @property {string} summary
 * @property {string} template .github/ISSUE_TEMPLATE のファイル名
 * @property {string} githubLabel
 * @property {string} prefix
 * @property {string} note
 * @property {Field[]} required
 * @property {Field[]} optional
 * @property {RetiredField[]} [retired]
 */
/** checks の欄は string[]、ほかは string */
/** @typedef {string | string[]} FieldValue */
/** @typedef {Record<string, FieldValue>} Fields */
/** @typedef {{ name: string, size: number, mime: string, group: FileGroup }} CheckedFile */

export const LIMITS = {
  maxFiles: 3,
  maxFileBytes: 10 * 1024 * 1024,
  maxTotalBytes: 20 * 1024 * 1024,
  text: 200,
  textarea: 5000,
  code: 20000,
  contact: 100,
  fileName: 200,
};

/** @type {Record<string, FileType>} */
export const FILE_TYPES = {
  png: { mime: "image/png", group: "image" },
  jpg: { mime: "image/jpeg", group: "image" },
  jpeg: { mime: "image/jpeg", group: "image" },
  webp: { mime: "image/webp", group: "image" },
  gif: { mime: "image/gif", group: "image" },
  mp4: { mime: "video/mp4", group: "video" },
  webm: { mime: "video/webm", group: "video" },
  log: { mime: "text/plain; charset=utf-8", group: "text" },
  txt: { mime: "text/plain; charset=utf-8", group: "text" },
  json: { mime: "application/json; charset=utf-8", group: "json" },
};

export const FILE_ACCEPT = Object.keys(FILE_TYPES)
  .map((ext) => "." + ext)
  .join(",");

/**
 * @param {unknown} name
 * @returns {FileType | null}
 */
export function fileTypeOf(name) {
  const ext = /\.([a-z0-9]+)$/i.exec(String(name || ""))?.[1];
  return ext ? FILE_TYPES[ext.toLowerCase()] || null : null;
}

const FRONTENDS = [
  "Windows (Meltype IME)",
  "Windows (Meltype キーボード)",
  "macOS",
  "Linux (fcitx5)",
  "Linux (IBus)",
  "分からない・まだ入れていない",
];
const OS_SIMPLE = ["Windows", "Mac", "Linux"];

/** @type {Field} */
const CONTACT = {
  id: "contact",
  label: "連絡先",
  type: "text",
  placeholder: "GitHub: @name / Discord: name",
  hint: "詳しく聞くために連絡してもよい場合だけ書いてください。メールアドレスでなくてもかまいません",
  max: LIMITS.contact,
};

/** @type {Field} */
const ENVIRONMENT = {
  id: "environment",
  label: "実行環境",
  type: "code",
  hint: "「Meltype」の最初のページの「不具合の報告・提案」の「実行環境」をそのまま貼ってください",
};

export const PRIVATE_FIELDS = ["contact", "log", "environment"];

/** @type {Form[]} */
export const FORMS = [
  {
    id: "bug",
    label: "不具合の報告",
    summary: "動作しない、応答しない、クラッシュする、表示がおかしいなど",
    template: "1-bug.yml",
    githubLabel: "bug",
    prefix: "不具合",
    note: "誤変換や日本語・英語の誤判定、変換候補の追加要望については、「変換・判定に関する報告」から報告してください。パスワードや個人情報など、公開したくない内容は含めないでください。ログに入力した文字列の一部が含まれる場合があるため、添付する前に内容を確認してください。",
    required: [
      {
        id: "actual",
        label: "不具合の内容",
        type: "textarea",
        placeholder:
          "Discord のメッセージ欄で kyouha と入力して Space を押すと、文字が消えます。本来は「今日は」に変換されるはずです。",
        hint: "使用していたアプリ、再現手順、実際の動作、期待する動作を記載してください。スクリーンショットや録画も添付できます。",
      },
      {
        id: "frontend",
        label: "OS・フロントエンド",
        type: "select",
        options: FRONTENDS,
      },
      {
        id: "version",
        label: "Meltype のバージョン",
        type: "text",
        placeholder: "1.9.0",
        hint: "「ばーじょん」と入力して変換すると確認できます。インストールできていない場合は「未インストール」と記載してください。",
      },
    ],
    optional: [
      ENVIRONMENT,
      {
        id: "log",
        label: "ログ",
        type: "code",
        hint: "設定「ファイルにログを書く」を ON にしてから操作し、「Meltype」→「打鍵数・ログ」→「ログ」→「コピー」。Windows の更新の不具合は %LOCALAPPDATA%\\Meltype\\update\\install.log の中身。見られて困る部分は消してから貼ってください",
      },
      CONTACT,
    ],
    // フォームから外した欄。保存済みの報告 (180 日で消える) の表示だけに使う
    retired: [
      { id: "os", label: "OS", type: "select" },
      { id: "app", label: "どのアプリで", type: "text" },
      { id: "steps", label: "何をしたら", type: "textarea" },
      { id: "expected", label: "どうなってほしかったか", type: "textarea" },
      { id: "frequency", label: "起きる頻度", type: "select" },
      { id: "mode", label: "使っていたモード (Windows)", type: "select" },
      { id: "os-detail", label: "OS の詳細", type: "text" },
    ],
  },
  {
    id: "misdetection",
    label: "変換・判定に関する報告",
    summary:
      "誤変換、日本語・英語の誤判定、変換候補の不足、辞書への語句の追加など",
    template: "2-misdetection.yml",
    githubLabel: "誤判定",
    prefix: "変換",
    note: "変換結果や日本語・英語の判定に関する問題、変換候補の追加要望を受け付けています。複数の事例をまとめて報告することもできます。パスワードや個人情報など、公開したくない内容は含めないでください。",
    required: [
      {
        id: "typed",
        label: "入力した文字列",
        type: "text",
        placeholder: "nihongowohanasu",
        hint: "変換前の文字列や、追加してほしい語句の読みを入力してください。",
      },
      {
        id: "expected",
        label: "期待する変換結果",
        type: "text",
        placeholder: "日本語を話す",
      },
    ],
    optional: [
      {
        id: "actual",
        label: "実際の変換結果",
        type: "text",
        placeholder: "にほんgoを話す",
        hint: "変換候補の追加要望の場合は省略できます。",
      },
      {
        id: "key",
        label: "問題が発生したタイミング",
        type: "select",
        options: [
          "Space (変換)",
          "Enter (確定)",
          "入力中",
          "句読点・記号の入力時",
          "その他",
        ],
      },
      {
        id: "zenzai",
        label: "Zenzai (zenz) の利用状況",
        type: "select",
        options: ["使っていない", "使っている", "分からない"],
        hint: "設定の「Zenzai を使う」が有効になっているか確認してください。",
      },
      {
        id: "context",
        label: "前後の文章",
        type: "textarea",
        hint: "前後の文章によって変換や判定の結果が変わる場合があります。",
      },
      {
        id: "app",
        label: "使用していたアプリ",
        type: "text",
        placeholder: "Visual Studio Code / Slack",
      },
      { id: "os", label: "OS", type: "select", options: OS_SIMPLE },
      {
        id: "version",
        label: "Meltype のバージョン",
        type: "text",
        placeholder: "1.9.0",
        hint: "「ばーじょん」と入力して変換すると確認できます。",
      },
      ENVIRONMENT,
      {
        id: "note",
        label: "補足・その他の事例",
        type: "textarea",
        placeholder: "しゃおみ → Xiaomi\nふぁーうぇい → Huawei",
        hint: "複数の事例や、追加してほしい語句の用途などがあれば記載してください。",
      },
      CONTACT,
    ],
    // 廃止した項目。保存済みの報告の表示にのみ使用する。
    retired: [{ id: "kind", label: "種類", type: "select" }],
  },
  {
    id: "dictionary",
    label: "辞書に足してほしい語",
    summary: "出ない変換候補・英字にしてほしい固有名詞・同音異義語",
    template: "3-dictionary.yml",
    githubLabel: "辞書",
    prefix: "辞書",
    note: "自分で辞書 (dictionaries/) を直して Pull Request を送ってもらうこともできます。",
    required: [
      {
        id: "kind",
        label: "種類",
        type: "select",
        options: [
          "カタカナで打ったときに英字の候補を出してほしい (しゃおみ → Xiaomi)",
          "ローマ字として読めても英字のままにしてほしい語 (固有名詞・英単語)",
          "変換の候補に出してほしい語 (同音異義語・新語)",
          "そのほか",
        ],
      },
      {
        id: "words",
        label: "語",
        type: "textarea",
        placeholder: "しゃおみ → Xiaomi\nふぁーうぇい → Huawei",
        hint: "1 行に 1 語。「読み → 出してほしい語」の形で書いてください",
      },
    ],
    optional: [
      {
        id: "note",
        label: "補足",
        type: "textarea",
        hint: "どんなときに使う語か など",
      },
      CONTACT,
    ],
  },
  {
    id: "idea",
    label: "改善・機能の提案",
    summary: "こうなったら使いやすい、こんな機能がほしい",
    template: "4-idea.yml",
    githubLabel: "提案",
    prefix: "提案",
    note: "今は不具合の修正と判定・変換の精度を優先しているため、すぐには入れられないことがあります。",
    required: [
      {
        id: "problem",
        label: "困っていること",
        type: "textarea",
        placeholder: "Discord で絵文字を打つとき、毎回 : を打つのが面倒",
        hint: "どんな場面で、何が不便か",
      },
      {
        id: "idea",
        label: "こうなってほしい",
        type: "textarea",
        hint: "具体例があれば書いてください",
      },
      {
        id: "version",
        label: "Meltype のバージョン",
        type: "text",
        placeholder: "1.4.0",
        hint: "「ばーじょん」と打って変換すると、候補に出ます。インストールできていないときは「未インストール」と書いてください",
      },
    ],
    optional: [CONTACT],
    // フォームから外した欄。保存済みの報告 (180 日で消える) の表示だけに使う
    retired: [
      { id: "examples", label: "具体例", type: "textarea" },
      { id: "os", label: "対象の OS", type: "checks" },
    ],
  },
];

/**
 * @param {unknown} id
 * @returns {Form | null}
 */
export function formById(id) {
  return FORMS.find((form) => form.id === id) || null;
}

/**
 * @param {unknown} template
 * @returns {Form | null}
 */
export function formByTemplate(template) {
  const name = String(template || "").toLowerCase();
  return FORMS.find((form) => form.template === name) || null;
}

/** @param {Field} field */
export function maxLength(field) {
  return (
    field.max ||
    LIMITS[
      field.type === "select" || field.type === "checks" ? "text" : field.type
    ] ||
    LIMITS.text
  );
}

/**
 * @param {Field} field
 * @param {unknown} raw
 * @returns {FieldValue}
 */
function cleanValue(field, raw) {
  if (field.type === "checks") {
    const list = Array.isArray(raw)
      ? raw
      : raw == null || raw === ""
        ? []
        : [raw];
    return field.options.filter((option) => list.includes(option));
  }
  if (raw == null) return "";
  const text = String(raw).replace(/\r\n?/g, "\n");
  return field.type === "code" ? text.replace(/\s+$/, "") : text.trim();
}

/** @param {FieldValue} value */
function isEmpty(value) {
  return Array.isArray(value) ? value.length === 0 : value === "";
}

/**
 * @param {Form} form
 * @param {unknown} input
 * @returns {{ errors: Record<string, string>, fields: Fields }}
 */
export function validateFields(form, input) {
  /** @type {Record<string, string>} */
  const errors = {};
  /** @type {Fields} */
  const fields = {};
  /** @type {Map<string, unknown>} */
  const source = new Map(
    input && typeof input === "object" ? Object.entries(input) : [],
  );
  for (const { field, required } of [
    ...form.required.map((f) => ({ field: f, required: true })),
    ...form.optional.map((f) => ({ field: f, required: false })),
  ]) {
    const value = cleanValue(field, source.get(field.id));
    if (isEmpty(value)) {
      if (required)
        errors[field.id] =
          field.type === "select" ? "選んでください" : "書いてください";
      continue;
    }
    if (
      field.type === "select" &&
      (typeof value !== "string" || !field.options.includes(value))
    ) {
      errors[field.id] = "選択肢から選んでください";
      continue;
    }
    if (typeof value === "string" && value.length > maxLength(field)) {
      errors[field.id] =
        `${maxLength(field).toLocaleString("ja-JP")} 文字までです`;
      continue;
    }
    fields[field.id] = value;
  }
  return { errors, fields };
}

/**
 * @param {unknown} files
 * @returns {{ error: string, files?: undefined } | { files: CheckedFile[], error?: undefined }}
 */
export function validateFiles(files) {
  /** @type {readonly ({ name?: unknown, size?: unknown } | null | undefined)[]} */
  const list = Array.isArray(files) ? files : [];
  if (list.length > LIMITS.maxFiles)
    return { error: `添付は ${LIMITS.maxFiles} ファイルまでです` };
  let total = 0;
  const clean = [];
  for (const file of list) {
    const name = String((file && file.name) || "")
      .replace(/[\u0000-\u001f\u007f\\/]/g, "_")
      .slice(0, LIMITS.fileName);
    const size = Number(file && file.size);
    const type = fileTypeOf(name);
    if (!name || !type)
      return {
        error: `${name || "名前のないファイル"} は添付できない種類です`,
      };
    if (!Number.isSafeInteger(size) || size <= 0)
      return { error: `${name} は空のファイルです` };
    if (size > LIMITS.maxFileBytes)
      return {
        error: `${name} は大きすぎます (1 ファイル ${formatBytes(LIMITS.maxFileBytes)} まで)`,
      };
    total += size;
    clean.push({ name, size, mime: type.mime, group: type.group });
  }
  if (total > LIMITS.maxTotalBytes)
    return {
      error: `添付は合計 ${formatBytes(LIMITS.maxTotalBytes)} までです`,
    };
  return { files: clean };
}

/**
 * @param {FieldValue | undefined} text
 * @param {number} [length]
 */
function firstLine(text, length = 60) {
  const line =
    String(text || "")
      .split("\n")
      .find((l) => l.trim()) || "";
  const trimmed = line.trim();
  return trimmed.length > length ? trimmed.slice(0, length - 1) + "…" : trimmed;
}

/**
 * @param {Form} form
 * @param {Fields} fields
 */
export function titleFor(form, fields) {
  switch (form.id) {
    case "bug":
      return `[${form.prefix}] ${firstLine(fields.actual)}`;
      case "misdetection": {
       const typed = firstLine(fields.typed, 40);
       const actual = firstLine(fields.actual, 30);
       const expected = firstLine(fields.expected, 30);
      return actual
        ? `[${form.prefix}] ${typed} → ${actual} (期待: ${expected})`
        : `[${form.prefix}] ${typed} → ${expected}`;
    }
    case "dictionary": {
      const lines = String(fields.words || "")
        .split("\n")
        .filter((l) => l.trim());
      return `[${form.prefix}] ${firstLine(lines[0])}${lines.length > 1 ? ` ほか ${lines.length - 1} 語` : ""}`;
    }
    default:
      return `[${form.prefix}] ${firstLine(fields.problem)}`;
  }
}

/**
 * @param {Form} form
 * @param {Fields} fields
 */
export function privateLabels(form, fields) {
  return [...form.required, ...form.optional]
    .filter((field) => {
      const value = fields[field.id];
      return (
        PRIVATE_FIELDS.includes(field.id) && value != null && !isEmpty(value)
      );
    })
    .map((field) => field.label);
}

/**
 * @param {Form} form
 * @param {Fields} fields
 */
export function toMarkdown(form, fields) {
  const parts = [];
  for (const field of [
    ...form.required,
    ...form.optional,
    ...(form.retired ?? []),
  ]) {
    if (PRIVATE_FIELDS.includes(field.id)) continue;
    const value = fields[field.id];
    if (value == null || isEmpty(value)) continue;
    const body = Array.isArray(value)
      ? value.join(", ")
      : field.type === "code"
        ? "```text\n" + value + "\n```"
        : value;
    parts.push(`### ${field.label}\n\n${body}`);
  }
  return parts.join("\n\n");
}

// Issue の本文。ダッシュボードの下書きの表示と、Worker が作る Issue の本文の両方に使う
/**
 * @param {Form} form
 * @param {{ id: number, created_at: number, fields: Fields, attachments: { name: string, size: number, uploaded_at: number | null }[] }} report created_at は UNIX 秒
 * @param {string} origin 報告ダッシュボードのオリジン
 */
export function issueBody(form, report, origin) {
  // 素の #番号 は GitHub が同じリポジトリの Issue へのリンクにするので、報告はダッシュボードへのリンクで書く
  const link = `[報告ダッシュボードの #${report.id}](${origin}/dashboard/?id=${report.id})`;
  const lines = [toMarkdown(form, report.fields)];
  const files = report.attachments.filter((a) => a.uploaded_at);
  if (files.length)
    lines.push(
      `### 添付\n\n${files.map((a) => `- ${a.name} (${formatBytes(a.size)})`).join("\n")}\n\n添付は${link}にあります。`,
    );
  const hidden = privateLabels(form, report.fields);
  if (hidden.length)
    lines.push(
      `${hidden.join("・")}は公開しないため載せていません。${link}にあります。`,
    );
  const jst = new Date((report.created_at + 9 * 60 * 60) * 1000)
    .toISOString()
    .slice(0, 16)
    .replace("T", " ");
  lines.push(`---\n報告フォームから (${link}、${jst} JST)`);
  return lines.join("\n\n");
}

/** @param {number} bytes */
export function formatBytes(bytes) {
  if (bytes >= 1024 * 1024)
    return `${(bytes / 1024 / 1024).toFixed(bytes >= 10 * 1024 * 1024 ? 0 : 1)} MB`;
  if (bytes >= 1024) return `${Math.round(bytes / 1024)} KB`;
  return `${bytes} B`;
}
