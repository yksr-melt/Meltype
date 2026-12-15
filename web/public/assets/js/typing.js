/* SPDX-License-Identifier: GPL-3.0-or-later */
/* Copyright (C) 2026 Meltype Contributors */

// タイピング (/typing/)。誰でも遊べ、打った記録は調査に同意した人だけが送る。
// 決まり: 同意するまでは打鍵をどこにも送らない (打った記録はこのページのメモリーにだけ置く)。
// 決まり: 送るのは打鍵だけ。画面に出す打った文字も、打鍵から組み立てる (typing-check.js の replay。Backspace は Meltype と同じく日本語なら 1 音消す)。
import {
  HttpError,
  at,
  detectOs,
  errorMessage,
  escapeHtml,
  getJson,
  icon,
  initHeader,
  requireElement,
} from "./common.js";
import { align, toRomaji } from "./romaji.js";
import {
  TYPING_VERSION,
  compare,
  previewKana,
  replay,
  suspicious,
} from "./typing-check.js";
import { CONSENT_VERSION } from "./typing-consent.js";
import { KINDS, SENTENCES } from "./typing-sentences.js";

/** @import { Keystroke } from "./typing-check.js" */
/** @typedef {(typeof SENTENCES)[number]} Sentence */
/**
 * @typedef {object} Trial
 * @property {Keystroke[]} keys
 * @property {Map<string, number>} open 押したまま離していないキーの code から keys の位置
 * @property {number | null} startedAt 最初の打鍵の performance.now()
 * @property {boolean} ime
 */
/** @typedef {{ sentence: Sentence, keys: Keystroke[], duration: number }} Entry */
/** @typedef {Entry[] & { sent?: boolean }} Round */
/** @typedef {{ id: string, token: string, consent: number }} Session */
/** @typedef {{ session: Session | null, past: string[], done: string[], auto: boolean, kind: string }} Saved */
/**
 * Cloudflare Turnstile の API のうち使う分
 * @typedef {object} Turnstile
 * @property {(element: HTMLElement, options: { sitekey?: string, action: string }) => string | undefined} render
 * @property {(widget?: string) => void} reset
 * @property {(widget?: string) => string | undefined} getResponse
 */

const STORAGE_KEY = "meltype-typing";
const ROUND = 10;
// 全部の種類の文を混ぜて出す選択肢。種類の id (sentences/ のファイル名の [a-z]+) と重ならない値にしている
const ALL_KINDS = "*";

const root = requireElement("[data-typing]", HTMLElement);
/**
 * @overload
 * @param {string} name
 * @returns {HTMLElement}
 */
/**
 * @template {Element} T
 * @overload
 * @param {string} name
 * @param {{ new (): T, prototype: T }} type
 * @returns {T}
 */
/**
 * @param {string} name
 * @param {{ new (): Element, prototype: Element }} [type]
 */
function $(name, type = HTMLElement) {
  return requireElement(`[data-${name}]`, type, root);
}
const intro = $("intro", HTMLFormElement);
const play = $("play");
const result = $("result");
const board = $("board");
const sendForm = $("send", HTMLFormElement);
const autoInput = $("auto", HTMLInputElement);

// 覚えること: いま使える参加 (session)、同意文が変わる前の参加のトークン (past。送った記録を消せるように残す)、
// 打った文の id (done)、続けて送るか (auto)、文の種類 (kind)。
/** @type {Saved} */
const defaults = {
  session: null,
  past: [],
  done: [],
  auto: true,
  kind: ALL_KINDS,
};
// 保存を拒否された場合だけ、ページを開いているあいだはメモリーに置く。
/** @type {Saved | undefined} */
let temporary;

/** @returns {Saved} */
function load() {
  if (temporary) return temporary;
  let stored;
  try {
    stored = localStorage.getItem(STORAGE_KEY);
  } catch {
    return (temporary = defaults);
  }
  try {
    const saved = stored === null ? null : JSON.parse(stored);
    if (saved && Array.isArray(saved.done)) return { ...defaults, ...saved };
  } catch {
    /* 壊れた保存内容は初めから */
  }
  return defaults;
}

/** @param {Partial<Saved>} changes */
function save(changes) {
  const next = { ...load(), ...changes };
  if (temporary) {
    temporary = next;
    return;
  }
  try {
    localStorage.setItem(STORAGE_KEY, JSON.stringify(next));
  } catch {
    temporary = next;
  }
}

// 参加の作成・削除をまたいで、別のタブが古いトークンで保存内容を上書きしないようにする
/**
 * @template T
 * @param {() => T} action
 */
