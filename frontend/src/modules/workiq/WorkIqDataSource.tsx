import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { DialogControls } from "@elements/DialogControls";
import { runArrowQuery } from "@elements/DataGrid/arrowQuery";

type Table = {
    id: string;
    path: string;
    friendlyName?: string;
    name?: string;
    figure?: { value?: number };
    /** a saved Explorer query: its SQL runs instead of "select * from path" */
    sql?: string;
    /** the saved Explorer query's id (a linked sheet reads the query by id; the server holds its SQL) */
    queryId?: string;
};
type Saved = {
    id: string;
    name: string;
    note?: string;
    input: string;
    repository?: string;
    source?: { from: string; entity: unknown };
};
type Product = { id: number; name: string; kind: "product" | "asset"; tables: number };
type ProductTable = { assetId: number; name: string; tableId: string };
type Pick = { tables: Array<Table>; product?: Product; rows: number };

const api = (path: string) =>
    fetch(`${$V.api.endpoints.root}${path}`, { credentials: "include" }).then(async (r) => {
        const d = await r.json().catch(() => null);
        if (!r.ok) throw new Error(d?.message ?? $L.l104);
        return d?.data ?? d;
    });

/** A spreadsheet holds at most 1,048,576 rows; loading is offered in steps up to that. */
const ROW_OPTIONS = [1_000, 10_000, 100_000, 1_048_575];
const CHUNK = 5_000;

interface Picker extends VPTypeApp.DialogAttributes {
    done: (pick: Pick | null) => void;
}

