import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { WorkIq } from "@modules/workiq/workiq";
import { WorkIqDialog } from "@modules/workiq/WorkIqDialog";
import { AgentReceipts } from "@elements/AgentReceipts";

export type CommentAnchor = {
    kind: "word" | "cell" | "slide" | "page" | "file";
    /** what the chip says: the quoted text, "Sheet1!B3", "Slide 2" */
    label: string;
    quote?: string;
    sel?: unknown;
    sheet?: string;
    range?: string;
    slide?: number;
    page?: number;
    /** a Word body block (in-file comments) */
    block?: number;
};
export type Person = { id: number; name: string; email: string };
type Comment = {
    id: string;
    author: Person;
    text: string;
    createdDate: string;
    editedAt?: string | null;
    mine: boolean;
    canDelete: boolean;
    mentions: Array<Person>;
};
type Thread = {
    id: string;
    anchor?: CommentAnchor | null;
    resolved: boolean;
    resolvedBy?: Person | null;
    resolvedAt?: string | null;
    assignee?: Person | null;
    comments: Array<Comment>;
    forYou: boolean;
    /** stored inside the file (written in the editor or a PDF annotation): shown here, read-only */
    inFile?: boolean;
};
type Filter = "all" | "open" | "resolved" | "you";

interface Attrs {
    file: WorkIq.File;
    /** where the selection is now (asked when a comment is started) */
    anchor: () => Promise<CommentAnchor | null>;
    /** select the place a thread points at */
    jump: (a: CommentAnchor) => void;
    /** a thread to open first (?comment= links) */
    focus?: string | null;
    /** start a new comment right away (Add comment) */
    compose?: number;
    close: () => void;
    count?: (open: number) => void;
}

const initials = (name: string) =>
    name
        .split(/\s+/)
        .filter(Boolean)
        .slice(0, 2)
        .map((w) => w[0]!.toUpperCase())
        .join("");
const hue = (s: string) => [...s].reduce((h, c) => (h * 31 + c.charCodeAt(0)) % 360, 7);
const ago = (iso: string) => {
    const s = (Date.now() - new Date(iso).getTime()) / 1000;
    if (s < 45) return $L.l4538;
    const rtf = new Intl.RelativeTimeFormat(undefined, { numeric: "auto" });
    if (s < 3600) return rtf.format(-Math.round(s / 60), "minute");
    if (s < 86400) return rtf.format(-Math.round(s / 3600), "hour");
    if (s < 86400 * 7) return rtf.format(-Math.round(s / 86400), "day");
    return new Date(iso).toLocaleDateString([], { month: "short", day: "numeric" });
};

