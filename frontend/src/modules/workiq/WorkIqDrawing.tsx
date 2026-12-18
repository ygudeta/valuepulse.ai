import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { WorkIq } from "@modules/workiq/workiq";
import { WorkIqComments } from "@modules/workiq/WorkIqComments";
import { WorkIqVersions } from "@modules/workiq/WorkIqVersions";
import { WorkIqShare } from "@modules/workiq/WorkIqShare";
import { PickDialog } from "@modules/workiq/WorkIqCanvas";
import { drawingApi, drawingName, type DocDrawing, type Drawing } from "@modules/workiq/workiqDrawings";
import { checkMermaid, mountEditor, type Editor } from "@modules/workiq/drawingEngine";

const fill = (text: string, values: Record<string, unknown>) =>
    Object.entries(values).reduce((t, [k, v]) => t.replace(`%${k}%`, String(v ?? "")), text);
const reasonOf = (e: any): string => e?.response?.message ?? e?.message ?? $L.l104;

const saveAs = (blob: Blob, name: string) => {
    const a = document.createElement("a");
    a.href = URL.createObjectURL(blob);
    a.download = name;
    a.click();
    setTimeout(() => URL.revokeObjectURL(a.href), 2000);
};

/** An image fetched with the session, released when it leaves the screen. Mount it with a key per picture. */
const Picture: m.ClosureComponent<{ path: string; alt: string }> = ({ attrs }) => {
    let url = "",
        error = "",
        gone = false;
    drawingApi
        .picture(attrs.path)
        .then((b) => gone || (url = URL.createObjectURL(b)))
        .catch((e) => (error = reasonOf(e)))
        .finally(() => m.redraw());
    return {
        onremove: () => {
            gone = true;
            if (url) URL.revokeObjectURL(url);
        },
        view: ({ attrs }) =>
            error ? (
                <p role="alert">{error}</p>
            ) : url ? (
                <img src={url} alt={attrs.alt} />
            ) : (
                <div class="vp:skeleton vp:h-40 vp:w-full" />
            ),
    };
};

/** New › Drawing › From Mermaid text. A refused text keeps the dialog open and creates nothing. */
export const WorkIqNewDrawing: m.ClosureComponent<
    VPTypeApp.DialogAttributes & { parentId?: string | null; created: (d: Drawing) => void }
> = ({ attrs }) => {
    const st = { name: "", mermaid: "", error: "", busy: false };
    attrs._screen && (attrs._screen.size = "medium");
    const create = async (e: Event) => {
        e.preventDefault();
        if (st.busy) return;
        st.busy = true;
        st.error = "";
        try {
            // text that can't be drawn is refused here, on the dialog, before any file exists
            await checkMermaid(st.mermaid).catch((x) => {
                throw new Error(fill($L.workiqDrawingBadMermaid, { reason: reasonOf(x).split("\n")[0] }));
            });
            const d = await drawingApi.create({ name: st.name, parentId: attrs.parentId, mermaid: st.mermaid });
            $U.dialog.close(attrs);
            attrs.created(d);
        } catch (x) {
            st.error = reasonOf(x);
        }
        st.busy = false;
        m.redraw();
    };
    return {
        view: () => (
            <form data-workiq-new-drawing onsubmit={create}>
                <h3>{$L.workiqDrawingFromMermaid}</h3>
                <label>
                    <span>{$L.workiqDrawingName}</span>
                    <input
                        type="text"
                        value={st.name}
                        maxlength="200"
                        oncreate={({ dom }) => (dom as HTMLInputElement).focus()}
                        oninput={(e: Event) => (st.name = (e.target as HTMLInputElement).value)}
                    />
                </label>
                <label>
                    <span>{$L.workiqDrawingMermaid}</span>
                    <textarea
                        rows={8}
                        value={st.mermaid}
                        placeholder={"flowchart LR\n  A[Owner] --> B[Agent registry]"}
                        aria-invalid={st.error ? "true" : undefined}
                        oninput={(e: Event) => (st.mermaid = (e.target as HTMLTextAreaElement).value)}
                    />
                </label>
                {st.error && <p role="alert">{st.error}</p>}
                <div data-actions>
                    <button type="button" class="vp:btn vp:btn-ghost" onclick={() => $U.dialog.close(attrs)}>
                        {$L.l080}
                    </button>
                    <button type="submit" class="vp:btn vp:btn-primary" disabled={st.busy || !st.mermaid.trim()}>
                        {$L.l2431}
                    </button>
                </div>
            </form>
        ),
    };
};

