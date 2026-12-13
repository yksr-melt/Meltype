/* SPDX-License-Identifier: GPL-3.0-or-later */
/* Copyright (C) 2026 Meltype Contributors */

// Cloudflare の D1・R2・KV・ASSETS を worker のテストで置き換える。@cloudflare/workers-types は入れていないので、worker が使うメソッドだけを型にする。
import { readFileSync, readdirSync } from "node:fs";
import { DatabaseSync, type SQLInputValue } from "node:sqlite";

type Row = Record<string, unknown>;
type D1Result<T = Row> = {
  results: T[];
  success: true;
  meta: { changes?: number; last_row_id?: number };
};

class Statement {
  readonly db: DatabaseSync;
  readonly sql: string;
  readonly args: SQLInputValue[];

  constructor(db: DatabaseSync, sql: string, args: SQLInputValue[] = []) {
    this.db = db;
    this.sql = sql;
    this.args = args;
  }

  bind(...args: SQLInputValue[]): Statement {
    return new Statement(this.db, this.sql, args);
  }

  returnsRows(): boolean {
    return (
      /^\s*(select|with)\b/i.test(this.sql) || /\breturning\b/i.test(this.sql)
    );
  }

  async first<T = Row>(): Promise<T | null> {
    return (
      (this.db.prepare(this.sql).get(...this.args) as T | undefined) ?? null
    );
  }

  async all<T = Row>(): Promise<D1Result<T>> {
    return {
      results: this.db.prepare(this.sql).all(...this.args) as T[],
      success: true,
      meta: {},
    };
  }

  async run<T = Row>(): Promise<D1Result<T>> {
    if (this.returnsRows()) return this.all<T>();
    const info = this.db.prepare(this.sql).run(...this.args);
    return {
      results: [],
      success: true,
      meta: {
        changes: Number(info.changes),
        last_row_id: Number(info.lastInsertRowid),
      },
    };
  }
}

export class FakeD1 {
  readonly db: DatabaseSync;

  // dir はマイグレーションのフォルダー (報告は migrations、タイピング調査は migrations-typing)
  constructor(dir: "migrations" | "migrations-typing" = "migrations") {
    const migrations = new URL(`../${dir}/`, import.meta.url);
    this.db = new DatabaseSync(":memory:");
    this.db.exec("PRAGMA foreign_keys = ON");
    for (const name of readdirSync(migrations)
      .filter((n) => n.endsWith(".sql"))
      .sort()) {
      this.db.exec(readFileSync(new URL(name, migrations), "utf8"));
    }
  }

  prepare(sql: string): Statement {
    return new Statement(this.db, sql);
  }

  async batch(statements: Statement[]): Promise<D1Result[]> {
    this.db.exec("BEGIN");
    try {
      const results: D1Result[] = [];
      for (const statement of statements) results.push(await statement.run());
      this.db.exec("COMMIT");
      return results;
    } catch (e) {
      this.db.exec("ROLLBACK");
      throw e;
    }
  }
}

type R2PutOptions = {
  httpMetadata?: Record<string, string>;
  customMetadata?: Record<string, string>;
};
type R2Range = { offset: number; length: number };

export class FakeR2 {
  readonly objects = new Map<
    string,
    { bytes: Uint8Array; options: R2PutOptions }
  >();

  async put(
    key: string,
    value: BodyInit,
    options: R2PutOptions = {},
  ): Promise<void> {
    const bytes =
      value instanceof Uint8Array
        ? value
        : new Uint8Array(await new Response(value).arrayBuffer());
    this.objects.set(key, { bytes, options });
  }

  async get(
    key: string,
    options: { range?: R2Range } = {},
  ): Promise<{ body: ReadableStream<Uint8Array>; size: number } | null> {
    const object = this.objects.get(key);
    if (!object) return null;
    let bytes = object.bytes;
    if (options.range)
      bytes = bytes.slice(
        options.range.offset,
        options.range.offset + options.range.length,
      );
    return {
      body: new Blob([bytes as Uint8Array<ArrayBuffer>]).stream(),
      size: object.bytes.length,
    };
  }

  async delete(keys: string | string[]): Promise<void> {
    for (const key of Array.isArray(keys) ? keys : [keys])
      this.objects.delete(key);
  }
}

type KVPutOptions = {
  metadata?: Record<string, unknown>;
  expirationTtl?: number;
};

export class FakeKV {
  readonly values = new Map<
    string,
    { value: string; metadata: Record<string, unknown> | undefined }
  >();
  readonly puts: { key: string; value: string; options: KVPutOptions }[] = [];

  async getWithMetadata(
    key: string,
  ): Promise<{ value: string | null; metadata: unknown; cacheStatus: null }> {
    const entry = this.values.get(key);
    return entry
      ? {
          value: entry.value,
          metadata: entry.metadata ?? null,
          cacheStatus: null,
        }
      : { value: null, metadata: null, cacheStatus: null };
  }

  async put(
    key: string,
    value: string,
    options: KVPutOptions = {},
  ): Promise<void> {
    this.values.set(key, { value, metadata: options.metadata });
    this.puts.push({ key, value, options });
  }
}

export const ASSETS = {
  async fetch(_request: Request): Promise<Response> {
    return new Response("<!doctype html><title>dashboard</title>", {
      headers: { "content-type": "text/html; charset=utf-8" },
    });
  },
};
