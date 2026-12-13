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

/**
 * A drawing's own screen: its picture, the description in words, export, history, comments and sharing. Shapes can't
 * be edited here: that needs the drawing editor, which isn't part of the app yet, and the screen says so.
 */
export const WorkIqDrawingView: m.ClosureComponent<{ file: WorkIq.File; reload: () => Promise<unknown> }> = ({
    attrs,
}) => {
    const st = {
        drawing: null as Drawing | null,
        error: "",
        loaded: 0,
        panel: (m.route.param("comment") ? "comments" : "") as "" | "comments" | "versions",
    };
    const load = (version: number) => {
        st.loaded = version;
        return drawingApi
            .get(attrs.file.id)
            .then((d) => ((st.drawing = d), (st.error = "")))
            .catch((e) => (st.error = reasonOf(e)))
            .finally(() => m.redraw());
    };
    load(attrs.file.version);
    const exportAs = async (format: "png" | "svg", button: HTMLElement) => {
        (button.closest("details") as HTMLDetailsElement | null)?.removeAttribute("open");
        try {
            const blob = await drawingApi.picture(drawingApi.exportPath(attrs.file.id, format));
            saveAs(blob, `${drawingName(attrs.file.name)}.${format}`);
        } catch (e) {
            $U.toast.open({ type: "warning", message: reasonOf(e) });
        }
    };
    const toggle = (p: "comments" | "versions") => (st.panel = st.panel == p ? "" : p);
    return {
        onupdate: ({ attrs }) => {
            if (attrs.file.version != st.loaded) load(attrs.file.version);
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
                            {$L.l2087} {f.version}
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
                                onclick={() => toggle("versions")}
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
                                onclick={() => toggle("comments")}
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
                            {d && (
                                <>
                                    <p role="status" data-drawing-notice>
                                        {d.pending ? $L.workiqDrawingPending : $L.workiqDrawingNoEditor}
                                    </p>
                                    {d.drawn && (
                                        <figure>
                                            {m(Picture, {
                                                key: `${d.id}:${d.version}`,
                                                path: drawingApi.exportPath(d.id, "png"),
                                                alt: d.description,
                                            } as any)}
                                        </figure>
                                    )}
                                    <section aria-labelledby="workiq-drawing-words">
                                        <h2 id="workiq-drawing-words">{$L.workiqDrawingDescription}</h2>
                                        <p data-drawing-description>{d.description}</p>
                                    </section>
                                    {d.mermaid && (
                                        <details data-drawing-source open={d.pending}>
                                            <summary>{$L.workiqDrawingMermaid}</summary>
                                            <pre tabindex="0">{d.mermaid}</pre>
                                        </details>
                                    )}
                                </>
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
                                            await load(st.loaded);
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
                                            onclick={() =>
                                                m.route.set($V.routes.list.workiqfile, { id: item.drawingId })
                                            }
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
