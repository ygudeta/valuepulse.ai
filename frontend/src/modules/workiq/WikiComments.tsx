import m from "mithril";
import { $U } from "@core/utilities";
import { WorkIqDialog } from "@modules/workiq/WorkIqDialog";
import { Body, Composer, type Person } from "@modules/workiq/WorkIqComments";

export type WikiAnchor = { quote: string; prefix?: string; suffix?: string; offset?: number };
type Reaction = { emoji: string; count: number; mine: boolean };
export type WikiComment = {
    id: string;
    author: Person;
    text: string;
    createdDate: string;
    editedAt?: string | null;
    mine: boolean;
    canDelete: boolean;
    mentions: Array<Person>;
    reactions: Array<Reaction>;
};
export type WikiThread = {
    id: string;
    quote?: string | null;
    prefix?: string | null;
    suffix?: string | null;
    offset?: number | null;
    anchorLost: boolean;
    resolved: boolean;
    resolvedBy?: Person | null;
    forYou: boolean;
    comments: Array<WikiComment>;
};

interface Attrs {
    pageId: number;
    threads: Array<WikiThread>;
    reload: () => Promise<void>;
    /** the passage selected on the page when the comment was started (null: a comment on the whole page) */
    anchor: () => WikiAnchor | null;
    /** start a comment right away (the Comment button / shortcut); changes each time */
    compose: number;
    active: string;
    setActive: (id: string) => void;
    jump: (t: WikiThread) => void;
    close: () => void;
}

const EMOJIS = ["👍", "❤️", "🎉", "👀"];
const hue = (s: string) => [...s].reduce((h, c) => (h * 31 + c.charCodeAt(0)) % 360, 7);
const initials = (name: string) =>
    name
        .split(/\s+/)
        .filter(Boolean)
        .slice(0, 2)
        .map((w) => w[0]!.toUpperCase())
        .join("");
const ago = (iso: string) => {
    const s = (Date.now() - new Date(iso + (/[zZ]|[+-]\d\d:\d\d$/.test(iso) ? "" : "Z")).getTime()) / 1000;
    if (s < 45) return "just now";
    const rtf = new Intl.RelativeTimeFormat(undefined, { numeric: "auto" });
    if (s < 3600) return rtf.format(-Math.round(s / 60), "minute");
    if (s < 86400) return rtf.format(-Math.round(s / 3600), "hour");
    return rtf.format(-Math.round(s / 86400), "day");
};

/**
 * Discussion on a wiki page: the WorkIQ comments panel (threads, replies, Open / Resolved, edit and delete your own,
 * @mentions) with reactions, for a page. The @ picker offers only people who can read the space. Every action is a
 * button; new replies and resolved state are announced in a polite live region.
 */
