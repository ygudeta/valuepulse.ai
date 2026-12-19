import m from "mithril";
import type { Editor } from "@tiptap/core";
import { $U } from "@core/utilities";
import { EditorText } from "@elements/EditorText";
import { DataBlockNode } from "@modules/workiq/WikiDataBlock";

/** One stretch of a change: unchanged (eq), inserted (ins) or deleted (del). */
export type Seg = { op: "eq" | "ins" | "del"; text: string };
export type SgChange = {
    id: number;
    index: number;
    kind: "added" | "removed" | "changed";
    label: string;
    status: "open" | "needs-review" | "accepted" | "rejected";
    reason?: string | null;
    segments: Array<Seg>;
    formatOnly: boolean;
    canApply: boolean;
    decidedBy?: string | null;
    decidedAt?: string | null;
    resultVersion?: number | null;
};
export type Sg = {
    id: string;
    suggester: string;
    mine: boolean;
    baseVersion: number;
    pageVersion: number;
    note?: string | null;
    aiDrafted: boolean;
    createdDate: string;
    closed: boolean;
    open: number;
    changes: Array<SgChange>;
};
export type SgList = { openCount: number; canReview: boolean; verified: boolean; suggestions: Array<Sg> };
type CompareChange = { index: number; kind: SgChange["kind"]; label: string; segments: Array<Seg>; formatOnly: boolean };
type Compare = {
    from: number;
    to: number;
    fromTitle: string;
    toTitle: string;
    titleChanged: boolean;
    added: number;
    removed: number;
    changed: number;
    changes: Array<CompareChange>;
    items: Array<{ type: "same" | "change"; count: number; changeIndex: number }>;
};

const q = <T,>(method: string, url: string, params?: Record<string, unknown>, body?: object | null) =>
    $U.http.query<T>({ method: method as any, url, params, body, background: method == "GET" });
const fail = (e: any) => $U.toast.open({ type: "warning", message: e?.response?.message ?? e?.message ?? "Something went wrong." });
const cap = (s: string) => s.charAt(0).toUpperCase() + s.slice(1);
const utc = (iso: string) => new Date(/[zZ]|[+-]\d\d:?\d\d$/.test(iso) ? iso : iso + "Z");
const stamp = (iso: string) => utc(iso).toLocaleString([], { dateStyle: "medium", timeStyle: "short" });

/** What a change is, in words (used as its accessible name too): "Heading changed", "List item added". */
export const changeName = (c: { kind: string; label: string }) =>
    `${cap(c.label)} ${c.kind == "added" ? "added" : c.kind == "removed" ? "removed" : "changed"}`;

/**
 * The words of a change. Inserted text is green and underlined, deleted text is red and struck through, and each
 * stretch also carries hidden text ("inserted:", "deleted:") so the meaning never rests on colour alone.
 */
export const DiffText = (segments: Array<Seg>) =>
    segments.map((s) =>
        s.op == "ins" ? (
            <ins data-diff="ins">
                <span class="vp:sr-only">inserted: </span>
                {s.text}
                <span class="vp:sr-only"> (end of inserted text)</span>
            </ins>
        ) : s.op == "del" ? (
            <del data-diff="del">
                <span class="vp:sr-only">deleted: </span>
                {s.text}
                <span class="vp:sr-only"> (end of deleted text)</span>
            </del>
        ) : (
            <span>{s.text}</span>
        ),
    );

const statusText = (c: SgChange) =>
    c.status == "accepted"
        ? `Accepted${c.decidedBy ? ` by ${c.decidedBy}` : ""}`
        : c.status == "rejected"
          ? `Rejected${c.decidedBy ? ` by ${c.decidedBy}` : ""}`
          : c.status == "needs-review"
            ? "Needs review"
            : "";

// ------------------------------------------------------------------ suggest edit

interface SuggestAttrs {
    pageId: number;
    content: string;
    baseVersion: number;
    onDone: (sent: boolean) => void;
}

