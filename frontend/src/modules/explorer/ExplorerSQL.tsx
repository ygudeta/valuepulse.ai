import m from "mithril";
import * as monaco from "monaco-editor";
import { splitStatements, statementAt } from "@core/sqlStatements";
import { describeSqlError } from "@core/sqlErrors";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { EntityPick } from "@elements/EntityPick";
import { ScrollThumb } from "@elements/ScrollThumb";
import { ResizePanels } from "@elements/ResizePanels";
import { SQLWorkspace } from "@elements/SQLWorkspace";
import { runArrowQuery } from "@elements/DataGrid/arrowQuery";
import { WorkIqDialog } from "@modules/workiq/WorkIqDialog";
import { AddToDashboard } from "@modules/aichats/AddToDashboard";
import type { ChartSpec } from "@elements/DataGrid/AutoChart";

/**
 * Save to source (Sigma-style write-back): the query plus the grid's steps become a new view or table in the table's
 * own database. The name defaults next to the source table; the backend translates, checks and creates it.
 */
const saveToSource =
    (repositoryId: string, sourceSql: string, path: string) => async (transform: string, summary: string) => {
        const parts = path.split(".");
        const base = (parts.at(-1) || "result").replace(/\W/g, "_").toLowerCase();
        const prefix = parts.slice(0, -1).join(".");
        const target = await WorkIqDialog.ask({
            title: $L.l2510,
            message: `${$L.l2511}${summary ? ` (${summary})` : ""}. ${$L.l2512}:`,
            value: `${prefix ? prefix + "." : ""}${base}_saved`,
            ok: $L.l2510,
        });
        if (!target) return;
        // no text field: OK = view, the left button = table
        const choice = await WorkIqDialog.ask({
            title: target,
            message: $L.l2515,
            value: undefined!,
            ok: $L.l2513,
            alt: $L.l2514,
        });
        if (choice === null) return;
        const kind = choice === WorkIqDialog.ALT ? "table" : "view";
        const res = await fetch(`${$V.api.endpoints.root}/repository/${encodeURIComponent(repositoryId)}/writeback`, {
            method: "POST",
            credentials: "include",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify({ sourceSql, transform, target, kind }),
        });
        const body = await res.json().catch(() => null);
        if (!res.ok) return $U.toast.open({ type: "error", message: body?.message ?? res.statusText });
        $U.toast.open({ type: "success", message: `${$L.l2516} ${body.kind} ${body.target}` });
    };
