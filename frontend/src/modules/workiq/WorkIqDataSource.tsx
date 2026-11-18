import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { DialogControls } from "@elements/DialogControls";
import { runArrowQuery } from "@elements/DataGrid/arrowQuery";

type Table = { id: string; path: string; friendlyName?: string; name?: string; figure?: { value?: number } };
type Pick = { table: Table; rows: number };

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
        list: Array<Table> = [],
        rows = 10_000,
        timer = 0,
        busy = false,
        picked = false;
    const search = () => {
        busy = true;
        fetch(`${$V.api.endpoints.root}/repository?search=${encodeURIComponent(q)}&limit=12`, {
            credentials: "include",
        })
            .then((r) => r.json())
            .then(
                (d) =>
                    (list = (d?.data ?? []).filter((t: any) =>
                        ["table", "view"].includes(String(t.type).toLowerCase()),
                    )),
            )
            .catch(() => (list = []))
            .finally(() => ((busy = false), m.redraw()));
    };
    search();
    const choose = (table: Table) => {
        picked = true;
        $U.dialog.close(attrs);
        attrs.done({ table, rows });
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
                    <div data-data-source-bar>
                        <input
                            type="search"
                            placeholder={$L.l2519}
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
                    <div data-data-source-list data-busy={busy}>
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
    const { table } = pick;
    $U.toast.open({ type: "info", message: `${$L.l2522} ${table.path}…` });
    try {
        const name = `sheet_${String(table.id).replace(/\W/g, "_")}`;
        const { grid } = await runArrowQuery(table.id, `select * from ${table.path}`, pick.rows, name);
        const duck = await import("@elements/DataGrid/duck");
        const cols = grid.columns.map((c) => c.name);
        const sheet = (table.friendlyName || table.path.split(".").at(-1) || "Data")
            .replace(/[\[\]:*?/\\]/g, " ")
            .slice(0, 31);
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
            body: JSON.stringify({ products: [], tables: [table.id], how: "dataset" }),
        }).catch(() => undefined);
        $U.toast.open({
            type: "success",
            message: `${grid.loaded.toLocaleString()} ${$L.l2492} · ${table.path}${grid.capped ? ` (${$L.l2494} ${pick.rows.toLocaleString()})` : ""}`,
        });
    } catch (e: any) {
        $U.toast.open({ type: "error", message: e?.message ?? $L.l104 });
    }
};
