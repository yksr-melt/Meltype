/* SPDX-License-Identifier: GPL-3.0-or-later */
/* Copyright (C) 2026 Meltype Contributors */

export const ICONS = "/assets/img/icons.svg";

/**
 * @param {string} name
 * @param {string} [extra]
 */
export function icon(name, extra = "") {
  return `<svg class="ic${extra ? " " + extra : ""}" aria-hidden="true"><use href="${ICONS}#i-${name}"/></svg>`;
}

/** @type {Record<string, string>} */
const HTML_ESCAPES = {
  "&": "&amp;",
  "<": "&lt;",
  ">": "&gt;",
  '"': "&quot;",
  "'": "&#39;",
};

/** @param {unknown} value */
export function escapeHtml(value) {
  return String(value ?? "").replace(/[&<>"']/g, (c) => HTML_ESCAPES[c] ?? c);
}

/** @param {unknown} value */
export function formatNumber(value) {
  return Number(value || 0).toLocaleString("ja-JP");
}

/**
 * @param {string | number | Date} value
 * @param {boolean} [withTime]
 */
export function formatDate(value, withTime = false) {
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return "";
  /** @type {Intl.DateTimeFormatOptions} */
  const options = {
    year: "numeric",
    month: "long",
    day: "numeric",
    timeZone: "Asia/Tokyo",
  };
  if (withTime) Object.assign(options, { hour: "2-digit", minute: "2-digit" });
  return date.toLocaleString("ja-JP", options);
}

/** @param {string | number | Date} value */
export function relativeTime(value) {
  const seconds = Math.round((Date.now() - new Date(value).getTime()) / 1000);
  if (seconds < 60) return "たった今";
  if (seconds < 3600) return `${Math.floor(seconds / 60)} 分前`;
  if (seconds < 86400) return `${Math.floor(seconds / 3600)} 時間前`;
  if (seconds < 86400 * 30) return `${Math.floor(seconds / 86400)} 日前`;
  return formatDate(value);
}

let toastTimer = 0;

/** @param {string} message */
export function toast(message) {
  let element = document.querySelector(".toast");
  if (!element) {
    element = document.createElement("div");
    element.className = "toast";
    element.setAttribute("role", "status");
    document.body.append(element);
  }
  element.textContent = message;
  element.classList.add("is-shown");
  clearTimeout(toastTimer);
  toastTimer = window.setTimeout(
    () => element.classList.remove("is-shown"),
    2200,
  );
}

/** @param {string} text */
export async function copyText(text) {
  try {
    await navigator.clipboard.writeText(text);
    return true;
  } catch {
    const area = document.createElement("textarea");
    area.value = text;
    area.setAttribute("readonly", "");
    area.style.position = "fixed";
    area.style.opacity = "0";
    document.body.append(area);
    area.select();
    const ok = document.execCommand("copy");
    area.remove();
    return ok;
  }
}

/** @param {ParentNode} [root] */
export function initCopyButtons(root = document) {
  root.querySelectorAll("[data-copy]").forEach((button) => {
    if (!(button instanceof HTMLElement)) return;
    button.addEventListener("click", async () => {
      const ok = await copyText(button.dataset.copy ?? "");
      toast(ok ? "コピーしました" : "コピーできませんでした");
      if (ok) {
        button.classList.add("is-done");
        setTimeout(() => button.classList.remove("is-done"), 1400);
      }
    });
  });
}

// いま使っているのがマウスかタッチかを html の .is-mouse で示す。
// (hover: hover) はマウスもつながるスマホ・タブレットでも当てはまり、タップしたカードが浮いたまま残るため、
// 浮き上がりはマウスで動かしているあいだだけにする。
function trackPointer() {
  const root = document.documentElement;
  /** @param {PointerEvent} event */
  const set = (event) =>
    root.classList.toggle("is-mouse", event.pointerType === "mouse");
  window.addEventListener("pointermove", set, { passive: true });
  window.addEventListener("pointerdown", set, { passive: true });
}

export function initHeader() {
  trackPointer();
  const header = document.querySelector("[data-header]");
  const toggle = document.querySelector("[data-nav-toggle]");
  const nav = document.querySelector("[data-nav]");
  /** @param {boolean} open */
  const setOpen = (open) => {
    if (!toggle || !nav) return;
    nav.classList.toggle("is-open", open);
    toggle.setAttribute("aria-expanded", String(open));
    requireElement("use", SVGUseElement, toggle).setAttribute(
      "href",
      `${ICONS}#i-${open ? "close" : "menu"}`,
    );
  };
  if (header) {
    const bar = requireElement(".header-inner", HTMLElement, header);
    let scrolled = false;
    let openedAt = 0;
    let tappedIsland = false;
    /** @param {boolean} open */
    const setIsland = (open) => {
      header.classList.toggle("is-open", open);
      openedAt = window.scrollY;
      if (!open) setOpen(false);
    };
    const update = () => {
      const y = window.scrollY;
      if (!scrolled && y > 80) scrolled = true;
      else if (scrolled && y < 24) scrolled = false;
      header.classList.toggle("is-scrolled", scrolled);
      if (header.classList.contains("is-open") && Math.abs(y - openedAt) > 160)
        setIsland(false);
    };
    update();
    window.addEventListener("scroll", update, { passive: true });
    // マウスで乗せたときは、少し待ってから広げ、離れても少し待ってから縮める。
    // 通りすがりのカーソルでヒョっと広がったり、端をかすめただけで閉じたりしないように。
    let peekTimer = 0;
    /**
     * @param {boolean} on
     * @param {number} delay
     */
    const setPeek = (on, delay) => {
      clearTimeout(peekTimer);
      peekTimer = window.setTimeout(
        () => header.classList.toggle("is-peek", on),
        delay,
      );
    };
    bar.addEventListener("pointerenter", (event) => {
      if (event.pointerType === "mouse") setPeek(true, scrolled ? 90 : 0);
    });
    bar.addEventListener("pointerleave", (event) => {
      if (event.pointerType === "mouse") setPeek(false, 320);
    });
    bar.addEventListener("pointerdown", (event) => {
      tappedIsland =
        event.pointerType !== "mouse" &&
        scrolled &&
        !header.classList.contains("is-open");
    });
    bar.addEventListener(
      "click",
      (event) => {
        if (!tappedIsland) return;
        tappedIsland = false;
        event.preventDefault();
        event.stopPropagation();
        setIsland(true);
      },
      true,
    );
    document.addEventListener("click", (event) => {
      if (
        header.classList.contains("is-open") &&
        !(event.target instanceof Node && header.contains(event.target))
      )
        setIsland(false);
    });
  }
  if (toggle instanceof HTMLElement && nav) {
    toggle.addEventListener("click", () =>
      setOpen(!nav.classList.contains("is-open")),
    );
    nav.addEventListener("click", (event) => {
      if (event.target instanceof Element && event.target.closest("a"))
        setOpen(false);
    });
    document.addEventListener("keydown", (event) => {
      if (event.key === "Escape" && nav.classList.contains("is-open")) {
        setOpen(false);
        toggle.focus();
      }
    });
  }
}

// navigator.userAgentData は Chromium だけにあり、TypeScript の DOM の型に無い
/** @typedef {Navigator & { userAgentData?: { platform: string } }} UserAgentNavigator */

export function detectOs() {
  /** @type {UserAgentNavigator} */
  const nav = navigator;
  const platform =
    (nav.userAgentData && nav.userAgentData.platform) || nav.platform || "";
  const agent = nav.userAgent || "";
  if (/android|iphone|ipad|ipod/i.test(agent)) return "mobile";
  if (/win/i.test(platform) || /windows/i.test(agent)) return "windows";
  if (/mac/i.test(platform) || /mac os x/i.test(agent)) return "mac";
  if (/linux|x11/i.test(platform) || /linux/i.test(agent)) return "linux";
  return "unknown";
}

export const prefersReducedMotion = () =>
  window.matchMedia("(prefers-reduced-motion: reduce)").matches;

/**
 * API が失敗を返すときの本文 (web/src の error())
 * @typedef {object} ApiErrorBody
 * @property {string} [error]
 * @property {Record<string, string>} [fields] 欄の id ごとの直してほしい所
 * @property {string} [files]
 * @property {number} [retryAfter] 秒
 */

export class HttpError extends Error {
  /**
   * @param {string} message
   * @param {number} status
   * @param {ApiErrorBody | null} body
   */
  constructor(message, status, body) {
    super(message);
    this.status = status;
    this.body = body;
  }
}

/**
 * 同じオリジンの API を呼ぶ。本文の形は検査しないので、T は呼び出し側が API に合わせて書く
 * @template T
 * @param {string} url
 * @param {RequestInit} [options]
 * @returns {Promise<T>}
 */
export async function getJson(url, options) {
  const response = await fetch(url, options);
  let body = null;
  try {
    body = await response.json();
  } catch {
    body = null;
  }
  if (!response.ok) {
    throw new HttpError(
      (body && body.error) || `通信できませんでした (${response.status})`,
      response.status,
      body,
    );
  }
  return body;
}

/**
 * 範囲の中を読む。範囲の外を読んだら前提が崩れているので例外にする
 * @template T
 * @param {ArrayLike<T>} array
 * @param {number} index
 * @returns {T}
 */
export function at(array, index) {
  const value = array[index];
  if (value === undefined) throw new RangeError(`${index} は範囲の外です`);
  return value;
}

/** @param {unknown} error */
export function errorMessage(error) {
  return error instanceof Error ? error.message : String(error);
}

/**
 * ページの HTML に必ずある要素を取る。無いか型が違えば、HTML とスクリプトが食い違っているので例外にする
 * @template {Element} T
 * @param {string} selector
 * @param {{ new (): T, prototype: T }} type
 * @param {ParentNode} [root]
 * @returns {T}
 */
export function requireElement(selector, type, root = document) {
  const element = root.querySelector(selector);
  if (!(element instanceof type))
    throw new Error(`${selector} が ${type.name} としてありません`);
  return element;
}