import { ChatInput } from "@modules/aichats/ChatInput";
import { EntityProfile } from "@elements/EntityProfile";
import { FloatingPopper } from "@elements/FloatingPopper";
import { BIBoardUpsert } from "@modules/bi/BIBoardUpsert";
import { updateSQLModelRepos, createSQLModel } from "@core/sql";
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

    let wrapper = null as null | Element, //Assistant wrapper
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
            remote: async (transform: string, limit: number) => {
                const res = await fetch(
                    `${$V.api.endpoints.root}/repository/${encodeURIComponent(currentRepositoryID!)}/query/grid`,
                    {
                        method: "POST",
                        credentials: "include",
                        headers: { "Content-Type": "application/json", Accept: "application/vnd.apache.arrow.stream" },
                        body: JSON.stringify({ sourceSql: shown.sql || getQueryInput(), transform, limit }),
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
                if (!lookupLoads.has(id)) {
                    // a saved lookup knows its table's path (the tree may not list that table yet)
                    const t = tables.find((x) => x.id == id);
                    const path = t?.path || known || "";
                    const p = runArrowQuery(
                        id,
                        `SELECT * FROM ${path}`,
                        500_000,
                        `lookup_${id.replace(/\W/g, "_").slice(0, 40)}`,
                    ).then(({ grid: g }) => ({
                        table: g.table,
                        columns: g.columns,
                        path,
                        rows: g.loaded,
                        capped: !!g.capped,
                    }));
                    p.catch(() => lookupLoads.delete(id));
                    lookupLoads.set(id, p);
                }
                return lookupLoads.get(id)!;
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
            if (chunkAction?.type == "set") return setQueryValue(chunkAction.value);
            if (chunkAction?.type == "run") return runAnswer(chunkAction.value);
            const message = transient.html?.trim() || chunkAction?.prompt;
            if (!message) return;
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
                        run = chunks
                            .find((c) => c.type == "buttons")
                            ?.data?.find((b: any) => b.action?.type == "run")?.action,
                        insight = chunks.find((c) => c.type == "sql_insight"),
                        safe = !(insight?.checks ?? []).some((c: any) => c.status == "warn");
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
                    },
                ],
            });
        },
        setRepository = (repository?: VPTypeRepositories.RepositoryCompound) => {
            if (!repository) return;
            currentRepositoryID = repository.id; //Mandatory
            query.repository = repository; //Just to sync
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
            void executeQuery();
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
        fixFailure = () => {
            const f = result.failure;
            if (!f) return;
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
            const save = saveToSource(currentRepositoryID!, runSql, query.repository?.path ?? "");
            /** Apply to query: the grid's steps written into this query (the source's SQL), shown in the editor and run */
            const sourceSql = runSql;
            const toSql = async (transform: string, summary: string) => {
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
                    setQueryValue(String(out.sql).trim() + ";");
                    $U.toast.open({ type: "success", message: `${$L.l3128}${summary ? ` · ${summary}` : ""}` });
                    // the grid clears its steps first (they are in the SQL now), then the query runs with them
                    setTimeout(() => executeQuery(), 0);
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
                        ask: asked,
                        onChart,
                        columnMeta,
                        ...gridHooks,
                        steps: steps.saved,
                    };
                    m.redraw();
                },
            )
                .then(({ grid, plain }) => {
                    status.query.error = null;
                    queryState.touched = true;
                    result.grid = {
                        ...grid,
                        onSave: save,
                        onToSql: toSql,
                        onSaveWorkbook: workbook,
                        ask: asked,
                        onChart,
                        columnMeta,
                        ...gridHooks,
                        steps: steps.saved,
                    };
                    // the Run button passes its click event here: only a real callback is called
                    typeof onDone == "function" && onDone(grid);
                    result.table = historyItem.output = plain;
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
        view: ({ attrs: { isActive } }) => {
            const isQuerying = status.query.busy,
                queryError = status.query.error;
            return (
                <div class="ExplorerSQL" data-workbench-active={isActive}>
                    {/** Left - Repositories */}
                    <div data-sql-repository onbeforeupdate={() => isActive}>
                        <header data-panel-head>
                            <i class="vp:i-[solar--database-bold-duotone]" />
                            <b>{$L.l3143}</b>
                            {!!tables.length && (
                                <small>
                                    {tables.length} {$L.l3036}
                                </small>
                            )}
                        </header>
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
                            onRawData: (data) => updateSQLModelRepos(editor.model, data),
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
                    {m(ResizePanels, { orientation: "horizontal", target: "previous", minimum: 100 })}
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
                            profile: m(EntityProfile, { source: query.source, profile: { callbacks } }),
                            /** AI BI */
                            controls: !$U.auth.can($A.permissions.biBoardCreate, $A.scopes.bi)
                                ? undefined
                                : m(FloatingPopper, {
                                      options: { arrow: true },
                                      anchor: (
                                          <button class="vp:btn vp:btn-sm">
                                              {/* PulseBI: same name and icon as in the top navigation (builds a dashboard from this query) */}
                                              <i class={`vp:text-sm ${$A.icons.ui.chartDT}`} />
                                              <span class="vp:pt-0.5 vp:text-smx vp:font-normal">{$L.l008}</span>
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
                    {m(ResizePanels, { orientation: "horizontal", target: "next", minimum: 200 })}
                    {/** Right - Assistant */}
                    <div data-sql-assistant onbeforeupdate={() => isActive}>
                        <header data-panel-head data-assistant-head>
                            <span data-assistant-mark>
                                <i class={$A.icons.ui.aiGenerate} />
                            </span>
                            <span>
                                <b>{$L.l467}</b>
                                <small>{$L.l3144}</small>
                            </span>
                        </header>
                        <div data-chat-wrapper oncreate={({ dom }) => (wrapper = dom)}>
                            <div data-scroll-content class="vp:flex vp:min-h-full vp:flex-col">
                                {conversations.length ? (
                                    m(ConversationList, {
                                        list: conversations,
                                        action: ask,
                                        size: "small",
                                        asking: transient.asking,
                                    })
                                ) : (
                                    <div data-assistant-start>
                                        <p>
                                            {$L.l3145} <b>{query.repository?.name ?? $L.l3146}</b>
                                            {$L.l3147}
                                        </p>
                                        {assistantStarters().map((s) => (
                                            <button type="button" onclick={() => usePrompt(s.text)}>
                                                <i class={s.icon} />
                                                <span>{s.text}</span>
                                            </button>
                                        ))}
                                        <small>{$L.l3148}</small>
                                    </div>
                                )}
                            </div>
                            {m(ScrollThumb, { padding: -10 })}
                        </div>
                        {m(ChatInput, {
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
                        })}
                    </div>
                </div>
            );
        },
    };
};