const dark = () => document.documentElement.dataset.theme == "dark";

interface CanvasAttrs {
    drawing: Drawing;
    readOnly: boolean;
    ready: (handle: { save: () => Promise<boolean> }) => void;
    saved: (d: Drawing) => void;
    reopen: () => void;
}

/**
 * The app stops pointer moves and releases at the document (app.ts); the editor listens for them on the window, so
 * without this nothing can be dragged or drawn. They're let through only while a drawing canvas is on screen.
 */
let canvases = 0;
const letPointerThrough = (on: boolean) => {
    canvases += on ? 1 : -1;
    for (const type of ["pointermove", "pointerup"]) {
        const listening = $V.events.types[type];
        if (listening) listening.propagate = canvases > 0;
    }
};

/** Saves still running for drawings whose screen has been left: opening one again waits for its save. */
const leaving = new Map<string, Promise<unknown>>();

/** The canvas: mounts the editor (loaded on demand) into an element Mithril leaves alone, and saves what changes. */
const Canvas: m.ClosureComponent<CanvasAttrs> = ({ attrs }) => {
    let editor: Editor | null = null,
        gone = false,
        timer = 0,
        saved = 0,
        version = attrs.drawing.version,
        running: Promise<boolean> = Promise.resolve(true);
    const state = { loading: true, status: "" as "" | "unsaved" | "saving" | "saved" | "conflict" | "failed", error: "" };
    const readOnly = attrs.readOnly;
    const set = (status: typeof state.status, error = "") => {
        if (state.status == status && state.error == error) return;
        state.status = status;
        state.error = error;
        m.redraw();
    };

    /** Stores the shapes with this version's PNG and SVG. False when it couldn't: the canvas keeps the work. */
    const store = async (force: boolean) => {
        window.clearTimeout(timer);
        if (!editor || readOnly) return true;
        if (state.status == "conflict") return false;
        const now = editor.version();
        if (!force && now == saved) return true;
        set("saving");
        try {
            const scene = editor.scene();
            const pictures = await editor.pictures().catch(() => ({}));
            const d = await drawingApi.save(attrs.drawing.id, { excalidraw: scene, ...pictures, baseVersion: version });
            version = d.version;
            saved = now;
            set("saved");
            if (!gone) attrs.saved(d);
            return true;
        } catch (e: any) {
            set(e?.code == 409 ? "conflict" : "failed", reasonOf(e));
            return false;
        }
    };
    // one save at a time, so each is made from the version the one before produced
    const save = (force = false) => (running = running.then(() => store(force)));

    const changed = () => {
        // once the screen is left the editor empties itself as it closes: that is not an edit
        if (gone || readOnly || !editor || state.loading || state.status == "conflict") return;
        if (editor.version() == saved) return;
        set("unsaved");
        window.clearTimeout(timer);
        timer = window.setTimeout(() => save(), 1500);
    };

    const unload = (e: BeforeUnloadEvent) => {
        if (editor && !readOnly && editor.version() != saved) e.preventDefault();
    };
    const keys = (e: KeyboardEvent) => {
        if ((e.metaKey || e.ctrlKey) && e.key.toLowerCase() == "s") {
            e.preventDefault();
            e.stopPropagation();
            save();
        }
    };
    const themes = new MutationObserver(() => editor?.theme(dark()));

    const start = async (host: HTMLElement) => {
        try {
            const d = attrs.drawing;
            const made = await mountEditor(host, {
                scene: (d.excalidraw ?? {}) as any,
                name: drawingName(d.name),
                readOnly,
                dark: dark(),
                changed,
            });
            if (gone) return made.unmount();
            editor = made;
            saved = editor.version();
            attrs.ready({ save: () => save() });
            themes.observe(document.documentElement, { attributeFilter: ["data-theme"] });
            state.loading = false;
            m.redraw();
            if (readOnly) return;
            if (d.pending && d.mermaid) {
                await editor.drawMermaid(d.mermaid);
                await save(true);
            } else if (!d.drawn && editor.scene().elements.length) {
                // shapes an agent sent as Excalidraw JSON have no pictures yet
                await save(true);
            }
        } catch (e) {
            state.loading = false;
            state.error = reasonOf(e);
            state.status = "failed";
            m.redraw();
        }
    };

    const copy = async () => {
        if (!editor) return;
        try {
            const d = await drawingApi.create({
                name: fill($L.workiqDrawingCopyName, { name: drawingName(attrs.drawing.name) }),
                excalidraw: editor.scene(),
                ...(await editor.pictures().catch(() => ({}))),
            });
            saved = editor.version();
            m.route.set($V.routes.list.workiqfile, { id: d.id });
        } catch (e) {
            $U.toast.open({ type: "warning", message: reasonOf(e) });
        }
    };

    window.addEventListener("beforeunload", unload);
    letPointerThrough(true);
    return {
        onremove: () => {
            // leaving the screen: store what's on the canvas before it goes
            const last = editor && !readOnly && editor.version() != saved ? save() : running;
            gone = true;
            window.clearTimeout(timer);
            window.removeEventListener("beforeunload", unload);
            themes.disconnect();
            letPointerThrough(false);
            const id = attrs.drawing.id;
            const closing: Promise<unknown> = last.finally(() => {
                window.clearTimeout(timer);
                const closed = editor;
                editor = null; // nothing may be read or saved from an editor that is closing
                closed?.unmount();
                if (leaving.get(id) == closing) leaving.delete(id);
            });
            leaving.set(id, closing);
        },
        view: ({ attrs }) => (
            <div data-canvas onkeydown={keys}>
                <div data-canvas-bar>
                    <span role="status" data-save-state={state.loading ? "loading" : state.status || "idle"}>
                        {state.loading
                            ? $L.workiqDrawingLoading
                            : state.status == "saving"
                              ? $L.workiqDrawingSaving
                              : state.status == "saved"
                                ? $L.workiqDrawingSaved
                                : state.status == "unsaved"
                                  ? $L.workiqDrawingUnsaved
                                  : ""}
                    </span>
                    {state.error && <span role="alert">{state.error}</span>}
                    {state.status == "conflict" && (
                        <>
                            <button type="button" class="vp:btn vp:btn-sm" onclick={attrs.reopen}>
                                {$L.workiqDrawingReload}
                            </button>
                            <button type="button" class="vp:btn vp:btn-sm" onclick={copy}>
                                {$L.workiqDrawingSaveCopy}
                            </button>
                        </>
                    )}
                    {state.status == "failed" && !state.loading && (
                        <button type="button" class="vp:btn vp:btn-sm" onclick={() => save(true)}>
                            {$L.workiqDrawingSaveAgain}
                        </button>
                    )}
                </div>
                <div
                    data-excalidraw
                    aria-label={drawingName(attrs.drawing.name)}
                    oncreate={({ dom }) => void start(dom as HTMLElement)}
                />
            </div>
        ),
    };
};