/** The editor on a copy of the page, with a note for the editors. Nothing on the page changes until an editor accepts. */
export const SuggestEditor: m.ClosureComponent<SuggestAttrs> = () => {
    let editor: Editor | null = null;
    let note = "";
    let busy = false;
    let error = "";
    return {
        view: ({ attrs }) => (
            <div data-sg-editor>
                <p data-sg-hint role="note">
                    You are suggesting an edit. The page does not change until an editor accepts your suggestion.
                </p>
                {m(EditorText, {
                    content: attrs.content,
                    onMount: (e: Editor) => (editor = e),
                    onUnmount: () => (editor = null),
                    extensions: [DataBlockNode],
                    className: "WikiEditor",
                    controls: () => (
                        <div>
                            <button type="button" data-sg-cancel onclick={() => attrs.onDone(false)}>
                                Cancel
                            </button>
                        </div>
                    ),
                } as any)}
                <label data-sg-note-box>
                    <span>Note for the editors (optional)</span>
                    <textarea
                        class="vp:textarea vp:textarea-sm"
                        data-sg-note
                        rows={2}
                        maxlength={500}
                        placeholder="Say what you changed and why"
                        value={note}
                        oninput={(e: Event) => (note = (e.target as HTMLTextAreaElement).value)}
                    />
                </label>
                {error && (
                    <p role="alert" data-sg-error>
                        {error}
                    </p>
                )}
                <div class="vp:flex vp:gap-2">
                    <button
                        type="button"
                        class="vp:btn vp:rounded-full vp:btn-primary vp:btn-sm"
                        data-sg-send
                        disabled={busy}
                        onclick={async () => {
                            if (busy || !editor) return;
                            busy = true;
                            error = "";
                            m.redraw();
                            try {
                                await q("POST", "/wiki/pages/:id/suggestions", { id: attrs.pageId }, { html: editor.getHTML(), note, baseVersion: attrs.baseVersion });
                                attrs.onDone(true);
                            } catch (e: any) {
                                error = e?.response?.message ?? "The suggestion could not be sent.";
                            } finally {
                                busy = false;
                                m.redraw();
                            }
                        }}
                    >
                        Send suggestion
                    </button>
                    <button type="button" class="vp:btn vp:rounded-full vp:btn-ghost vp:btn-sm" onclick={() => attrs.onDone(false)}>
                        Cancel
                    </button>
                </div>
            </div>
        ),
    };
};

// ------------------------------------------------------------------ the list of suggestions (side panel)

interface PanelAttrs {
    list: SgList | null;
    onOpen: (id: string) => void;
    onClose: () => void;
}

export const SuggestionsPanel: m.Component<PanelAttrs> = {
    view: ({ attrs: { list, onOpen, onClose } }) => (
        <aside data-wiki-panel data-sg-panel aria-label="Suggestions">
            <header>
                <b>{list?.canReview ? "Suggestions" : "Your suggestions"}</b>
                <button type="button" aria-label="Close" onclick={onClose}>
                    <i class="vp:i-[solar--close-circle-linear]" />
                </button>
            </header>
            {(!list || list.suggestions.length == 0) && <p class="vp:px-4 vp:text-sm">No suggestions yet.</p>}
            <ol>
                {(list?.suggestions ?? []).map((s) => (
                    <li data-sg-item data-closed={s.closed}>
                        <span class="vp:grid vp:grow">
                            <b>
                                {s.mine ? "You" : s.suggester} {s.aiDrafted && <em data-sg-ai>AI-drafted</em>}
                            </b>
                            <small>
                                {stamp(s.createdDate)} · {s.closed ? "decided" : `${s.open} of ${s.changes.length} open`}
                            </small>
                            {s.note && <small data-sg-note-text>{s.note}</small>}
                        </span>
                        <button type="button" class="vp:btn vp:rounded-full vp:btn-outline vp:btn-xs" data-sg-open onclick={() => onOpen(s.id)}>
                            {list?.canReview && !s.closed ? "Review" : "View"}
                        </button>
                    </li>
                ))}
            </ol>
        </aside>
    ),
};

// ------------------------------------------------------------------ review one suggestion

