import m from "mithril";
import { $V } from "@core/values";

/** Import work items from a CSV into a project: upload, map columns, preview every row (nothing exists yet), import with progress, undo. */

type Mapping = {
    title: string;
    description: string;
    type: string;
    status: string;
    priority: string;
    assignee: string;
    due: string;
    labels: string;
};
type Upload = { runId: string; headers: Array<string>; rowCount: number; sample: Array<Array<string>>; suggested: Record<string, string | null> };
type PreviewRow = { row: number; title: string | null; skip: boolean; notes: Array<string> };
type Preview = { runId: string; total: number; create: number; skipped: number; withNotes: number; keptAsText: number; rows: Array<PreviewRow> };
type Run = {
    id: string;
    state: "preview" | "queued" | "running" | "done" | "failed" | "undone";
    sourceName?: string;
    total: number;
    done: number;
    skipped: number;
    startedBy: string;
    startedByKind: string;
    canUndo: boolean;
};

const FIELDS: Array<[keyof Mapping, string, boolean]> = [
    ["title", "Title", true],
    ["description", "Description", false],
    ["type", "Type", false],
    ["status", "Status", false],
    ["priority", "Priority", false],
    ["assignee", "Assignee (email)", false],
    ["due", "Due date", false],
    ["labels", "Labels", false],
];

const root = () => $V.api.endpoints.root as string;

const call = async <T,>(method: string, url: string, body?: FormData | object): Promise<T> => {
    const json = body && !(body instanceof FormData);
    const res = await fetch(root() + url, {
        method,
        body: json ? JSON.stringify(body) : (body as FormData | undefined),
        headers: json ? { "Content-Type": "application/json" } : undefined,
        credentials: "include",
    });
    if (!res.ok) throw new Error((await res.json().catch(() => null))?.message ?? res.statusText);
    return (await res.json()) as T;
};

export type WorkImportAttrs = { projectId: string; projectName: string; onChanged: () => void; onClose: () => void };

