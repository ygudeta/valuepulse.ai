import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { DialogControls } from "@elements/DialogControls";
import { WorkIqShare } from "@modules/workiq/WorkIqShare";
import { pickDataSource } from "@modules/workiq/WorkIqDataSource";
import { chartsOf, colName, colIndex } from "@modules/workiq/WorkIqLinkedZip";
import type { WorkIq } from "@modules/workiq/workiq";

/**
 * Spreadsheets linked to live warehouse queries: a range of a sheet holds the rows of a saved query or a catalog table,
 * read-only (the sheet is protected, only the linked cells are locked), and can be refreshed by hand or on a schedule.
 * Formula columns beside the range extend to new rows, the Excel table behind the range grows, pivots refresh and charts
 * that ended at the range's last row follow it. The server keeps the link, its runs (lineage) and the last stored rows.
 */

type Ed = { execute: (c: string, p?: any) => Promise<any> };
export type LinkCtx = {
    file: WorkIq.File;
    rank: number;
    editor: () => Ed | undefined;
    ready: () => boolean;
    /** the editor's own window (its keys and clicks never reach this page's document) */
    win?: () => Window | null | undefined;
};

export type Link = {
    key: string;
    sheet: string;
    sourceKind: "query" | "table";
    sourceName: string;
    tableId: string;
    ownerId: number;
    owner?: string;
    rowCap: number;
    rows: number;
    totalRows: number | null;
    capped: boolean;
    version: number;
    appliedVersion: number;
    lastRefreshAt?: string;
    lastRefreshBy?: string;
    lastOrigin?: string;
    schedule: "off" | "hourly" | "daily";
    nextRunAt?: string;
    stoppedAt?: string;
    stopReason?: string;
    stopFix?: string;
};
type Data = { columns: Array<string>; rows: Array<Array<unknown>> };
/** What is linked: a saved query (queryId) or a catalog table (tableId). Never SQL: the server writes the statement itself. */
type Source = { tableId: string; queryId?: string; name: string; kind: "query" | "table"; rows?: number };

/**
 * Sheet protection for the linked range: every edit option off, so typing in, inserting into, deleting from, clearing and
 * formatting the locked range are refused. Only pivots stay on (they are read-only over the range). Cells beside the range are
 * unlocked, so the analyst's own cells stay editable.
 */
export const PROTECT_OPTIONS = {
    formatCells: false,
    formatColumns: false,
    formatRows: false,
    insertColumns: false,
    insertRows: false,
    insertHyperlinks: false,
    deleteColumns: false,
    deleteRows: false,
    sort: false,
    autoFilter: false,
    pivotTables: true,
    selectLockedCells: true,
    selectUnlockedCells: true,
};

/**
 * Protects the active sheet; the strict options first, the engine's defaults (also closed to edits) when it does not know them.
 * With the file's lock key as the password, the sheet's own Unprotect asks for a password nobody types: the engine refuses it,
 * and every edit inside the locked range is refused before it lands. Only an editor's browser gets the key from the server
 * (edit rights checked on each request), to write a refresh.
 */
const protect = async (ex: (c: string, p?: any) => Promise<any>, password?: string) => {
    const pw = password ? { password } : {};
    for (const options of [PROTECT_OPTIONS, {}]) {
        try {
            await ex("review.protectSheet", { ...options, ...pw });
            return true;
        } catch {
            /* try the next */
        }
    }
    return false;
};

/** Unprotects the active sheet to write it: with the lock key, else (a sheet locked before keys existed) without a password. */
const unprotect = async (ex: (c: string, p?: any) => Promise<any>, password?: string) => {
    if (password && (await ex("review.unprotectSheet", { password }).then(() => true, () => false))) return true;
    return ex("review.unprotectSheet").then(() => true, () => false);
};

/** Where formula columns are filled down from, and whether a fill is needed (zero old rows: the first data row is the template). */
export const fillPlan = (oldRows: number, nRows: number): { from: number; to: number } | null => {
    const from = oldRows > 0 ? oldRows + 1 : 2;
    return nRows + 1 > from ? { from, to: nRows + 1 } : null;
};

const root = () => $V.api.endpoints.root;
const call = async (fileId: string, path: string, method = "GET", body?: unknown) => {
    const r = await fetch(`${root()}/workiq/files/${fileId}/links${path}`, {
        method,
        credentials: "include",
        headers: body ? { "Content-Type": "application/json" } : undefined,
        body: body ? JSON.stringify(body) : undefined,
    });
    const d = await r.json().catch(() => null);
    if (!r.ok) throw Object.assign(new Error(d?.message ?? $L.l104), { status: r.status });
    return d?.data ?? d;
};

const state = {
    fileId: "",
    links: [] as Array<Link>,
    busy: new Set<string>(),
    /** a refresh that was refused or could not be applied: shown in the banner under the link */
    errors: {} as Record<string, string>,
    /** the version whose rows could not be put into the sheet: not tried again on its own */
    failed: {} as Record<string, number>,
    waited: 0,
    intentDone: false,
    sheetMissing: {} as Record<string, number>,
    /** announced message: an edit in the locked range was refused */
    notice: "",
    noticeTimer: 0,
    /** links whose sheet was checked this session to be locked with the key (not an older lock without a password) */
    secured: new Set<string>(),
};