/** A text box with @mention suggestions (people in the company); keeps the names it inserted → ids. */
export const Composer: m.ClosureComponent<{
    placeholder: string;
    ok: string;
    initial?: string;
    canAssign?: boolean;
    /** who the @ picker offers (default: people in the company); the wiki passes people who can read the space */
    people?: (q: string) => Promise<Array<Person>>;
    busy?: boolean;
    autofocus?: boolean;
    submit: (text: string, mentions: Array<number>, assignee: number | null) => void;
    cancel: () => void;
}> = () => {
    const st = {
        text: "",
        picked: new Map<string, Person>(),
        suggestions: [] as Array<Person>,
        at: -1,
        index: 0,
        assign: false,
        el: null as HTMLTextAreaElement | null,
    };
    let timer = 0;
    const mentioned = () => [...st.picked.values()].filter((p) => st.text.includes(`@${p.name}`));
    const lookFor = (a: { people?: (q: string) => Promise<Array<Person>> }) => {
        const el = st.el!;
        const upto = el.value.slice(0, el.selectionStart ?? el.value.length);
        const mm = /(^|\s)@([^\s@]{0,30})$/.exec(upto);
        clearTimeout(timer);
        if (!mm) return ((st.suggestions = []), (st.at = -1));
        st.at = upto.length - mm[2]!.length - 1;
        timer = window.setTimeout(async () => {
            st.suggestions = (await (a.people ? a.people(mm[2]!) : WorkIq.api.people(mm[2]!)).catch(() => [])).slice(0, 6) as Array<Person>;
            st.index = 0;
            m.redraw();
        }, 150);
    };
    const pick = (p: Person) => {
        const el = st.el!;
        const caret = el.selectionStart ?? el.value.length;
        st.text = el.value.slice(0, st.at) + `@${p.name} ` + el.value.slice(caret);
        st.picked.set(p.name, p);
        st.suggestions = [];
        st.at = -1;
        requestAnimationFrame(() => {
            el.focus();
            const pos = st.text.length - (el.value.length - caret);
            el.setSelectionRange(pos, pos);
        });
    };
    return {
        oninit: ({ attrs }) => void (st.text = attrs.initial ?? ""),
        view: ({ attrs }) => {
            const ms = mentioned();
            const send = () => {
                if (!st.text.trim() || attrs.busy) return;
                attrs.submit(
                    st.text.trim(),
                    ms.map((p) => p.id),
                    attrs.canAssign && st.assign && ms[0] ? ms[0].id : null,
                );
            };
            return (
                <div data-cm-composer>
                    <textarea
                        rows={2}
                        placeholder={attrs.placeholder}
                        aria-label={attrs.placeholder || attrs.ok}
                        aria-autocomplete="list"
                        aria-controls={st.suggestions.length ? "cm-mention-list" : undefined}
                        aria-activedescendant={st.suggestions.length ? `cm-mention-${st.index}` : undefined}
                        value={st.text}
                        oncreate={({ dom }) => {
                            st.el = dom as HTMLTextAreaElement;
                            if (attrs.autofocus) (dom as HTMLTextAreaElement).focus();
                        }}
                        oninput={(e: Event) => {
                            st.text = (e.target as HTMLTextAreaElement).value;
                            const t = e.target as HTMLTextAreaElement;
                            t.style.height = "auto";
                            t.style.height = `${Math.min(t.scrollHeight, 220)}px`;
                            lookFor(attrs);
                        }}
                        onkeydown={(e: KeyboardEvent) => {
                            if (st.suggestions.length) {
                                if (e.key == "ArrowDown")
                                    return (e.preventDefault(), (st.index = (st.index + 1) % st.suggestions.length));
                                if (e.key == "ArrowUp")
                                    return (
                                        e.preventDefault(),
                                        (st.index = (st.index + st.suggestions.length - 1) % st.suggestions.length)
                                    );
                                if (e.key == "Enter" || e.key == "Tab")
                                    return (e.preventDefault(), pick(st.suggestions[st.index]!));
                                if (e.key == "Escape") return (e.preventDefault(), (st.suggestions = []));
                            }
                            if (e.key == "Enter" && (e.metaKey || e.ctrlKey)) (e.preventDefault(), send());
                            if (e.key == "Escape") attrs.cancel();
                        }}
                    />
                    {st.suggestions.length > 0 && (
                        <ul data-cm-mentions id="cm-mention-list" role="listbox" aria-label="People you can mention">
                            {st.suggestions.map((p, i) => (
                                <li
                                    id={`cm-mention-${i}`}
                                    role="option"
                                    aria-selected={i == st.index}
                                    data-active={i == st.index}
                                    onmousedown={(e: Event) => (e.preventDefault(), pick(p))}
                                >
                                    <span data-cm-avatar style={`--h:${hue(p.name)}`}>
                                        {initials(p.name)}
                                    </span>
                                    <span class="vp:grid vp:min-w-0">
                                        <b class="vp:truncate">{p.name}</b>
                                        <small class="vp:truncate">{p.email}</small>
                                    </span>
                                </li>
                            ))}
                        </ul>
                    )}
                    {attrs.canAssign && ms[0] && (
                        <label data-cm-assign>
                            <input
                                type="checkbox"
                                class="vp:checkbox vp:checkbox-xs vp:checkbox-primary"
                                checked={st.assign}
                                onchange={(e: Event) => (st.assign = (e.target as HTMLInputElement).checked)}
                            />
                            {$L.l4523.replace("%name%", ms[0].name)}
                        </label>
                    )}
                    <footer>
                        <button
                            type="button"
                            class="vp:btn vp:rounded-full vp:btn-ghost vp:btn-sm"
                            onclick={attrs.cancel}
                        >
                            {$L.l4517}
                        </button>
                        <button
                            type="button"
                            class="vp:btn vp:rounded-full vp:btn-primary vp:btn-sm"
                            disabled={!st.text.trim() || attrs.busy}
                            onclick={send}
                        >
                            {attrs.busy && <i class="vp:i-[svg-spinners--ring-resize]" />}
                            {st.assign && ms[0] && attrs.canAssign ? $L.l4541 : attrs.ok}
                        </button>
                    </footer>
                </div>
            );
        },
    };
};