interface ReviewAttrs {
    pageId: number;
    suggestionId: string;
    /** the page is Verified right now */
    verified: () => boolean;
    onPage: (page: any) => void;
    onChanged: () => void;
    onClose: () => void;
}

/** The highlighted diff of one suggestion with Accept and Reject on each change (editors only). */
export const ReviewView: m.ClosureComponent<ReviewAttrs> = (vnode) => {
    let attrs = vnode.attrs;
    const st = {
        sg: null as Sg | null,
        canReview: false,
        busy: 0,
        ask: null as null | SgChange,
        choice: null as null | "keep" | "recheck",
        said: "",
        gone: false,
    };
    const load = async () => {
        const r = await q<SgList>("GET", "/wiki/pages/:id/suggestions", { id: attrs.pageId }).catch(() => null);
        st.canReview = r?.canReview ?? false;
        st.sg = r?.suggestions.find((s) => s.id == attrs.suggestionId) ?? null;
        st.gone = !st.sg;
        m.redraw();
    };
    const say = (t: string) => ((st.said = t), m.redraw());
    const decide = async (c: SgChange, accept: boolean, choice: "keep" | "recheck" | null) => {
        if (st.busy) return;
        st.busy = c.id;
        try {
            if (accept) {
                const r = await q<{ suggestion: Sg; page: any }>(
                    "POST",
                    "/wiki/pages/:id/suggestions/:sid/changes/:cid/accept",
                    { id: attrs.pageId, sid: attrs.suggestionId, cid: c.id },
                    { verified: choice },
                );
                st.sg = r.suggestion;
                attrs.onPage(r.page);
                const now = r.suggestion.changes.find((x) => x.id == c.id);
                if (now?.status == "needs-review") say(`This change could not be applied: ${now.reason ?? "the page has moved on"}. The page is unchanged.`);
                else say("Change accepted. The page has a new version.");
            } else {
                st.sg = await q<Sg>("POST", "/wiki/pages/:id/suggestions/:sid/changes/:cid/reject", { id: attrs.pageId, sid: attrs.suggestionId, cid: c.id });
                say("Change rejected. The page is unchanged.");
            }
            attrs.onChanged();
        } catch (e: any) {
            fail(e);
            await load();
        } finally {
            st.busy = 0;
            m.redraw();
        }
    };
    const accept = (c: SgChange) => {
        // a Verified page: ask once per review whether it stays verified
        if (attrs.verified() && !st.choice) {
            st.ask = c;
            return;
        }
        void decide(c, true, attrs.verified() ? st.choice : null);
    };
    let loadedFor = "";
    return {
        view: ({ attrs: a }) => {
            if (a.suggestionId != loadedFor) {
                // first view, or another suggestion chosen from the list: (re)load, and forget the last review's answers
                loadedFor = a.suggestionId;
                attrs = a;
                st.sg = null; st.gone = false; st.ask = null; st.choice = null; st.said = "";
                void load();
            }
            const s = st.sg;
            return (
                <section data-sg-review aria-label="Suggested changes">
                    <div class="vp:flex vp:items-center vp:gap-2">
                        <button type="button" class="vp:btn vp:rounded-full vp:btn-ghost vp:btn-sm" data-sg-back onclick={attrs.onClose}>
                            <i class="vp:i-[solar--arrow-left-linear]" aria-hidden="true" /> Back to the page
                        </button>
                    </div>
                    {!s && <p>{st.gone ? "This suggestion is not available." : "Loading…"}</p>}
                    {s && (
                        <>
                            <h2 data-sg-title>
                                Suggestion from {s.mine ? "you" : s.suggester} {s.aiDrafted && <em data-sg-ai>AI-drafted</em>}
                            </h2>
                            <p class="vp:text-sm vp:opacity-70">
                                {stamp(s.createdDate)} · made on version {s.baseVersion}, the page is now at version {s.pageVersion}
                                {s.aiDrafted && ". An AI agent wrote this suggestion; it takes effect only when an editor accepts it."}
                            </p>
                            {s.note && <blockquote data-sg-note-text>{s.note}</blockquote>}
                            <ol data-sg-changes>
                                {s.changes.map((c, i) => (
                                    <li
                                        data-sg-change
                                        data-kind={c.kind}
                                        data-status={c.status}
                                        tabindex={-1}
                                        role="group"
                                        aria-label={`Change ${i + 1} of ${s.changes.length}: ${changeName(c)}${statusText(c) ? ", " + statusText(c) : ""}`}
                                    >
                                        <header>
                                            <b>{changeName(c)}</b>
                                            {statusText(c) && <span data-sg-status>{statusText(c)}</span>}
                                        </header>
                                        <p data-diff-text>{DiffText(c.segments)}</p>
                                        {c.formatOnly && <small>Only the formatting changed.</small>}
                                        {c.status == "needs-review" && c.reason && (
                                            <small data-sg-reason role="note">
                                                {c.reason} The page was not changed.
                                            </small>
                                        )}
                                        {st.canReview && (c.status == "open" || c.status == "needs-review") && (
                                            <div data-sg-actions>
                                                <button
                                                    type="button"
                                                    class="vp:btn vp:rounded-full vp:btn-primary vp:btn-xs"
                                                    data-sg-accept
                                                    disabled={!!st.busy || !c.canApply}
                                                    title={c.canApply ? "" : "This change cannot be applied to the page as it is now"}
                                                    onclick={() => accept(c)}
                                                >
                                                    Accept
                                                </button>
                                                <button
                                                    type="button"
                                                    class="vp:btn vp:rounded-full vp:btn-outline vp:btn-xs"
                                                    data-sg-reject
                                                    disabled={!!st.busy}
                                                    onclick={() => decide(c, false, null)}
                                                >
                                                    Reject
                                                </button>
                                            </div>
                                        )}
                                    </li>
                                ))}
                            </ol>
                        </>
                    )}
                    {st.ask && (
                        <div
                            data-sg-verify
                            role="alertdialog"
                            aria-labelledby="sg-verify-q"
                            tabindex={-1}
                            oncreate={({ dom }) => (dom as HTMLElement).focus()}
                        >
                            <b id="sg-verify-q">This page is Verified. Should it stay verified after this change?</b>
                            <div class="vp:flex vp:flex-wrap vp:gap-2">
                                <button
                                    type="button"
                                    class="vp:btn vp:rounded-full vp:btn-primary vp:btn-sm"
                                    data-sg-keep
                                    onclick={() => {
                                        const c = st.ask!;
                                        st.ask = null;
                                        st.choice = "keep";
                                        void decide(c, true, "keep");
                                    }}
                                >
                                    Keep verified
                                </button>
                                <button
                                    type="button"
                                    class="vp:btn vp:rounded-full vp:btn-outline vp:btn-sm"
                                    data-sg-recheck
                                    onclick={() => {
                                        const c = st.ask!;
                                        st.ask = null;
                                        st.choice = "recheck";
                                        void decide(c, true, "recheck");
                                    }}
                                >
                                    Send back for re-check
                                </button>
                                <button type="button" class="vp:btn vp:rounded-full vp:btn-ghost vp:btn-sm" data-sg-verify-cancel onclick={() => (st.ask = null)}>
                                    Cancel
                                </button>
                            </div>
                        </div>
                    )}
                    <div class="vp:sr-only" role="status" aria-live="polite" data-sg-said>
                        {st.said}
                    </div>
                    {st.said && (
                        <p data-sg-said-visible class="vp:text-sm">
                            {st.said}
                        </p>
                    )}
                </section>
            );
        },
    };
};

