import m from "mithril";
import { $V } from "@core/values";

/** Import a wiki space from a zip of HTML or Markdown files: pick, preview (nothing exists yet), import with progress, undo. */

type Counts = Record<string, number>;
type Skipped = { path: string; reason: string };
type Unresolved = { from: string; target: string; kind: string };
type Report = {
    pages: number;
    folderPages: number;
    images: number;
    cleaned: Counts;
    skipped: Array<Skipped>;
    unresolved: Array<Unresolved>;
    notes: Array<string>;
    limits: string;
};
type Run = {
    id: string;
    state: "preview" | "queued" | "running" | "done" | "failed" | "undone";
    sourceName?: string;
    total: number;
    done: number;
    startedBy: string;
    startedByKind: string;
    createdAt: string;
    canUndo: boolean;
    report: Report;
};
type Node = { index: number; parentIndex: number | null; title: string; folder: boolean };

const CLEANED: Record<string, string> = {
    scripts: "scripts removed",
    eventHandlers: "event handlers (onclick and similar) removed",
    styleBlocks: "style blocks removed",
    styleAttributes: "inline styles removed",
    embeddedFrames: "embedded frames and objects removed",
    forms: "form parts removed",
    javascriptLinks: "unsafe links removed",
    dataUrls: "unsafe inline data removed",
    remoteImages: "remote images turned into links",
    remoteLoads: "remote loads removed",
    otherTags: "other unsupported tags removed",
    deepNesting: "deeply nested parts kept as plain text",
};

const root = () => $V.api.endpoints.root as string;
const message = async (res: Response) => (await res.json().catch(() => null))?.message ?? res.statusText;

const call = async <T,>(method: string, url: string, body?: FormData): Promise<T> => {
    const res = await fetch(root() + url, { method, body, credentials: "include" });
    if (!res.ok) throw new Error(await message(res));
    return (await res.json()) as T;
};

export type WikiImportAttrs = { spaceId: number; canUndoAny: boolean; onChanged: () => void; onClose: () => void };