function withStorageLock(action) {
  return navigator.locks
    ? navigator.locks.request(STORAGE_KEY, action)
    : action();
}

/** @type {{ queue: Sentence[], index: number, round: Round, trial: Trial }} */
const state = { queue: [], index: 0, round: [], trial: newTrial() };

/**
 * @param {string} kind
 * @param {string} message
 */
function setStatus(kind, message) {
  const name =
    kind === "danger" || kind === "warn"
      ? "alert"
      : kind === "ok"
        ? "check"
        : "info";
  // callout に is-ok は無いので、うまくいったときも is-info で出す
  $("result-status").innerHTML = message
    ? `<p class="callout is-${kind === "ok" ? "info" : kind}">${icon(name)}<span>${escapeHtml(message)}</span></p>`
    : "";
}

/** @param {HTMLElement} section */
function show(section) {
  for (const element of [intro, play, result])
    element.hidden = element !== section;
}

/**
 * @template T
 * @param {T[]} items
 */
function shuffle(items) {
  const array = [...items];
  for (let i = array.length - 1; i > 0; i -= 1) {
    const j = Math.floor(Math.random() * (i + 1));
    [array[i], array[j]] = [at(array, j), at(array, i)];
  }
  return array;
}

// まだ打っていない文を優先して出す (同じ人が何度も同じ文を打つと、文ごとの比べ方が偏るため)
function nextRound() {
  const { done: played, kind } = load();
  const done = new Set(played);
  const pool = SENTENCES.filter(
    (s) => (kind === ALL_KINDS || s.kind === kind) && !s.retired,
  );
  return [
    ...shuffle(pool.filter((s) => !done.has(s.id))),
    ...shuffle(pool.filter((s) => done.has(s.id))),
  ].slice(0, ROUND);
}

// 同意した参加は、同意を取り直すまで使い続ける (同じ人の打ち方をまとめて見られるように)
/** @param {Saved} saved */
const sessionAlive = ({ session }) => session?.consent === CONSENT_VERSION;
/** @param {Saved} saved */
const tokens = ({ session, past }) => [
  ...(session ? [session.token] : []),
  ...past,
];
let changingSession = false;

function updateSessionControls() {
  const saved = load();
  $("forget-wrap").hidden = !tokens(saved).length;
  $("forget", HTMLButtonElement).disabled = changingSession;
  $("send-button", HTMLButtonElement).disabled =
    changingSession || !$("consent", HTMLInputElement).checked;
  if (!sessionAlive(saved)) $("auto-wrap").hidden = true;
}

/** @param {() => Promise<void>} action */
async function changeSession(action) {
  changingSession = true;
  updateSessionControls();
  try {
    await withStorageLock(action);
  } finally {
    changingSession = false;
    updateSessionControls();
  }
}

/** @param {Sentence} sentence */
const hasEnglish = (sentence) => /[a-z]/.test(sentence.reading);

// ---- 1. はじめる ----

const kindOptions = [
  { id: ALL_KINDS, label: "シャッフル (全部の種類)" },
  ...KINDS,
];
const kindSelect = $("kind", HTMLSelectElement);
kindSelect.innerHTML = kindOptions
  .map(
    (kind) => `<option value="${kind.id}">${escapeHtml(kind.label)}</option>`,
  )
  .join("");
const savedKind = load().kind;
kindSelect.value = kindOptions.some((kind) => kind.id === savedKind)
  ? savedKind
  : ALL_KINDS;

intro.addEventListener("submit", async (event) => {
  event.preventDefault();
  const kind = kindSelect.value;
  await withStorageLock(() => save({ kind }));
  startRound();
});

// ---- 2. 打つ ----

/** @returns {Trial} */
function newTrial() {
  return { keys: [], open: new Map(), startedAt: null, ime: false };
}

function startRound() {
  state.queue = nextRound();
  state.index = 0;
  state.round = [];
  $("total").textContent = String(state.queue.length);
  show(play);
  loadSentence();
  board.focus();
}

function currentSentence() {
  const sentence = state.queue[state.index];
  if (!sentence) throw new Error(`${state.index + 1} 文目のお手本がありません`);
  return sentence;
}

function loadSentence() {
  const sentence = currentSentence();
  state.trial = newTrial();
  $("count").textContent = String(state.index + 1);
  $("text").textContent = sentence.text;
  $("reading").textContent = sentence.reading;
  $("reading-romaji").textContent = toRomaji(sentence.reading);
  $("ime-note").hidden = true;
  render();
}

