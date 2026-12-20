import m from "mithril";
import * as monaco from "monaco-editor";
import "@core/monacoEditor";
import { splitStatements, statementAt, withoutLeadingComments } from "@core/sqlStatements";
import { describeSqlError } from "@core/sqlErrors";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { EntityPick } from "@elements/EntityPick";
import { ResizePanels } from "@elements/ResizePanels";
import { SQLWorkspace } from "@elements/SQLWorkspace";
import { runArrowQuery } from "@elements/DataGrid/arrowQuery";
import { applyAgentLayout, pivotOnScreen } from "@elements/DataGrid/Pivot";
import { WorkIqDialog } from "@modules/workiq/WorkIqDialog";
import { openAsLinkedSheet } from "@modules/workiq/WorkIqLinked";
import { AddToDashboard } from "@modules/aichats/AddToDashboard";
import type { ChartSpec } from "@elements/DataGrid/AutoChart";

/**
 * Save to source (Sigma-style write-back): the query plus the grid's steps become a new view or table in the table's
 * own database. The dialog shows the destination, a schema picker and the exact statement; the backend translates,
 * checks and creates it.
 */
const saveToSource =
    (repositoryId: string, sourceSql: string, path: string) => async (transform: string, summary: string) =>
        $U.dialog.open(SaveToSource, { repositoryId, sourceSql, transform, summary, path });
import { ChatInput } from "@modules/aichats/ChatInput";
import { AssistantPanel, AssistantToggle } from "@elements/AssistantPanel";
import { SaveToSource } from "@elements/SaveToSource";
import { EntityProfile } from "@elements/EntityProfile";
import { FloatingPopper } from "@elements/FloatingPopper";
import { BIBoardUpsert } from "@elements/lazyViews";
import { updateSQLModelRepos, createSQLModel, setSQLModelMeasures, type BusinessMeasure } from "@core/sql";
import { ConversationList } from "@modules/aichats/ConversationList";
import { RepositoriesTree } from "@modules/repositories/RepositoriesTree";

interface ExplorerSQL {
    query: VPTypeExplorer.Query;
    editor: {
        instance: monaco.editor.IStandaloneCodeEditor;
        container: HTMLElement;
    };
    workbench: VPTypeExplorer.Workbench;
    hub: VPTypeApp.HubInstance;
    isActive?: boolean;
    callbacks?: {
        update?: () => void;
        delete?: () => void;
    };
    /** the page's chrome: the tab strip (above the editor), the saved queries, and the left panel's switch */
    chrome?: {
        tabs: () => m.Children;
        queries: () => m.Children;
        left: "schema" | "queries";
        setLeft: (v: "schema" | "queries") => void;
        newQuery: () => m.Children;
        saveNew: (query: VPTypeExplorer.Query) => void;
    };
}

/**
 * Save to WorkIQ: the grid's rows as shown become an Excel workbook (one sheet, an Excel table) in My Drive, recorded
 * as built from the table, then open in the spreadsheet editor for formulas.
 */
const saveToWorkIq =
    (repositoryId: string, defaultName: string, productId?: string | number) =>
    async (rows: () => Promise<Uint8Array>, summary: string) => {
        const name = await WorkIqDialog.ask({
            title: $L.l2523,
            message: `${$L.l2524}${summary ? ` (${summary})` : ""}.`,
            value: defaultName,
            ok: $L.l2525,
        });
        if (!name) return;
        $U.toast.open({ type: "info", message: `${$L.l2526}…` });
        try {
            const body = await rows();
            const qs = new URLSearchParams({ name, table: repositoryId });
            if (productId) qs.set("product", String(productId));
            const res = await fetch(`${$V.api.endpoints.root}/workiq/files/from-data?${qs}`, {
                method: "POST",
                credentials: "include",
                headers: { "Content-Type": "application/vnd.apache.arrow.stream" },
                body: body as unknown as BodyInit,
            });
            const out = await res.json().catch(() => null);
            if (!res.ok) throw new Error(out?.message ?? res.statusText);
            $U.toast.open({
                type: "success",
                message: `${out.file.name} · ${Number(out.rows).toLocaleString()} ${$L.l2492}`,
            });
            m.route.set(`/workiq/file/${out.file.id}`);
        } catch (e) {
            $U.toast.open({ type: "error", message: String((e as Error)?.message ?? e) });
        }
    };

/** what a statement would read, before it runs (POST query/estimate) */
type QueryEstimate = {
    platform: string;
    tables: Array<{ name: string; fullName?: string; rows?: number }>;
    rows?: number;
    bytes?: number;
    costUsd?: number;
    warnings: Array<string>;
    exact: boolean;
};

/** 13215676 -> "13.2 MB" */
const bytesLabel = (b: number) => {
    const u = ["B", "KB", "MB", "GB", "TB", "PB"];
    let i = 0,
        v = b;
    while (v >= 1000 && i < u.length - 1) ((v /= 1000), i++);
    return `${v >= 100 || i == 0 ? Math.round(v) : v.toFixed(1)} ${u[i]}`;
};
const usd = (x: number) => (x <= 0 ? "$0" : x < 0.0001 ? "< $0.0001" : x < 1 ? `$${x.toFixed(4)}` : `$${x.toFixed(2)}`);

/** A failed run: the error in words (sqlErrors) and where it is in the editor */
type RunFailure = import("@core/sqlErrors").SqlError & {
    sql: string;
    /** 1-based statement number in the last Run all */
    statement?: number;
    editorLine?: number;
    editorColumn?: number;
};

/** One statement of a Run all: its SQL, how it went, and its result */
type RunEntry = {
    sql: string;
    state: "waiting" | "running" | "done" | "error" | "skipped";
    rows?: number;
    ms?: number;
    error?: string;
    /** the failure, as the error panel shows it */
    failure?: RunFailure;
    grid?: import("@elements/DataGrid/DataGrid").DataGrid;
};