/**
 * The password the file's linked sheets are protected with. The server hands it to editors only (403 for everyone else),
 * checking edit rights on every call, so it is asked for each time a write needs it and never kept.
 */
export const lockKey = async (ctx: LinkCtx): Promise<string> => ((await call(ctx.file.id, "/lock")) as { key: string }).key;

/** a key or clipboard action that would change a cell */
export const isEditAttempt = (e: { type: string; key?: string; ctrlKey?: boolean; metaKey?: boolean }) =>
    e.type == "paste" ||
    e.type == "cut" ||
    e.type == "beforeinput" ||
    (e.type == "keydown" &&
        (e.key == "Delete" || e.key == "Backspace" || e.key == "F2" || (e.key?.length == 1 && !e.ctrlKey && !e.metaKey)));

/** Does the selection (like "B3" or "A1:C4") touch the table range (like "A1:D40")? */
export const touchesRange = (selection: unknown, range: string) => {
    const a = parseRange(/:/.test(String(selection)) ? String(selection) : `${selection}:${selection}`);
    const b = parseRange(range);
    return !!a && !!b && a.c1 <= b.c2 && a.c2 >= b.c1 && a.r1 <= b.r2 && a.r2 >= b.r1;
};

/** Said aloud (and shown) when an edit lands in a locked linked range. */
const notify = (msg: string) => {
    state.notice = msg;
    window.clearTimeout(state.noticeTimer);
    state.noticeTimer = window.setTimeout(() => ((state.notice = ""), m.redraw()), 6000);
    m.redraw();
};

/** the banner polls the link list every this many 1.5 s ticks */
export const POLL_TICKS = 4;

const when = (iso?: string) =>
    iso ? new Date(iso).toLocaleString([], { dateStyle: "medium", timeStyle: "short" }) : "";
const q = (sheet: string) => `'${sheet.replace(/'/g, "''")}'`;
const tableName = (key: string) => `vpl_${key}`;
const nth = (n: number) => n.toLocaleString();

// ---- writing the range ----

const parseRange = (r: string) => {
    const mm = /^\$?([A-Z]+)\$?(\d+):\$?([A-Z]+)\$?(\d+)$/.exec(r.replace(/^.*!/, ""));
    return mm ? { c1: colIndex(mm[1]!), r1: +mm[2]!, c2: colIndex(mm[3]!), r2: +mm[4]! } : null;
};

/**
 * Puts the query's rows into the link's sheet, in place: the range, its table and everything that rests on it. First time:
 * a new sheet. Later: the table's old extent is replaced, formula columns beside it are filled down to the new rows,
 * pivots are refreshed and charts follow. The sheet is protected afterwards with only the linked cells locked.
 */
export const apply = async (ed: Ed, link: Link, data: Data, first: boolean, lock?: string) => {
    const ex = (c: string, p: any = {}) => ed.execute(c, p);
    const S = q(link.sheet),
        nCols = data.columns.length,
        nRows = data.rows.length;
    if (!nCols) throw new Error("The source returned no columns, so there is nothing to put in the sheet.");
    const before = await ex("document.inspect");
    const sheet = (before.sheets as Array<any>).find((s) => s.name == link.sheet);
    if (first) await ex("home.insertSheet", { name: link.sheet });
    else if (!sheet) throw new Error($L.linkedSheetGone.replace("%s%", link.sheet));
    await ex("sheet.activate", { sheet: link.sheet });
    await unprotect(ex, lock);
    let locked = false;
    try {
        const tname = tableName(link.key);
        const table = sheet?.tables?.find((t: any) => t.name == tname);
        const old = table ? parseRange(table.range) : null;
        // a range that had no rows has no table yet, only its header: it is as wide as this result
        const oldCols = old?.c2 ?? (first ? 0 : nCols),
            oldRows = old ? old.r2 - 1 : 0;
        // formula (and other) columns the analyst added beside the range
        const ext: Array<{ c: number; formula: boolean }> = [];
        for (let c = oldCols + 1; oldCols && c <= oldCols + 60; c++) {
            const a = colName(c);
            const r = await ex("sheet.read", { range: `${S}!${a}1:${a}2`, formulas: true });
            const v = (r?.values ?? []) as Array<Array<unknown>>;
            if (v.flat().every((x) => x == null || x === "")) break;
            ext.push({ c, formula: typeof v[1]?.[0] == "string" && String(v[1]![0]).startsWith("=") });
        }
        if (oldCols && ext.length && nCols != oldCols)
            throw new Error($L.linkedColumnsChanged.replace("%a%", String(oldCols)).replace("%b%", String(nCols)));
        const lastCol = ext.length ? ext[ext.length - 1]!.c : Math.max(oldCols, nCols);
        if (oldRows > nRows) {
            // fewer rows: the tail goes, formula cells beside it too. With no rows left, the first data row's formulas stay as the template.
            await ex("edit.clearContents", { range: `${S}!A${nRows + 2}:${colName(Math.max(nCols, oldCols))}${oldRows + 1}` });
            if (ext.length) {
                const keep = nRows == 0 ? 3 : nRows + 2;
                if (oldRows + 1 >= keep)
                    await ex("edit.clearContents", {
                        range: `${S}!${colName(ext[0]!.c)}${keep}:${colName(lastCol)}${oldRows + 1}`,
                    });
            }
        }
        if (oldCols > nCols)
            await ex("edit.clearContents", {
                range: `${S}!${colName(nCols + 1)}1:${colName(oldCols)}${Math.max(oldRows, nRows) + 1}`,
            });
        await ex("range.setValues", { range: `${S}!A1`, values: [data.columns], parse: false });
        for (let off = 0; off < nRows; off += 5000)
            await ex("range.setValues", { range: `${S}!A${off + 2}`, values: data.rows.slice(off, off + 5000) });
        const full = `A1:${colName(nCols)}${nRows + 1}`;
        if (nRows) {
            if (table) await ex("table.resize", { table: tname, range: full });
            else await ex("insert.table", { range: full, name: tname, header: true });
        }
        // formula columns: the formula of the last old row (the first data row when there were none) is carried down to the new rows
        const fill = fillPlan(oldRows, nRows);
        if (fill && nRows > oldRows)
            for (const e of ext.filter((x) => x.formula))
                await ex("edit.fillDown", { range: `${colName(e.c)}${fill.from}:${colName(e.c)}${fill.to}` });
        await ex("data.refreshAll", {}).catch(() => undefined);
        if (!first && nRows != oldRows)
            await extendCharts(ed, link.sheet, oldRows + 1, nRows + 1, before).catch(() => undefined);
        // read-only: every cell unlocked, the linked ones locked, then the sheet protected with every edit option off
        if (first) {
            // a readable first look: columns fit their values, the header row stays in view
            await ex("home.autofitColumnWidth", { cols: `A:${colName(nCols)}` }).catch(() => undefined);
            await ex("view.freezePanes", { cell: "A2" }).catch(() => undefined);
        }
        await ex("home.lockCell", { range: "A1:XFD1048576", on: false });
        await ex("home.lockCell", { range: full, on: true });
    } finally {
        locked = await protect(ex, lock);
    }
    // never leave the range looking locked when it is not: say so
    if (!locked) throw new Error($L.linkedNotLocked);
    if (!first && before.activeSheet != null)
        await ex("sheet.activate", { sheet: before.activeSheet }).catch(() => undefined);
    else await ex("selection.set", { range: "A1" }).catch(() => undefined);
};

