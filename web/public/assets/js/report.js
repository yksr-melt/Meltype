/* SPDX-License-Identifier: GPL-3.0-or-later */
/* Copyright (C) 2026 Meltype Contributors */

import {
  HttpError,
  errorMessage,
  escapeHtml,
  getJson,
  icon,
  initHeader,
  requireElement,
} from "./common.js";
import {
  FILE_ACCEPT,
  FORMS,
  LIMITS,
  fileTypeOf,
  formById,
  formByTemplate,
  formatBytes,
  maxLength,
  validateFields,
} from "./report-schema.js";
/** @import { Field, FieldValue, FileGroup, FileType, Form } from "./report-schema.js" */

const DRAFT_KEY = "meltype-report-draft";
/** @type {Record<string, string>} */
const FORM_ICONS = {
  bug: "bug",
  misdetection: "wand",
  dictionary: "book",
  idea: "sparkle",
};
/** @type {Record<FileGroup, string>} */
const GROUP_ICONS = {
  image: "image",
  video: "video",
  text: "file",
  json: "braces",
};

// スクリーンショットを貼り付けたときの File は名前に拡張子が無いので、MIME から付ける
/** @type {Record<string, string>} */
const IMAGE_EXTENSIONS = {
  "image/png": "png",
  "image/jpeg": "jpg",
  "image/webp": "webp",
  "image/gif": "gif",
};

const root = requireElement("[data-report]", HTMLElement);
const formElement = requireElement("[data-form]", HTMLFormElement, root);
const picker = requireElement("[data-picker]", HTMLElement, root);
const body = requireElement("[data-form-body]", HTMLElement, root);
const note = requireElement("[data-form-note]", HTMLElement, root);
const requiredBox = requireElement("[data-required]", HTMLElement, root);
const optionalBox = requireElement("[data-optional]", HTMLElement, root);
const fileInput = requireElement("[data-file-input]", HTMLInputElement, root);
const dropzone = requireElement("[data-dropzone]", HTMLElement, root);
const fileList = requireElement("[data-file-list]", HTMLElement, root);
const filesTotal = requireElement("[data-files-total]", HTMLElement, root);
const filesError = requireElement("[data-files-error]", HTMLElement, root);
const submitButton = requireElement("[data-submit]", HTMLButtonElement, root);
const status = requireElement("[data-status]", HTMLElement, root);
const done = requireElement("[data-done]", HTMLElement, root);
const trap = requireElement("[data-trap]", HTMLInputElement, root);
const startedAt = performance.now();

/**
 * @typedef {object} FileEntry
 * @property {File} file
 * @property {FileType} type
 * @property {HTMLElement} [element] renderFiles が作る一覧の行
 * @property {string} [url] サムネイルの object URL
 */

/** @type {{ form: Form | null, values: Record<string, FieldValue>, files: FileEntry[], sending: boolean }} */
const state = { form: null, values: {}, files: [], sending: false };

/** @param {Record<string, FieldValue>} values */

function migrateDictionaryValues(values) {
  const words = typeof values.words === "string" ? values.words : "";
  const [first = "", ...rest] = words.split(/\r?\n/);
  const [typed = "", ...expected] = first.split("→");

  values.typed ||= typed.trim();
  values.expected ||= expected.join("→").trim();
  values.note = [values.kind, ...rest, values.note].filter(Boolean).join("\n");

  delete values.words;
  delete values.kind;
}

function loadDraft() {
  try {
    const draft = JSON.parse(sessionStorage.getItem(DRAFT_KEY) || "null");
    if (draft && typeof draft === "object") {
      state.values = draft.values || {};
      if (draft.form === "dictionary") {
        migrateDictionaryValues(state.values);
        return "misdetection";
      }
      return draft.form || null;
    }
  } catch {
    return null;
  }
  return null;
}

function saveDraft() {
  try {
    sessionStorage.setItem(
      DRAFT_KEY,
      JSON.stringify({
        form: state.form && state.form.id,
        values: state.values,
      }),
    );
  } catch {
    return;
  }
}

function clearDraft() {
  try {
    sessionStorage.removeItem(DRAFT_KEY);
  } catch {
    return;
  }
}

