import * as duckdb from "@duckdb/duckdb-wasm";
import mvpWasm from "@duckdb/duckdb-wasm/dist/duckdb-mvp.wasm?url";
import mvpWorker from "@duckdb/duckdb-wasm/dist/duckdb-browser-mvp.worker.js?url";
import ehWasm from "@duckdb/duckdb-wasm/dist/duckdb-eh.wasm?url";
import ehWorker from "@duckdb/duckdb-wasm/dist/duckdb-browser-eh.worker.js?url";

/**
 * DuckDB compiled to WebAssembly (C++), self-hosted (no CDN): the in-browser engine behind the canvas grid. Query
 * results arrive as Arrow and are loaded as tables; sorting, filtering, search, counts and column stats then run here in
 * milliseconds instead of going back to the warehouse. One database per tab, created on first use.
 */
let instance: Promise<duckdb.AsyncDuckDB> | null = null;
let connection: Promise<duckdb.AsyncDuckDBConnection> | null = null;

export const duck = () =>
    (instance ??= (async () => {
        const bundle = await duckdb.selectBundle({
            mvp: { mainModule: mvpWasm, mainWorker: mvpWorker },
            eh: { mainModule: ehWasm, mainWorker: ehWorker },
        });
        const worker = new Worker(bundle.mainWorker!);
        const db = new duckdb.AsyncDuckDB(new duckdb.VoidLogger(), worker);
        await db.instantiate(bundle.mainModule, bundle.pthreadWorker);
        return db;
    })());

export const conn = () => (connection ??= duck().then((db) => db.connect()));

/** A safe SQL identifier. */
export const ident = (name: string) => `"${name.replace(/"/g, '""')}"`;

/** Loads an Arrow IPC stream as a (replaced) table. */
export const loadArrow = async (table: string, bytes: Uint8Array) => {
    const c = await conn();
    await c.query(`DROP TABLE IF EXISTS ${ident(table)}`);
    await c.insertArrowFromIPCStream(bytes, { name: table, create: true });
};

export type Row = Record<string, unknown>;

/** Runs SQL and returns plain rows (small results: windows of the grid, counts, stats). */
export const rows = async (sql: string): Promise<Array<Row>> => {
    const c = await conn();
    const t = await c.query(sql);
    return t.toArray().map((r: any) => r.toJSON());
};

/** Column names and DuckDB types of a table. */
export const columns = async (table: string) =>
    (await rows(`DESCRIBE ${ident(table)}`)).map((r) => ({ name: String(r.column_name), type: String(r.column_type) }));

export const dropTable = async (table: string) => {
    const c = await conn();
    await c.query(`DROP TABLE IF EXISTS ${ident(table)}`);
};
