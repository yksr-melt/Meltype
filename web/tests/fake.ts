/* SPDX-License-Identifier: GPL-3.0-or-later */
/* Copyright (C) 2026 Meltype Contributors */

// Cloudflare の D1・R2・KV・ASSETS を worker のテストで置き換える。
// workers-types の型を満たすが、中身を作るのは worker が使うメソッドと引数の形だけで、ほかは呼ぶと例外にする。
import type {
  D1Database,
  D1ExecResult,
  D1PreparedStatement,
  D1Result,
  KVNamespace,
  KVNamespaceGetWithMetadataResult,
  KVNamespacePutOptions,
  R2Bucket,
  R2GetOptions,
  R2Object,
  R2ObjectBody,
  R2PutOptions,
  ReadableStream as WorkersReadableStream,
} from "@cloudflare/workers-types/index.ts";
import { readFileSync, readdirSync } from "node:fs";
import { DatabaseSync, type SQLInputValue } from "node:sqlite";

function unsupported(name: string): never {
  throw new Error(`テストの fake は ${name} を扱わない`);
}

function sqlValue(value: unknown): SQLInputValue {
  if (
    value === null ||
    typeof value === "number" ||
    typeof value === "bigint" ||
    typeof value === "string" ||
    value instanceof Uint8Array
  )
    return value;
  throw new TypeError(`D1 に渡せない値: ${String(value)}`);
}

function d1Result<T>(results: T[], changes = 0, lastRowId = 0): D1Result<T> {
  return {
    results,
    success: true,
    meta: {
      duration: 0,
      size_after: 0,
      rows_read: 0,
      rows_written: changes,
      last_row_id: lastRowId,
      changed_db: changes > 0,
      changes,
    },
  };
}

class Statement implements D1PreparedStatement {
  readonly db: DatabaseSync;
  readonly sql: string;
  readonly args: SQLInputValue[];

  constructor(db: DatabaseSync, sql: string, args: SQLInputValue[] = []) {
    this.db = db;
    this.sql = sql;
    this.args = args;
  }

  bind(...args: unknown[]): Statement {
    return new Statement(this.db, this.sql, args.map(sqlValue));
  }

  returnsRows(): boolean {
    return (
      /^\s*(select|with)\b/i.test(this.sql) || /\breturning\b/i.test(this.sql)
    );
  }

  // 行の型は呼ぶ側が決める (D1 と同じ)
  async first<T = Record<string, unknown>>(
    colName?: string,
  ): Promise<T | null> {
    const row = this.db.prepare(this.sql).get(...this.args);
    if (!row) return null;
    return (colName === undefined ? row : row[colName]) as T;
  }

  async all<T = Record<string, unknown>>(): Promise<D1Result<T>> {
    return d1Result(this.db.prepare(this.sql).all(...this.args) as T[]);
  }

  async run<T = Record<string, unknown>>(): Promise<D1Result<T>> {
    if (this.returnsRows()) return this.all<T>();
    const info = this.db.prepare(this.sql).run(...this.args);
    return d1Result<T>([], Number(info.changes), Number(info.lastInsertRowid));
  }

  raw(): never {
    return unsupported("D1PreparedStatement.raw");
  }
}

export class FakeD1 implements D1Database {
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

  async batch<T = unknown>(
    statements: D1PreparedStatement[],
  ): Promise<D1Result<T>[]> {
    this.db.exec("BEGIN");
    try {
      const results: D1Result<T>[] = [];
      for (const statement of statements)
        results.push(await statement.run<T>());
      this.db.exec("COMMIT");
      return results;
    } catch (e) {
      this.db.exec("ROLLBACK");
      throw e;
    }
  }

  exec(): Promise<D1ExecResult> {
    return unsupported("D1Database.exec");
  }

  withSession(): never {
    return unsupported("D1Database.withSession");
  }

  dump(): Promise<ArrayBuffer> {
    return unsupported("D1Database.dump");
  }
}

type StoredObject = { bytes: Uint8Array; options: R2PutOptions };

function r2Object(key: string, object: StoredObject): R2Object {
  const { httpMetadata, customMetadata } = object.options;
  return {
    key,
    version: "",
    size: object.bytes.length,
    etag: "",
    httpEtag: '""',
    checksums: { toJSON: () => ({}) },
    uploaded: new Date(0),
    // worker は R2HTTPMetadata だけを渡す
    httpMetadata:
      httpMetadata && !("get" in httpMetadata) ? httpMetadata : undefined,
    customMetadata,
    storageClass: "Standard",
    writeHttpMetadata: () => unsupported("R2Object.writeHttpMetadata"),
  };
}