/** Charts whose series ended at the old last row of the linked range now end at the new one. */
const extendCharts = async (ed: Ed, sheetName: string, oldLast: number, newLast: number, inspected: any) => {
    const inWorkbook = (inspected.sheets as Array<any>).flatMap((s) => s.charts ?? []);
    if (!inWorkbook.length) return;
    const saved = await ed.execute("file.saveBytes", { format: "xlsx" });
    const bytes = Uint8Array.from(atob(saved.base64), (c) => c.charCodeAt(0));
    const S = q(sheetName);
    for (const chart of await chartsOf(bytes)) {
        const vals = chart.series.map((s) => s.val).filter((r) => !!r);
        if (!vals.length || vals.some((r) => r!.sheet != sheetName || r!.r2 != oldLast)) continue;
        const match = inWorkbook.filter((c) => c.at == chart.at);
        if (match.length != 1) continue;
        const cols = vals.map((r) => r!.c1).sort((a, b) => a - b);
        if (cols[cols.length - 1]! - cols[0]! + 1 != new Set(cols).size) continue;
        const names = chart.series.map((s) => s.name).filter((r) => !!r);
        const startRow = names.length == vals.length ? names[0]!.r1 : vals[0]!.r1;
        const cat = chart.series[0]?.cat;
        await ed.execute("chart.selectData", {
            chart: match[0].id,
            range: `${S}!${colName(cols[0]!)}${startRow}:${colName(cols[cols.length - 1]!)}${newLast}`,
            ...(cat && cat.sheet == sheetName
                ? { categories: `${S}!${colName(cat.c1)}${cat.r1}:${colName(cat.c1)}${newLast}` }
                : {}),
        });
    }
};

// ---- the link's life ----

const refreshList = async (ctx: LinkCtx) => {
    const list = (await call(ctx.file.id, "")) as Array<Link>;
    // keep the order the person sees; an entry being worked on keeps its screen state
    state.links = list;
    m.redraw();
};

const markApplied = async (ctx: LinkCtx, link: Link) => {
    if (ctx.rank < 3) return;
    const v = await call(ctx.file.id, `/${link.key}/applied`, "POST", { version: link.version }).catch(() => null);
    if (v) Object.assign(link, v);
};