/** A drawing's own screen: the editor, the description in words, export, history, comments and sharing. */
export const WorkIqDrawingView: m.ClosureComponent<{ file: WorkIq.File; reload: () => Promise<unknown> }> = ({
    attrs,
}) => {
    const st = {
        drawing: null as Drawing | null,
        error: "",
        /** the newest version this screen knows; the canvas is rebuilt only for changes made elsewhere */
        loaded: 0,
        opened: 0,
        panel: (m.route.param("comment") ? "comments" : "") as "" | "comments" | "versions",
    };
    let canvas: { save: () => Promise<boolean> } | null = null;
    const load = (version: number) => {
        st.loaded = version;
        return Promise.resolve(leaving.get(attrs.file.id))
            .then(() => drawingApi.get(attrs.file.id))
            .then((d) => {
                st.drawing = d;
                st.loaded = Math.max(version, d.version);
                st.opened++;
                canvas = null;
                st.error = "";
            })
            .catch((e) => (st.error = reasonOf(e)))
            .finally(() => m.redraw());
    };
    load(attrs.file.version);
    const exportAs = async (format: "png" | "svg", button: HTMLElement) => {
        (button.closest("details") as HTMLDetailsElement | null)?.removeAttribute("open");
        try {
            if (canvas && !(await canvas.save())) throw new Error($L.workiqDrawingExportUnsaved);
            const blob = await drawingApi.picture(drawingApi.exportPath(attrs.file.id, format));
            saveAs(blob, `${drawingName(attrs.file.name)}.${format}`);
        } catch (e) {
            $U.toast.open({ type: "warning", message: reasonOf(e) });
        }
    };
    const toggle = async (p: "comments" | "versions") => {
        // a restore must not throw away strokes that aren't stored yet
        if (p == "versions" && st.panel != p && canvas) await canvas.save();
        st.panel = st.panel == p ? "" : p;
        m.redraw();
    };
    return {
        onupdate: ({ attrs }) => {
            if (attrs.file.version > st.loaded) load(attrs.file.version);
        },
        view: ({ attrs }) => {
            const f = attrs.file,
                d = st.drawing,
                rank = WorkIq.rank(f.role);
            return (
                <section data-workiq-drawing>
                    <header>
                        <a
                            class="vp:btn vp:btn-square vp:btn-ghost vp:btn-sm"
                            href={$V.routes.list.workiq}
                            title={$L.l2031}
                            aria-label={$L.l2031}
                            onclick={(e: Event) => (
                                e.preventDefault(),
                                m.route.set($V.routes.list.workiq, f.parentId ? { folder: f.parentId } : {})
                            )}
                        >
                            <i class="vp:i-[solar--arrow-left-linear]" />
                        </a>
                        <i class={WorkIq.kindIcon.drawing} />
                        <h1>{drawingName(f.name)}</h1>
                        <small>
                            {$L.l2087} {Math.max(f.version, d?.version ?? 0)}
                            {rank < 3 ? ` · ${$L.workiqDrawingViewOnly}` : ""}
                        </small>
                        <span class="vp:grow" />
                        <details data-export>
                            <summary class="vp:btn vp:btn-sm">{$L.workiqDrawingExport}</summary>
                            <div>
                                {(["png", "svg"] as const).map((format) => (
                                    <button
                                        type="button"
                                        data-export-format={format}
                                        onclick={(e: Event) => exportAs(format, e.currentTarget as HTMLElement)}
                                    >
                                        {format.toUpperCase()}
                                    </button>
                                ))}
                            </div>
                        </details>
                        {rank >= 3 && (
                            <button
                                type="button"
                                class="vp:btn vp:btn-ghost vp:btn-sm"
                                aria-pressed={st.panel == "versions" ? "true" : "false"}
                                onclick={() => void toggle("versions")}
                            >
                                {$L.l4573}
                            </button>
                        )}
                        {rank >= 2 && (
                            <button
                                type="button"
                                class="vp:btn vp:btn-ghost vp:btn-sm"
                                data-comments-toggle
                                aria-pressed={st.panel == "comments" ? "true" : "false"}
                                onclick={() => void toggle("comments")}
                            >
                                {$L.l4507}
                            </button>
                        )}
                        <button
                            type="button"
                            class="vp:btn vp:btn-primary vp:btn-sm"
                            onclick={() => $U.dialog.open(WorkIqShare, { entity: f, callback: attrs.reload })}
                        >
                            {$L.l2074}
                        </button>
                    </header>
                    <div data-body>
                        <main>
                            {st.error && <p role="alert">{st.error}</p>}
                            {!d && !st.error && <div class="vp:skeleton vp:h-64 vp:w-full" />}
                            {d && d.pending && rank < 3 && (
                                <p role="status" data-drawing-notice>
                                    {$L.workiqDrawingPending}
                                </p>
                            )}
                            {d &&
                                [d].map(() =>
                                    m(Canvas, {
                                        key: `${d.id}:${st.opened}`,
                                        drawing: d,
                                        readOnly: rank < 3,
                                        ready: (handle) => (canvas = handle),
                                        saved: (next) => {
                                            st.drawing = next;
                                            st.loaded = next.version;
                                            attrs.reload();
                                        },
                                        reopen: () => void attrs.reload().then(() => load(st.loaded)),
                                    } as CanvasAttrs & { key: string }),
                                )}
                            {d && (
                                <details data-drawing-words>
                                    <summary>{$L.workiqDrawingDescription}</summary>
                                    <p data-drawing-description>{d.description}</p>
                                    {d.mermaid && (
                                        <>
                                            <h2>{$L.workiqDrawingMermaid}</h2>
                                            <pre tabindex="0">{d.mermaid}</pre>
                                        </>
                                    )}
                                </details>
                            )}
                        </main>
                        {st.panel && (
                            <div data-side>
                                {st.panel == "comments" &&
                                    rank >= 2 &&
                                    m(WorkIqComments, {
                                        file: f,
                                        anchor: async () => ({ kind: "file" as const, label: "" }),
                                        jump: () => undefined,
                                        focus: m.route.param("comment"),
                                        close: () => (st.panel = ""),
                                    })}
                                {st.panel == "versions" &&
                                    m(WorkIqVersions, {
                                        file: f,
                                        close: () => (st.panel = ""),
                                        restored: async () => {
                                            await attrs.reload();
                                            await load(st.loaded + 1);
                                        },
                                    })}
                            </div>
                        )}
                    </div>
                </section>
            );
        },
    };
};