/**
 * @param {string[]} options
 * @param {string} value
 */
function matchOption(options, value) {
  if (!value) return "";
  if (options.includes(value)) return value;
  const lower = value.toLowerCase();
  return (
    options.find((option) => option.toLowerCase().startsWith(lower)) ||
    options.find((option) =>
      lower.startsWith(option.toLowerCase().split(" ")[0] ?? ""),
    ) ||
    ""
  );
}

function applyQuery() {
  const params = new URLSearchParams(location.search);
  const form =
    formById(params.get("form")) || formByTemplate(params.get("template"));
  for (const [key, value] of params) {
    if (key === "form" || key === "template" || !value) continue;
    state.values[key] = value;
  }
  if (form?.id === "dictionary") {
    migrateDictionaryValues(state.values);
    return "misdetection";
  }
  return form?.id ?? null;
}

function renderPicker() {
  picker.insertAdjacentHTML(
    "beforeend",
    FORMS.filter((form) => form.id !== "dictionary")
      .map((form) => {
        return `<label class="form-option card">
        <input type="radio" name="form" value="${form.id}">
        ${icon(FORM_ICONS[form.id] ?? "")}
        <b>${escapeHtml(form.label)}</b>
        <small>${escapeHtml(form.summary)}</small>
      </label>`;
      })
      .join(""),
  );
  picker.addEventListener("change", (event) => {
    const target = event.target;
    if (target instanceof HTMLInputElement && target.name === "form")
      selectForm(target.value, true);
  });
}

/**
 * @param {Field} field
 * @param {boolean} required
 */
function fieldHtml(field, required) {
  const id = `f-${field.id}`;
  const wide =
    field.type === "textarea" ||
    field.type === "code" ||
    field.type === "checks";
  const hint = field.hint
    ? `<span class="hint" id="${id}-hint">${escapeHtml(field.hint)}</span>`
    : "";
  const describedBy = [field.hint ? `${id}-hint` : "", `${id}-error`]
    .filter(Boolean)
    .join(" ");
  const common = `id="${id}" name="${field.id}" aria-describedby="${describedBy}"${required ? ' aria-required="true"' : ""}`;
  const placeholder = field.placeholder
    ? ` placeholder="${escapeHtml(field.placeholder)}"`
    : "";
  let control = "";
  let counter = "";
  if (field.type === "select") {
    control = `<select class="select" ${common}><option value="">選んでください</option>${field.options.map((o) => `<option>${escapeHtml(o)}</option>`).join("")}</select>`;
  } else if (field.type === "checks") {
    control = `<div class="checks">${field.options
      .map(
        (o, i) =>
          `<label class="check"><input type="checkbox" name="${field.id}" value="${escapeHtml(o)}" id="${id}-${i}">${escapeHtml(o)}</label>`,
      )
      .join("")}</div>`;
    return `<div class="field is-wide" data-field="${field.id}"><fieldset aria-describedby="${describedBy}"><legend>${escapeHtml(field.label)}</legend>${hint}${control}</fieldset><span class="field-error" id="${id}-error"></span></div>`;
  } else if (field.type === "text") {
    control = `<input class="input" type="text" autocomplete="off" ${common}${placeholder}>`;
  } else {
    control = `<textarea class="textarea${field.type === "code" ? " is-code" : ""}" ${common}${placeholder}${field.type === "code" ? ' spellcheck="false" wrap="off"' : ""} rows="${field.type === "code" ? 6 : 4}"></textarea>`;
    counter = `<span class="counter" data-counter="${field.id}"></span>`;
  }
  return `<div class="field${wide ? " is-wide" : ""}" data-field="${field.id}">
    <label for="${id}">${escapeHtml(field.label)}${required ? '<span class="req">必須</span>' : ""}</label>
    ${wide ? hint + control : control + hint}${counter}
    <span class="field-error" id="${id}-error"></span>
  </div>`;
}

/** @param {string} fieldId */
function checkboxesOf(fieldId, checkedOnly = false) {
  return [
    ...formElement.querySelectorAll(
      `input[name="${fieldId}"]${checkedOnly ? ":checked" : ""}`,
    ),
  ].filter((box) => box instanceof HTMLInputElement);
}