export const ExplorerSQL: m.ClosureComponent<ExplorerSQL> = ({
    attrs: {
        hub,
        query,
        callbacks,
        workbench,
        editor: { container, instance },
    },
}) => {
    workbench.enter = () => {
        editor.placeholder.appendChild(container);
        instance.setModel(editor.model);
        // Run / Run all shortcuts (⌘/Ctrl+Enter, ⇧⌘/Ctrl+Shift+Enter): one editor serves every tab, so the keys call
        // whichever tab is on screen
        const shared = instance as any;
        shared.__vpRun = () => run();
        shared.__vpSave = () => saveQuery();
        shared.__vpFormat = () => formatQuery();
        // drops from the schema tree (a table's path, a column's name): inserted as typed text where the pointer is
        // (Monaco's own drop handling reads it as a snippet and leaves "$0" behind)
        if (!shared.__vpDrop) {
            shared.__vpDrop = true;
            instance.updateOptions({ dropIntoEditor: { enabled: false } });
            const host = instance.getDomNode();
            host?.addEventListener("dragover", (e) => e.preventDefault());
            host?.addEventListener("drop", (e) => {
                const text = e.dataTransfer?.getData("text/plain");
                if (!text) return;
                e.preventDefault();
                const target = instance.getTargetAtClientPoint(e.clientX, e.clientY);
                const pos = target?.position ?? instance.getPosition();
                const model = instance.getModel();
                if (!pos || !model) return;
                // a space on either side unless one is there already
                const line = model.getLineContent(pos.lineNumber);
                const before = line[pos.column - 2] ?? " ",
                    after = line[pos.column - 1] ?? " ";
                const insert = `${/\s|\(|,/.test(before) ? "" : " "}${text}${/\s|\)|,/.test(after) ? "" : " "}`;
                instance.executeEdits("vp-drop", [
                    {
                        range: new monaco.Range(pos.lineNumber, pos.column, pos.lineNumber, pos.column),
                        text: insert,
                        forceMoveMarkers: true,
                    },
                ]);
                instance.focus();
            });
        }
        if (!shared.__vpEditKeys) {
            shared.__vpEditKeys = true;
            // ⌘/Ctrl+S saves, ⇧⌥F formats (as in VS Code)
            instance.addCommand(monaco.KeyMod.CtrlCmd | monaco.KeyCode.KeyS, () => shared.__vpSave?.());
            instance.addCommand(monaco.KeyMod.Shift | monaco.KeyMod.Alt | monaco.KeyCode.KeyF, () =>
                shared.__vpFormat?.(),
            );
        }
        // the estimate follows the statement under the cursor (one editor serves every tab)
        shared.__vpCursor = () => scheduleEstimate();
        if (!shared.__vpCursorWatch) {
            shared.__vpCursorWatch = true;
            instance.onDidChangeCursorSelection(() => shared.__vpCursor?.());
        }
        scheduleEstimate();
        // the tab's business measures for autocomplete (once; again when its table changes)
        measuresLoaded || ((measuresLoaded = true), loadMeasures());
        shared.__vpRunAll = () => executeAll();
        if (!shared.__vpKeys) {
            shared.__vpKeys = true;
            instance.addCommand(monaco.KeyMod.CtrlCmd | monaco.KeyCode.Enter, () => shared.__vpRun?.());
            instance.addCommand(monaco.KeyMod.CtrlCmd | monaco.KeyMod.Shift | monaco.KeyCode.Enter, () =>
                shared.__vpRunAll?.(),
            );
        }
        instance.restoreViewState(editorState);
        requestAnimationFrame(() => instance.focus());
    };
    workbench.leave = () => {
        editorState = instance.saveViewState();
    };

    let measuresLoaded = false;
    /** the page's chrome (save dialog for a new query), kept from the last view */
    let chromeRef: ExplorerSQL["chrome"] | undefined;
    let wrapper = null as null | Element, //Assistant wrapper
        /** the PulseIQ panel on the right (Ask PulseIQ in the toolbar); focus goes to it only when opened by hand */
        assistant = { open: true, focus: false },
        editorState = null as null | monaco.editor.ICodeEditorViewState,
        currentRepositoryID = query.repository?.id;

    const stores = { biboards: {} },
        history = [] as VPTypeExplorer.SQLHistory,
        //session = $U.random.id(),
        transient = {} as VPTypeAIChats.Transient,
        conversations = [] as VPTypeAIChats.Conversations,
        status = { query: { busy: false, error: null as null | Error } },
        queryState = $U.http.document<VPTypeExplorer.ResultTable>({
            path: $V.api.endpoints.repository.query,
            status: status.query,
        }),
        editor = {
            //model: monaco.editor.createModel(query.input || "", LanguageIdEnum.SPARK),
            model: createSQLModel(query.input || "", query.repository?.platform?.key),
            placeholder: document.createElement("div"),
        },
        // the canvas grid holds a million rows: the limit is how much to bring into the browser
        limits = {
            list: [1_000, 10_000, 100_000, 1_000_000, 2_000_000],
            current: 100_000,
        },
        result = {
            key: $U.random.id(), //Added for performance,
            table: queryState.data,
            grid: undefined as import("@elements/DataGrid/DataGrid").DataGrid | undefined,
            /** Run all: one entry per statement, in order (each keeps its own result) */
            runs: [] as Array<RunEntry>,
            /** the last run's failure: the error panel in place of the grid, and a marker in the editor */
            failure: null as RunFailure | null,
            active: -1,
        },
        respositoriesState = $U.http.collection<VPTypeRepositories.RepositoryCompound>({
            path: $V.api.endpoints.repository.collection,
            params: {
                from: query.source.from,
                entity: query.source.entity.id,
            },
        }),
        /**
         * "Ask next" belongs at the end of the answer, after the chart and the reading of the numbers: it is taken out
         * of the SQL answer and put back once the run is read (or as soon as nothing more is coming).
         */
        later = { followups: undefined as any },
        placeFollowups = () => {
            const chunk = later.followups;
            if (!chunk) return;
            later.followups = undefined;
            conversations.push({ type: "response", chunks: [chunk] } as any);
            m.redraw();
            requestAnimationFrame(() => wrapper?.scrollTo({ behavior: "smooth", top: wrapper.scrollHeight }));
        },
        /** the chart on the Visualization tab for the current result, and the SQL that produced it */
        shown = { spec: undefined as ChartSpec | undefined, sql: "" },
        /**
         * The chart you made → PulseBI: the chart as it is on the Visualization tab (type, axes, measures, colour-by)
         * becomes a live widget on a new dashboard or a new page of an existing one; no AI, nothing re-asked.
         */
        chartToDashboard = async () => {
            document.body.click();
            const grid = result.grid;
            if (!grid || !shown.sql) return $U.toast.open({ type: "info", message: $L.l2651 });
            let spec = shown.spec;
            if (!spec) {
                // the chart tab was never opened: the automatic pick
                const viz = await import("@elements/DataGrid/AutoChart"),
                    duck = await import("@elements/DataGrid/duck"),
                    prof = await viz.profile(grid.table, grid.columns);
                spec =
                    viz.pickType(prof, await duck.rows(`SELECT * FROM ${duck.ident(grid.table)} LIMIT 12`)) ??
                    undefined;
            }
            if (!spec) return $U.toast.open({ type: "info", message: $L.l2651 });
            const viz = await import("@elements/DataGrid/AutoChart"),
                title = query.name || query.repository?.name || "Explorer chart",
                platform = grid.platform || query.repository?.platform?.key,
                cartesianish = !["map", "kpi", "gauge", "table", "scatter", "bubble"].includes(spec.type),
                // one widget per panel, as the Visualization tab draws it (counts, money and rates apart)
                groups = cartesianish ? viz.measureGroups(spec) : [spec.measures],
                visuals = groups.map((measures, i) => {
                    const part: ChartSpec = {
                            ...spec!,
                            measures,
                            type: spec!.type == "combo" && i > 0 ? "line" : spec!.type,
                        },
                        name =
                            groups.length > 1
                                ? `${title} · ${measures.map((m) => m.replace(/_/g, " ")).join(", ")}`
                                : title,
                        dims = [part.x, part.y, part.series, part.label].filter((d): d is string => !!d),
                        widget: VPTypeAIChats.AnswerWidget = {
                            title: name,
                            // the chart's data, grouped and rolled up as shown (the dashboard draws the same picture)
                            sql: viz.chartSql(shown.sql, part, platform),
                            chartType: part.type,
                            measures: part.measures,
                            dimensions: part.type == "scatter" || part.type == "bubble" ? dims.slice(1) : dims,
                            ...(cartesianish
                                ? { x: part.x, y: part.measures, series: part.series ?? part.y }
                                : part.type == "scatter" || part.type == "bubble"
                                  ? { x: part.x, y: part.measures.slice(0, 1), size: part.measures[1] }
                                  : {}),
                        };
                    return { key: `chart-${i}`, title: name, widget, featured: true };
                }),
                fromProduct = query.source?.from == "product";
            $U.dialog.open(AddToDashboard, {
                title,
                productId: fromProduct ? (query.source.entity as any)?.id : undefined,
                repositoryId: fromProduct ? undefined : currentRepositoryID,
                visuals,
            });
        },
        /** tables in the tree (id, name, path), to find what the catalog says about a result column */
        tables = [] as Array<{ id: string; name?: string; path?: string }>,
        definitions = new Map<string, Promise<Array<any>>>(),
        /**
         * A result column as the catalog describes it: from the definitions of the tables the query reads (the one
         * selected in the tree first), matched by column name.
         */
        columnMeta = async (name: string): Promise<import("@elements/DataGrid/DataGrid").ColumnMeta | undefined> => {
            const sql = (shown.sql || query.input || "").toLowerCase();
            const ids = [
                currentRepositoryID,
                ...tables
                    .filter((t) => {
                        const n = (t.name || t.path?.split(".").at(-1) || "").toLowerCase().replace(/[^a-z0-9_]/g, "");
                        return !!n && new RegExp(`(^|[^a-z0-9_])${n}($|[^a-z0-9_])`).test(sql);
                    })
                    .map((t) => t.id),
            ].filter((x, i, all): x is string => !!x && all.indexOf(x) == i);
            for (const id of ids.slice(0, 8)) {
                if (!definitions.has(id))
                    definitions.set(
                        id,
                        fetch(`${$V.api.endpoints.root}/repository/${encodeURIComponent(id)}`, {
                            credentials: "include",
                        })
                            .then((r) => (r.ok ? r.json() : null))
                            .then((d) =>
                                ((d?.data ?? d)?.definitions ?? []).map((x: any) => ({
                                    ...x,
                                    __table: (d?.data ?? d)?.path ?? (d?.data ?? d)?.name,
                                })),
                            )
                            .catch(() => []),
                    );
                const def = (await definitions.get(id)!).find(
                    (x) => String(x.name).toLowerCase() == name.toLowerCase(),
                );
                if (!def) continue;
                const cls = def.classification ?? {};
                return {
                    table: def.__table,
                    column: def.name,
                    description: def.note,
                    classification:
                        [cls.semantic?.label, cls.attribute?.label].filter(Boolean).join(" · ") || undefined,
                    sensitivity: cls.sensitivity,
                    rules: (def.rules ?? []).map((r: any) => {
                        const c = (id: string) => (r.conditions ?? []).find((x: any) => x.id == id);
                        const pattern = c("format")?.value,
                            allowed = c("allowedValues")?.value,
                            nullCheck = c("nullCheck")?.value,
                            maxMissing = c("maxMissing")?.value;
                        return {
                            label: r.label,
                            pattern: typeof pattern == "string" && pattern ? pattern : undefined,
                            allowed: Array.isArray(allowed) && allowed.length ? allowed.map(String) : undefined,
                            notNull: nullCheck == "enabled",
                            maxMissingPct:
                                nullCheck == "enabled" && typeof maxMissing == "number" ? maxMissing : undefined,
                        };
                    }),
                };
            }
            return undefined;
        },
        /** POST to the API as JSON; a readable error when it fails */
        postJson = async (path: string, body: unknown) => {
            const res = await fetch(`${$V.api.endpoints.root}${path}`, {
                method: "POST",
                credentials: "include",
                headers: { "Content-Type": "application/json" },
                body: JSON.stringify(body),
            });
            const raw = await res.text();
            let out: any = null;
            try {
                out = JSON.parse(raw);
            } catch {
                /* not JSON: an error page */
            }
            if (!res.ok) throw new Error(out?.message || raw.split("\n")[0]?.slice(0, 200) || `HTTP ${res.status}`);
            return out;
        },
        /** lookups: a table of the source loaded into DuckDB once (its first 500,000 rows) */
        lookupLoads = new Map<string, Promise<any>>(),
        /** a saved query (its steps are saved with it); a new tab isn't until it is saved */
        savedId = () => (query._saved !== false && /^\d+$/.test(String(query.id)) ? String(query.id) : null),
        /** the grid's steps saved with the query: undefined while being read, null when there are none */
        steps = { saved: undefined as undefined | null | import("@elements/DataGrid/DataGrid").GridSteps, timer: 0 },
        /** what the grid can ask Explorer for: lookups in the source's tables, and PulseIQ for formulas and AI columns */
        gridHooks = {
            /** the grid's steps saved with the query (formulas, lookups, AI columns, filters, grouping, formats) */
            onSteps: (st: import("@elements/DataGrid/DataGrid").GridSteps) => {
                steps.saved = st;
                const id = savedId();
                if (!id) return;
                fetch(`${$V.api.endpoints.root}/explorer/${id}/grid`, {
                    method: "PUT",
                    credentials: "include",
                    headers: { "Content-Type": "application/json" },
                    body: JSON.stringify(st),
                }).catch(() => undefined);
            },
            /**
             * Warehouse mode: one of the grid's queries run in the source on all rows (the steps are translated to
             * its dialect by the backend), its rows back as Arrow.
             */
            /** the source's own SQL for one of the grid's statements (translated and read-only checked, not run) */
            sourceSql: async (transform: string) => {
                const res = await fetch(
                    `${$V.api.endpoints.root}/repository/${encodeURIComponent(currentRepositoryID!)}/query/grid/sql`,
                    {
                        method: "POST",
                        credentials: "include",
                        headers: { "Content-Type": "application/json" },
                        body: JSON.stringify({ sourceSql: withoutLeadingComments(shown.sql || getQueryInput()), transform }),
                    },
                );
                const out = await res.json().catch(() => null);
                if (!res.ok || !out?.sql) throw new Error(out?.message ?? res.statusText);
                return String(out.sql);
            },
            remote: async (transform: string, limit: number) => {
                const res = await fetch(
                    `${$V.api.endpoints.root}/repository/${encodeURIComponent(currentRepositoryID!)}/query/grid`,
                    {
                        method: "POST",
                        credentials: "include",
                        headers: { "Content-Type": "application/json", Accept: "application/vnd.apache.arrow.stream" },
                        body: JSON.stringify({
                            sourceSql: withoutLeadingComments(shown.sql || getQueryInput()),
                            transform,
                            limit,
                        }),
                    },
                );
                if (!res.ok) {
                    const body = await res.json().catch(() => null);
                    throw new Error(body?.message ?? res.statusText);
                }
                const { tableFromIPC } = await import("apache-arrow");
                const table = tableFromIPC(new Uint8Array(await res.arrayBuffer()));
                const names = table.schema.fields.map((f) => f.name);
                return table.toArray().map((row: any) =>
                    Object.fromEntries(
                        names.map((n) => {
                            const v = row[n];
                            return [n, typeof v == "bigint" ? Number(v) : v];
                        }),
                    ),
                );
            },
            /** the tables in the tree and the other tables of the same database */
            lookupSources: async () => {
                const sib = currentRepositoryID
                    ? await fetch(
                          `${$V.api.endpoints.root}/repository/${encodeURIComponent(currentRepositoryID)}/siblings`,
                          { credentials: "include" },
                      )
                          .then((r) => (r.ok ? r.json() : []))
                          .catch(() => [])
                    : [];
                for (const t of sib as Array<{ id: string; name: string; path?: string }>)
                    if (!tables.some((x) => x.id == t.id)) tables.push({ id: t.id, name: t.name, path: t.path });
                // the query's own schema first, then the rest of the database
                const schema = (query.repository?.path ?? tables.find((t) => t.id == currentRepositoryID)?.path ?? "")
                    .split(".")
                    .slice(0, -1)
                    .join(".")
                    .toLowerCase();
                const near = (t: { path?: string }) =>
                    !!schema && (t.path ?? "").toLowerCase().startsWith(schema + ".");
                return [...tables]
                    .sort((x, y) => Number(near(y)) - Number(near(x)))
                    .map((t) => ({ id: t.id, name: t.name || t.path?.split(".").at(-1) || t.id, path: t.path }));
            },
            loadLookup: (id: string, known?: string) => {
                // the looked-up table is read by the engine the query runs on (DuckDB, Trino, Spark over the Iceberg
                // catalog), so a lookup doesn't quietly fall back to the warehouse; the source only if it can't serve it
                const engine = (engines.forId == currentRepositoryID ? engines.chosen : (query as any).engine) || "";
                const memo = `${id}|${engine}`;
                if (!lookupLoads.has(memo)) {
                    // a saved lookup knows its table's path (the tree may not list that table yet)
                    const t = tables.find((x) => x.id == id);
                    const path = t?.path || known || "";
                    const read = (on?: string) =>
                        runArrowQuery(id, `SELECT * FROM ${path}`, 500_000, `lookup_${id.replace(/\W/g, "_").slice(0, 40)}`, undefined, on || undefined);
                    const p = (engine ? read(engine).catch(() => read()) : read()).then(({ grid: g }) => ({
                        table: g.table,
                        columns: g.columns,
                        path,
                        rows: g.loaded,
                        capped: !!g.capped,
                    }));
                    p.catch(() => lookupLoads.delete(memo));
                    lookupLoads.set(memo, p);
                }
                return lookupLoads.get(memo)!;
            },
            aiFormula: (
                prompt: string,
                columns: Array<any>,
                functions: string,
                previous?: { formula: string; error: string },
            ) =>
                postJson("/explorer/ai/formula", {
                    prompt,
                    columns,
                    functions,
                    source: getQuerySource(),
                    previous: previous?.formula,
                    error: previous?.error,
                }),
            aiColumn: (input: { prompt: string; kind: string; categories?: Array<string>; values: Array<string> }) =>
                postJson("/explorer/ai/column", input),
        },
        /** the question PulseIQ last answered (what the chart should show) */
        lastQuestion = () =>
            String(([...conversations].reverse().find((c: any) => c.type == "prompt" && !c.hidden) as any)?.html ?? "")
                .replace(/<[^>]+>/g, " ")
                .trim(),
        /**
         * PulseIQ's query in the editor and run: the result opens on its chart (the one the question asks for), the
         * chart is kept in the answer, then PulseIQ reads the numbers and says what stands out.
         */
        runAnswer = (sql: string) => {
            const question = lastQuestion();
            setQueryValue(sql);
            executeQuery(async (grid) => {
                await snapshotChart(grid, sql, question);
                explainResult(grid, sql);
                // if the read-out never comes back, the next questions still show
                setTimeout(placeFollowups, 90_000);
            }, question);
        },
        snapshotChart = async (grid: import("@elements/DataGrid/DataGrid").DataGrid, sql: string, question: string) => {
            try {
                const viz = await import("@elements/DataGrid/AutoChart");
                const prof = await viz.profile(grid.table, grid.columns);
                const duck = await import("@elements/DataGrid/duck");
                const first = await duck.rows(`SELECT * FROM ${duck.ident(grid.table)} LIMIT 12`);
                const auto = viz.pickType(prof, first);
                const spec = viz.askedSpec(question, prof, auto) ?? auto;
                if (!spec || spec.type == "table") return;
                const out = await viz.render(grid.table, spec, prof);
                if (out.kind == "table") return;
                const run = grid.run;
                conversations.push({
                    type: "response",
                    chunks: [
                        {
                            type: "viz",
                            data: {
                                out,
                                caption: spec.reason,
                                rows: grid.loaded,
                                onOpen: () => {
                                    if (result.grid && result.grid.run == run) {
                                        result.grid = { ...result.grid, showChart: Date.now() };
                                        m.redraw();
                                    } else runAnswer(sql);
                                },
                            },
                        } as any,
                    ],
                } as any);
                m.redraw();
                await $U.dom.nextFrame();
                wrapper?.scrollTo({ behavior: "smooth", top: wrapper.scrollHeight });
            } catch {
                /* the chart is on the Visualization tab either way */
            }
        },
        ask = (chunkAction?: VPTypeAIChats.ChunkAction, hiddenPrompt = "") => {
            if (chunkAction?.type == "pivot") return applyAgentLayout(chunkAction.value, chunkAction.prompt as string | undefined);
            if (chunkAction?.type == "set") return setQueryValue(chunkAction.value);
            if (chunkAction?.type == "run") return runAnswer(chunkAction.value);
            const message = transient.html?.trim() || chunkAction?.prompt;
            if (!message) return;
            // Fix with PulseIQ (or a starter) while the panel is closed: open it first, so the answer has somewhere to go
            if (!assistant.open) (assistant.open = true), m.redraw.sync();
            $U.socket.chat({
                hub,
                chunkAction,
                transient,
                conversations,
                wrapper,
                method: $V.api.hub.methods.sqlAssist,
                // the answer's query goes straight to the editor and runs (when it checked out valid and read-only),
                // so the result and its chart are there as the answer is read
                onResponse: (response: any) => {
                    const chunks = (response?.chunks ?? []) as Array<any>,
                        pivot = chunks
                            .find((c) => c.type == "buttons")
                            ?.data?.find((b: any) => b.action?.type == "pivot")?.action,
                        run = chunks
                            .find((c) => c.type == "buttons")
                            ?.data?.find((b: any) => b.action?.type == "run")?.action,
                        insight = chunks.find((c) => c.type == "sql_insight"),
                        safe = !(insight?.checks ?? []).some((c: any) => c.status == "warn");
                    // asked while the Pivot tab is open: the answer is a new layout, applied now (the pivot lists it as an agent change)
                    if (pivot?.value) return applyAgentLayout(pivot.value, pivot.prompt);
                    if (run?.value && safe) {
                        const at = chunks.findIndex(
                            (c) => c.type == "list" && (c.data ?? []).some((i: any) => i.action?.type == "follow"),
                        );
                        if (at >= 0) later.followups = chunks.splice(at, 1)[0];
                        runAnswer(String(run.value));
                    }
                },
                payload: () => [
                    {
                        //sessionId: session,
                        sessionId: $U.random.id(), //Temporary solution for schema aware assistance
                        userPrompt: message + hiddenPrompt,
                        repoId: currentRepositoryID,
                        currentSql: editor.model.getValue().trim(),
                        source: getQuerySource(),
                        // while the Pivot tab is open the request changes the pivot layout (the result's columns and the layout now shown)
                        pivot: (() => {
                            const p = pivotOnScreen();
                            return p ? { columns: p.columns, layout: JSON.stringify(p.layout) } : undefined;
                        })(),
                    },
                ],
            });
        },
        setRepository = (repository?: VPTypeRepositories.RepositoryCompound) => {
            if (!repository) return;
            const changed = currentRepositoryID != repository.id;
            currentRepositoryID = repository.id; //Mandatory
            query.repository = repository; //Just to sync
            changed && loadMeasures();
        },
        /**
         * The business measures autocomplete offers (semantic layer): the data product's when the query is on one, else
         * the table's. Neither warehouse editor can suggest "Revenue" as defined by the business, across warehouses.
         */
        loadMeasures = async () => {
            const productId = query.source?.from == "product" ? (query.source.entity as any)?.id : null;
            const url = productId
                ? `${$V.api.endpoints.root}/products/${productId}/semantics`
                : currentRepositoryID
                  ? `${$V.api.endpoints.root}/semantic-views/tables/${encodeURIComponent(String(currentRepositoryID))}/latest`
                  : "";
            if (!url) return;
            try {
                const res = await fetch(url, { credentials: "include" });
                if (!res.ok) return;
                const body = await res.json();
                const view = body?.data ?? body;
                setSQLModelMeasures(editor.model, (view?.measures ?? []) as Array<BusinessMeasure>);
            } catch {
                /* columns and tables still complete */
            }
        },
        selectAllFrom = (repository: VPTypeRepositories.RepositoryCompound) =>
            `SELECT * from ${repository.path || ""};`,
        setQueryValue = (value: string) => {
            query.input = value;
            $U.editor.pushModelValue(editor.model, value);
        },
        /** Run: the selection if there is one, else the statement the cursor is in (as DBeaver / DataGrip / Snowflake) */
        getQueryInput = () => {
            const selected = instance
                .getSelections()
                ?.map((selection) => editor.model.getValueInRange(selection))?.[0]
                ?.trim();
            if (selected)
                return splitStatements(selected).length > 1
                    ? selected
                    : (splitStatements(selected)[0]?.sql ?? selected);
            const text = editor.model.getValue();
            if (!text.trim()) return query.input;
            const pos = instance.getModel() == editor.model ? instance.getPosition() : null;
            const at = statementAt(text, pos ? editor.model.getOffsetAt(pos) : 0);
            return at?.sql ?? text.trim();
        },
        /** the statements Run all goes through: the selection's, or the whole editor's */
        allStatements = () => {
            const selected = instance
                .getSelections()
                ?.map((selection) => editor.model.getValueInRange(selection))?.[0]
                ?.trim();
            return splitStatements(selected || editor.model.getValue());
        },
        /**
         * Run all: each statement on its own, in order, stopping at the first error. Each keeps its result (its own DuckDB
         * table); the strip above the grid switches between them. One statement is just Run.
         */
        executeAll = async () => {
            if (status.query.busy) return;
            const list = allStatements();
            if (list.length > 1 && refuseMultiStatement(list.map((s) => s.sql).join(";\n"))) return;
            if (list.length <= 1) return void executeQuery();
            result.runs = list.map((s) => ({ sql: s.sql, state: "waiting" }) as RunEntry);
            result.active = -1;
            m.redraw();
            for (let i = 0; i < list.length; i++) {
                const run = result.runs[i]!;
                run.state = "running";
                result.active = i;
                m.redraw();
                const t0 = performance.now();
                const ok = await executeQuery(undefined, undefined, {
                    sql: run.sql,
                    table: `s${i + 1}`,
                    keepRuns: true,
                });
                run.ms = Math.round(performance.now() - t0);
                if (ok) {
                    run.state = "done";
                    run.grid = result.grid;
                    run.rows = result.grid?.loaded;
                } else {
                    run.state = "error";
                    run.error = String((status.query.error as any)?.message ?? status.query.error ?? $L.l104);
                    run.failure = result.failure ?? undefined;
                    result.runs.slice(i + 1).forEach((r) => (r.state = "skipped"));
                    // the failed statement stays on screen: its error panel, its line marked in the editor
                    result.active = i;
                    break;
                }
            }
            m.redraw();
        },
        /**
         * Run (button, Cmd/Ctrl+Enter): a selection holding several statements runs them one after another, as Run all
         * does (DataGrip, DBeaver); otherwise the selection or the statement at the cursor. A database is never sent
         * several statements at once (Snowflake and BigQuery reject that).
         */
        run = () => {
            const selected = instance
                .getSelections()
                ?.map((selection) => editor.model.getValueInRange(selection))?.[0]
                ?.trim();
            if (selected && splitStatements(selected).length > 1) return void executeAll();
            if (!selected && refuseMultiStatement(editor.model.getValue())) return;
            void executeQuery();
        },
        /**
         * MariaDB and ClickHouse accept one read-only statement per run: a text holding several is refused with the
         * reason on screen, instead of quietly running only the statement at the cursor.
         */
        refuseMultiStatement = (text: string): boolean => {
            const key = String(
                (query.repository as any)?.platform?.key || (query.source?.entity as any)?.platform?.key || "",
            ).toLowerCase();
            if ((key != "mariadb" && key != "clickhouse") || splitStatements(text).length < 2) return false;
            const message =
                "Refused: this connection accepts one read-only statement at a time. Several statements in one query are not run; keep one statement and run again.";
            result.runs = [];
            result.active = -1;
            result.grid = undefined;
            status.query.error = new Error(message);
            result.failure = { ...failureFor(text, message), message } as RunFailure;
            markFailure(result.failure);
            m.redraw();
            return true;
        },
        /**
         * Cost before you run: what the statement at the cursor (or the selection) would read — tables and rows from the
         * catalog, BigQuery's exact bytes and price — and warnings about shapes that read far more than needed.
         */
        estimate = { sql: "", data: null as null | QueryEstimate, timer: 0 },
        scheduleEstimate = () => {
            clearTimeout(estimate.timer);
            estimate.timer = window.setTimeout(async () => {
                if (!currentRepositoryID) return;
                const text = getQueryInput();
                const sql = splitStatements(text).length > 1 ? (splitStatements(text)[0]?.sql ?? "") : text;
                if (!sql.trim() || sql == estimate.sql) return;
                estimate.sql = sql;
                try {
                    const res = await fetch(
                        `${$V.api.endpoints.root}/repository/${encodeURIComponent(currentRepositoryID)}/query/estimate`,
                        {
                            method: "POST",
                            credentials: "include",
                            headers: { "Content-Type": "application/json" },
                            body: JSON.stringify({ input: sql }),
                        },
                    );
                    if (estimate.sql != sql) return;
                    estimate.data = res.ok ? await res.json() : null;
                } catch {
                    estimate.data = null;
                }
                m.redraw();
            }, 600);
        },
        /** a query on screen that is saved (has an id on the server) */
        isSavedQuery = () => query._saved !== false && /^\d+$/.test(String(query.id)),
        /** ⌘S: a saved query saves its SQL at once; a new one asks for a name first */
        saveQuery = async () => {
            query.input = editor.model.getValue();
            if (!isSavedQuery()) return chromeRef?.saveNew(query);
            try {
                const res = await fetch(`${$V.api.endpoints.root}/explorer/${query.id}`, {
                    method: "PUT",
                    credentials: "include",
                    headers: { "Content-Type": "application/json" },
                    body: JSON.stringify({
                        name: query.name,
                        note: query.note ?? "",
                        input: query.input,
                        pinned: !!query.pinned,
                        engine: (query as any).engine || null,
                        repository: currentRepositoryID ?? null,
                        source: {
                            from: query.source?.from,
                            entity: (query.source?.entity as any)?.id ?? query.source?.entity,
                        },
                    }),
                });
                if (!res.ok) throw new Error((await res.json().catch(() => null))?.message ?? res.statusText);
                $U.toast.open({ type: "success", message: `${query.name} · ${$L.l1989}` });
            } catch (e) {
                $U.toast.open({ type: "error", message: String((e as Error)?.message ?? e) });
            }
        },
        /** the platform's SQL dialect for the formatter */
        formatterLanguage = () => {
            const key = String(
                (query.repository as any)?.platform?.key ||
                    (query.source?.entity as any)?.platform?.key ||
                    estimate.data?.platform ||
                    "",
            ).toLowerCase();
            return (
                (
                    {
                        snowflake: "snowflake",
                        bigquery: "bigquery",
                        databricks: "spark",
                        postgresql: "postgresql",
                        mysql: "mysql",
                        mariadb: "mariadb",
                        clickhouse: "clickhouse",
                        mssql: "transactsql",
                        oracledb: "plsql",
                        redshift: "redshift",
                    } as Record<string, string>
                )[key] ?? "sql"
            );
        },
        /** ⇧⌥F: the selection, or the whole query, laid out (keywords upper case); undo puts it back */
        formatQuery = async () => {
            const { format } = await import("sql-formatter");
            const selection = instance.getSelection();
            const range = selection && !selection.isEmpty() ? selection : editor.model.getFullModelRange();
            const text = editor.model.getValueInRange(range);
            try {
                const out = format(text, {
                    language: formatterLanguage() as any,
                    keywordCase: "upper",
                    functionCase: "upper",
                    dataTypeCase: "upper",
                    tabWidth: 2,
                    linesBetweenQueries: 1,
                });
                instance.pushUndoStop();
                instance.executeEdits("vp-format", [{ range, text: out, forceMoveMarkers: true }]);
                instance.pushUndoStop();
            } catch (e) {
                $U.toast.open({
                    type: "warning",
                    message: `${$L.l3180}: ${String((e as Error)?.message ?? e).split("\n")[0]}`,
                });
            }
        },
        /** a link that opens this saved query (in Explorer, with its SQL and grid steps) */
        shareQuery = async () => {
            if (!isSavedQuery()) {
                $U.toast.open({ type: "info", message: $L.l3181 });
                return chromeRef?.saveNew(query);
            }
            const url = `${location.origin}${$V.routes.list.explorer}?from=query&entity=${query.id}`;
            await navigator.clipboard.writeText(url).catch(() => undefined);
            $U.toast.open({ type: "success", message: $L.l3182 });
        },
        /** show one statement's result from the last Run all */
        showRun = (i: number) => {
            const run = result.runs[i];
            if (!run?.grid && !run?.failure) return;
            result.active = i;
            result.grid = run.grid;
            result.failure = run.grid ? null : (run.failure ?? null);
            result.key = $U.random.id();
            m.redraw();
        },
        /** a failure in words, placed in the editor: the statement's line plus the line the database reported */
        failureFor = (sql: string, raw: string): RunFailure => {
            const e = describeSqlError(raw, sql);
            // positions count from the statement's SQL, after the comments above it (they never reach the database)
            const lead = /^(?:\s+|--[^\n]*(?:\n|$)|\/\*[\s\S]*?\*\/)*/.exec(sql)?.[0].length ?? 0;
            const text = editor.model.getValue();
            const at = text.indexOf(sql);
            const start = at >= 0 ? editor.model.getPositionAt(at + lead) : null;
            let line = start ? start.lineNumber + Math.max(0, (e.line ?? 1) - 1) : undefined;
            // no column from the database (Oracle, MySQL): no column in the panel either
            let column =
                !start || e.column == null
                    ? undefined
                    : (e.line ?? 1) <= 1
                      ? start.column + Math.max(0, (e.column ?? 1) - 1)
                      : (e.column ?? 1);
            // a position past the statement (the server wrapped the query: BigQuery) can't be placed: mark the statement
            const lastLine = at >= 0 ? editor.model.getPositionAt(at + sql.length).lineNumber : undefined;
            if (line != null && (line > (lastLine ?? line) || (column ?? 1) > editor.model.getLineMaxColumn(line))) {
                line = start?.lineNumber;
                column = undefined;
                e.line = e.column = undefined;
            }
            const index = result.runs.findIndex((r) => r.sql == sql);
            return { ...e, sql, editorLine: line, editorColumn: column, statement: index >= 0 ? index + 1 : undefined };
        },
        /** underline the failing statement (or the exact spot) in the editor */
        markFailure = (f: RunFailure | null) => {
            monaco.editor.setModelMarkers(editor.model, "vp-run", []);
            if (!f?.editorLine) return;
            const text = editor.model.getValue();
            const at = text.indexOf(f.sql);
            const end = at >= 0 ? editor.model.getPositionAt(at + f.sql.length) : null;
            const exact = f.line != null && f.column != null;
            monaco.editor.setModelMarkers(editor.model, "vp-run", [
                {
                    severity: monaco.MarkerSeverity.Error,
                    message: `${f.title}${f.subject ? `: ${f.subject}` : ""}\n${f.message}`,
                    startLineNumber: f.editorLine,
                    startColumn: exact ? f.editorColumn! : 1,
                    endLineNumber: exact ? f.editorLine : (end?.lineNumber ?? f.editorLine),
                    endColumn: exact
                        ? f.editorColumn! + Math.max(1, f.subject?.length ?? 1)
                        : (end?.column ?? editor.model.getLineMaxColumn(f.editorLine)),
                },
            ]);
        },
        /** the error panel's actions */
        revealFailure = () => {
            const f = result.failure;
            if (!f?.editorLine) return;
            instance.revealLineInCenter(f.editorLine);
            instance.setPosition({ lineNumber: f.editorLine, column: f.editorColumn ?? 1 });
            instance.focus();
        },
        /**
         * Opens the PulseIQ panel before a prompt is handed to it: its input copies a pending prompt when it mounts,
         * so opening it after setting one left "Fix this query:<br>SELECT…" in the box after it was sent
         */
        openAssistant = () => {
            if (!assistant.open) (assistant.open = true), m.redraw.sync();
        },
        fixFailure = () => {
            const f = result.failure;
            if (!f) return;
            openAssistant();
            transient.html = `Fix this query:<br>${f.sql}`;
            ask(undefined, `<br>This is the error for this query:<br>${f.raw}`);
        },
        getQuerySource = () =>
            query.source?.from == "connection"
                ? {
                      from: "repository",
                      entity: currentRepositoryID,
                  }
                : {
                      from: query.source.from,
                      entity: query.source.entity.id,
                  },
        /**
         * "What stands out": exact facts over the whole result from DuckDB (row count; per measure: total, average,
         * min and max with the row they occur in) plus the first rows go to PulseIQ, which may only quote those numbers.
         */
        explainResult = async (grid: import("@elements/DataGrid/DataGrid").DataGrid, sql: string) => {
            try {
                const duck = await import("@elements/DataGrid/duck");
                const t = duck.ident(grid.table);
                const num = (c: { name: string; type: string }) =>
                    /^(TINYINT|SMALLINT|INTEGER|BIGINT|HUGEINT|FLOAT|DOUBLE|REAL|DECIMAL|U)/i.test(c.type) &&
                    !/(^|_)(id|key|code|year|month)$/i.test(c.name);
                const measures = grid.columns.filter(num).slice(0, 8);
                const labelCol = grid.columns.find((c) => !num(c));
                const facts: Record<string, unknown> = { rows: grid.loaded, columns: grid.columns.map((c) => c.name) };
                if (measures.length) {
                    const [r] = await duck.rows(
                        `SELECT ${measures
                            .map((c, i) => {
                                const q = duck.ident(c.name),
                                    l = labelCol ? `CAST(${duck.ident(labelCol.name)} AS VARCHAR)` : "NULL";
                                return `sum(${q})::DOUBLE AS s${i}, avg(${q})::DOUBLE AS a${i}, min(${q})::DOUBLE AS mn${i}, max(${q})::DOUBLE AS mx${i}, arg_min(${l}, ${q}) AS mnl${i}, arg_max(${l}, ${q}) AS mxl${i}`;
                            })
                            .join(", ")} FROM ${t}`,
                    );
                    facts.measures = measures.map((c, i) => ({
                        column: c.name,
                        total: r?.[`s${i}`],
                        average: r?.[`a${i}`],
                        min: r?.[`mn${i}`],
                        min_at: labelCol ? { [labelCol.name]: r?.[`mnl${i}`] } : undefined,
                        max: r?.[`mx${i}`],
                        max_at: labelCol ? { [labelCol.name]: r?.[`mxl${i}`] } : undefined,
                    }));
                }
                const sample = (await duck.rows(`SELECT * FROM ${t} LIMIT 60`)).map((row) =>
                    Object.fromEntries(
                        Object.entries(row).map(([k, v]) => [
                            k,
                            typeof v == "bigint" ? Number(v) : v instanceof Date ? v.toISOString().slice(0, 10) : v,
                        ]),
                    ),
                );
                const question = [...conversations].reverse().find((c: any) => c.type == "prompt" && !c.hidden) as any;
                $U.socket.chat({
                    hub,
                    transient,
                    conversations,
                    wrapper,
                    method: "ExplainSqlResult",
                    onResponse: () => placeFollowups(),
                    payload: () => [
                        {
                            sessionId: $U.random.id(),
                            repoId: currentRepositoryID,
                            question: String(question?.html ?? "").replace(/<[^>]+>/g, " "),
                            sql,
                            facts: JSON.stringify(facts, (_k, v) => (typeof v == "bigint" ? Number(v) : v)),
                            sample: JSON.stringify(sample),
                            rowCount: grid.loaded,
                            columnCount: grid.columns.length,
                            source: getQuerySource(),
                        },
                    ],
                });
            } catch {
                /* the result is still on screen; the read-out is optional */
                placeFollowups();
            }
        },
        executeQuery = (
            onDone?: (grid: import("@elements/DataGrid/DataGrid").DataGrid) => void,
            question?: string,
            opts?: { sql?: string; table?: string; keepRuns?: boolean },
        ): Promise<boolean> => {
            // a plain Run replaces the statements of the last Run all
            if (!opts?.keepRuns) ((result.runs = []), (result.active = -1));
            const runSql = opts?.sql ?? getQueryInput();
            // a safety net: several statements from any path (pasted SQL, a selection) run one after another
            if (!opts?.sql && !question && splitStatements(runSql).length > 1) {
                void executeAll();
                return Promise.resolve(true);
            }
            // the Run button passes its click event: only a PulseIQ run carries a question
            const asked = typeof question == "string" && question ? question : undefined;
            shown.spec = undefined;
            shown.sql = "";
            const onChart = (spec: ChartSpec) => (shown.spec = spec);
            if (status.query.busy) return Promise.resolve(false);
            result.failure = null;
            markFailure(null);
            const historyItem = { limit: limits.current, start: new Date() } as (typeof history)[0];
            queryState.params.id = currentRepositoryID;
            historyItem.repository = query.repository;
            // Arrow → DuckDB-WASM → canvas grid: up to a million rows, sorted and filtered in the browser
            status.query.busy = true;
            // the grid keeps its key across runs: a run with the same columns keeps calculated columns, filters, grouping
            // and formats (the grid starts over itself when the columns change)
            m.redraw();
            const save = saveToSource(
                currentRepositoryID!,
                withoutLeadingComments(runSql),
                query.repository?.path ?? "",
            );
            /** Apply to query: the grid's steps written into this query (the source's SQL), shown in the editor and run */
            const sourceSql = withoutLeadingComments(runSql);
            /**
             * The query's own final ORDER BY: the grid's steps wrap the query, which loses its order, so a plain
             * ORDER BY on column names (no expressions, no positions) is put back on the outside when the grid has none.
             */
            const outerOrder = (transform: string) => {
                if (/\border\s+by\b/i.test(transform) || /\bgroup\s+by\b/i.test(transform)) return transform;
                const m = /\border\s+by\s+([^()]+?)\s*(?:\blimit\s+\d+\s*)?;?\s*$/i.exec(sourceSql);
                if (!m) return transform;
                const items = m[1]!.split(",").map((x) => x.trim());
                const simple = /^("[^"]+"|`[^`]+`|\[[^\]]+\]|[A-Za-z_][\w$]*)(\s+(asc|desc))?(\s+nulls\s+(first|last))?$/i;
                return items.length && items.every((x) => simple.test(x))
                    ? `${transform} ORDER BY ${items.map((x) => x.replace(/^`([^`]+)`|^\[([^\]]+)\]/, (_, b, c) => `"${b ?? c}"`)).join(", ")}`
                    : transform;
            };
            const toSql = async (transform0: string, summary: string) => {
                const transform = outerOrder(transform0);
                try {
                    const res = await fetch(
                        `${$V.api.endpoints.root}/repository/${encodeURIComponent(currentRepositoryID!)}/query/grid/sql`,
                        {
                            method: "POST",
                            credentials: "include",
                            headers: { "Content-Type": "application/json" },
                            body: JSON.stringify({ sourceSql, transform }),
                        },
                    );
                    const out = await res.json().catch(() => null);
                    if (!res.ok || !out?.sql) throw new Error(out?.message ?? res.statusText);
                    // only the statement that ran is replaced (its comments stay above it); the editor's other
                    // statements are left as they are. One undo puts the old statement back.
                    const applied = String(out.sql).trim();
                    const body = withoutLeadingComments(runSql).replace(/;\s*$/, "");
                    const text = editor.model.getValue();
                    let at = text.indexOf(body);
                    let range: monaco.IRange;
                    if (at >= 0) {
                        const start = editor.model.getPositionAt(at),
                            end = editor.model.getPositionAt(at + body.length);
                        range = {
                            startLineNumber: start.lineNumber,
                            startColumn: start.column,
                            endLineNumber: end.lineNumber,
                            endColumn: end.column,
                        };
                    } else {
                        // the statement was edited since it ran: add the new one after the editor's text, keep the rest
                        const last = editor.model.getFullModelRange();
                        range = {
                            startLineNumber: last.endLineNumber,
                            startColumn: last.endColumn,
                            endLineNumber: last.endLineNumber,
                            endColumn: last.endColumn,
                        };
                        at = text.length;
                    }
                    const insert = at == text.length && text.trim() ? `\n\n${applied};` : applied;
                    instance.pushUndoStop();
                    editor.model.pushEditOperations([], [{ range, text: insert, forceMoveMarkers: true }], () => null);
                    instance.pushUndoStop();
                    query.input = editor.model.getValue();
                    // the cursor in the new statement: Run (below) runs it alone, not the whole editor
                    const startAt = editor.model.getPositionAt(at == text.length && text.trim() ? at + 2 : at);
                    instance.setPosition(startAt);
                    instance.revealLineInCenter(startAt.lineNumber);
                    $U.toast.open({ type: "success", message: `${$L.l3128}${summary ? ` · ${summary}` : ""}` });
                    // the grid clears its steps first (they are in the SQL now), then the statement runs with them
                    setTimeout(() => executeQuery(undefined, undefined, { sql: applied }), 0);
                    return true;
                } catch (e) {
                    $U.toast.open({ type: "error", message: String((e as Error)?.message ?? e) });
                    return false;
                }
            };
            const workbook = saveToWorkIq(
                currentRepositoryID!,
                query.name || query.repository?.name || query.repository?.path?.split(".").at(-1) || "Query result",
                query.source?.from == "product" ? (query.source.entity as any)?.id : undefined,
            );
            // Open as linked sheet: a spreadsheet whose range holds this statement's rows and refreshes from the source
            const linked = async () => {
                // a saved query keeps its own name; an unsaved tab ("Untitled 1") is named after the table it reads
                const savedQuery = !!query.id && !!query.name && !/^Untitled\b/i.test(query.name);
                const sql = sourceSql.replace(/;\s*$/, "");
                const plain = /^\s*select\s+\*\s+from\s+[\w."`\[\]]+(\s+limit\s+\d+)?\s*$/i.test(sql);
                let name = (savedQuery && query.name) || query.repository?.name || query.repository?.path?.split(".").at(-1) || "";
                if (!name) {
                    const t = await fetch(`${$V.api.endpoints.root}/repository/${encodeURIComponent(currentRepositoryID!)}`, { credentials: "include" })
                        .then((r) => r.json())
                        .catch(() => null);
                    name = t?.data?.friendlyName || t?.data?.name || t?.friendlyName || t?.name || "";
                }
                // the server reads the saved query (or builds the table's SELECT) itself: it never runs SQL typed here
                if (!savedQuery && !plain) return $U.toast.open({ type: "info", message: $L.linkedSaveFirst });
                openAsLinkedSheet({
                    tableId: currentRepositoryID!,
                    queryId: savedQuery ? String(query.id) : undefined,
                    name: (savedQuery || plain ? name : "") || query.name || "Query result",
                    kind: savedQuery ? "query" : "table",
                });
            };
            historyItem.input = runSql;
            // the editor's text is what the tab saves; the statement that ran is what history and the grid use
            query.input = editor.model.getValue().trim() || runSql;
            return runArrowQuery(
                currentRepositoryID!,
                runSql,
                limits.current || 100_000,
                // one DuckDB table per tab: tabs run their queries independently (on open, too), and a shared table let
                // one tab's run replace the rows under another tab's grid
                `explorer_result_${String(query.id ?? "new").replace(/\W/g, "_")}${opts?.table ? `_${opts.table}` : ""}`,
                (grid) => {
                    // the first rows are in: show the grid while the rest arrive
                    result.grid = {
                        ...grid,
                        onSave: save,
                        onToSql: toSql,
                        onSaveWorkbook: workbook,
                        onLinkSheet: linked,
                        ask: asked,
                        onChart,
                        columnMeta,
                        ...gridHooks,
                        steps: steps.saved,
                    };
                    m.redraw();
                },
                // a saved query's engine applies from its first run, before the engine list has loaded
                (engines.forId == currentRepositoryID ? engines.chosen : (query as any).engine) || undefined,
            )
                .then(({ grid, plain }) => {
                    status.query.error = null;
                    queryState.touched = true;
                    result.grid = {
                        ...grid,
                        onSave: save,
                        onToSql: toSql,
                        onSaveWorkbook: workbook,
                        onLinkSheet: linked,
                        ask: asked,
                        onChart,
                        columnMeta,
                        ...gridHooks,
                        steps: steps.saved,
                    };
                    // the Run button passes its click event here: only a real callback is called
                    typeof onDone == "function" && onDone(grid);
                    result.table = historyItem.output = plain;
                    // the run's whole count (plain holds only the first rows)
                    historyItem.rows = (plain as any)?.total ?? grid.loaded;
                    shown.sql = historyItem.input;
                    return true;
                })
                .catch((error) => {
                    // the run failed: PulseIQ's next questions still close its answer
                    placeFollowups();
                    queryState.data = undefined;
                    result.grid = undefined;
                    status.query.error = historyItem.error = error;
                    // the error panel takes the grid's place and the editor marks the line (no toast to chase)
                    result.failure = failureFor(runSql, String(error?.message ?? error ?? $L.l104));
                    markFailure(result.failure);
                    return false;
                })
                .finally(() => {
                    status.query.busy = false;
                    historyItem.end = new Date();
                    history.unshift(historyItem);
                    m.redraw();
                });
        },
        actions = {
            executeQuery: () => run(),
            executeAll,
            showRun,
            saveQuery,
            formatQuery,
            shareQuery,
            revealFailure,
            fixFailure,
            setHistory: ({ input, repository, limit }: VPTypeExplorer.SQLHistory[0]) => {
                setRepository(repository);
                limits.current = limit || 0;
                setQueryValue(input);
            },
        };
    // the steps saved with this query, read once (the grid applies them when its rows are in)
    {
        const id = savedId();
        if (!id) steps.saved = null;
        else
            fetch(`${$V.api.endpoints.root}/explorer/${id}/grid`, { credentials: "include" })
                .then((r) => (r.ok ? r.json() : null))
                .catch(() => null)
                .then((st) => {
                    steps.saved = st && typeof st == "object" ? st : null;
                    if (result.grid) result.grid = { ...result.grid, steps: steps.saved };
                    m.redraw();
                });
    }
    $U.socket.listen({
        hub,
        wrapper,
        transient,
        conversations,
        transform: (response) => ({ title: response }),
    });
    /**
     * Where the query runs: on the source (compute pushdown) or on a composable engine (Trino, Spark, DuckDB) reading the
     * table's Iceberg REST catalog. Offered only for tables an engine's catalog serves; remembered per table.
     */
    type EngineCatalog = { name: string; kind: string; platform: string; connection?: string; servesTable: boolean };
    const engines = {
        forId: "" as string | undefined,
        list: [] as Array<{ key: string; name: string; type: string; catalog: string; warehouse: string; catalogs?: Array<EngineCatalog> }>,
        chosen: "",
    };
    /**
     * Cross-platform joins: with an engine chosen, autocomplete also offers every table its catalogs serve, by engine name
     * (catalog.namespace.table), next to the tree's own tables. Loaded once per engine.
     */
    let treeRepos: Array<any> = [];
    const engineTables = new Map<string, Array<any>>();
    const catalogLogo = (kind?: string) =>
        kind == "unity"
            ? "/images/platforms/databricks.png"
            : kind == "snowflake-horizon"
              ? "/images/platforms/snowflake.png"
              : kind == "biglake"
                ? "/images/platforms/google_bigquery.png"
                : undefined;
    const applyRepos = () => {
        const extra = (engines.chosen && engineTables.get(engines.chosen)) || [];
        updateSQLModelRepos(editor.model, [...treeRepos, ...extra]);
    };
    const loadEngineTables = () => {
        const id = currentRepositoryID,
            key = engines.chosen;
        if (!id || !key) return applyRepos();
        if (engineTables.has(key)) return applyRepos();
        engineTables.set(key, []);
        fetch(`${$V.api.endpoints.root}/repository/${encodeURIComponent(id)}/engines/${encodeURIComponent(key)}/tables`, { credentials: "include" })
            .then((r) => (r.ok ? r.json() : []))
            .catch(() => [])
            .then((list: Array<{ catalog: string; namespace: string; table: string; path: string; tableId: string; columns: Array<{ name: string; type?: string }> }>) => {
                // catalog › namespace › table nodes, the shape the editor's autocomplete walks
                const cats = new Map<string, any>();
                for (const t of Array.isArray(list) ? list : []) {
                    const cat = cats.get(t.catalog) ?? { id: `engine:${t.catalog}`, name: t.catalog, path: t.catalog, type: "catalog", items: [] };
                    cats.set(t.catalog, cat);
                    let ns = cat.items.find((n: any) => n.name == t.namespace);
                    if (!ns) cat.items.push((ns = { id: `engine:${t.catalog}.${t.namespace}`, name: t.namespace, path: `${t.catalog}.${t.namespace}`, type: "schema", items: [] }));
                    ns.items.push({
                        id: t.tableId,
                        name: t.table,
                        path: t.path,
                        type: "table",
                        definitions: (t.columns ?? []).map((c) => ({ name: c.name, type: c.type ?? "" })),
                    });
                }
                engineTables.set(key, [...cats.values()]);
                if (engines.chosen == key) applyRepos();
            });
    };
    const engineMemoKey = (id?: string) => `vp.explorer.engine.${id ?? ""}`;
    const loadEngines = () => {
        const id = currentRepositoryID;
        if (!id || engines.forId == id) return;
        engines.forId = id;
        engines.list = [];
        try {
            engines.chosen = (query as any).engine || localStorage.getItem(engineMemoKey(id)) || "";
        } catch {
            engines.chosen = (query as any).engine || "";
        }
        fetch(`${$V.api.endpoints.root}/repository/${encodeURIComponent(id)}/engines`, { credentials: "include" })
            .then((r) => (r.ok ? r.json() : []))
            .catch(() => [])
            .then((list: typeof engines.list) => {
                if (engines.forId != id) return;
                engines.list = Array.isArray(list) ? list : [];
                if (engines.chosen && !engines.list.some((e) => e.key == engines.chosen)) engines.chosen = "";
                (query as any).engine = engines.chosen || null;
                loadEngineTables();
                m.redraw();
            });
    };
    const engineLogo = (t?: string) =>
        t == "trino" ? "/images/platforms/engine_trino.svg" : t == "spark" ? "/images/platforms/engine_spark.svg" : t == "duckdb" ? "/images/platforms/engine_duckdb.svg" : undefined;
    const engineChip = () => {
        loadEngines();
        if (!engines.list.length) return null;
        const cur = engines.list.find((e) => e.key == engines.chosen),
            pick = (key: string) => {
                engines.chosen = key;
                (query as any).engine = key || null;
                loadEngineTables();
                try {
                    localStorage.setItem(engineMemoKey(currentRepositoryID), key);
                } catch {
                    /* private mode */
                }
            };
        return m(FloatingPopper, {
            options: { placement: "bottom-end", arrow: true, trigger: "click" },
            anchor: (
                <button type="button" class="vp:btn vp:btn-sm" data-engine-chip data-engine={cur ? cur.type : "pushdown"} title={$L.l3943}>
                    {cur ? <img src={engineLogo(cur.type)} alt="" /> : <i class="vp:i-[solar--server-square-cloud-linear]" />}
                    <span>{cur ? cur.name : $L.l3944}</span>
                    <i class={`${$A.icons.ui.chevronDown} vp:opacity-50`} />
                </button>
            ),
            content: (close: () => void) => (
                <div data-engine-menu>
                    <small>{$L.l3945}</small>
                    <button type="button" aria-checked={String(!cur)} onclick={() => (pick(""), close())}>
                        <i class="vp:i-[solar--server-square-cloud-linear]" />
                        <span>
                            <b>{$L.l3944}</b>
                            <small>{$L.l3946}</small>
                        </span>
                    </button>
                    {engines.list.map((e) => (
                        <button type="button" aria-checked={String(cur?.key == e.key)} onclick={() => (pick(e.key), close())}>
                            <img src={engineLogo(e.type)} alt="" />
                            <span>
                                <b>{e.name}</b>
                                <small>{$L.l3947.replace("%catalog%", e.catalog)}</small>
                            </span>
                        </button>
                    ))}
                    {/* the chosen engine's catalogs: any of them can be joined in one query (catalog.namespace.table) */}
                    {!!cur?.catalogs?.length && (
                        <div data-engine-catalogs>
                            <small>{$L.l5964}</small>
                            <ul>
                                {cur.catalogs.map((c) => (
                                    <li title={[c.platform, c.connection].filter(Boolean).join(" · ")}>
                                        {catalogLogo(c.kind) ? <img src={catalogLogo(c.kind)} alt="" /> : <i class={$A.icons.ui.databaseDT} />}
                                        <code>{c.name}</code>
                                        {c.servesTable && <small>{$L.l5967}</small>}
                                    </li>
                                ))}
                            </ul>
                            <p>{$L.l5963}</p>
                        </div>
                    )}
                </div>
            ),
        });
    };
    /** the estimate in the toolbar: "Reads up to 150K rows" (or BigQuery's "Scans 13.2 MB · $0.0001"), and its warnings */
    const estimateChip = () => {
        const e = estimate.data;
        if (!e || (!e.rows && e.bytes == null && !e.warnings.length)) return null;
        const text =
            e.bytes != null
                ? `${$L.l3175} ${bytesLabel(e.bytes)}${e.costUsd != null ? ` · ${usd(e.costUsd)}` : ""}`
                : e.rows != null
                  ? `${$L.l3176} ${$U.number.humanized(e.rows)} ${$L.l2719}`
                  : $L.l3177;
        return m(FloatingPopper, {
            options: { placement: "bottom-end", arrow: true, trigger: "hover" },
            anchor: (
                <span data-estimate data-warn={e.warnings.length > 0}>
                    <i
                        class={
                            e.warnings.length ? "vp:i-[solar--danger-triangle-linear]" : "vp:i-[solar--database-linear]"
                        }
                    />
                    <span title={text}>{text}</span>
                </span>
            ),
            content: (
                <div data-estimate-detail>
                    <b>{e.exact ? $L.l3178 : $L.l3179}</b>
                    <ul>
                        {e.tables.map((t) => (
                            <li>
                                <span>{t.fullName ?? t.name}</span>
                                <small>{t.rows != null ? `${$U.number.humanized(t.rows)} ${$L.l2719}` : "?"}</small>
                            </li>
                        ))}
                    </ul>
                    {e.warnings.map((w) => (
                        <p data-estimate-warning>
                            <i class="vp:i-[solar--danger-triangle-linear]" />
                            {w}
                        </p>
                    ))}
                </div>
            ),
        });
    };
    /** what to ask first, about the table in use (and the last error, when there is one) */
    const assistantStarters = () => {
        const t = query.repository?.name ?? "this table";
        const list = [
            { icon: "vp:i-[solar--list-check-linear]", text: `${$L.l3136} ${t}` },
            { icon: "vp:i-[solar--chart-2-linear]", text: `${$L.l3137} ${t} ${$L.l3138}` },
            { icon: "vp:i-[solar--magnifer-zoom-in-linear]", text: `${$L.l3139} ${t} ${$L.l3140}` },
            { icon: "vp:i-[solar--document-text-linear]", text: $L.l3141 },
        ];
        return status.query.error ? [{ icon: "vp:i-[solar--bug-linear]", text: $L.l3142 }, ...list.slice(0, 3)] : list;
    };
    /** a starter goes into the prompt, ready to edit or send */
    const usePrompt = (text: string) => {
        transient.html = text;
        const box = document.querySelector<HTMLTextAreaElement>(
            "[data-workbench-active='true'] [data-sql-assistant] textarea",
        );
        if (box) {
            box.value = text;
            box.dispatchEvent(new Event("input", { bubbles: true }));
            box.focus();
        }
        m.redraw();
    };
    return {
        onremove: () => editor.model.dispose(),
        oncreate: async ({ attrs: { isActive } }) => {
            await $U.dom.nextFrame();
            isActive && workbench.enter?.();
        },
        view: ({ attrs: { isActive, chrome } }) => {
            const left = chrome?.left ?? "schema";
            chromeRef = chrome;
            const isQuerying = status.query.busy,
                queryError = status.query.error;
            return (
                <div class="ExplorerSQL" data-workbench-active={isActive}>
                    {/** Left - Repositories */}
                    <div data-sql-repository data-left={left} onbeforeupdate={() => isActive}>
                        {/** Schema (the source's tables) | Queries (saved), as Snowflake's Databases / Workspaces */}
                        <header data-panel-switch>
                            <button
                                type="button"
                                data-active={left == "schema"}
                                onclick={() => chrome?.setLeft("schema")}
                            >
                                <i class="vp:i-[solar--database-bold-duotone]" />
                                {$L.l3143}
                                {!!tables.length && (
                                    <small title={`${tables.length} ${$L.l3036}`}>{tables.length}</small>
                                )}
                            </button>
                            <button
                                type="button"
                                data-active={left == "queries"}
                                onclick={() => chrome?.setLeft("queries")}
                            >
                                <i class="vp:i-[solar--code-file-bold-duotone]" />
                                {$L.l3158}
                            </button>
                            {isActive && chrome?.newQuery()}
                        </header>
                        {left == "queries" && isActive && <div data-queries-pane>{chrome?.queries()}</div>}
                        {m(RepositoriesTree, {
                            state: respositoriesState,
                            omit: ["explorer"],
                            scroll: { top: 64, invisible: true },
                            active: (item) => item.id == currentRepositoryID,
                            disable: () => isQuerying,
                            onclick: (item, { isTabular }) => {
                                if (isTabular) {
                                    setRepository(item);
                                    setQueryValue(selectAllFrom(item));
                                }
                            },
                            onRawData: (data) => {
                                treeRepos = data ?? [];
                                applyRepos();
                            },
                            onListItems: (list) => {
                                for (const { item, isTabular } of list)
                                    if (isTabular && item?.id && !tables.some((t) => t.id == item.id))
                                        tables.push({ id: String(item.id), name: (item as any).name, path: item.path });
                                /** Try setting query environment from incoming data */
                                for (const { item, isTabular } of list) {
                                    if (isTabular) {
                                        //Do not show empty query for the user
                                        if (!query.input.trim()) {
                                            setRepository(item);
                                            setQueryValue(selectAllFrom(item));
                                            break;
                                        }
                                        //Try setting current repository from saved query input
                                        if (
                                            !currentRepositoryID &&
                                            query.input
                                                .toLocaleLowerCase()
                                                .includes(item.path?.toLowerCase() || $V.separator)
                                        ) {
                                            setRepository(item);
                                            break;
                                        }
                                    }
                                }
                                /** Set repository fallback, remedy */
                                for (const { item, isTabular } of list) {
                                    if (isTabular && !currentRepositoryID) {
                                        setRepository(item);
                                        break;
                                    }
                                }
                                /** Initial query, if not queried */
                                queryState.touched || executeQuery();
                            },
                        })}
                    </div>
                    {m(ResizePanels, { orientation: "horizontal", target: "previous", minimum: 220, persist: "vp.explorer.schemaWidth" })}
                    {/** Middle - Editor & Result */}
                    {m(SQLWorkspace, {
                        editor,
                        limits,
                        result,
                        actions,
                        history,
                        onbeforeupdate: () => isActive,
                        status: {
                            disabled: isQuerying || !currentRepositoryID,
                            querying: isQuerying,
                            empty:
                                !result?.table?.rows.length && !isQuerying
                                    ? queryState.touched
                                        ? $L.l610 //No result found
                                        : $L.l607 //Setting environment
                                    : false,
                        },
                        elements: {
                            /** Source Entity */
                            /** where this tab's query runs: platform › database › schema › table (Databricks, Snowflake) */
                            profile: m(FloatingPopper, {
                                options: { placement: "bottom-start", arrow: true },
                                anchor: (() => {
                                    const e: any = query.source?.entity,
                                        repo: any = query.repository,
                                        platform = repo?.platform?.key
                                            ? repo.platform
                                            : (e?.platform ?? e?.repository?.platform),
                                        path = String(repo?.path ?? e?.path ?? "")
                                            .split(".")
                                            .filter(Boolean),
                                        figure = repo?.figure?.value != null ? repo.figure : e?.figure;
                                    return (
                                        <button type="button" data-source-crumb title={$L.l3159}>
                                            {platform?.image ? (
                                                <img src={platform.image} alt="" />
                                            ) : (
                                                <i class={$A.icons.ui.databaseDT} />
                                            )}
                                            {query.source?.from == "product" && (
                                                <>
                                                    <b>{e?.name}</b>
                                                    <i class={$A.icons.ui.chevronRight} />
                                                </>
                                            )}
                                            {platform?.label && <span data-crumb-platform>{platform.label}</span>}
                                            {path.map((p, i) => (
                                                <>
                                                    <i class={$A.icons.ui.chevronRight} />
                                                    {i == path.length - 1 ? <b>{p}</b> : <span>{p}</span>}
                                                </>
                                            ))}
                                            {/* the table's own figure (rows, or columns), with its label */}
                                            {figure?.value != null && (
                                                <small>
                                                    {$U.number.humanized(figure.value)}{" "}
                                                    {$A.safe.label("figure", figure.label)}
                                                </small>
                                            )}
                                            <i class={`${$A.icons.ui.chevronDown} vp:opacity-50`} />
                                        </button>
                                    );
                                })(),
                                content: (
                                    <div class="vp:p-3">
                                        {m(EntityProfile, { source: query.source, profile: { callbacks } })}
                                        <small class="vp:mt-2 vp:block vp:max-w-72 vp:opacity-60">{$L.l3160}</small>
                                    </div>
                                ),
                            }),
                            tabs: isActive ? chrome?.tabs() : null,
                            /** cost before you run */
                            estimate: [engineChip(), estimateChip()],
                            /** AI BI */
                            controls: [
                                // Ask PulseIQ: shows or hides the assistant on the right (same toggle as every editor)
                                m(AssistantToggle, {
                                    open: assistant.open,
                                    onclick: () => ((assistant.open = !assistant.open), (assistant.focus = assistant.open)),
                                }),
                                !$U.auth.can($A.permissions.biBoardCreate, $A.scopes.bi)
                                ? undefined
                                : m(FloatingPopper, {
                                      options: { arrow: true },
                                      anchor: (
                                          <button class="vp:btn vp:btn-sm">
                                              {/* PulseBI: same name and icon as in the top navigation (builds a dashboard from this query) */}
                                              <i class={`vp:text-sm ${$A.icons.ui.chartDT}`} />
                                              <span data-tool-label class="vp:pt-0.5 vp:text-smx vp:font-normal">{$L.l2460}</span>
                                              <i class={`vp:text-smx ${$A.icons.ui.chevronDown}`} />
                                          </button>
                                      ),
                                      content: (
                                          <ul class="vp:sh-menu">
                                              {/** The chart on the Visualization tab, as a widget (new dashboard or a page of one) */}
                                              <li>
                                                  <button class="vp:text-primary" onclick={chartToDashboard}>
                                                      <i class="vp:i-[hugeicons--dashboard-square-add]" />
                                                      {$L.l2650}
                                                  </button>
                                              </li>
                                              <li data-menu-title>{$L.l2652}</li>
                                              {query._saved !== false ? (
                                                  <>
                                                      {/** Add to existing */}
                                                      {$U.auth.can($A.permissions.biBoardsList, $A.scopes.bi) && (
                                                          <li>
                                                              {m(EntityPick, {
                                                                  arrow: true,
                                                                  store: stores.biboards,
                                                                  placement: "right",
                                                                  path: $V.api.endpoints.bi.collection,
                                                                  from: "biboard",
                                                                  anchor: (
                                                                      <button class="vp:sh-menu-arrow">
                                                                          <i class={$A.icons.ui.widget} />
                                                                          {$L.l472}
                                                                      </button>
                                                                  ),
                                                                  profiles: {
                                                                      floating: {
                                                                          onclick: (board, close) => {
                                                                              $U.dialog.open(BIBoardUpsert, {
                                                                                  entity: board,
                                                                                  sources: [
                                                                                      { from: "query", entity: query },
                                                                                  ],
                                                                              });
                                                                              close?.();
                                                                          },
                                                                      },
                                                                  },
                                                              })}
                                                          </li>
                                                      )}
                                                      {/** Add new */}
                                                      <li>
                                                          <button
                                                              onclick={() => {
                                                                  document.body.click();
                                                                  $U.dialog.open(BIBoardUpsert, {
                                                                      sources: [{ from: "query", entity: query }],
                                                                  });
                                                              }}
                                                          >
                                                              <i class={$A.icons.ui.plus} />
                                                              {$L.l473}
                                                          </button>
                                                      </li>
                                                  </>
                                              ) : (
                                                  <li data-menu-title class="vp:max-w-52">
                                                      {$L.l267}
                                                  </li>
                                              )}
                                          </ul>
                                      ),
                                  }),
                            ],
                            /** Fix Query */
                            fix:
                                queryError &&
                                m(FloatingPopper, {
                                    options: { mode: "tooltip" },
                                    anchor: (
                                        <button
                                            class="vp:join-item vp:btn vp:text-sm vp:text-white vp:btn-error vp:btn-sm"
                                            onclick={() => {
                                                // the failing statement (not the whole editor) and its error
                                                if (result.failure) fixFailure();
                                                else {
                                                    openAssistant();
                                                    transient.html = `Fix this query:<br>${query.input}`;
                                                    ask(
                                                        undefined,
                                                        `<br>This is the error for this query:<br>${queryError.toString()}`,
                                                    );
                                                }
                                                status.query.error = null;
                                            }}
                                        >
                                            <i class={$A.icons.ui.wrench} />
                                            {$L.l416}
                                        </button>
                                    ),
                                    content: $L.l3154,
                                }),
                        },
                    })}
                    {assistant.open && m(ResizePanels, { orientation: "horizontal", target: "next", minimum: 200 })}
                    {/** Right - Assistant: the shared PulseIQ panel, with the main PulseIQ composer (dictation included) */}
                    {assistant.open &&
                        m(AssistantPanel, {
                            context: $L.l6355,
                            onClose: () => (assistant.open = false),
                            autofocus: assistant.focus,
                            marks: { "data-sql-assistant": "", onbeforeupdate: (() => isActive) as any },
                            scroller: (dom) => (wrapper = dom),
                            empty: !conversations.length,
                            intro: (
                                <>
                                    {$L.l3145} <b>{query.repository?.name ?? $L.l3146}</b>
                                    {$L.l3147}
                                </>
                            ),
                            suggestions: assistantStarters().map((st) => ({
                                icon: st.icon,
                                label: st.text,
                                onclick: () => usePrompt(st.text),
                            })),
                            tip: $L.l3148,
                            body: conversations.length
                                ? m(ConversationList, {
                                      list: conversations,
                                      action: ask,
                                      size: "small",
                                      asking: transient.asking,
                                  })
                                : null,
                            composerSlot: m(ChatInput, {
                            hub,
                            transient,
                            action: ask,
                            size: "small",
                            // speak the question or the correction: dictation into the prompt
                            voice: true,
                            busy: !currentRepositoryID,
                            disabled: !currentRepositoryID,
                            placeholder: hub.waiting
                                ? $L.l594 //Connecting
                                : !hub.connected
                                  ? $L.l596 //Not connected
                                  : !currentRepositoryID
                                    ? $L.l607 //Setting environment
                                    : transient.asking
                                      ? $L.l595 //Working
                                      : $L.l584, //Ask to generate or correct
                            }),
                        })}
                </div>
            );
        },
    };
};