/** Old and new picture side by side: nothing changes until "Replace image". */
const ReviewRefresh: m.ClosureComponent<
    VPTypeApp.DialogAttributes & { documentId: string; item: DocDrawing; replace: () => Promise<unknown> }
> = ({ attrs }) => {
    const st = { busy: false };
    attrs._screen && (attrs._screen.size = "large");
    return {
        view: () => {
            const { item, documentId } = attrs;
            const name = drawingName(item.name ?? "");
            return (
                <article data-workiq-review-drawing>
                    <h3>{fill($L.workiqDrawingReviewTitle, { name })}</h3>
                    <div data-compare>
                        <figure>
                            <figcaption>{fill($L.workiqDrawingInDocument, { v: item.insertedVersion })}</figcaption>
                            {m(Picture, {
                                path: drawingApi.embeddedPath(documentId, item.drawingId),
                                alt: fill($L.workiqDrawingInDocument, { v: item.insertedVersion }),
                            })}
                        </figure>
                        <figure>
                            <figcaption>{fill($L.workiqDrawingLatest, { v: item.currentVersion })}</figcaption>
                            {m(Picture, {
                                path: drawingApi.exportPath(item.drawingId, "png"),
                                alt: fill($L.workiqDrawingLatest, { v: item.currentVersion }),
                            })}
                        </figure>
                    </div>
                    <div data-actions>
                        <button
                            type="button"
                            class="vp:btn vp:btn-ghost"
                            oncreate={({ dom }) => (dom as HTMLElement).focus()}
                            onclick={() => $U.dialog.close(attrs)}
                        >
                            {$L.l080}
                        </button>
                        <button
                            type="button"
                            class="vp:btn vp:btn-primary"
                            disabled={st.busy}
                            onclick={async () => {
                                st.busy = true;
                                await attrs.replace();
                                $U.dialog.close(attrs);
                            }}
                        >
                            {$L.workiqDrawingReplace}
                        </button>
                    </div>
                </article>
            );
        },
    };
};