/** @param {Field} field */
function controlOf(field) {
  const element = formElement.querySelector(`#f-${field.id}`);
  return element instanceof HTMLInputElement ||
    element instanceof HTMLSelectElement ||
    element instanceof HTMLTextAreaElement
    ? element
    : null;
}

/** @param {Form} form */
function fillValues(form) {
  for (const field of [...form.required, ...form.optional]) {
    const value = state.values[field.id];
    if (value == null) continue;
    if (field.type === "checks") {
      const list = Array.isArray(value) ? value : String(value).split(",");
      checkboxesOf(field.id).forEach(
        (box) => (box.checked = list.includes(box.value)),
      );
      continue;
    }
    const control = controlOf(field);
    if (!control) throw new Error(`#f-${field.id} がありません`);
    control.value =
      field.type === "select"
        ? matchOption(field.options, String(value))
        : String(value);
  }
  updateCounters();
}

/**
 * @param {string} id
 * @param {boolean} focus
 */
function selectForm(id, focus) {
  const form = formById(id === "dictionary" ? "misdetection" : id);
  if (!form) return;
  state.form = form;
  const radio = picker.querySelector(`input[value="${id}"]`);
  if (radio instanceof HTMLInputElement) radio.checked = true;
  note.innerHTML = `${icon("info")}<span>${escapeHtml(form.note)}</span>`;
  requiredBox.innerHTML = form.required
    .map((field) => fieldHtml(field, true))
    .join("");
  optionalBox.innerHTML = form.optional
    .map((field) => fieldHtml(field, false))
    .join("");
  body.hidden = false;
  fillValues(form);
  saveDraft();
  if (focus) {
    const first = requiredBox.querySelector("input, select, textarea");
    body.scrollIntoView({ behavior: "smooth", block: "start" });
    if (first instanceof HTMLElement)
      setTimeout(() => first.focus({ preventScroll: true }), 350);
  }
}

/**
 * @param {Field} field
 * @returns {FieldValue}
 */
function readValue(field) {
  if (field.type === "checks")
    return checkboxesOf(field.id, true).map((box) => box.value);
  const element = controlOf(field);
  return element ? element.value : "";
}

/** @param {Form} form */
function collect(form) {
  /** @type {Record<string, FieldValue>} */
  const values = {};
  for (const field of [...form.required, ...form.optional])
    values[field.id] = readValue(field);
  return values;
}

function updateCounters() {
  const form = state.form;
  if (!form) return;
  formElement.querySelectorAll("[data-counter]").forEach((counter) => {
    if (!(counter instanceof HTMLElement)) return;
    const field = [...form.required, ...form.optional].find(
      (f) => f.id === counter.dataset.counter,
    );
    if (!field) throw new Error(`${counter.dataset.counter} の欄がありません`);
    const length = readValue(field).length;
    const max = maxLength(field);
    counter.textContent =
      length > max * 0.6
        ? `${length.toLocaleString("ja-JP")} / ${max.toLocaleString("ja-JP")}`
        : "";
    counter.classList.toggle("is-over", length > max);
  });
}

/** @param {Record<string, string>} errors */
function showErrors(errors) {
  formElement.querySelectorAll("[data-field]").forEach((element) => {
    if (!(element instanceof HTMLElement)) return;
    const message = errors[element.dataset.field ?? ""];
    element.classList.toggle("is-invalid", Boolean(message));
    const target = requireElement(".field-error", HTMLElement, element);
    target.textContent = message || "";
    const control = element.querySelector(
      "input:not([type=checkbox]), select, textarea",
    );
    if (control)
      control.setAttribute("aria-invalid", message ? "true" : "false");
  });
}

/** @param {string} fieldId */
function validateOne(fieldId) {
  if (!state.form) return;
  const { errors } = validateFields(state.form, collect(state.form));
  const element = formElement.querySelector(`[data-field="${fieldId}"]`);
  if (!element || !element.classList.contains("is-invalid")) return;
  const message = errors[fieldId];
  element.classList.toggle("is-invalid", Boolean(message));
  requireElement(".field-error", HTMLElement, element).textContent =
    message || "";
}