function render() {
  const sentence = currentSentence();
  const typed = replay(state.trial.keys, sentence.reading);
  const { kana, pending } = previewKana(typed, sentence.reading);
  $("kana").textContent = kana;
  $("pending").textContent = pending;
  $("romaji").textContent = typed.toLowerCase();
}

// 時刻は performance.now() で測る。event.timeStamp は、ブラウザーや設定 (指紋対策など) によって 0 や粗い値になり、打鍵の間隔が取れないため
/** @param {number} startedAt */
function elapsed(startedAt) {
  return Math.max(0, Math.round(performance.now() - startedAt));
}

/** @param {KeyboardEvent} event */
function onKeyDown(event) {
  if (play.hidden) return;
  const trial = state.trial;
  // IME がオンのときは打ったキーが分からない (Process・229 になる) ので、この文は記録しない
  if (event.isComposing || event.key === "Process" || event.keyCode === 229) {
    event.preventDefault();
    trial.ime = true;
    $("ime-note").hidden = false;
    return;
  }
  if (event.ctrlKey || event.metaKey || event.altKey) return;
  const printable =
    event.key.length === 1 && event.key >= " " && event.key <= "~";
  if (!printable && !["Backspace", "Enter", "Shift"].includes(event.key))
    return;
  event.preventDefault();
  if (event.key === "Enter") {
    if (!event.repeat) finishSentence();
    return;
  }
  if (trial.ime) {
    // IME をオフにして打ち直したら、そこから記録し直す
    state.trial = newTrial();
    $("ime-note").hidden = true;
    onKeyDown(event);
    return;
  }
  // 押しっぱなしの繰り返しは、字を消す Backspace だけ打鍵として残す (どこをどう直したかを打鍵から再現できるように)。
  // 繰り返しの打鍵は離した時刻が無いので null のまま
  if (event.repeat && event.key !== "Backspace") return;
  const startedAt = (trial.startedAt ??= performance.now());
  if (!event.repeat) trial.open.set(event.code, trial.keys.length);
  trial.keys.push([event.code, event.key, elapsed(startedAt), null]);
  render();
}

/** @param {KeyboardEvent} event */
function onKeyUp(event) {
  if (play.hidden) return;
  const trial = state.trial;
  const index = trial.open.get(event.code);
  if (index === undefined) return;
  trial.open.delete(event.code);
  // open に入っている打鍵は keys にあり、startedAt も決まっている
  const key = trial.keys[index];
  if (!key || trial.startedAt === null) return;
  key[3] = Math.max(key[2], elapsed(trial.startedAt));
}

board.addEventListener("keydown", onKeyDown);
board.addEventListener("keyup", onKeyUp);
board.addEventListener("click", () => board.focus());
board.addEventListener("focus", () => ($("focus-hint").hidden = true));
board.addEventListener("blur", () => ($("focus-hint").hidden = false));

function finishSentence() {
  const trial = state.trial;
  const sentence = currentSentence();
  // 打った字が残っていれば startedAt は決まっている
  if (
    trial.ime ||
    trial.startedAt === null ||
    !replay(trial.keys, sentence.reading)
  )
    return;
  const duration = Math.max(1, Math.round(performance.now() - trial.startedAt));
  state.round.push({ sentence, keys: trial.keys, duration });
  withStorageLock(() =>
    save({ done: [...new Set([...load().done, sentence.id])] }),
  );
  next();
}

function next() {
  state.index += 1;
  if (state.index < state.queue.length) loadSentence();
  else showResult();
}

$("skip").addEventListener("click", () => {
  next();
  board.focus();
});

// ---- 3. 結果 ----

function showScores() {
  let chars = 0;
  let wrong = 0;
  let ms = 0;
  let backspaces = 0;
  /** @type {Map<string, number>} */
  const misses = new Map();
  for (const entry of state.round) {
    const typed = replay(entry.keys, entry.sentence.reading);
    const ops = compare(entry.sentence.reading, typed);
    chars += ops.filter((op) => op.want).length;
    wrong += ops.filter((op) => op.op !== "same").length;
    ms += entry.duration;
    backspaces += entry.keys.filter(([, key]) => key === "Backspace").length;
    // 抜けた・打ち間違えた字は、英語が混ざった文ならお手本のローマ字の字で数える (英語の部分をかなにすると読めないため)
    const shown = hasEnglish(entry.sentence)
      ? align(toRomaji(entry.sentence.reading), typed.toLowerCase())
      : ops;
    for (const op of shown)
      if (op.op === "omit" || op.op === "sub")
        misses.set(op.want, (misses.get(op.want) || 0) + 1);
  }
  $("speed").textContent = ms ? String(Math.round((chars / ms) * 60000)) : "-";
  $("accuracy").textContent = chars
    ? String(Math.max(0, Math.round((1 - wrong / chars) * 1000) / 10))
    : "-";
  $("backspaces").textContent = String(backspaces);
  const totalSeconds = Math.round(ms / 1000);
  $("time").textContent = ms
    ? totalSeconds >= 60
      ? `${Math.floor(totalSeconds / 60)}分${totalSeconds % 60}秒`
      : `${totalSeconds}秒`
    : "-";
  const top = [...misses].sort((a, b) => b[1] - a[1]).slice(0, 8);
  $("misses").innerHTML = top.length
    ? `<h3>抜けた・打ち間違えた字</h3><ul>${top.map(([char, n]) => `<li><b>${escapeHtml(char)}</b><span>${n} 回</span></li>`).join("")}</ul>`
    : state.round.length
      ? "<p>打ち終わった文には間違いがありませんでした！</p>"
      : "";
}