export const WikiComments: m.ClosureComponent<Attrs> = ({ attrs }) => {
    const st = {
        tab: "open" as "open" | "resolved",
        composing: false,
        anchor: null as WikiAnchor | null,
        busy: "",
        replying: "",
        editing: "",
        said: "",
        seen: attrs.compose,
    };
    const say = (t: string) => {
        st.said = t;
        m.redraw();
    };
    const fail = (e: any) => $U.toast.open({ type: "warning", message: e?.response?.message ?? e?.message ?? "Something went wrong." });
    const start = (withSelection: boolean, a: Attrs) => {
        st.composing = true;
        st.anchor = withSelection ? a.anchor() : null;
        st.tab = "open";
    };
    if (attrs.compose) start(true, attrs);

    const people = (qs: string) =>
        $U.http.query<Array<Person>>({ method: "GET", url: "/wiki/pages/:id/mentionable", params: { id: attrs.pageId, q: qs }, background: true });
    const run = async (fn: () => Promise<unknown>, done?: string) => {
        try {
            await fn();
            await attrs.reload();
            if (done) say(done);
        } catch (e) {
            fail(e);
        } finally {
            st.busy = "";
            m.redraw();
        }
    };
    const create = (text: string, mentions: Array<number>, parentId?: string) => {
        st.busy = parentId ?? "new";
        return run(async () => {
            const body: any = { text, mentions, parentId };
            if (!parentId && st.anchor) Object.assign(body, st.anchor);
            await $U.http.query({ method: "POST", url: "/wiki/pages/:id/comments", params: { id: attrs.pageId }, body });
            if (!parentId) st.composing = false;
            st.replying = "";
        }, parentId ? "Reply added" : "Comment added");
    };
    const resolve = (t: WikiThread, resolved: boolean) =>
        run(
            () =>
                $U.http.query({
                    method: "POST",
                    url: "/wiki/pages/:id/comments/:cid/resolve",
                    params: { id: attrs.pageId, cid: t.id },
                    body: { resolved },
                }),
            resolved ? "Thread resolved" : "Thread reopened",
        );
    const react = (c: WikiComment, emoji: string) =>
        run(
            () =>
                $U.http.query({
                    method: "POST",
                    url: "/wiki/pages/:id/comments/:cid/react",
                    params: { id: attrs.pageId, cid: c.id },
                    body: { emoji },
                }),
            "Reaction updated",
        );
    const edit = (c: WikiComment, text: string) =>
        run(async () => {
            await $U.http.query({ method: "PATCH", url: "/wiki/pages/:id/comments/:cid", params: { id: attrs.pageId, cid: c.id }, body: { text } });
            st.editing = "";
        }, "Comment edited");
    const remove = async (c: WikiComment, thread: boolean) => {
        if (!(await WorkIqDialog.confirm({ title: thread ? "Delete this comment thread?" : "Delete this comment?", ok: "Delete" }))) return;
        await run(
            () => $U.http.query({ method: "DELETE", url: "/wiki/pages/:id/comments/:cid", params: { id: attrs.pageId, cid: c.id } }),
            "Comment deleted",
        );
    };

    const commentView = (c: WikiComment, t: WikiThread, first: boolean) => (
        <div data-cm-comment>
            <header data-cm-author>
                <span data-cm-avatar aria-hidden="true" style={`--h:${hue(c.author.name)}`}>
                    {initials(c.author.name)}
                </span>
                <span class="vp:grid vp:min-w-0 vp:grow">
                    <b class="vp:truncate">{c.author.name}</b>
                    <small title={new Date(c.createdDate).toLocaleString()}>
                        {ago(c.createdDate)}
                        {c.editedAt ? " (edited)" : ""}
                    </small>
                </span>
                {c.mine && (
                    <button type="button" data-cm-icon aria-label="Edit comment" title="Edit" onclick={() => (st.editing = c.id)}>
                        <i class="vp:i-[solar--pen-linear]" aria-hidden="true" />
                    </button>
                )}
                {c.canDelete && (
                    <button type="button" data-cm-icon aria-label="Delete comment" title="Delete" onclick={() => remove(c, first)}>
                        <i class="vp:i-[solar--trash-bin-minimalistic-linear]" aria-hidden="true" />
                    </button>
                )}
            </header>
            {st.editing == c.id
                ? m(Composer, {
                      placeholder: "Edit comment",
                      ok: "Save",
                      initial: c.text,
                      autofocus: true,
                      people,
                      submit: (text) => edit(c, text),
                      cancel: () => (st.editing = ""),
                  })
                : Body(c)}
            <div data-cm-reactions role="group" aria-label="Reactions">
                {c.reactions.map((r) => (
                    <button
                        type="button"
                        data-cm-react
                        data-mine={r.mine}
                        aria-pressed={r.mine}
                        aria-label={`${r.emoji} ${r.count}${r.mine ? ", you reacted" : ""}`}
                        onclick={() => react(c, r.emoji)}
                    >
                        {r.emoji} <small>{r.count}</small>
                    </button>
                ))}
                {EMOJIS.filter((e) => !c.reactions.some((r) => r.emoji == e)).map((e) => (
                    <button type="button" data-cm-react data-add aria-label={`React with ${e}`} onclick={() => react(c, e)}>
                        {e}
                    </button>
                ))}
            </div>
            {void t}
        </div>
    );

    return {
        onupdate: ({ attrs: a }) => {
            if (a.compose != st.seen) ((st.seen = a.compose), start(true, a));
        },
        view: ({ attrs: a }) => {
            const open = a.threads.filter((t) => !t.resolved);
            const done = a.threads.filter((t) => t.resolved);
            const list = st.tab == "open" ? open : done;
            return (
                <aside data-workiq-comments data-wiki-comments aria-label="Page comments">
                    <header>
                        <i class="vp:i-[solar--chat-round-line-linear] vp:text-xl" aria-hidden="true" />
                        <h2 class="vp:text-base vp:font-bold">Comments</h2>
                        <span class="vp:grow" />
                        <button
                            type="button"
                            data-cm-new
                            class="vp:btn vp:rounded-full vp:btn-primary vp:btn-sm"
                            onclick={() => start(false, a)}
                        >
                            <i class="vp:i-[solar--add-circle-linear]" aria-hidden="true" /> Page comment
                        </button>
                        <button type="button" class="vp:btn vp:btn-square vp:btn-ghost vp:btn-sm" aria-label="Close comments" onclick={a.close}>
                            <i class="vp:i-[solar--close-circle-linear]" aria-hidden="true" />
                        </button>
                    </header>
                    <div class="vp:sr-only" role="status" aria-live="polite">
                        {st.said}
                    </div>
                    <nav data-cm-filters role="tablist" aria-label="Comment status">
                        {(
                            [
                                ["open", "Open", open.length],
                                ["resolved", "Resolved", done.length],
                            ] as Array<["open" | "resolved", string, number]>
                        ).map(([k, label, n]) => (
                            <button
                                type="button"
                                role="tab"
                                id={`wcm-tab-${k}`}
                                aria-selected={st.tab == k}
                                aria-controls="wcm-list"
                                data-active={st.tab == k}
                                onclick={() => (st.tab = k)}
                            >
                                {label}
                                <small aria-label={`${n} ${label}`}>{n}</small>
                            </button>
                        ))}
                    </nav>
                    <div data-cm-list id="wcm-list" role="tabpanel" aria-labelledby={`wcm-tab-${st.tab}`}>
                        {st.composing && (
                            <article data-cm-thread data-active aria-label="New comment">
                                <div data-cm-anchor data-static>
                                    <i class="vp:i-[solar--text-selection-linear]" aria-hidden="true" />
                                    <span class="vp:truncate">{st.anchor ? `On: “${st.anchor.quote}”` : "On: the whole page"}</span>
                                </div>
                                {m(Composer, {
                                    placeholder: "Comment or add others with @",
                                    ok: "Comment",
                                    autofocus: true,
                                    busy: st.busy == "new",
                                    people,
                                    submit: (text, mentions) => create(text, mentions),
                                    cancel: () => ((st.composing = false), (st.anchor = null)),
                                })}
                            </article>
                        )}
                        {!st.composing && list.length == 0 && (
                            <div data-cm-empty>
                                <i class="vp:i-[solar--chat-round-dots-linear]" aria-hidden="true" />
                                <p>
                                    {st.tab == "open"
                                        ? "No open comments. Select text on the page and choose Comment."
                                        : "No resolved comments."}
                                </p>
                            </div>
                        )}
                        {list.map((t) => {
                            const [first, ...replies] = t.comments;
                            const active = a.active == t.id;
                            return (
                                <article
                                    key={t.id}
                                    id={`wcm-${t.id}`}
                                    tabindex={0}
                                    data-cm-thread
                                    data-active={active}
                                    data-resolved={t.resolved}
                                    aria-label={`Thread by ${first?.author.name ?? "someone"}${t.quote ? `, on “${t.quote}”` : ", on the page"}`}
                                    oncreate={({ dom }) => active && dom.scrollIntoView({ block: "center" })}
                                    onclick={() => (a.setActive(t.id), a.jump(t))}
                                    onkeydown={(e: KeyboardEvent) => {
                                        if (e.target == e.currentTarget && (e.key == "Enter" || e.key == " ")) {
                                            e.preventDefault();
                                            a.setActive(t.id);
                                            a.jump(t);
                                        }
                                    }}
                                >
                                    {t.quote && (
                                        <div data-cm-anchor title={t.quote}>
                                            <i class="vp:i-[solar--text-selection-linear]" aria-hidden="true" />
                                            <span class="vp:truncate">“{t.quote}”</span>
                                        </div>
                                    )}
                                    {t.anchorLost && (
                                        <div data-cm-lost>
                                            <i class="vp:i-[solar--danger-triangle-linear]" aria-hidden="true" /> Original passage changed
                                        </div>
                                    )}
                                    {first && commentView(first, t, true)}
                                    {replies.map((c) => commentView(c, t, false))}
                                    {t.resolved && t.resolvedBy && (
                                        <div data-cm-resolved>
                                            <i class="vp:i-[solar--check-circle-bold]" aria-hidden="true" />
                                            Marked as resolved by {t.resolvedBy.name}
                                        </div>
                                    )}
                                    {st.replying == t.id ? (
                                        m(Composer, {
                                            placeholder: "Reply or add others with @",
                                            ok: "Reply",
                                            autofocus: true,
                                            busy: st.busy == t.id,
                                            people,
                                            submit: (text, mentions) => create(text, mentions, t.id),
                                            cancel: () => (st.replying = ""),
                                        })
                                    ) : (
                                        <div data-cm-actions>
                                            <button
                                                type="button"
                                                data-cm-reply
                                                onclick={(e: Event) => (e.stopPropagation(), (st.replying = t.id))}
                                            >
                                                Reply
                                            </button>
                                            <button
                                                type="button"
                                                data-cm-reply
                                                data-cm-resolve-btn
                                                onclick={(e: Event) => (e.stopPropagation(), resolve(t, !t.resolved))}
                                            >
                                                {t.resolved ? "Reopen" : "Resolve"}
                                            </button>
                                        </div>
                                    )}
                                </article>
                            );
                        })}
                    </div>
                </aside>
            );
        },
    };
};