/** @param {Event} event */
function onInput(event) {
  const target = event.target;
  if (
    !(
      target instanceof HTMLInputElement ||
      target instanceof HTMLSelectElement ||
      target instanceof HTMLTextAreaElement
    )
  )
    return;
  const name = target.name;
  if (!name || !state.form || name === "form" || name === "website") return;
  const field = [...state.form.required, ...state.form.optional].find(
    (f) => f.id === name,
  );
  if (!field) return;
  state.values[name] = readValue(field);
  saveDraft();
  updateCounters();
  validateOne(name);
}

/**
 * @param {string} kind
 * @param {string} message
 */
function setStatus(kind, message) {
  status.innerHTML = message
    ? `<p class="callout is-${kind}">${icon(kind === "danger" ? "alert" : "info")}<span>${escapeHtml(message)}</span></p>`
    : "";
}

function fileRules() {
  requireElement("[data-file-rules]", HTMLElement, root).textContent =
    `画像 (PNG・JPEG・WebP・GIF)・動画 (MP4・WebM)・ログ (.log・.txt)・設定 (.json)。${LIMITS.maxFiles} ファイル・1 ファイル ${formatBytes(LIMITS.maxFileBytes)}・合計 ${formatBytes(LIMITS.maxTotalBytes)} まで`;
  fileInput.accept = FILE_ACCEPT;
}

function totalSize() {
  return state.files.reduce((sum, entry) => sum + entry.file.size, 0);
}

function renderFiles() {
  fileList.innerHTML = "";
  for (const entry of state.files) {
    const item = document.createElement("li");
    item.className = "file-item";
    entry.element = item;
    const thumb = document.createElement("span");
    thumb.className = "file-thumb";
    if (entry.type.group === "image" || entry.type.group === "video") {
      entry.url ||= URL.createObjectURL(entry.file);
      const media =
        entry.type.group === "image"
          ? document.createElement("img")
          : document.createElement("video");
      media.src = entry.url;
      if (media instanceof HTMLVideoElement) media.muted = true;
      else media.alt = "";
      thumb.append(media);
    } else {
      thumb.innerHTML = icon(GROUP_ICONS[entry.type.group]);
    }
    const meta = document.createElement("span");
    meta.className = "file-meta";
    meta.innerHTML = `<b>${escapeHtml(entry.file.name)}</b><small>${formatBytes(entry.file.size)}</small><span class="file-progress" hidden><span></span></span>`;
    const remove = document.createElement("button");
    remove.type = "button";
    remove.className = "icon-btn";
    remove.innerHTML = `${icon("trash")}<span class="sr-only">${escapeHtml(entry.file.name)} を外す</span>`;
    remove.addEventListener("click", () => {
      if (state.sending) return;
      if (entry.url) URL.revokeObjectURL(entry.url);
      state.files = state.files.filter((e) => e !== entry);
      renderFiles();
    });
    item.append(thumb, meta, remove);
    fileList.append(item);
  }
  filesTotal.textContent = state.files.length
    ? `${state.files.length} / ${LIMITS.maxFiles} ファイル・${formatBytes(totalSize())} / ${formatBytes(LIMITS.maxTotalBytes)}`
    : "";
}

/** @param {File[]} list */
function addFiles(list) {
  // 添付を受け付けていないとき (R2 が無い) は何もしない
  if (root.hasAttribute("data-no-attachments")) return;
  /** @type {string[]} */
  const problems = [];
  for (const original of list) {
    let file = original;
    if (!fileTypeOf(file.name) && file.type.startsWith("image/")) {
      const ext = IMAGE_EXTENSIONS[file.type];
      if (ext)
        file = new File(
          [file],
          `screenshot-${new Date().toISOString().replace(/[-:T]/g, "").slice(0, 14)}.${ext}`,
          { type: file.type },
        );
    }
    const type = fileTypeOf(file.name);
    if (!type) {
      problems.push(`${file.name} は添付できない種類です`);
      continue;
    }
    if (file.size === 0) {
      problems.push(`${file.name} は空のファイルです`);
      continue;
    }
    if (file.size > LIMITS.maxFileBytes) {
      problems.push(
        `${file.name} は大きすぎます (1 ファイル ${formatBytes(LIMITS.maxFileBytes)} まで)`,
      );
      continue;
    }
    if (state.files.length >= LIMITS.maxFiles) {
      problems.push(`添付は ${LIMITS.maxFiles} ファイルまでです`);
      break;
    }
    if (totalSize() + file.size > LIMITS.maxTotalBytes) {
      problems.push(
        `${file.name} を足すと合計 ${formatBytes(LIMITS.maxTotalBytes)} を超えます`,
      );
      continue;
    }
    state.files.push({ file, type });
  }
  filesError.textContent = problems.join("。");
  filesError.style.display = problems.length ? "block" : "";
  renderFiles();
}