// Turnstile は同意の欄を出すときに読み込む。ページと一緒に読むと、読み終わる前に欄を出したとき確認の枠が出ないため。
// 読み込めないとき (広告ブロッカーなど) は、送れない理由を出す
const TURNSTILE_ERROR =
  "人かどうかの確認 (Turnstile) を読み込めませんでした。広告ブロッカーなどを止めてから、ページを読み込み直してください";
/** @type {Promise<Turnstile | undefined> | null} */
let turnstileLoading = null;
/** @type {{ turnstile: Turnstile, id: string | undefined } | null} */
let turnstileWidget = null;
/** @type {Window & { turnstile?: Turnstile }} */
const win = window;

function loadTurnstile() {
  turnstileLoading ??= new Promise((resolve, reject) => {
    const script = document.createElement("script");
    script.src =
      "https://challenges.cloudflare.com/turnstile/v0/api.js?render=explicit";
    script.async = true;
    script.onload = () => resolve(win.turnstile);
    script.onerror = () => {
      turnstileLoading = null;
      script.remove();
      reject(new Error(TURNSTILE_ERROR));
    };
    document.head.append(script);
  });
  return turnstileLoading;
}

async function showSendForm() {
  sendForm.hidden = false;
  $("auto-wrap").hidden = true;
  $("consent", HTMLInputElement).checked = false;
  $("send-button", HTMLButtonElement).disabled = true;
  const element = $("turnstile");
  try {
    const turnstile = await loadTurnstile();
    if (!turnstile) throw new Error(TURNSTILE_ERROR);
    if (turnstileWidget === null)
      turnstileWidget = {
        turnstile,
        id: turnstile.render(element, {
          sitekey: element.dataset.sitekey,
          action: "typing",
        }),
      };
    else turnstile.reset(turnstileWidget.id);
  } catch (e) {
    setStatus("danger", errorMessage(e));
  }
}

function showResult() {
  show(result);
  result.focus();
  showScores();
  setStatus("", "");
  updateSessionControls();
  const saved = load();
  if (!state.round.length) {
    sendForm.hidden = true;
    $("auto-wrap").hidden = true;
    return;
  }
  if (sessionAlive(saved)) {
    // 同意したあとは、もう一度聞かない。続けて送るのをやめたら、その回は送らない
    sendForm.hidden = true;
    $("auto-wrap").hidden = false;
    autoInput.checked = saved.auto;
    $("again").focus();
    if (saved.auto) sendRound();
  } else {
    showSendForm();
  }
}

autoInput.addEventListener("change", async () => {
  const round = state.round;
  const auto = autoInput.checked;
  await withStorageLock(() => save({ auto }));
  if (auto && state.round === round && round.length) sendRound();
});

$("consent").addEventListener("change", updateSessionControls);