/** Rows a scheduled run (or somebody else's refresh) left that this sheet doesn't show yet. */
const applyPending = async (ctx: LinkCtx, link: Link) => {
    const ed = ctx.editor();
    if (!ed || state.busy.has(link.key) || state.failed[link.key] == link.version) return;
    state.busy.add(link.key);
    try {
        const d = await call(ctx.file.id, `/${link.key}/data`);
        const sheets = ((await ed.execute("document.inspect")).sheets as Array<any>).map((s) => s.name);
        if (!sheets.includes(link.sheet)) {
            // the file may still be loading: wait a few rounds before saying so
            if ((state.sheetMissing[link.key] = (state.sheetMissing[link.key] ?? 0) + 1) < 6) return;
            throw new Error($L.linkedSheetGone.replace("%s%", link.sheet));
        }
        await apply(ed, d.link, d, false, await lockKey(ctx));
        Object.assign(link, d.link);
        await markApplied(ctx, link);
        delete state.errors[link.key];
    } catch (e: any) {
        state.failed[link.key] = link.version;
        state.errors[link.key] = e?.message ?? $L.l104;
    } finally {
        state.busy.delete(link.key);
        m.redraw();
    }
};

const refresh = async (ctx: LinkCtx, link: Link) => {
    const ed = ctx.editor();
    if (!ed || state.busy.has(link.key)) return;
    state.busy.add(link.key);
    delete state.errors[link.key];
    m.redraw();
    try {
        const r = await call(ctx.file.id, `/${link.key}/refresh`, "POST");
        try {
            await apply(ed, r.link, r, false, await lockKey(ctx));
        } catch (e: any) {
            state.failed[link.key] = r.link.version;
            Object.assign(link, r.link);
            throw new Error($L.linkedNotApplied.replace("%s%", e?.message ?? ""));
        }
        Object.assign(link, r.link);
        await markApplied(ctx, link);
        $U.toast.open({ type: "success", message: `${link.sourceName} · ${nth(link.rows)} ${$L.l2492}` });
    } catch (e: any) {
        state.errors[link.key] = e?.message ?? $L.l104;
        $U.toast.open({ type: "error", message: state.errors[link.key]! });
    } finally {
        state.busy.delete(link.key);
        m.redraw();
    }
};

const sheetNameFor = async (ed: Ed, wanted: string) => {
    const names = ((await ed.execute("document.inspect")).sheets as Array<any>).map((s) => String(s.name).toLowerCase());
    const base = wanted.replace(/[\[\]:*?/\\]/g, " ").trim().slice(0, 27) || "Data";
    let name = base;
    for (let i = 2; names.includes(name.toLowerCase()); i++) name = `${base} (${i})`;
    return name;
};

/** Links these sources into the open file: the sharing notice first, then one sheet per source. */
export const linkSources = async (ctx: LinkCtx, sources: Array<Source>) => {
    const ed = ctx.editor();
    if (!ed || !sources.length) return;
    if (ctx.rank < 3) return $U.toast.open({ type: "info", message: $L.linkedNeedEdit });
    const notice = await call(ctx.file.id, "/share-notice").catch((e) => ($U.toast.open({ type: "error", message: e.message }), null));
    if (!notice) return;
    const cap = await new Promise<number | null>((done) =>
        $U.dialog.open(ShareNotice, {
            done,
            ctx,
            notice,
            names: sources.map((s) => s.name),
            rows: Math.min(sources[0]!.rows ?? notice.maxRows, notice.maxRows),
        } as NoticeAttrs),
    );
    if (!cap) return;
    for (const s of sources) {
        try {
            const sheet = await sheetNameFor(ed, s.name);
            const res = await call(ctx.file.id, "", "POST", {
                sheet,
                sourceKind: s.kind,
                // an id only: the server loads the saved query, or builds the table's SELECT, and checks it as this person
                ...(s.kind == "query" ? { queryId: s.queryId } : { tableId: s.tableId }),
                sourceName: s.name,
                rowCap: cap,
            });
            await apply(ed, res.link, res, true, await lockKey(ctx));
            await markApplied(ctx, res.link);
            // a refresh of the list may have brought it in already
            state.links = [...state.links.filter((l) => l.key != res.link.key), res.link];
            $U.toast.open({ type: "success", message: `${s.name} · ${nth(res.link.rows)} ${$L.l2492}` });
        } catch (e: any) {
            $U.toast.open({ type: "error", message: `${s.name}: ${e?.message ?? $L.l104}` });
        }
    }
    m.redraw();
};