export class FakeR2 implements R2Bucket {
  readonly objects = new Map<string, StoredObject>();

  async put(
    key: string,
    value: unknown,
    options: R2PutOptions = {},
  ): Promise<R2Object> {
    // worker が送るのは Uint8Array だけ
    if (!(value instanceof Uint8Array))
      return unsupported("Uint8Array でない R2Bucket.put");
    const object = { bytes: value, options };
    this.objects.set(key, object);
    return r2Object(key, object);
  }

  async get(
    key: string,
    options: R2GetOptions = {},
  ): Promise<R2ObjectBody | null> {
    if (options.onlyIf) return unsupported("R2Bucket.get の onlyIf");
    const object = this.objects.get(key);
    if (!object) return null;
    let bytes = object.bytes;
    const range = options.range;
    if (range) {
      if (
        !("offset" in range) ||
        range.offset === undefined ||
        range.length === undefined
      )
        return unsupported("offset と length でない R2Bucket.get の range");
      bytes = bytes.slice(range.offset, range.offset + range.length);
    }
    const response = new Response(new Uint8Array(bytes));
    return {
      ...r2Object(key, object),
      writeHttpMetadata: () => unsupported("R2Object.writeHttpMetadata"),
      // ワークアラウンド: workers-types の ReadableStream は DOM の型と read() の戻り値の型が違う (実体は同じ ReadableStream)
      body: response.body as unknown as WorkersReadableStream,
      bodyUsed: false,
      arrayBuffer: () => unsupported("R2ObjectBody.arrayBuffer"),
      bytes: () => unsupported("R2ObjectBody.bytes"),
      text: () => unsupported("R2ObjectBody.text"),
      json: () => unsupported("R2ObjectBody.json"),
      blob: () => unsupported("R2ObjectBody.blob"),
    };
  }

  async delete(keys: string | string[]): Promise<void> {
    for (const key of Array.isArray(keys) ? keys : [keys])
      this.objects.delete(key);
  }

  head(): never {
    return unsupported("R2Bucket.head");
  }

  createMultipartUpload(): never {
    return unsupported("R2Bucket.createMultipartUpload");
  }

  resumeMultipartUpload(): never {
    return unsupported("R2Bucket.resumeMultipartUpload");
  }

  list(): never {
    return unsupported("R2Bucket.list");
  }
}

export class FakeKV implements KVNamespace {
  readonly values = new Map<string, { value: string; metadata: unknown }>();
  readonly puts: {
    key: string;
    value: string;
    options: KVNamespacePutOptions;
  }[] = [];

  // worker が使うのは getWithMetadata(key) だけ。ほかの形は 2 つ目のシグネチャで受けて例外にする
  getWithMetadata<Metadata = unknown>(
    key: string,
  ): Promise<KVNamespaceGetWithMetadataResult<string, Metadata>>;
  getWithMetadata(key: string | string[], options: unknown): never;
  async getWithMetadata<Metadata>(
    key: string | string[],
    ...rest: unknown[]
  ): Promise<KVNamespaceGetWithMetadataResult<string, Metadata>> {
    if (typeof key !== "string" || rest.length)
      return unsupported(
        "getWithMetadata(key) でない KVNamespace.getWithMetadata",
      );
    const entry = this.values.get(key);
    return {
      value: entry?.value ?? null,
      // メタデータの型は呼ぶ側が決める (KV と同じ)
      metadata: (entry?.metadata ?? null) as Metadata | null,
      cacheStatus: null,
    };
  }

  async put(
    key: string,
    value: unknown,
    options: KVNamespacePutOptions = {},
  ): Promise<void> {
    // worker が送るのは文字列だけ
    if (typeof value !== "string")
      return unsupported("文字列でない KVNamespace.put");
    this.values.set(key, { value, metadata: options.metadata });
    this.puts.push({ key, value, options });
  }

  get(): never {
    return unsupported("KVNamespace.get");
  }

  list(): never {
    return unsupported("KVNamespace.list");
  }

  delete(): never {
    return unsupported("KVNamespace.delete");
  }
}

export const ASSETS = {
  async fetch(_request: Request): Promise<Response> {
    return new Response("<!doctype html><title>dashboard</title>", {
      headers: { "content-type": "text/html; charset=utf-8" },
    });
  },
};