/** The drawings a user can see, to choose one for a document. */
const findDrawings = async (q: string) => {
    const lists = await Promise.all(
        (q ? [{ q }] : [{ view: "recent" }, { view: "shared" }, { view: "files" }]).map((query) =>
            WorkIq.api
                .list(query)
                .then((r) => r.items)
                .catch(() => [] as Array<WorkIq.File>),
        ),
    );
    const found = new Map(lists.flat().map((x) => [x.id, x]));
    return [...found.values()]
        .filter((x) => x.kind == "drawing" && !x.trashed)
        .map((x) => ({ label: drawingName(x.name), sub: x.location, icon: WorkIq.kindIcon.drawing, value: x }));
};

interface PanelAttrs {
    file: WorkIq.File;
    canEdit: boolean;
    /** store what's typed first: false stops the insert or refresh, so nothing is lost */
    save: () => Promise<boolean>;
    /** reopen the editor on the new version */
    changed: () => Promise<unknown>;
    close: () => void;
    /** true once after Insert › Drawing: open the picker */
    takeInsert: () => boolean;
}

/** "Drawings in this document": what the document holds, whether it is current, insert and review and refresh. */
export const WorkIqDrawingsPanel: m.ClosureComponent<PanelAttrs> = ({ attrs }) => {
    const st = { items: [] as Array<DocDrawing>, loading: true, error: "", busy: false, id: "" };
    let current = attrs;
    const load = () => {
        st.id = current.file.id;
        return drawingApi
            .inDocument(st.id)
            .then((l) => ((st.items = l), (st.error = "")))
            .catch((e) => (st.error = reasonOf(e)))
            .finally(() => ((st.loading = false), m.redraw()));
    };
    const change = async (done: string, action: (documentId: string) => Promise<unknown>) => {
        st.busy = true;
        m.redraw();
        try {
            if (!(await current.save())) throw new Error($L.workiqDrawingSaveFirst);
            await action(current.file.id);
            await current.changed();
            await load();
            $U.toast.open({ type: "success", message: done });
        } catch (e) {
            $U.toast.open({ type: "warning", message: reasonOf(e) });
        }
        st.busy = false;
        m.redraw();
    };
    const pick = () =>
        $U.dialog.open(PickDialog, {
            title: $L.workiqDrawingInsertNote,
            load: findDrawings,
            pick: (x: any) => change($L.workiqDrawingInserted, (id) => drawingApi.insert(id, x.id)),
        } as any);
    const asked = () => {
        if (current.takeInsert() && current.canEdit) pick();
    };
    load();
    return {
        oncreate: asked,
        onupdate: ({ attrs }) => {
            current = attrs;
            if (attrs.file.id != st.id) load();
            asked();
        },
        view: ({ attrs }) => {
            current = attrs;
            return (
                <aside data-workiq-doc-drawings aria-busy={st.loading || st.busy ? "true" : "false"}>
                    <header>
                        <b class="vp:grow">{$L.workiqDrawingsInDocument}</b>
                        <button
                            type="button"
                            class="vp:btn vp:btn-square vp:btn-ghost vp:btn-sm"
                            aria-label={$L.l2031}
                            onclick={attrs.close}
                        >
                            <i class="vp:i-[solar--close-circle-linear]" />
                        </button>
                    </header>
                    {attrs.canEdit && (
                        <button type="button" class="vp:btn vp:btn-sm" disabled={st.busy} onclick={pick}>
                            {$L.workiqDrawingInsert}
                        </button>
                    )}
                    {st.error && <p role="alert">{st.error}</p>}
                    {!st.loading && !st.error && !st.items.length && <p>{$L.workiqDrawingNone}</p>}
                    <ul>
                        {st.items.map((item) => (
                            <li data-doc-drawing={item.drawingId}>
                                <b>{item.name ? drawingName(item.name) : $L.workiqDrawingHidden}</b>
                                {item.name && (
                                    <p data-drawing-state={item.outOfDate ? "old" : "current"}>
                                        {item.outOfDate
                                            ? fill($L.workiqDrawingOutOfDate, {
                                                  v: item.insertedVersion,
                                                  m: item.currentVersion,
                                                  by: item.changedBy,
                                              })
                                            : fill($L.workiqDrawingUpToDate, { v: item.insertedVersion })}
                                    </p>
                                )}
                                {item.name && (
                                    <div data-actions>
                                        <button
                                            type="button"
                                            class="vp:btn vp:btn-ghost vp:btn-sm"
                                            onclick={async () => {
                                                // leaving closes the document: store what's typed first
                                                if (await current.save())
                                                    m.route.set($V.routes.list.workiqfile, { id: item.drawingId });
                                                else
                                                    $U.toast.open({
                                                        type: "warning",
                                                        message: $L.workiqDrawingSaveFirst,
                                                    });
                                            }}
                                        >
                                            {$L.workiqDrawingOpen}
                                        </button>
                                        {attrs.canEdit && item.outOfDate && (
                                            <button
                                                type="button"
                                                class="vp:btn vp:btn-sm"
                                                disabled={st.busy}
                                                onclick={() =>
                                                    $U.dialog.open(ReviewRefresh, {
                                                        documentId: attrs.file.id,
                                                        item,
                                                        replace: () =>
                                                            change($L.workiqDrawingReplaced, (id) =>
                                                                drawingApi.refresh(id, item.drawingId),
                                                            ),
                                                    } as any)
                                                }
                                            >
                                                {$L.workiqDrawingReview}
                                            </button>
                                        )}
                                    </div>
                                )}
                            </li>
                        ))}
                    </ul>
                </aside>
            );
        },
    };
};