// ------------------------------------------------------------------ compare two versions

interface CompareAttrs {
    pageId: number;
    from: number;
    to: number;
    onClose: () => void;
}

export const CompareView: m.ClosureComponent<CompareAttrs> = ({ attrs }) => {
    const st = { r: null as Compare | null, error: "", cur: -1, said: "" };
    let loadedFor = "";
    const load = (a: CompareAttrs) => {
        loadedFor = `${a.from}-${a.to}`;
        st.r = null; st.error = ""; st.cur = -1;
        void q<Compare>("GET", "/wiki/pages/:id/compare", { id: a.pageId, from: a.from, to: a.to })
            .then((r) => {
                st.r = r;
                st.said = `${r.changes.length} ${r.changes.length == 1 ? "change" : "changes"} between version ${r.from} and version ${r.to}`;
            })
            .catch((e: any) => (st.error = e?.response?.message ?? "These versions could not be compared."))
            .finally(() => m.redraw());
    };
    const go = (root: HTMLElement | null, d: number) => {
        const n = st.r?.changes.length ?? 0;
        if (!n || !root) return;
        st.cur = (st.cur + d + n) % n;
        const el = root.querySelectorAll<HTMLElement>("[data-sg-change]")[st.cur];
        el?.scrollIntoView({ block: "center" });
        el?.focus({ preventScroll: true });
        st.said = `Change ${st.cur + 1} of ${n}`;
        m.redraw();
    };
    let root: HTMLElement | null = null;
    return {
        view: ({ attrs: a }) => {
            if (loadedFor != `${a.from}-${a.to}`) load(a);
            const r = st.r;
            return (
                <section data-sg-compare aria-label="Compare versions" oncreate={({ dom }) => (root = dom as HTMLElement)}>
                    <div class="vp:flex vp:items-center vp:gap-2">
                        <button type="button" class="vp:btn vp:rounded-full vp:btn-ghost vp:btn-sm" data-sg-back onclick={attrs.onClose}>
                            <i class="vp:i-[solar--arrow-left-linear]" aria-hidden="true" /> Back to the page
                        </button>
                    </div>
                    {st.error && <p role="alert">{st.error}</p>}
                    {!r && !st.error && <p>Loading…</p>}
                    {r && (
                        <>
                            <h2 data-sg-title>
                                Version {r.from} compared with version {r.to}
                            </h2>
                            <p data-sg-count>
                                <b>{r.changes.length}</b> {r.changes.length == 1 ? "change" : "changes"}: {r.added} added, {r.removed} removed, {r.changed} changed
                            </p>
                            {r.titleChanged && (
                                <p data-sg-titlechange>
                                    Title: {DiffText([{ op: "del", text: r.fromTitle }, { op: "eq", text: " " }, { op: "ins", text: r.toTitle }])}
                                </p>
                            )}
                            <div class="vp:flex vp:gap-2" data-sg-nav>
                                <button type="button" class="vp:btn vp:rounded-full vp:btn-outline vp:btn-xs" data-sg-prev disabled={!r.changes.length} onclick={() => go(root, -1)}>
                                    Previous change
                                </button>
                                <button type="button" class="vp:btn vp:rounded-full vp:btn-outline vp:btn-xs" data-sg-next disabled={!r.changes.length} onclick={() => go(root, 1)}>
                                    Next change
                                </button>
                            </div>
                            {r.changes.length == 0 && !r.titleChanged && <p>These two versions have the same content.</p>}
                            <ol data-sg-changes>
                                {r.items.map((it) =>
                                    it.type == "same" ? (
                                        <li data-sg-same>
                                            {it.count} unchanged {it.count == 1 ? "section" : "sections"}
                                        </li>
                                    ) : (
                                        (() => {
                                            const c = r.changes[it.changeIndex]!;
                                            return (
                                                <li
                                                    data-sg-change
                                                    data-kind={c.kind}
                                                    tabindex={-1}
                                                    role="group"
                                                    aria-label={`Change ${c.index + 1} of ${r.changes.length}: ${changeName(c)}`}
                                                >
                                                    <header>
                                                        <b>{changeName(c)}</b>
                                                    </header>
                                                    <p data-diff-text>{DiffText(c.segments)}</p>
                                                    {c.formatOnly && <small>Only the formatting changed.</small>}
                                                </li>
                                            );
                                        })()
                                    ),
                                )}
                            </ol>
                        </>
                    )}
                    <div class="vp:sr-only" role="status" aria-live="polite">
                        {st.said}
                    </div>
                </section>
            );
        },
    };
};