/** Insert live data (spreadsheet menus): pick a saved query or a catalog table. */
export const insertLiveData = async (ctx: LinkCtx) => {
    const pick = await pickDataSource();
    if (!pick) return;
    await linkSources(
        ctx,
        pick.tables.map((t) => ({
            tableId: String(t.id).replace(/^Table\//, ""),
            queryId: t.queryId,
            name: t.friendlyName || t.name || t.path.split(".").at(-1) || "Data",
            kind: t.queryId ? "query" : "table",
            rows: pick.rows,
        })),
    );
};

/** What Explorer's "Open as linked sheet" leaves for the new file. */
const INTENT = "vp.linkIntent";
export const openAsLinkedSheet = async (source: Source) => {
    try {
        const r = await fetch(`${root()}/workiq/files/new`, {
            method: "POST",
            credentials: "include",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify({ kind: "spreadsheet", name: source.name }),
        });
        const d = await r.json().catch(() => null);
        if (!r.ok) throw new Error(d?.message ?? $L.l104);
        const file = d?.data ?? d;
        sessionStorage.setItem(INTENT, JSON.stringify({ fileId: file.id, source }));
        m.route.set($V.routes.list.workiqfile, { id: file.id });
    } catch (e: any) {
        $U.toast.open({ type: "error", message: e?.message ?? $L.l104 });
    }
};

// ---- dialogs ----

type NoticeAttrs = VPTypeApp.DialogAttributes & {
    /** the row limit chosen, or null when the person cancelled */
    done: (cap: number | null) => void;
    ctx: LinkCtx;
    notice: { people: number; teams: number; names: Array<string>; maxRows: number };
    names: Array<string>;
    rows: number;
};

/** Before linking: who the file is shared with sees the stored values, whether or not they can read the source. */
const ShareNotice: m.ClosureComponent<NoticeAttrs> = ({ attrs }) => {
    (attrs as Required<VPTypeApp.DialogAttributes>)._screen.size = "small";
    let answered = false,
        cap = attrs.rows;
    const finish = (ok: boolean) => {
        answered = true;
        $U.dialog.close(attrs);
        attrs.done(ok ? cap : null);
    };
    const caps = [...new Set([100, 1_000, 10_000, 100_000, attrs.notice.maxRows, attrs.rows].filter((n) => n <= attrs.notice.maxRows))].sort((a, b) => a - b);
    return {
        onremove: () => answered || attrs.done(null),
        view: () => {
            const { people, teams, maxRows } = attrs.notice;
            const who = [
                people ? `${people} ${people == 1 ? $L.linkedPerson : $L.linkedPeople}` : "",
                teams ? `${teams} ${teams == 1 ? $L.linkedTeam : $L.linkedTeams}` : "",
            ].filter(Boolean);
            return (
                <article data-linked-notice class="vp:space-y-3 vp:p-4">
                    <header class="vp:flex vp:items-center">
                        <h3 class="vp:grow vp:text-xl">{$L.linkedNoticeTitle}</h3>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    <p>
                        <b>{attrs.names.join(", ")}</b>
                    </p>
                    <p data-linked-shared class="vp:rounded vp:bg-warning/15 vp:p-2">
                        {who.length
                            ? $L.linkedNoticeShared.replace("%n%", who.join(` ${$L.linkedAnd} `))
                            : $L.linkedNoticeAlone}
                    </p>
                    {attrs.notice.names.length > 0 && <small>{attrs.notice.names.join(", ")}</small>}
                    <p>
                        <a
                            href="#"
                            data-linked-sharelist
                            class="vp:link vp:link-primary"
                            onclick={(e: Event) => (
                                e.preventDefault(),
                                $U.dialog.open(WorkIqShare, { entity: attrs.ctx.file, callback: () => undefined })
                            )}
                        >
                            {$L.linkedShareList}
                        </a>
                    </p>
                    <p class="vp:flex vp:items-center vp:gap-2">
                        <label for="linked-cap">{$L.linkedRowLimit}</label>
                        <select id="linked-cap" data-linked-cap class="vp:select vp:select-sm" onchange={(e: Event) => (cap = +(e.target as HTMLSelectElement).value)}>
                            {caps.map((n) => (
                                <option value={n} selected={n == cap}>
                                    {nth(n)}
                                </option>
                            ))}
                        </select>
                    </p>
                    <p>
                        <small>{$L.linkedLimit.replace("%n%", nth(maxRows))}</small>
                    </p>
                    <footer class="vp:flex vp:justify-end vp:gap-2">
                        <button type="button" class="vp:btn vp:btn-ghost vp:btn-sm" data-linked-cancel onclick={() => finish(false)}>
                            {$L.linkedCancel}
                        </button>
                        <button type="button" class="vp:btn vp:btn-primary vp:btn-sm" data-linked-confirm onclick={() => finish(true)}>
                            {$L.linkedLink}
                        </button>
                    </footer>
                </article>
            );
        },
    };
};

type LinkAttrs = VPTypeApp.DialogAttributes & { ctx: LinkCtx; link: Link };

const SCHEDULES: Array<Link["schedule"]> = ["off", "hourly", "daily"];
const scheduleLabel = (s: Link["schedule"]) => ({ off: $L.linkedOff, hourly: $L.linkedHourly, daily: $L.linkedDaily })[s];

const ScheduleDialog: m.ClosureComponent<LinkAttrs> = ({ attrs }) => {
    (attrs as Required<VPTypeApp.DialogAttributes>)._screen.size = "small";
    let kind = attrs.link.schedule,
        busy = false;
    const mine = String(attrs.link.ownerId) == String($V.user.me?.id);
    const save = async () => {
        busy = true;
        try {
            const v = await call(attrs.ctx.file.id, `/${attrs.link.key}/schedule`, "PUT", { kind });
            Object.assign(attrs.link, v);
            delete state.errors[attrs.link.key];
            $U.dialog.close(attrs);
        } catch (e: any) {
            $U.toast.open({ type: "error", message: e?.message ?? $L.l104 });
        } finally {
            busy = false;
            m.redraw();
        }
    };
    return {
        view: () => (
            <article data-linked-schedule-dialog class="vp:space-y-3 vp:p-4">
                <header class="vp:flex vp:items-center">
                    <h3 class="vp:grow vp:text-xl">{$L.linkedSchedule}</h3>
                    {m(DialogControls, { dialog: attrs })}
                </header>
                <p>{$L.linkedScheduleHelp.replace("%s%", attrs.link.owner ?? "")}</p>
                {!mine && <p class="vp:text-warning">{$L.linkedOwnerOnly}</p>}
                <div role="radiogroup" class="vp:flex vp:flex-col vp:gap-1">
                    {SCHEDULES.map((s) => (
                        <label class="vp:flex vp:items-center vp:gap-2">
                            <input
                                type="radio"
                                name="linked-schedule"
                                class="vp:radio vp:radio-sm"
                                checked={kind == s}
                                disabled={!mine}
                                onchange={() => (kind = s)}
                            />
                            {scheduleLabel(s)}
                        </label>
                    ))}
                </div>
                <footer class="vp:flex vp:justify-end vp:gap-2">
                    <button type="button" class="vp:btn vp:btn-ghost vp:btn-sm" onclick={() => $U.dialog.close(attrs)}>
                        {$L.linkedCancel}
                    </button>
                    <button
                        type="button"
                        class="vp:btn vp:btn-primary vp:btn-sm"
                        data-linked-schedule-save
                        disabled={!mine || busy}
                        onclick={save}
                    >
                        {$L.linkedSave}
                    </button>
                </footer>
            </article>
        ),
    };
};

const LineageDialog: m.ClosureComponent<LinkAttrs> = ({ attrs }) => {
    (attrs as Required<VPTypeApp.DialogAttributes>)._screen.size = "large";
    let d: any = null,
        error = "";
    call(attrs.ctx.file.id, `/${attrs.link.key}/lineage`)
        .then((x) => (d = x))
        .catch((e) => (error = e.message))
        .finally(() => m.redraw());
    const origin = (r: any) => ({ link: $L.linkedOriginLink, person: $L.linkedOriginPerson, agent: $L.linkedOriginAgent, schedule: $L.linkedOriginSchedule })[r.origin as string] ?? r.origin;
    return {
        view: () => (
            <article data-linked-lineage-dialog class="vp:space-y-3 vp:p-4">
                <header class="vp:flex vp:items-center">
                    <h3 class="vp:grow vp:text-xl">{$L.linkedLineage}</h3>
                    {m(DialogControls, { dialog: attrs })}
                </header>
                {error && <p class="vp:text-error">{error}</p>}
                {d && (
                    <div class="vp:space-y-3">
                        <p data-linked-lineage-source>
                            <b>{$L.linkedSource}</b>: {d.source.name} ({d.source.kind == "query" ? $L.linkedQuery : $L.linkedTable})
                        </p>
                        <pre data-linked-lineage-sql class="vp:max-h-40 vp:overflow-auto vp:rounded vp:bg-base-200 vp:p-2 vp:text-xs">
                            {d.source.sql}
                        </pre>
                        <table data-linked-lineage-runs class="vp:table vp:table-xs">
                            <thead>
                                <tr>
                                    <th>{$L.linkedWhen}</th>
                                    <th>{$L.linkedBy}</th>
                                    <th>{$L.linkedRunAs}</th>
                                    <th>{$L.linkedOrigin}</th>
                                    <th>{$L.linkedRowsCol}</th>
                                    <th>{$L.linkedResult}</th>
                                </tr>
                            </thead>
                            <tbody>
                                {d.runs.map((r: any) => (
                                    <tr data-result={r.result}>
                                        <td>{when(r.at)}</td>
                                        <td>{r.by}</td>
                                        <td>{r.runAs}</td>
                                        <td>{origin(r)}</td>
                                        <td>{nth(r.rows)}</td>
                                        <td title={r.message ?? ""}>
                                            {r.result}
                                            {r.message ? `: ${r.message}` : ""}
                                        </td>
                                    </tr>
                                ))}
                            </tbody>
                        </table>
                    </div>
                )}
            </article>
        ),
    };
};

/**
 * The safety net behind the password: once per session each linked sheet is checked to be locked with the file's key (a sheet
 * locked before keys existed can be unprotected without a password, so it is locked again with the key), and a linked sheet
 * found unprotected (an older copy of the file, or someone who had the key) is locked again with its stored values restored.
 */
const reprotect = async (ctx: LinkCtx) => {
    const ed = ctx.editor();
    if (!ed) return;
    const doc = await ed.execute("document.inspect");
    const active = doc?.activeSheet;
    let moved = false;
    for (const l of state.links) {
        const s = ((doc?.sheets ?? []) as Array<any>).find((x) => x.name == l.sheet);
        const open = s?.protected === false;
        if (!s || state.busy.has(l.key) || (!open && state.secured.has(l.key))) continue;
        state.busy.add(l.key);
        try {
            // the key first: a sheet is never unprotected without the means to lock it again
            const key = await lockKey(ctx);
            await ed.execute("sheet.activate", { sheet: l.sheet });
            moved = true;
            // locked with the key: Unprotect without it is refused, and nothing needs doing
            if (!open && !(await ed.execute("review.unprotectSheet", {}).then(() => true, () => false))) {
                state.secured.add(l.key);
                continue;
            }
            // anything typed while the sheet was open is replaced by the stored values again, and the range is locked with the key
            const d = await call(ctx.file.id, `/${l.key}/data`);
            await apply(ed, d.link, d, false, key);
            Object.assign(l, d.link);
            state.secured.add(l.key);
            if (open) notify($L.linkedRefused.replace("%s%", l.sourceName));
        } catch {
            /* the next check tries again */
        } finally {
            state.busy.delete(l.key);
        }
    }
    if (moved && active != null) await ed.execute("sheet.activate", { sheet: active }).catch(() => undefined);
};

// ---- the banner ----

const unlink = async (ctx: LinkCtx, link: Link) => {
    const ok = confirm($L.linkedUnlinkAsk.replace("%s%", link.sourceName));
    if (!ok) return;
    try {
        // the key is read before the link goes (the last link of a file takes the key with it)
        const key = await lockKey(ctx).catch(() => undefined);
        await call(ctx.file.id, `/${link.key}`, "DELETE");
        const ed = ctx.editor();
        // the range becomes ordinary cells: the sheet is unprotected, the table stays
        if (ed) {
            await ed.execute("sheet.activate", { sheet: link.sheet }).catch(() => undefined);
            await unprotect((c, p) => ed.execute(c, p ?? {}), key);
        }
        state.links = state.links.filter((l) => l.key != link.key);
    } catch (e: any) {
        $U.toast.open({ type: "error", message: e?.message ?? $L.l104 });
    }
    m.redraw();
};

const rowsText = (l: Link) =>
    l.capped
        ? l.totalRows != null
            ? $L.linkedBannerCap.replace("%n%", nth(l.rows)).replace("%m%", nth(l.totalRows))
            : $L.linkedBannerCapUnknown.replace("%n%", nth(l.rows))
        : `${nth(l.rows)} ${$L.l2492}`;

const Row: m.Component<{ ctx: LinkCtx; link: Link }> = {
    view: ({ attrs: { ctx, link } }) => {
        const busy = state.busy.has(link.key);
        return (
            <div data-linked-banner data-key={link.key} role="region" aria-label={$L.linkedBanner} class="vp:border-b vp:border-base-300 vp:bg-base-200 vp:px-3 vp:py-1 vp:text-sm">
                <div class="vp:flex vp:flex-wrap vp:items-center vp:gap-x-3 vp:gap-y-1">
                    <i class="vp:i-[solar--link-round-bold-duotone]" />
                    <b data-linked-source>{link.sourceName}</b>
                    <span data-linked-rows>{rowsText(link)}</span>
                    <span data-linked-readonly title={$L.linkedReadOnlyHint}>
                        <i class="vp:i-[solar--lock-keyhole-minimalistic-linear]" /> {$L.linkedReadOnly}
                    </span>
                    <span data-linked-last>
                        {link.lastRefreshAt
                            ? $L.linkedLast
                                  .replace("%t%", when(link.lastRefreshAt))
                                  .replace("%who%", link.lastOrigin == "schedule" ? $L.linkedBySchedule : (link.lastRefreshBy ?? ""))
                            : ""}
                    </span>
                    {link.schedule != "off" && !link.stoppedAt && (
                        <span data-linked-next>
                            {scheduleLabel(link.schedule)}
                            {link.nextRunAt ? ` · ${$L.linkedNext.replace("%t%", when(link.nextRunAt))}` : ""}
                        </span>
                    )}
                    <span class="vp:grow" />
                    <button type="button" class="vp:btn vp:btn-primary vp:btn-xs" data-linked-refresh disabled={busy} onclick={() => refresh(ctx, link)}>
                        <i class={busy ? "vp:i-[svg-spinners--ring-resize]" : "vp:i-[solar--refresh-linear]"} />
                        {busy ? $L.linkedRefreshing : $L.linkedRefresh}
                    </button>
                    <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs" data-linked-schedule onclick={() => $U.dialog.open(ScheduleDialog, { ctx, link } as LinkAttrs)}>
                        <i class="vp:i-[solar--clock-circle-linear]" /> {$L.linkedSchedule}: {scheduleLabel(link.schedule)}
                    </button>
                    <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs" data-linked-lineage onclick={() => $U.dialog.open(LineageDialog, { ctx, link } as LinkAttrs)}>
                        <i class="vp:i-[solar--routing-2-linear]" /> {$L.linkedLineage}
                    </button>
                    {ctx.rank >= 3 && (
                        <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs" data-linked-unlink onclick={() => unlink(ctx, link)}>
                            {$L.linkedUnlink}
                        </button>
                    )}
                </div>
                {link.capped && (
                    <p data-linked-cap-warning class="vp:mt-1 vp:rounded vp:bg-warning/20 vp:px-2 vp:py-0.5">
                        <i class="vp:i-[solar--danger-triangle-linear]" /> {$L.linkedCapWarn}
                    </p>
                )}
                {link.stoppedAt && (
                    <p data-linked-stopped role="status" aria-live="polite" class="vp:mt-1 vp:rounded vp:bg-error/15 vp:px-2 vp:py-0.5">
                        <i class="vp:i-[solar--close-circle-linear]" />{" "}
                        <b>{$L.linkedStopped.replace("%t%", when(link.stoppedAt))}</b>: {link.stopReason} {link.stopFix} {$L.linkedStoredKept}
                    </p>
                )}
                {state.errors[link.key] && (
                    <p data-linked-error class="vp:mt-1 vp:rounded vp:bg-error/15 vp:px-2 vp:py-0.5" role="alert">
                        <i class="vp:i-[solar--close-circle-linear]" /> {state.errors[link.key]}
                    </p>
                )}
            </div>
        );
    },
};

export const LinkedBanner: m.ClosureComponent<{ ctx: LinkCtx }> = ({ attrs }) => {
    let timer = 0,
        ticks = 0;
    const ctx = () => attrs.ctx;
    /** another file opened in this page: start from its links */
    const ensureFile = (c: LinkCtx) => {
        if (state.fileId == c.file.id) return;
        Object.assign(state, { fileId: c.file.id, links: [], errors: {}, failed: {}, intentDone: false, sheetMissing: {} });
        state.busy.clear();
        state.secured.clear();
        ticks = 0;
        refreshList(c).catch(() => undefined);
    };
    const tick = async () => {
        const c = ctx();
        ensureFile(c);
        if (!c.ready()) return;
        listen(c.win?.());
        ticks++;
        // Explorer's "Open as linked sheet": the new file links its source once its editor is up
        if (!state.intentDone) {
            state.intentDone = true;
            const raw = sessionStorage.getItem(INTENT);
            if (raw) {
                try {
                    const it = JSON.parse(raw);
                    if (it.fileId == c.file.id) {
                        sessionStorage.removeItem(INTENT);
                        await linkSources(c, [it.source]);
                    }
                } catch {}
            }
        }
        // one cheap list call every 6 s, for readers as well as editors: a scheduled run that stopped shows in the banner at once
        if (ticks % POLL_TICKS == 0 && !document.hidden) await refreshList(c).catch(() => undefined);
        if (c.rank >= 3)
            for (const l of state.links) if (l.version > l.appliedVersion) await applyPending(c, l);
        // the sheet's own Unprotect asks for the lock key, which nobody types: this is only the safety net for sheets locked
        // before keys existed or opened from an older copy (edit rights only)
        if (c.rank >= 3 && state.links.length && state.busy.size == 0) await reprotect(c).catch(() => undefined);
    };
    ensureFile(attrs.ctx);
    /** an edit attempt while the selection is inside a linked range: tell the person it is refused */
    let watching = false;
    const onEdit = (e: Event) => {
        if (watching || !isEditAttempt(e as any)) return;
        const c = ctx();
        const ed = c.editor();
        if (!ed || !state.links.length) return;
        watching = true;
        ed.execute("document.inspect")
            .then((doc: any) => {
                const name = (doc?.sheets ?? [])[doc?.activeSheet]?.name ?? doc?.activeSheet;
                const sel = doc?.selection ?? doc?.activeCell ?? "A1";
                for (const l of state.links) {
                    if (l.sheet != name) continue;
                    const t = ((doc.sheets as Array<any>) ?? []).find((s) => s.name == l.sheet)?.tables?.find((x: any) => x.name == tableName(l.key));
                    if (t?.range && touchesRange(sel, t.range)) return notify($L.linkedRefused.replace("%s%", l.sourceName));
                }
            })
            .catch(() => undefined)
            .finally(() => (watching = false));
    };
    const events = ["keydown", "paste", "cut", "beforeinput"];
    /** a menu click (like Unprotect) is followed by an immediate check instead of waiting for the next tick */
    let recheck = 0;
    const onClick = () => {
        window.clearTimeout(recheck);
        recheck = window.setTimeout(() => {
            const c = ctx();
            if (c.rank >= 3 && c.ready() && state.links.length && state.busy.size == 0) reprotect(c).catch(() => undefined);
        }, 150);
    };
    /** the editor's window too (a new one after each reload of the frame): typing happens there */
    let frameWin: Window | null = null;
    const unlisten = () => {
        if (!frameWin) return;
        try {
            frameWin.removeEventListener("click", onClick, true);
            for (const t of events) frameWin.removeEventListener(t, onEdit, true);
        } catch {
            /* the frame is gone */
        }
        frameWin = null;
    };
    const listen = (w: Window | null | undefined) => {
        if (!w || w == frameWin) return;
        unlisten();
        try {
            w.addEventListener("click", onClick, true);
            for (const t of events) w.addEventListener(t, onEdit, true);
            frameWin = w;
        } catch {
            /* not reachable */
        }
    };
    return {
        oncreate: () => {
            document.addEventListener("click", onClick, true);
            timer = window.setInterval(() => tick().catch(() => undefined), 1500);
            for (const t of events) document.addEventListener(t, onEdit, true);
        },
        onremove: () => {
            window.clearInterval(timer);
            window.clearTimeout(recheck);
            document.removeEventListener("click", onClick, true);
            for (const t of events) document.removeEventListener(t, onEdit, true);
            unlisten();
        },
        view: () =>
            state.links.length ? (
                <div data-linked>
                    {state.links.map((l) => m(Row, { key: l.key, ctx: attrs.ctx, link: l }))}
                    <p data-linked-refused role="status" aria-live="polite" class={state.notice ? "vp:bg-warning/20 vp:px-3 vp:py-0.5 vp:text-sm" : "vp:sr-only"}>
                        {state.notice}
                    </p>
                </div>
            ) : null,
    };
};