function initFiles() {
  fileRules();
  fileInput.addEventListener("change", () => {
    addFiles([...(fileInput.files ?? [])]);
    fileInput.value = "";
  });
  ["dragenter", "dragover"].forEach((type) =>
    dropzone.addEventListener(type, (event) => {
      event.preventDefault();
      dropzone.classList.add("is-over");
    }),
  );
  ["dragleave", "drop"].forEach((type) =>
    dropzone.addEventListener(type, () => dropzone.classList.remove("is-over")),
  );
  dropzone.addEventListener("drop", (event) => {
    event.preventDefault();
    if (event.dataTransfer && event.dataTransfer.files.length)
      addFiles([...event.dataTransfer.files]);
  });
  document.addEventListener("paste", (event) => {
    if (!state.form || state.sending) return;
    const files = [...(event.clipboardData ? event.clipboardData.files : [])];
    if (!files.length) return;
    event.preventDefault();
    addFiles(files);
    dropzone.scrollIntoView({ behavior: "smooth", block: "center" });
  });
}

/**
 * @param {number} id
 * @param {string | null} token
 * @param {number} index
 * @param {FileEntry} entry
 * @returns {Promise<void>}
 */
function uploadOne(id, token, index, entry) {
  return new Promise((resolve, reject) => {
    const element = entry.element;
    if (!element) throw new Error(`${entry.file.name} の行がありません`);
    const progress = requireElement(".file-progress", HTMLElement, element);
    const bar = progress.firstElementChild;
    if (!(bar instanceof HTMLElement))
      throw new Error(".file-progress の中のバーがありません");
    progress.hidden = false;
    element.classList.remove("is-error");
    const request = new XMLHttpRequest();
    request.open("PUT", `/api/reports/${id}/files/${index}`);
    request.setRequestHeader("Authorization", `Bearer ${token}`);
    request.setRequestHeader("Content-Type", "application/octet-stream");
    request.upload.addEventListener("progress", (event) => {
      if (event.lengthComputable)
        bar.style.width = `${Math.round((event.loaded / event.total) * 100)}%`;
    });
    request.addEventListener("load", () => {
      if (request.status >= 200 && request.status < 300) {
        bar.style.width = "100%";
        element.classList.add("is-done");
        resolve();
      } else {
        let message = `送れませんでした (${request.status})`;
        try {
          message = JSON.parse(request.responseText).error || message;
        } catch {
          message = `送れませんでした (${request.status})`;
        }
        element.classList.add("is-error");
        reject(new Error(message));
      }
    });
    request.addEventListener("error", () => {
      element.classList.add("is-error");
      reject(new Error("通信が切れました"));
    });
    request.send(entry.file);
  });
}

/** @param {CreatedReport} result */
async function uploadAll(result) {
  const failed = [];
  for (const [index, entry] of state.files.entries()) {
    /** @type {Error | null} */
    let lastError = null;
    for (let attempt = 0; attempt < 2; attempt++) {
      try {
        await uploadOne(result.id, result.uploadToken, index, entry);
        lastError = null;
        break;
      } catch (e) {
        lastError = e instanceof Error ? e : new Error(String(e));
      }
    }
    if (lastError) failed.push(`${entry.file.name}: ${lastError.message}`);
  }
  return failed;
}

function turnstileToken() {
  const input = formElement.querySelector('[name="cf-turnstile-response"]');
  return input instanceof HTMLInputElement ? input.value : "";
}

function resetTurnstile() {
  // Turnstile のスクリプト (report/index.html) が読み込まれていれば window.turnstile がある
  /** @type {Window & { turnstile?: { reset(): void } }} */
  const win = window;
  if (win.turnstile) win.turnstile.reset();
}