/** "Load from data source": search the catalog's tables, choose how many rows. */
const DataSourcePicker: m.ClosureComponent<Picker> = ({ attrs }) => {
    (attrs as Required<VPTypeApp.DialogAttributes>)._screen.size = "small";
    let q = "",
        tab: "products" | "tables" | "queries" = "products",
        queries: Array<Saved> = [],
        list: Array<Table> = [],
        products: Array<Product> = [],
        // a product opened: its tables, ticked to load
        open: { product: Product; tables: Array<ProductTable & { on: boolean }>; busy: boolean } | null = null,
        rows = 10_000,
        timer = 0,
        busy = false,
        picked = false;
    const search = () => {
        busy = true;
        const run =
            tab == "queries"
                ? api(`/explorer?limit=100`).then(
                      (d) =>
                          (queries = (d ?? []).filter(
                              (x: Saved) => !q || `${x.name} ${x.note ?? ""}`.toLowerCase().includes(q.toLowerCase()),
                          )),
                  )
                : tab == "products"
                  ? api(`/workiq/data/products?q=${encodeURIComponent(q)}`).then((d) => (products = d ?? []))
                  : api(`/repository?search=${encodeURIComponent(q)}&limit=12`).then(
                        (d) =>
                            (list = (d ?? []).filter((t: any) =>
                                ["table", "view"].includes(String(t.type).toLowerCase()),
                            )),
                    );
        run.catch(() => ((list = []), (products = []))).finally(() => ((busy = false), m.redraw()));
    };
    search();
    const choose = (table: Table) => {
        picked = true;
        $U.dialog.close(attrs);
        attrs.done({ tables: [table], rows });
    };
    /** a saved query runs on its table's connection (a product's query: the product's first table) */
    const chooseQuery = async (x: Saved) => {
        // the source entity is the table (or product) object the query was written against
        const ent = (x.source?.entity ?? {}) as any;
        const entId = String(typeof ent == "object" ? (ent.id ?? ent.key ?? "") : ent);
        let tableId = x.repository || (x.source?.from == "repository" ? entId : "");
        let product: Product | undefined;
        if (!tableId && x.source?.from == "product" && entId) {
            const d = await api(`/workiq/data/products/${entId}/tables`).catch(() => null);
            tableId = d?.tables?.[0]?.tableId ?? "";
            if (d) product = { id: d.id, name: d.name, kind: "product", tables: d.tables.length };
        }
        if (!tableId) return $U.toast.open({ type: "error", message: $L.l3042 });
        picked = true;
        $U.dialog.close(attrs);
        attrs.done({
            tables: [{ id: tableId.replace(/^Table\//, ""), path: x.name, friendlyName: x.name, sql: x.input, queryId: x.id }],
            product,
            rows,
        });
    };
    const openProduct = (product: Product) => {
        open = { product, tables: [], busy: true };
        api(`/workiq/data/products/${product.id}/tables`)
            .then((d) => open && (open.tables = (d?.tables ?? []).map((t: ProductTable) => ({ ...t, on: true }))))
            .catch((e) => $U.toast.open({ type: "error", message: e.message }))
            .finally(() => (open && (open.busy = false), m.redraw()));
    };
    const loadProduct = async () => {
        if (!open) return;
        const chosen = open.tables.filter((t) => t.on);
        if (!chosen.length) return;
        open.busy = true;
        m.redraw();
        // each table's path from the catalog (this also checks the person may read it)
        const tables: Array<Table> = [];
        for (const t of chosen) {
            const d = await api(`/repository/${encodeURIComponent(t.tableId)}`).catch(() => null);
            if (d?.path)
                tables.push({
                    id: t.tableId,
                    path: d.path,
                    friendlyName: t.name || d.friendlyName || d.name,
                    figure: d.figure,
                });
        }
        if (!tables.length) {
            open.busy = false;
            $U.toast.open({ type: "error", message: $L.l3034 });
            return m.redraw();
        }
        picked = true;
        $U.dialog.close(attrs);
        attrs.done({ tables, product: open.product, rows });
    };
    return {
        onremove: () => picked || attrs.done(null),
        view: () => (
            <article data-data-source>
                <header>
                    <h3 class="vp:text-xl">{$L.l2517}</h3>
                    {m(DialogControls, { dialog: attrs })}
                </header>
                <div>
                    <p>{$L.l2518}</p>
                    <div role="tablist" data-data-source-tabs>
                        {(
                            [
                                ["products", $L.l1781, "vp:i-[solar--box-bold-duotone]"],
                                ["tables", $L.l1195, "vp:i-[solar--database-bold-duotone]"],
                                ["queries", $L.l3043, "vp:i-[solar--code-file-bold-duotone]"],
                            ] as const
                        ).map(([k, label, icon]) => (
                            <button
                                type="button"
                                role="tab"
                                aria-selected={tab == k}
                                data-active={tab == k}
                                onclick={() => ((tab = k), (open = null), search())}
                            >
                                <i class={icon} />
                                {label}
                            </button>
                        ))}
                    </div>
                    <div data-data-source-bar>
                        <input
                            type="search"
                            placeholder={tab == "products" ? $L.l3035 : tab == "queries" ? $L.l3044 : $L.l2519}
                            value={q}
                            oncreate={({ dom }) => (dom as HTMLInputElement).focus()}
                            oninput={(e: InputEvent) => {
                                q = (e.target as HTMLInputElement).value;
                                clearTimeout(timer);
                                timer = window.setTimeout(search, 250);
                            }}
                        />
                        <select onchange={(e: Event) => (rows = +(e.target as HTMLSelectElement).value)}>
                            {ROW_OPTIONS.map((n) => (
                                <option value={n} selected={n == rows}>
                                    {n >= 1_000_000 ? $L.l2520 : `${n.toLocaleString()} ${$L.l2492}`}
                                </option>
                            ))}
                        </select>
                    </div>
                    {tab == "products" && open && (
                        <div data-data-source-product data-busy={open.busy}>
                            <header>
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-ghost vp:btn-xs"
                                    onclick={() => (open = null)}
                                >
                                    <i class="vp:i-[solar--alt-arrow-left-linear]" />
                                </button>
                                <b class="vp:grow">{open.product.name}</b>
                                <small>
                                    {open.tables.filter((t) => t.on).length} / {open.tables.length} {$L.l3036}
                                </small>
                            </header>
                            {open.tables.map((t) => (
                                <label>
                                    <input
                                        type="checkbox"
                                        class="vp:checkbox vp:checkbox-sm"
                                        checked={t.on}
                                        onchange={() => (t.on = !t.on)}
                                    />
                                    <i class="vp:i-[solar--database-bold-duotone]" />
                                    <span class="vp:grow">{t.name}</span>
                                </label>
                            ))}
                            {!open.busy && !open.tables.length && <p>{$L.l3037}</p>}
                            <footer>
                                <small>{$L.l3038}</small>
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-primary vp:btn-sm"
                                    disabled={open.busy || !open.tables.some((t) => t.on)}
                                    onclick={loadProduct}
                                >
                                    {open.busy ? (
                                        <i class="vp:i-[svg-spinners--ring-resize]" />
                                    ) : (
                                        <i class="vp:i-[solar--download-minimalistic-linear]" />
                                    )}
                                    {$L.l3039} {open.tables.filter((t) => t.on).length} {$L.l3036}
                                </button>
                            </footer>
                        </div>
                    )}
                    {tab == "products" && !open && (
                        <div data-data-source-list data-busy={busy}>
                            {products.map((p) => (
                                <button type="button" onclick={() => openProduct(p)}>
                                    <i
                                        class={
                                            p.kind == "product"
                                                ? "vp:i-[solar--box-bold-duotone]"
                                                : "vp:i-[solar--database-bold-duotone]"
                                        }
                                    />
                                    <span class="vp:grow vp:text-left">
                                        <b>{p.name}</b>
                                        <small>{p.kind == "product" ? $L.l2825 : $L.l3040}</small>
                                    </span>
                                    <small>
                                        {p.tables} {p.tables == 1 ? $L.l3041 : $L.l3036}
                                    </small>
                                </button>
                            ))}
                            {!busy && !products.length && <p>{$L.l2521}</p>}
                        </div>
                    )}
                    {tab == "queries" && (
                        <div data-data-source-list data-busy={busy}>
                            {queries.map((x) => (
                                <button type="button" onclick={() => chooseQuery(x)} title={x.input}>
                                    <i class="vp:i-[solar--code-file-bold-duotone]" />
                                    <span class="vp:min-w-0 vp:grow vp:text-left">
                                        <b>{x.name}</b>
                                        <small class="vp:truncate vp:font-mono">
                                            {x.input.replace(/\s+/g, " ").slice(0, 110)}
                                        </small>
                                    </span>
                                </button>
                            ))}
                            {!busy && !queries.length && <p>{$L.l3045}</p>}
                        </div>
                    )}
                    <div data-data-source-list data-busy={busy} hidden={tab != "tables"}>
                        {list.map((t) => (
                            <button type="button" onclick={() => choose(t)}>
                                <i class="vp:i-[solar--database-bold-duotone]" />
                                <span class="vp:grow vp:text-left">
                                    <b>{t.friendlyName || t.name || t.path}</b>
                                    <small>{t.path}</small>
                                </span>
                                {t.figure?.value != null && <small>{Number(t.figure.value).toLocaleString()}</small>}
                            </button>
                        ))}
                        {!busy && !list.length && <p>{$L.l2521}</p>}
                    </div>
                </div>
            </article>
        ),
    };
};

/** The same picker for linking: the tables (or saved queries) chosen and the row limit. */
export const pickDataSource = () => new Promise<Pick | null>((done) => $U.dialog.open(DataSourcePicker, { done } as Picker));

/** Spreadsheet column letters: 1 → A, 27 → AA. */
const colName = (n: number) => {
    let s = "";
    for (; n > 0; n = Math.floor((n - 1) / 26)) s = String.fromCharCode(65 + ((n - 1) % 26)) + s;
    return s;
};

type Editor = { execute: (c: string, p?: any) => Promise<any> };

/**
 * Data › Load from data source: the table's rows come through the Arrow endpoint into DuckDB-WASM, then go into a new
 * sheet in blocks (header row first) and become a table. The file records the table as a source, so the table's
 * lineage shows the spreadsheet.
 */
export const loadFromDataSource = async (editor: () => Editor | undefined, fileId: string) => {
    const pick = await new Promise<Pick | null>((done) => $U.dialog.open(DataSourcePicker, { done } as Picker));
    const ed = editor();
    if (!pick || !ed) return;
    const loaded: Array<string> = [];
    for (const table of pick.tables) {
        const ok = await loadTable(ed, table, pick.rows, fileId, pick.product);
        if (ok) loaded.push(ok);
    }
    if (pick.product && loaded.length)
        $U.toast.open({ type: "success", message: `${pick.product.name}: ${loaded.join(" · ")}` });
};

/** One table into a new tab (header row first, then rows in blocks), made a table, and recorded as the file's source. */
const loadTable = async (ed: Editor, table: Table, maxRows: number, fileId: string, product?: Product) => {
    $U.toast.open({ type: "info", message: `${$L.l2522} ${table.path}…` });
    try {
        const name = `sheet_${String(table.id).replace(/\W/g, "_")}`;
        // the query runs in the source database (the row limit is added there); rows stream back as Arrow into DuckDB-WASM
        const { grid } = await runArrowQuery(table.id, table.sql ?? `select * from ${table.path}`, maxRows, name);
        const duck = await import("@elements/DataGrid/duck");
        const cols = grid.columns.map((c) => c.name);
        const sheet = (table.friendlyName || table.path.split(".").at(-1) || "Data")
            .replace(/[\[\]:*?/\\]/g, " ")
            .slice(0, 31)
            .trim();
        await ed.execute("home.insertSheet", { name: sheet }).catch(() => undefined);
        await ed.execute("range.setValues", { range: "A1", values: [cols], parse: false });
        for (let off = 0; off < grid.loaded; off += CHUNK) {
            const rows = await duck.rows(`SELECT * FROM ${duck.ident(name)} LIMIT ${CHUNK} OFFSET ${off}`);
            const values = rows.map((r) =>
                cols.map((c) => {
                    const v = r[c];
                    return v == null
                        ? ""
                        : typeof v == "bigint"
                          ? Number(v)
                          : v instanceof Date
                            ? v.toISOString().slice(0, 19).replace("T", " ")
                            : typeof v == "object"
                              ? JSON.stringify(v)
                              : v;
                }),
            );
            await ed.execute("range.setValues", { range: `A${off + 2}`, values });
        }
        await ed
            .execute("insert.table", { range: `A1:${colName(cols.length)}${grid.loaded + 1}` })
            .catch(() => undefined);
        await duck.dropTable(name).catch(() => undefined);
        await fetch(`${$V.api.endpoints.root}/workiq/files/${fileId}/sources`, {
            method: "POST",
            credentials: "include",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify({ products: product ? [product.id] : [], tables: [table.id], how: "dataset" }),
        }).catch(() => undefined);
        const done = `${sheet} ${grid.loaded.toLocaleString()} ${$L.l2492}${grid.capped ? ` (${$L.l2494} ${maxRows.toLocaleString()})` : ""}`;
        if (!product)
            $U.toast.open({
                type: "success",
                message: `${grid.loaded.toLocaleString()} ${$L.l2492} · ${table.path}${grid.capped ? ` (${$L.l2494} ${maxRows.toLocaleString()})` : ""}`,
            });
        return done;
    } catch (e: any) {
        $U.toast.open({ type: "error", message: `${table.path}: ${e?.message ?? $L.l104}` });
        return null;
    }
};