/** The comment's text with its @mentions highlighted. */
export const Body = (c: { text: string; mentions: Array<Person> }) => {
    const names = c.mentions.map((p) => `@${p.name}`).filter((n) => c.text.includes(n));
    if (!names.length) return <p data-cm-text>{c.text}</p>;
    const re = new RegExp(`(${names.map((n) => n.replace(/[.*+?^${}()|[\]\\]/g, "\\$&")).join("|")})`, "g");
    return (
        <p data-cm-text>
            {c.text.split(re).map((part) => (names.includes(part) ? <b data-cm-mention>{part}</b> : part))}
        </p>
    );
};

/**
 * Comments beside the file (Google Docs style, and then some): threads anchored to what was selected (click the quote
 * to jump there), replies, resolve / re-open, edit and delete your own, @mentions with assignment (they get a CollabIQ
 * email; people without access can be shared with in one click), filters All · Open · Resolved · For you, deep links.
 */
export const WorkIqComments: m.ClosureComponent<Attrs> = ({ attrs }) => {
    const state = {
        threads: [] as Array<Thread>,
        loading: true,
        filter: "open" as Filter,
        composing: false,
        anchor: null as CommentAnchor | null,
        busy: "",
        replying: "",
        editing: "",
        active: attrs.focus ?? "",
        menu: "",
        noAccess: [] as Array<Person>,
        composeSeen: attrs.compose ?? 0,
    };
    const isOwner = () => WorkIq.rank(attrs.file.role) >= 4;
    const load = () =>
        $U.http
            .query<Array<Thread>>({
                method: "GET",
                url: "/workiq/files/:id/threads",
                params: { id: attrs.file.id },
                background: true,
            })
            .then((t) => {
                state.threads = t;
                attrs.count?.(t.filter((x) => !x.resolved).length);
                // a linked comment that's resolved: show it anyway
                if (state.active && t.find((x) => x.id == state.active)?.resolved) state.filter = "all";
            })
            .catch(() => undefined)
            .finally(() => ((state.loading = false), m.redraw()));
    load();
    const poll = window.setInterval(() => !document.hidden && !state.busy && load(), 20000);

    const startCompose = async () => {
        state.composing = true;
        state.anchor = await attrs.anchor().catch(() => null);
        m.redraw();
    };
    if (attrs.compose) void startCompose();

    const create = async (text: string, mentions: Array<number>, assigneeId: number | null, parentId?: string) => {
        state.busy = parentId ?? "new";
        try {
            const r = await $U.http.query<{ thread: Thread; noAccess: Array<Person>; emailed: number }>({
                method: "POST",
                url: "/workiq/files/:id/threads",
                params: { id: attrs.file.id },
                body: { text, parentId, mentions, assigneeId, anchor: parentId ? undefined : state.anchor },
            });
            state.noAccess = r.noAccess;
            if (!parentId) ((state.composing = false), (state.anchor = null), (state.active = r.thread.id));
            state.replying = "";
            await load();
        } catch (e: any) {
            $U.toast.open({ type: "warning", message: e?.response?.message ?? $L.l104 });
        } finally {
            state.busy = "";
            m.redraw();
        }
    };
    const act = async (fn: () => Promise<unknown>) => {
        try {
            await fn();
            await load();
        } catch (e: any) {
            $U.toast.open({ type: "warning", message: e?.response?.message ?? $L.l104 });
        }
    };
    const resolve = (t: Thread, resolved: boolean) =>
        act(() =>
            $U.http.query({
                method: "POST",
                url: "/workiq/files/:id/threads/:cid/resolve",
                params: { id: attrs.file.id, cid: t.id },
                body: { resolved },
            }),
        );
    const edit = (c: Comment, text: string) =>
        act(async () => {
            await $U.http.query({
                method: "PATCH",
                url: "/workiq/files/:id/threads/:cid",
                params: { id: attrs.file.id, cid: c.id },
                body: { text },
            });
            state.editing = "";
        });
    const remove = async (c: Comment, thread: boolean) => {
        if (!(await WorkIqDialog.confirm({ title: thread ? $L.l4534 : $L.l4540, ok: $L.l4521 }))) return;
        await act(() =>
            $U.http.query({
                method: "DELETE",
                url: "/workiq/files/:id/threads/:cid",
                params: { id: attrs.file.id, cid: c.id },
            }),
        );
    };
    const link = async (t: Thread) => {
        await navigator.clipboard
            .writeText(`${location.origin}/workiq/file/${attrs.file.id}?comment=${t.id}`)
            .catch(() => undefined);
        $U.toast.open({ type: "success", message: $L.l4535 });
    };
    /** in reading order, like Docs: by paragraph / sheet + cell / slide / page, then time */
    const pos = (t: Thread) => {
        const a = t.anchor as any;
        const sel = a?.sel?.anchor?.path?.[0];
        const cell = /^([A-Z]+)(\d+)/.exec(a?.range ?? "");
        const col = cell ? [...cell[1]!].reduce((n, ch) => n * 26 + ch.charCodeAt(0) - 64, 0) : 0;
        return [a?.slide ?? a?.page ?? sel ?? a?.block ?? 1e6, a?.sheet ?? "", cell ? Number(cell[2]) * 1000 + col : 0];
    };
    const ordered = () =>
        [...state.threads].sort((x, y) => {
            const [a1, a2, a3] = pos(x),
                [b1, b2, b3] = pos(y);
            return (
                (a1 as number) - (b1 as number) ||
                String(a2).localeCompare(String(b2)) ||
                (a3 as number) - (b3 as number) ||
                new Date(x.comments[0]?.createdDate ?? 0).getTime() -
                    new Date(y.comments[0]?.createdDate ?? 0).getTime()
            );
        });
    const shown = () =>
        ordered().filter((t) =>
            state.filter == "open"
                ? !t.resolved
                : state.filter == "resolved"
                  ? t.resolved
                  : state.filter == "you"
                    ? t.forYou
                    : true,
        );

    const author = (c: Comment, t: Thread, first: boolean) => (
        <header data-cm-author>
            <span data-cm-avatar style={`--h:${hue(c.author.name)}`}>
                {initials(c.author.name)}
            </span>
            <span class="vp:grid vp:min-w-0 vp:grow">
                <b class="vp:truncate">{c.author.name}</b>
                <small title={new Date(c.createdDate).toLocaleString()}>
                    {ago(c.createdDate)}
                    {c.editedAt ? ` ${$L.l4526}` : ""}
                </small>
            </span>
            {first && t.inFile && (
                <span data-cm-infile title={$L.l4545}>
                    {$L.l4544}
                </span>
            )}
            {first &&
                !t.inFile &&
                (t.resolved ? (
                    <button
                        type="button"
                        data-cm-icon
                        title={$L.l4519}
                        onclick={(e: Event) => (e.stopPropagation(), resolve(t, false))}
                    >
                        <i class="vp:i-[solar--restart-linear]" />
                    </button>
                ) : (
                    <button
                        type="button"
                        data-cm-icon
                        data-cm-resolve
                        title={$L.l4518}
                        onclick={(e: Event) => (e.stopPropagation(), resolve(t, true))}
                    >
                        <i class="vp:i-[solar--check-circle-linear]" />
                    </button>
                ))}
            {!t.inFile && (c.mine || c.canDelete || first) && (
                <span class="vp:relative">
                    <button
                        type="button"
                        data-cm-icon
                        onclick={(e: Event) => (e.stopPropagation(), (state.menu = state.menu == c.id ? "" : c.id))}
                    >
                        <i class="vp:i-[solar--menu-dots-bold]" />
                    </button>
                    {state.menu == c.id && (
                        <ul data-cm-menu onclick={(e: Event) => e.stopPropagation()}>
                            {c.mine && (
                                <li>
                                    <a onclick={() => ((state.editing = c.id), (state.menu = ""))}>
                                        <i class="vp:i-[solar--pen-linear]" /> {$L.l4520}
                                    </a>
                                </li>
                            )}
                            {c.canDelete && (
                                <li>
                                    <a onclick={() => ((state.menu = ""), remove(c, first))}>
                                        <i class="vp:i-[solar--trash-bin-minimalistic-linear]" /> {$L.l4521}
                                    </a>
                                </li>
                            )}
                            {first && (
                                <li>
                                    <a onclick={() => ((state.menu = ""), link(t))}>
                                        <i class="vp:i-[solar--link-linear]" /> {$L.l4522}
                                    </a>
                                </li>
                            )}
                        </ul>
                    )}
                </span>
            )}
        </header>
    );

    const commentView = (c: Comment, t: Thread, first: boolean) => (
        <div data-cm-comment>
            {author(c, t, first)}
            {state.editing == c.id
                ? m(Composer, {
                      placeholder: "",
                      ok: $L.l4542,
                      initial: c.text,
                      autofocus: true,
                      submit: (text) => edit(c, text),
                      cancel: () => (state.editing = ""),
                  })
                : Body(c)}
        </div>
    );

    return {
        onupdate: ({ attrs: a }) => {
            if (a.compose && a.compose != state.composeSeen) ((state.composeSeen = a.compose), void startCompose());
        },
        onremove: () => clearInterval(poll),
        view: () => {
            const list = shown();
            const counts = {
                all: state.threads.length,
                open: state.threads.filter((t) => !t.resolved).length,
                resolved: state.threads.filter((t) => t.resolved).length,
                you: state.threads.filter((t) => t.forYou).length,
            };
            return (
                <aside data-workiq-comments onclick={() => (state.menu = "")}>
                    <header>
                        <i class="vp:i-[solar--chat-round-line-linear] vp:text-xl" />
                        <b>{$L.l4507}</b>
                        <span class="vp:grow" />
                        <button
                            type="button"
                            class="vp:btn vp:rounded-full vp:btn-primary vp:btn-sm"
                            onclick={() => startCompose()}
                        >
                            <i class="vp:i-[solar--add-circle-linear]" /> {$L.l4512}
                        </button>
                        <button
                            type="button"
                            class="vp:btn vp:btn-square vp:btn-ghost vp:btn-sm"
                            aria-label={$L.l029}
                            onclick={attrs.close}
                        >
                            <i class="vp:i-[solar--close-circle-linear]" />
                        </button>
                    </header>
                    <nav data-cm-filters>
                        {(
                            [
                                ["open", $L.l4509],
                                ["you", $L.l4511],
                                ["resolved", $L.l4510],
                                ["all", $L.l4508],
                            ] as Array<[Filter, string]>
                        ).map(([k, label]) => (
                            <button type="button" data-active={state.filter == k} onclick={() => (state.filter = k)}>
                                {label}
                                {counts[k] > 0 && <small>{counts[k]}</small>}
                            </button>
                        ))}
                    </nav>
                    <div data-cm-list>
                        {state.noAccess.length > 0 && (
                            <div data-cm-noaccess>
                                <i class="vp:i-[solar--lock-keyhole-minimalistic-linear]" />
                                <div class="vp:grid vp:gap-2">
                                    <span>
                                        {$L.l4531.replace("%names%", state.noAccess.map((p) => p.name).join(", "))}
                                    </span>
                                    {isOwner() ? (
                                        <button
                                            type="button"
                                            class="vp:btn vp:justify-self-start vp:rounded-full vp:btn-primary vp:btn-xs"
                                            onclick={async () => {
                                                for (const p of state.noAccess)
                                                    await WorkIq.api.share(attrs.file.id, p.id, "commenter");
                                                for (const p of state.noAccess)
                                                    await WorkIq.api
                                                        .notify(attrs.file.id, p.id, "commenter")
                                                        .catch(() => undefined);
                                                $U.toast.open({
                                                    type: "success",
                                                    message: $L.l4466.replace(
                                                        "%names%",
                                                        state.noAccess.map((p) => p.name).join(", "),
                                                    ),
                                                });
                                                state.noAccess = [];
                                                m.redraw();
                                            }}
                                        >
                                            {$L.l4532}
                                        </button>
                                    ) : (
                                        <small>{$L.l4533}</small>
                                    )}
                                </div>
                                <button type="button" data-cm-icon onclick={() => (state.noAccess = [])}>
                                    <i class="vp:i-[solar--close-circle-linear]" />
                                </button>
                            </div>
                        )}
                        {state.composing && (
                            <article data-cm-thread data-active>
                                <div data-cm-anchor data-static>
                                    <i class="vp:i-[solar--text-selection-linear]" />
                                    <span class="vp:truncate">
                                        {$L.l4527.replace("%where%", state.anchor?.label || $L.l4528)}
                                    </span>
                                    <button type="button" title={$L.l4537} onclick={() => startCompose()}>
                                        <i class="vp:i-[solar--refresh-linear]" />
                                    </button>
                                </div>
                                {m(Composer, {
                                    placeholder: $L.l4513,
                                    ok: $L.l4515,
                                    canAssign: true,
                                    autofocus: true,
                                    busy: state.busy == "new",
                                    submit: (text, mentions, assignee) => create(text, mentions, assignee),
                                    cancel: () => ((state.composing = false), (state.anchor = null)),
                                })}
                            </article>
                        )}
                        {state.loading && <div class="vp:h-24 vp:skeleton vp:rounded-xl" />}
                        {!state.loading && !state.composing && list.length == 0 && (
                            <div data-cm-empty>
                                <i class="vp:i-[solar--chat-round-dots-linear]" />
                                <p>{state.threads.length ? $L.l4530 : $L.l4529}</p>
                            </div>
                        )}
                        {list.map((t) => {
                            const [first, ...replies] = t.comments;
                            const active = state.active == t.id;
                            return (
                                <article
                                    key={t.id}
                                    data-cm-thread
                                    data-active={active}
                                    data-resolved={t.resolved}
                                    oncreate={({ dom }) =>
                                        active && dom.scrollIntoView({ block: "center", behavior: "smooth" })
                                    }
                                    onclick={() => {
                                        state.active = t.id;
                                        if (t.anchor) attrs.jump(t.anchor);
                                    }}
                                >
                                    {t.anchor && t.anchor.kind != "file" && (
                                        <div data-cm-anchor title={t.anchor.quote ?? t.anchor.label}>
                                            <i
                                                class={
                                                    t.anchor.kind == "cell"
                                                        ? "vp:i-[solar--widget-4-linear]"
                                                        : t.anchor.kind == "slide"
                                                          ? "vp:i-[solar--presentation-graph-linear]"
                                                          : t.anchor.kind == "page"
                                                            ? "vp:i-[solar--document-linear]"
                                                            : "vp:i-[solar--text-selection-linear]"
                                                }
                                            />
                                            <span class="vp:truncate">{t.anchor.label}</span>
                                        </div>
                                    )}
                                    {t.assignee && (
                                        <div data-cm-assignee>
                                            <i class="vp:i-[solar--user-check-rounded-linear]" />
                                            {$L.l4524.replace("%name%", t.assignee.name)}
                                        </div>
                                    )}
                                    {first && commentView(first, t, true)}
                                    {replies.map((c) => commentView(c, t, false))}
                                    {!t.inFile && t.assignee && m(AgentReceipts, { kind: "comment", refId: t.id })}
                                    {t.resolved && t.resolvedBy && (
                                        <div data-cm-resolved>
                                            <i class="vp:i-[solar--check-circle-bold]" />
                                            {$L.l4525.replace("%name%", t.resolvedBy.name)}
                                        </div>
                                    )}
                                    {state.replying == t.id
                                        ? m(Composer, {
                                              placeholder: $L.l4514,
                                              ok: $L.l4516,
                                              canAssign: true,
                                              autofocus: true,
                                              busy: state.busy == t.id,
                                              submit: (text, mentions, assignee) =>
                                                  create(text, mentions, assignee, t.id),
                                              cancel: () => (state.replying = ""),
                                          })
                                        : active &&
                                          !t.inFile && (
                                              <button
                                                  type="button"
                                                  data-cm-reply
                                                  onclick={(e: Event) => (e.stopPropagation(), (state.replying = t.id))}
                                              >
                                                  {$L.l4514}
                                              </button>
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