sendForm.addEventListener("submit", async (event) => {
  event.preventDefault();
  if (changingSession || !$("consent", HTMLInputElement).checked) return;
  if (turnstileWidget === null) {
    setStatus("danger", TURNSTILE_ERROR);
    return;
  }
  const { turnstile, id: widget } = turnstileWidget;
  const round = state.round;
  setStatus("info", "準備しています");
  const os = detectOs();
  /** @param {string} name */
  const field = (name) =>
    requireElement(`[name="${name}"]`, HTMLSelectElement, intro).value;
  try {
    await changeSession(async () => {
      if (!sessionAlive(load())) {
        /** @type {{ id: string, token: string }} */
        const created = await getJson("/api/typing/sessions", {
          method: "POST",
          headers: { "content-type": "application/json" },
          body: JSON.stringify({
            consent: true,
            turnstile: turnstile.getResponse(widget),
            profile: {
              touch: field("touch"),
              layout: field("layout"),
              os: ["windows", "mac", "linux"].includes(os)
                ? os
                : /CrOS/.test(navigator.userAgent)
                  ? "chromeos"
                  : "other",
            },
          }),
        });
        // 新しい参加に切り替えても、前の参加の記録を消せるようにする
        save({
          session: {
            id: created.id,
            token: created.token,
            consent: CONSENT_VERSION,
          },
          past: tokens(load()),
          auto: true,
        });
        $("forget-status").textContent = "";
      }
    });
    if (state.round !== round || !sessionAlive(load())) return;
    sendForm.hidden = true;
    $("auto-wrap").hidden = false;
    autoInput.checked = load().auto;
    $("again").focus();
    await sendRound();
  } catch (e) {
    turnstile.reset(widget);
    setStatus("danger", errorMessage(e));
  }
});

// この回の文を順に送る。途中で失敗したら、そこで止めて知らせる
async function sendRound() {
  const round = state.round;
  const saved = load();
  if (changingSession || !saved.session || !sessionAlive(saved) || round.sent)
    return;
  const token = saved.session.token;
  round.sent = true;
  setStatus("info", "送っています");
  let sent = 0;
  // お手本と関係ない入力が続いた文は送らない (サーバーも同じ判定で受け付けない)
  const sendable = round.filter(
    (entry) =>
      !suspicious(
        entry.sentence.reading,
        replay(entry.keys, entry.sentence.reading),
      ),
  );
  const skipped = round.length - sendable.length;
  for (const entry of sendable) {
    if (load().session?.token !== token) return;
    const body = JSON.stringify({
      sentence: entry.sentence.id,
      keys: entry.keys,
      duration: entry.duration,
      version: TYPING_VERSION,
    });
    try {
      await getJson("/api/typing/trials", {
        method: "POST",
        headers: {
          "content-type": "application/json",
          authorization: `Bearer ${token}`,
        },
        body,
      });
      sent += 1;
    } catch (e) {
      round.sent = false;
      if (e instanceof HttpError && (e.status === 401 || e.status === 410)) {
        const status = e.status;
        await withStorageLock(() => {
          const current = load();
          if (current.session?.token === token) {
            // 同意を取り直す参加は削除用に残す。すでに消えた参加は残さない
            save({
              session: null,
              past: status === 410 ? tokens(current) : current.past,
            });
          }
        });
        updateSessionControls();
        if (state.round === round && !sessionAlive(load())) showSendForm();
      }
      if (state.round === round)
        setStatus(
          sent ? "warn" : "danger",
          sent
            ? `${sent} 文を送ったところで止まりました: ${errorMessage(e)}`
            : errorMessage(e),
        );
      return;
    }
  }
  const note = skipped
    ? ` お手本と関係ない入力が続いた ${skipped} 文は送りませんでした。`
    : "";
  if (state.round === round && load().session?.token === token)
    setStatus(
      "ok",
      `${sent} 文の記録を送りました。ありがとうございます！${note}`,
    );
}

$("again").addEventListener("click", startRound);
$("choose").addEventListener("click", () => {
  show(intro);
  kindSelect.focus();
});

// ---- 送った記録を消す (同意文で約束している) ----

$("forget").addEventListener("click", async () => {
  if (
    changingSession ||
    !window.confirm("このブラウザーから送った記録を、すべて消しますか？")
  )
    return;
  const status = $("forget-status");
  status.textContent = "消しています。";
  try {
    await changeSession(async () => {
      let deleted = 0;
      for (const token of tokens(load())) {
        try {
          /** @type {{ deleted: number }} */
          const result = await getJson("/api/typing/sessions", {
            method: "DELETE",
            headers: { authorization: `Bearer ${token}` },
          });
          deleted += result.deleted;
        } catch (e) {
          // 404 はもう消えている参加なので、消せたものとして進める
          if (!(e instanceof HttpError && e.status === 404)) throw e;
        }
        const { session, past } = load();
        save({
          session: session?.token === token ? null : session,
          past: past.filter((previous) => previous !== token),
        });
      }
      status.textContent = `送った記録 ${deleted} 文を消しました。`;
    });
  } catch (e) {
    status.textContent = errorMessage(e);
  }
});

// ---- はじめ ----

initHeader();
updateSessionControls();
window.addEventListener("storage", (event) => {
  if (event.key === STORAGE_KEY || event.key === null) updateSessionControls();
});
if (detectOs() === "mobile") $("mobile-note").hidden = false;