/** @param {number | undefined} seconds */
function retryText(seconds) {
  if (!seconds) return "";
  const minutes = Math.ceil(seconds / 60);
  return minutes >= 60
    ? `(あと約 ${Math.ceil(minutes / 60)} 時間)`
    : `(あと約 ${minutes} 分)`;
}

/** @typedef {{ id: number, uploadToken: string | null }} CreatedReport */

/** @param {SubmitEvent} event */
async function submit(event) {
  event.preventDefault();
  const form = state.form;
  if (state.sending || !form) return;
  const values = collect(form);
  const { errors } = validateFields(form, values);
  showErrors(errors);
  if (Object.keys(errors).length) {
    setStatus(
      "danger",
      "書いていない欄があります。赤く示した欄を確かめてください",
    );
    const first = formElement.querySelector(
      ".is-invalid input, .is-invalid select, .is-invalid textarea",
    );
    if (first instanceof HTMLElement) first.focus();
    return;
  }
  state.sending = true;
  submitButton.disabled = true;
  setStatus(
    "info",
    state.files.length
      ? "送っています。添付の大きさによっては少し時間がかかります"
      : "送っています",
  );
  try {
    /** @type {CreatedReport} */
    const result = await getJson("/api/reports", {
      method: "POST",
      headers: { "content-type": "application/json" },
      body: JSON.stringify({
        form: form.id,
        fields: values,
        files: state.files.map((entry) => ({
          name: entry.file.name,
          size: entry.file.size,
        })),
        website: trap.value,
        elapsed: Math.round(performance.now() - startedAt),
        turnstile: turnstileToken(),
      }),
    });
    const failed = state.files.length ? await uploadAll(result) : [];
    finish(result, failed);
  } catch (e) {
    state.sending = false;
    submitButton.disabled = false;
    resetTurnstile();
    const errorBody = e instanceof HttpError ? e.body : null;
    if (errorBody && errorBody.fields) showErrors(errorBody.fields);
    if (errorBody && errorBody.files) {
      filesError.textContent = errorBody.files;
      filesError.style.display = "block";
    }
    const retry =
      e instanceof HttpError && e.status === 429 && errorBody
        ? ` ${retryText(errorBody.retryAfter)}`
        : "";
    setStatus("danger", `${errorMessage(e)}${retry}`);
  }
}

/**
 * @param {CreatedReport} result
 * @param {string[]} failed
 */
function finish(result, failed) {
  state.sending = false;
  clearDraft();
  formElement.hidden = true;
  done.hidden = false;
  requireElement("[data-receipt]", HTMLElement, done).textContent =
    `#${result.id}`;
  requireElement("[data-done-files]", HTMLElement, done).textContent =
    failed.length
      ? `添付のうち ${failed.length} 件が届きませんでした (${failed.join("、")})。受付番号を書いて Discord か GitHub で送ってもらえると助かります。`
      : state.files.length
        ? `添付 ${state.files.length} 件も届きました。`
        : "";
  done.focus();
  done.scrollIntoView({ behavior: "smooth", block: "center" });
}

function reset() {
  state.files.forEach((entry) => entry.url && URL.revokeObjectURL(entry.url));
  state.files = [];
  /** @type {Record<string, FieldValue>} */
  const keep = {};
  for (const key of ["os", "frontend", "version", "environment", "contact"]) {
    const value = state.values[key];
    if (value) keep[key] = value;
  }
  state.values = keep;
  renderFiles();
  setStatus("", "");
  submitButton.disabled = false;
  done.hidden = true;
  formElement.hidden = false;
  resetTurnstile();
  if (state.form) selectForm(state.form.id, false);
  picker.scrollIntoView({ behavior: "smooth", block: "start" });
}

initHeader();
renderPicker();
initFiles();
const draftForm = loadDraft();
const queryForm = applyQuery();
const initial = queryForm || draftForm;
if (initial) selectForm(initial, false);
formElement.addEventListener("input", onInput);
formElement.addEventListener("change", onInput);
formElement.addEventListener("submit", submit);
requireElement("[data-again]", HTMLElement, done).addEventListener(
  "click",
  reset,
);