export const WikiImport: m.ClosureComponent<WikiImportAttrs> = (vnode) => {
    let step: "pick" | "preview" | "running" | "done" = "pick";
    let file: File | null = null;
    let busy = false;
    let error = "";
    let run: Run | null = null;
    let tree: Array<Node> = [];
    let past: Array<Run> = [];
    let timer: ReturnType<typeof setInterval> | undefined;

    const fail = (e: unknown) => {
        error = e instanceof Error ? e.message : "Something went wrong. Try again.";
        busy = false;
        m.redraw();
    };

    const loadPast = async () => {
        past = await call<Array<Run>>("GET", `/wiki/spaces/${vnode.attrs.spaceId}/imports`).catch(() => []);
        // a reload during an import picks the progress screen up again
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
                run = await call<Run>("GET", `/wiki/import/${run.id}`);
                if (run.state !== "queued" && run.state !== "running") {
                    clearInterval(timer);
                    step = "done";
                    vnode.attrs.onChanged();
                    loadPast();
                }
            } catch (e) {
                clearInterval(timer);
                fail(e);
            }
            m.redraw();
        }, 700);
    };

    const preview = async () => {
        if (!file || busy) return;
        busy = true;
        error = "";
        try {
            const form = new FormData();
            form.append("file", file, file.name);
            const r = await call<{ run: Run; tree: Array<Node> }>("POST", `/wiki/spaces/${vnode.attrs.spaceId}/import/preview`, form);
            run = r.run;
            tree = r.tree;
            step = "preview";
        } catch (e) {
            error = e instanceof Error ? e.message : "The file could not be read.";
        }
        busy = false;
        m.redraw();
    };

    const start = async () => {
        if (!run || busy) return;
        busy = true;
        error = "";
        try {
            run = await call<Run>("POST", `/wiki/import/${run.id}/commit`);
            step = "running";
            poll();
        } catch (e) {
            error = e instanceof Error ? e.message : "The import could not start.";
        }
        busy = false;
        m.redraw();
    };

    const undo = async (id: string) => {
        if (busy) return;
        busy = true;
        error = "";
        try {
            const r = await call<Run>("POST", `/wiki/import/${id}/undo`);
            if (run?.id === id) run = r;
            vnode.attrs.onChanged();
            await loadPast();
        } catch (e) {
            error = e instanceof Error ? e.message : "The import could not be undone.";
        }
        busy = false;
        m.redraw();
    };

    const depth = (n: Node): number => (n.parentIndex == null ? 0 : 1 + depth(tree[n.parentIndex]!));
    const cleanedRows = (r: Report) => Object.entries(r.cleaned ?? {}).filter(([, n]) => n > 0);

    const report = (r: Report, kept: boolean) => {
        const cleaned = cleanedRows(r);
        return (
            <section data-import-report aria-label="Cleaned and skipped">
                <h4>Cleaned / skipped</h4>
                {cleaned.length + r.skipped.length + r.unresolved.length + (r.notes?.length ?? 0) === 0 ? (
                    <p>
                        <i class="vp:i-[solar--check-circle-linear]" aria-hidden="true" /> Nothing needed cleaning.
                    </p>
                ) : (
                    <ul data-import-warnings>
                        {cleaned.map(([k, n]) => (
                            <li>
                                <i class="vp:i-[solar--shield-warning-linear]" aria-hidden="true" /> <b>{n}</b> {CLEANED[k] ?? k}
                            </li>
                        ))}
                        {r.skipped.map((s) => (
                            <li data-skipped>
                                <i class="vp:i-[solar--forbidden-circle-linear]" aria-hidden="true" /> Skipped <code>{s.path}</code>: {s.reason}
                            </li>
                        ))}
                        {r.unresolved.map((u) => (
                            <li data-unresolved>
                                <i class="vp:i-[solar--link-broken-linear]" aria-hidden="true" /> Unresolved {u.kind} in <code>{u.from}</code>: <code>{u.target}</code>
                                {u.kind === "link" ? " (kept as text)" : ""}
                            </li>
                        ))}
                        {(r.notes ?? []).map((n) => (
                            <li>
                                <i class="vp:i-[solar--info-circle-linear]" aria-hidden="true" /> {n}
                            </li>
                        ))}
                    </ul>
                )}
                {kept && <p data-muted>This report is kept with the import.</p>}
            </section>
        );
    };

    const body = () => {
        if (step === "pick")
            return (
                <div data-import-step="pick">
                    <p>Import pages from a zip of HTML or Markdown files. Folders become nested pages. You see a preview first; nothing is created until you choose Import.</p>
                    <label class="vp:grid vp:gap-1">
                        <span>Zip file</span>
                        <input
                            type="file"
                            accept=".zip,application/zip"
                            data-import-file
                            aria-describedby="wiki-import-limits"
                            onchange={(e: Event) => (file = (e.target as HTMLInputElement).files?.[0] ?? null)}
                        />
                    </label>
                    <p id="wiki-import-limits" class="vp:text-xs vp:opacity-70">
                        A zip can be up to 25 MB, hold up to 2000 files and unpack to up to 100 MB. Only .html, .md and pictures (png, jpg, gif, webp) are read.
                    </p>
                    <div class="vp:flex vp:gap-2">
                        <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" data-import-preview disabled={!file || busy} onclick={preview}>
                            {busy ? "Reading…" : "Preview"}
                        </button>
                    </div>
                    {past.length > 0 && (
                        <section data-import-history>
                            <h4>Earlier imports</h4>
                            <ul>
                                {past.map((p) => (
                                    <li data-import-run={p.state}>
                                        <span>
                                            {p.sourceName || "import"} · {p.done} of {p.total} pages · {p.state} · {p.startedBy}
                                            {p.startedByKind === "agent" ? " (AI agent)" : ""}
                                        </span>
                                        {p.canUndo && (
                                            <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs" data-import-undo onclick={() => undo(p.id)} disabled={busy}>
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
        if (step === "preview" && run)
            return (
                <div data-import-step="preview">
                    <h3>Preview: nothing is created yet</h3>
                    <p data-import-counts>
                        <b>{run.report.pages}</b> pages ({run.report.folderPages} made from folders), <b>{run.report.images}</b> images, <b>{run.report.skipped.length}</b> files skipped.
                    </p>
                    {report(run.report, false)}
                    <section aria-label="Page tree">
                        <h4>Page tree</h4>
                        <ul data-import-tree>
                            {tree.map((n) => (
                                <li style={{ paddingLeft: `${depth(n) * 16}px` }} data-folder={n.folder ? "1" : undefined}>
                                    <i class={n.folder ? "vp:i-[solar--folder-linear]" : "vp:i-[solar--document-text-linear]"} aria-hidden="true" /> {n.title}
                                    {n.folder ? " (folder)" : ""}
                                </li>
                            ))}
                        </ul>
                    </section>
                    <div class="vp:flex vp:gap-2">
                        <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" data-import-start disabled={busy} onclick={start}>
                            Import {run.total} pages
                        </button>
                        <button type="button" class="vp:btn vp:btn-ghost vp:btn-sm" onclick={() => ((step = "pick"), (run = null), (file = null))}>
                            Choose another file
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
                        {run.done} of {run.total} pages
                    </p>
                    <p data-muted>You can close this panel or reload the page: the import keeps going.</p>
                </div>
            );
        if (step === "done" && run)
            return (
                <div data-import-step="done">
                    <h3 data-import-result={run.state}>
                        {run.state === "done" ? "Import finished" : run.state === "undone" ? "Import undone" : "Import stopped"}
                    </h3>
                    <p>
                        {run.done} of {run.total} pages created.
                        {run.state === "undone" ? " They are in the trash." : ""}
                    </p>
                    {report(run.report, true)}
                    <div class="vp:flex vp:gap-2">
                        {run.canUndo && (
                            <button type="button" class="vp:btn vp:btn-sm" data-import-undo onclick={() => undo(run!.id)} disabled={busy}>
                                Undo this import
                            </button>
                        )}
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
            <div data-import-wiki class="vp:grid vp:gap-3 vp:px-4 vp:pb-4" style={{ overflowWrap: "anywhere", minWidth: 0 }}>
                {error && (
                    <p role="alert" data-import-error>
                        <i class="vp:i-[solar--danger-triangle-linear]" aria-hidden="true" /> {error}
                    </p>
                )}
                {body()}
            </div>
        ),
    };
};