export const WorkImport: m.ClosureComponent<WorkImportAttrs> = (vnode) => {
    let step: "pick" | "map" | "preview" | "running" | "done" = "pick";
    let file: File | null = null;
    let busy = false;
    let error = "";
    let upload: Upload | null = null;
    let mapping: Mapping = { title: "", description: "", type: "", status: "", priority: "", assignee: "", due: "", labels: "" };
    let preview: Preview | null = null;
    let run: Run | null = null;
    let past: Array<Run> = [];
    let timer: ReturnType<typeof setInterval> | undefined;

    const loadPast = async () => {
        past = await call<Array<Run>>("GET", `/work-tracker/projects/${vnode.attrs.projectId}/imports`).catch(() => []);
        const live = past.find((r) => r.state === "queued" || r.state === "running");
        if (live && step === "pick") {
            run = live;
            step = "running";
            poll();
        }
        m.redraw();
    };

    const poll = () => {
        clearInterval(timer);
        timer = setInterval(async () => {
            if (!run) return;
            try {
                run = await call<Run>("GET", `/work-tracker/import/${run.id}`);
                if (run.state !== "queued" && run.state !== "running") {
                    clearInterval(timer);
                    step = "done";
                    vnode.attrs.onChanged();
                    loadPast();
                }
            } catch (e) {
                clearInterval(timer);
                error = e instanceof Error ? e.message : "Could not read the progress.";
            }
            m.redraw();
        }, 700);
    };

    const attempt = async (what: () => Promise<void>, fallback: string) => {
        if (busy) return;
        busy = true;
        error = "";
        try {
            await what();
        } catch (e) {
            error = e instanceof Error ? e.message : fallback;
        }
        busy = false;
        m.redraw();
    };

    const send = () =>
        attempt(async () => {
            if (!file) return;
            const form = new FormData();
            form.append("file", file, file.name);
            upload = await call<Upload>("POST", `/work-tracker/projects/${vnode.attrs.projectId}/import`, form);
            const s = upload.suggested ?? {};
            mapping = {
                title: s.title ?? "", description: s.description ?? "", type: s.type ?? "", status: s.status ?? "",
                priority: s.priority ?? "", assignee: s.assignee ?? "", due: s.due ?? "", labels: s.labels ?? "",
            };
            step = "map";
        }, "The file could not be read.");

    const check = () =>
        attempt(async () => {
            if (!upload) return;
            const body = Object.fromEntries(Object.entries(mapping).map(([k, v]) => [k, v || null]));
            preview = await call<Preview>("POST", `/work-tracker/import/${upload.runId}/preview`, body);
            step = "preview";
        }, "The preview could not be made.");

    const start = () =>
        attempt(async () => {
            if (!preview) return;
            run = await call<Run>("POST", `/work-tracker/import/${preview.runId}/commit`);
            step = "running";
            poll();
        }, "The import could not start.");

    const undo = (id: string) =>
        attempt(async () => {
            const r = await call<Run>("POST", `/work-tracker/import/${id}/undo`);
            if (run?.id === id) run = r;
            vnode.attrs.onChanged();
            await loadPast();
        }, "The import could not be undone.");

    const download = (id: string) =>
        attempt(async () => {
            const res = await fetch(`${root()}/work-tracker/import/${id}/report.csv`, { credentials: "include" });
            if (!res.ok) throw new Error((await res.json().catch(() => null))?.message ?? res.statusText);
            const url = URL.createObjectURL(await res.blob());
            const a = document.createElement("a");
            a.href = url;
            a.download = "import-report.csv";
            a.click();
            URL.revokeObjectURL(url);
        }, "The report could not be downloaded.");

    const body = () => {
        if (step === "pick")
            return (
                <div data-import-step="pick">
                    <p>Import work items into {vnode.attrs.projectName} from a CSV file. You choose which column is which, then see a preview of every row. Nothing is created until you choose Import.</p>
                    <label data-field>
                        <span>CSV file</span>
                        <input type="file" accept=".csv,text/csv" data-import-file onchange={(e: Event) => (file = (e.target as HTMLInputElement).files?.[0] ?? null)} />
                    </label>
                    <p data-muted>Up to 5,000 rows and 5 MB. Text that starts with = + - or @ is kept as plain text and never run as a formula.</p>
                    <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" data-import-upload disabled={!file || busy} onclick={send}>
                        {busy ? "Reading…" : "Continue"}
                    </button>
                    {past.length > 0 && (
                        <section data-import-history>
                            <h4>Earlier imports</h4>
                            <ul>
                                {past.map((p) => (
                                    <li data-import-run={p.state}>
                                        <span>
                                            {p.sourceName || "import"} · {p.done} of {p.total} items · {p.state} · {p.startedBy}
                                            {p.startedByKind === "agent" ? " (AI agent)" : ""}
                                        </span>
                                        {p.canUndo && (
                                            <button type="button" class="vp:btn vp:btn-sm" data-import-undo onclick={() => undo(p.id)} disabled={busy}>
                                                Undo this import
                                            </button>
                                        )}
                                    </li>
                                ))}
                            </ul>
                        </section>
                    )}
                </div>
            );
        if (step === "map" && upload)
            return (
                <div data-import-step="map">
                    <h3>Match your columns</h3>
                    <p>
                        {upload.rowCount} rows found. Choose the column for each field. Title is required.
                    </p>
                    <div role="group" aria-label="Column mapping" data-import-mapping>
                        {FIELDS.map(([key, name, required]) => (
                            <label data-field>
                                <span>
                                    {name}
                                    {required ? " (required)" : ""}
                                </span>
                                <select
                                    class="vp:select vp:select-sm"
                                    name={`map-${key}`}
                                    data-map={key}
                                    required={required}
                                    value={mapping[key]}
                                    onchange={(e: Event) => (mapping[key] = (e.target as HTMLSelectElement).value)}
                                >
                                    <option value="">{required ? "Choose a column" : "Do not import"}</option>
                                    {upload!.headers.map((h) => (
                                        <option value={h} selected={mapping[key] === h}>
                                            {h}
                                        </option>
                                    ))}
                                </select>
                            </label>
                        ))}
                    </div>
                    <div class="vp:flex vp:gap-2">
                        <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" data-import-check disabled={!mapping.title || busy} onclick={check}>
                            {busy ? "Checking…" : "Preview rows"}
                        </button>
                        <button type="button" class="vp:btn vp:btn-ghost vp:btn-sm" onclick={() => ((step = "pick"), (upload = null), (file = null))}>
                            Choose another file
                        </button>
                    </div>
                    {!mapping.title && <p data-muted>Import stays off until a column is chosen for Title.</p>}
                </div>
            );
        if (step === "preview" && preview)
            return (
                <div data-import-step="preview">
                    <h3>Preview: nothing is created yet</h3>
                    <p data-import-counts>
                        <b>{preview.create}</b> to create, <b>{preview.skipped}</b> skipped, <b>{preview.withNotes}</b> with notes, <b>{preview.keptAsText}</b> kept as text.
                    </p>
                    <section data-import-report aria-label="Row notes">
                        <h4>Cleaned / skipped</h4>
                        {preview.rows.length === 0 ? (
                            <p>Every row can be imported as it is.</p>
                        ) : (
                            <ul data-import-warnings>
                                {preview.rows.map((r) => (
                                    <li data-row={r.row} data-skipped={r.skip ? "1" : undefined}>
                                        <i class={r.skip ? "vp:i-[solar--forbidden-circle-linear]" : "vp:i-[solar--info-circle-linear]"} aria-hidden="true" />{" "}
                                        <b>Row {r.row}</b>
                                        {r.title ? ` “${r.title}”` : ""}: {r.skip ? "skipped. " : ""}
                                        {r.notes.join(" ")}
                                    </li>
                                ))}
                            </ul>
                        )}
                    </section>
                    <div class="vp:flex vp:gap-2">
                        <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" data-import-start disabled={busy || preview.create === 0} onclick={start}>
                            Import {preview.create} items
                        </button>
                        <button type="button" class="vp:btn vp:btn-sm" data-import-report-download onclick={() => download(preview!.runId)}>
                            Download report (CSV)
                        </button>
                        <button type="button" class="vp:btn vp:btn-ghost vp:btn-sm" onclick={() => (step = "map")}>
                            Back
                        </button>
                    </div>
                </div>
            );
        if (step === "running" && run)
            return (
                <div data-import-step="running">
                    <h3>Importing…</h3>
                    <div
                        role="progressbar"
                        aria-label="Import progress"
                        aria-valuemin={0}
                        aria-valuemax={run.total}
                        aria-valuenow={run.done}
                        data-import-progress
                        style={{ background: "var(--vp-border, #ddd)", borderRadius: "6px", height: "10px", overflow: "hidden" }}
                    >
                        <div style={{ width: `${run.total ? Math.round((100 * run.done) / run.total) : 0}%`, height: "100%", background: "var(--vp-primary, #2563eb)" }} />
                    </div>
                    <p aria-live="polite" data-import-progress-text>
                        {run.done} of {run.total} items
                    </p>
                </div>
            );
        if (step === "done" && run)
            return (
                <div data-import-step="done">
                    <h3 data-import-result={run.state}>{run.state === "done" ? "Import finished" : run.state === "undone" ? "Import undone" : "Import stopped"}</h3>
                    <p>
                        {run.done} of {run.total} items created{run.skipped ? `, ${run.skipped} skipped` : ""}.
                        {run.state === "undone" ? " They are in the trash." : ""}
                    </p>
                    <div class="vp:flex vp:gap-2">
                        {run.canUndo && (
                            <button type="button" class="vp:btn vp:btn-sm" data-import-undo onclick={() => undo(run!.id)} disabled={busy}>
                                Undo this import
                            </button>
                        )}
                        <button type="button" class="vp:btn vp:btn-sm" data-import-report-download onclick={() => download(run!.id)}>
                            Download report (CSV)
                        </button>
                        <button type="button" class="vp:btn vp:btn-ghost vp:btn-sm" onclick={vnode.attrs.onClose}>
                            Close
                        </button>
                    </div>
                </div>
            );
        return null;
    };

    return {
        oninit: () => {
            loadPast();
        },
        onremove: () => clearInterval(timer),
        view: () => (
            <div data-import-work>
                {error && (
                    <p data-error role="alert" data-import-error>
                        {error}
                    </p>
                )}
                {body()}
            </div>
        ),
    };
};
