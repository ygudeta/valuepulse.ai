import m from "mithril";
import type { Editor } from "@tiptap/core";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { PageWrapper } from "@elements/PageWrapper";
import { AssistantPanel, AssistantToggle, type AssistantEntry } from "@elements/AssistantPanel";
import { EditorText } from "@elements/EditorText";
import { marked } from "marked";
import { FloatingPopper } from "@elements/FloatingPopper";
import { WorkIq } from "@modules/workiq/workiq";
import { WorkIqDialog } from "@modules/workiq/WorkIqDialog";
import { WorkIqMenu } from "@modules/workiq/WorkIqMenu";
import { CodeMapBanner } from "@modules/workiq/AgentKnowledge";
import { stripTags } from "@core/html";
import { WikiComments, type WikiAnchor, type WikiThread } from "@modules/workiq/WikiComments";
import { DataBlockNode, insertDataBlock, mountDataBlocks } from "@modules/workiq/WikiDataBlock";
import { WikiImport } from "@modules/workiq/WikiImport";
import { CompareView, ReviewView, SuggestEditor, SuggestionsPanel, type SgList } from "@modules/workiq/WikiSuggestions";

type WikiNote = {
    id: number;
    kind: "mention" | "reply" | "update" | "sg-new" | "sg-accepted" | "sg-rejected";
    text: string;
    count: number;
    at: string;
    read: boolean;
    actor: string;
    pageId: number;
    threadId?: string | null;
    pageTitle: string;
    spaceName: string;
};

/** The page's text with whitespace dropped, and where each character sits in the DOM (to find and mark a quoted passage). */
const squashed = (root: HTMLElement) => {
    const walker = document.createTreeWalker(root, NodeFilter.SHOW_TEXT);
    const chars: Array<string> = [];
    const where: Array<[Text, number]> = [];
    for (let n = walker.nextNode() as Text | null; n; n = walker.nextNode() as Text | null)
        for (let i = 0; i < n.data.length; i++) {
            if (/\s/.test(n.data[i]!)) continue;
            chars.push(n.data[i]!);
            where.push([n, i]);
        }
    return { text: chars.join(""), where };
};

type Space = {
    id: number;
    name: string;
    description?: string | null;
    icon: string;
    color: string;
    visibility: "company" | "restricted";
    role: string;
    pages: number;
    members: number;
};
type TreeItem = {
    id: number;
    parentId?: number | null;
    order: number;
    title: string;
    type: string;
    verified: boolean;
    stale: boolean;
};
type Page = {
    id: number;
    spaceId: number;
    spaceName: string;
    parentId?: number | null;
    title: string;
    type: string;
    category?: string | null;
    summary?: string | null;
    contentHtml: string;
    owner: string;
    ownerUserId: number;
    verified: boolean;
    verifiedBy?: string | null;
    verifiedAt?: string | null;
    reviewBy?: string | null;
    stale: boolean;
    version: number;
    updatedDate: string;
    updatedBy?: string | null;
    role: string;
    breadcrumbs: Array<TreeItem>;
    prev?: TreeItem | null;
    next?: TreeItem | null;
    children: Array<TreeItem>;
    backlinks: Array<TreeItem>;
};
/** A member: a person, or a role used as a group (kind "group": everyone with that role). */
type Member = {
    userId: number;
    name: string;
    email: string;
    role: string;
    kind?: "user" | "group";
    groupId?: number | null;
    people?: number | null;
};
type Group = { id: number; name: string; description?: string | null; people: number };
type HomeItem = { id: number; title: string; type: string; verified: boolean; stale: boolean; updatedDate: string; reviewBy?: string | null };
type Home = {
    spaceId: number;
    spaceName: string;
    role: string;
    canPin: boolean;
    pinned: Array<HomeItem>;
    recent: Array<HomeItem>;
    due: Array<HomeItem>;
    drafts: Array<HomeItem>;
};
type Hit = { id: number; title: string; type: string; snippetHtml: string };
type SpaceTemplate = { id: number; name: string; description?: string | null; html: string };
type Audience = { group: string; people: number };
type Preview = {
    action: string;
    pages: number;
    sourceSpace: string;
    targetSpace: string;
    sameSpace: boolean;
    audienceChanges: boolean;
    gain: Array<Audience>;
    lose: Array<Audience>;
    dataBlockPages: number;
    linkedFrom: number;
};
/** The Move to / Copy to dialog: what is moved, where to, and the audience preview the server returned. */
type Reloc = {
    id: number;
    title: string;
    copy: boolean;
    space: number;
    parent: number | null;
    withChildren: boolean;
    tree: Array<TreeItem>;
    preview: Preview | null;
    busy: boolean;
    error: string;
};
const countWord = (n: number, one: string, many: string) => `${n} ${n == 1 ? one : many}`;
const audienceText = (a: Array<Audience>) => a.map((g) => `${g.group}: ${g.people}`).join(", ");

const q = <T,>(method: string, url: string, params?: Record<string, unknown>, body?: object | null) =>
    $U.http.query<T>({ method: method as any, url, params, body, background: method == "GET" });

const TYPES: Array<[string, string, string]> = [
    ["overview", $L.l2300, "vp:i-[solar--compass-big-linear]"],
    ["guide", $L.l2301, "vp:i-[solar--book-2-linear]"],
    ["reference", $L.l2302, "vp:i-[solar--library-linear]"],
    ["troubleshooting", $L.l2303, "vp:i-[solar--bug-linear]"],
];
const typeIcon = (t: string) => TYPES.find((x) => x[0] == t)?.[2] ?? "vp:i-[solar--document-text-linear]";
const typeLabel = (t: string) => TYPES.find((x) => x[0] == t)?.[1] ?? t;

/** Starting points for a new page (Craft Wiki's page kinds plus common company pages). */
const TEMPLATES: Array<{ id: string; title: string; type: string; html: string; icon: string }> = [
    { id: "blank", title: $L.l2052, type: "guide", icon: "vp:i-[solar--document-add-linear]", html: "<p></p>" },
    {
        id: "overview",
        title: $L.l2300,
        type: "overview",
        icon: "vp:i-[solar--compass-big-linear]",
        html: "<h2>What this is</h2><p>One paragraph on the purpose and who it is for.</p><h2>Key links</h2><ul><li><p>Link and why it matters</p></li></ul><h2>Owners and contacts</h2><p>Who to ask.</p>",
    },
    {
        id: "howto",
        title: $L.l2304,
        type: "guide",
        icon: "vp:i-[solar--book-2-linear]",
        html: "<h2>Before you start</h2><ul><li><p>What you need</p></li></ul><h2>Steps</h2><ol><li><p>First step</p></li><li><p>Second step</p></li></ol><h2>Check it worked</h2><p>How to verify the result.</p>",
    },
    {
        id: "reference",
        title: $L.l2302,
        type: "reference",
        icon: "vp:i-[solar--library-linear]",
        html: "<h2>Definitions</h2><table><tbody><tr><th><p>Term</p></th><th><p>Meaning</p></th></tr><tr><td><p></p></td><td><p></p></td></tr></tbody></table><h2>Rules</h2><ul><li><p></p></li></ul>",
    },
    {
        id: "troubleshooting",
        title: $L.l2303,
        type: "troubleshooting",
        icon: "vp:i-[solar--bug-linear]",
        html: "<h2>Symptom</h2><p>What people see.</p><h2>Cause</h2><p>Why it happens.</p><h2>Fix</h2><ol><li><p>Step</p></li></ol><h2>Prevent it</h2><p></p>",
    },
    {
        id: "runbook",
        title: $L.l2305,
        type: "guide",
        icon: "vp:i-[solar--routing-2-linear]",
        html: '<h2>When to use</h2><p>The alert or situation.</p><h2>Checklist</h2><ul data-type="taskList"><li data-type="taskItem" data-checked="false"><p>Check one</p></li><li data-type="taskItem" data-checked="false"><p>Check two</p></li></ul><h2>Escalation</h2><p>Who, how and when.</p>',
    },
    {
        id: "meeting",
        title: $L.l2306,
        type: "reference",
        icon: "vp:i-[solar--users-group-rounded-linear]",
        html: '<p><strong>Date · Attendees</strong></p><h2>Agenda</h2><ol><li><p></p></li></ol><h2>Decisions</h2><ul><li><p></p></li></ul><h2>Action items</h2><ul data-type="taskList"><li data-type="taskItem" data-checked="false"><p>Action, owner, due</p></li></ul>',
    },
    {
        id: "decision",
        title: $L.l2307,
        type: "reference",
        icon: "vp:i-[solar--scale-linear]",
        html: "<h2>Context</h2><p>The situation and the question.</p><h2>Options</h2><ol><li><p>Option and trade-offs</p></li></ol><h2>Decision</h2><p>What we chose and why.</p><h2>Consequences</h2><p>What changes.</p>",
    },
];

const initials = (n: string) =>
    n
        .split(/\s+/)
        .filter(Boolean)
        .slice(0, 2)
        .map((w) => w[0]!.toUpperCase())
        .join("") || "?";
/** The server's timestamps are UTC without a zone ("2026-12-06T03:10:25"); read as local they showed UTC dates/times. */
const utc = (iso: string) => new Date(/[zZ]|[+-]\d\d:?\d\d$/.test(iso) ? iso : iso + "Z");
const when = (iso?: string | null) =>
    iso ? utc(iso).toLocaleDateString([], { month: "short", day: "numeric", year: "numeric" }) : "";
/** A review date is a calendar day (stored as that day's UTC midnight): shown as that day, wherever you are. */
const reviewDay = (iso: string) => {
    const [y, mo, d] = iso.slice(0, 10).split("-").map(Number);
    return new Date(y!, mo! - 1, d!);
};
const reviewWhen = (iso?: string | null) =>
    iso ? reviewDay(iso).toLocaleDateString([], { month: "short", day: "numeric", year: "numeric" }) : "";
/** Past due ("was due for review on") or due today / later ("is due for review on"). */
const reviewPast = (iso?: string | null) => {
    if (!iso) return true;
    const today = new Date();
    today.setHours(0, 0, 0, 0);
    return reviewDay(iso) < today;
};

/**
 * WorkIQ Wiki: a company knowledge base. Its own left menu (space switcher, page tree with nesting, order and drag and
 * drop), page types, owners, Verified pages and review dates, versions, backlinks, previous / next, an on-page table of
 * contents and PulseIQ drafting. Spaces are company-wide or restricted to members.
 */
export const WikiPage: m.ClosureComponent = () => {
    const state = {
        spaces: [] as Array<Space>,
        space: null as Space | null,
        tree: [] as Array<TreeItem>,
        page: null as Page | null,
        loading: true,
        editing: false,
        draft: { title: "", type: "guide", category: "", summary: "", reviewBy: "" },
        collapsed: new Set<number>(),
        filter: "",
        dragging: 0,
        panel: "" as
            | ""
            | "versions"
            | "members"
            | "templates"
            | "space"
            | "ai"
            | "comments"
            | "import"
            | "suggestions"
            | "relocate",
        /** space home (pinned, recent, due, my drafts), the search in the space, the space's own templates */
        home: null as Home | null,
        homeQ: "",
        hits: null as Array<Hit> | null,
        templates: [] as Array<SpaceTemplate>,
        /** Move to / Copy to dialog (null: closed) */
        reloc: null as Reloc | null,
        /** the tree row that is the tab stop (roving tabindex) and the row to focus after the next redraw */
        treeStop: 0,
        focusRow: 0,
        /** suggestions: the page's list, the one being reviewed, writing one, a confirmation, and the two versions picked to compare */
        sg: {
            list: null as SgList | null,
            review: "",
            suggesting: false,
            base: 0,
            sent: false,
            compare: null as null | { from: number; to: number },
            pick: [] as Array<number>,
        },
        /** page discussion: threads, whether I follow the page, the selected passage, and my notifications */
        cm: {
            threads: [] as Array<WikiThread>,
            following: false,
            active: "",
            /** changes each time Comment is chosen (0 = not asked) */
            compose: 0,
            anchor: null as WikiAnchor | null,
            lastSel: null as WikiAnchor | null,
            scrollTo: false,
            sig: "",
            unread: 0,
            notes: [] as Array<WikiNote>,
            said: "",
        },
        versions: [] as Array<{
            version: number;
            title: string;
            createdDate: string;
            by: string;
            note?: string;
            current: boolean;
        }>,
        members: [] as Array<Member>,
        people: [] as Array<{ id: number; name: string; email: string }>,
        groups: [] as Array<Group>,
        newParent: null as number | null,
        spaceDraft: { name: "", description: "", color: "#5B8DEF", visibility: "company" },
        pulse: "",
        pulsing: false,
        /** what PulseIQ wrote on this page in this session (newest first) */
        aiLog: [] as Array<AssistantEntry>,
        /** text is selected in the page editor, and PulseIQ rewrites only it (the composer's chip) */
        hasSel: false,
        onlySel: true,
        /** Link data: catalog hits (data products / assets / tables) to link from the page — its lineage */
        dataHits: [] as Array<{ type: string; name: string; route: string; description?: string }>,
        key: "",
        editingSpace: false,
        /** the editor's starting text: the published page, or the draft that came back */
        editContent: "",
        /** autosave: idle (nothing typed yet) | dirty (typed, not yet sent) | saving | saved | error (retrying) */
        save: "idle" as "idle" | "dirty" | "saving" | "saved" | "error",
        /** the published version this edit started from (sent with the first autosave) */
        baseVersion: 0,
        restored: false,
        /** other people who have this page open in the editor */
        others: [] as Array<string>,
        /** overlapping changes the second publisher must settle; null when there are none */
        conflicts: null as null | Array<{ id: string; baseHtml: string; mineHtml: string; theirsHtml: string }>,
        choices: {} as Record<string, "mine" | "theirs" | "both">,
        publishing: false,
    };
    let autosaveTimer: ReturnType<typeof setTimeout> | undefined;
    let beatTimer: ReturnType<typeof setInterval> | undefined;
    /** the editor's latest text, kept so a save still has it while the editor is out of the page (conflict screen) */
    let latestHtml = "";
    let editor: Editor | null = null;
    const route = () => m.route.param() as Record<string, string>;

    const loadSpaces = async () => {
        state.spaces = await q<Array<Space>>("GET", "/wiki/spaces").catch(() => []);
    };
    const openSpace = async (id: number) => {
        state.space = state.spaces.find((s) => s.id == id) ?? null;
        state.tree = await q<Array<TreeItem>>("GET", "/wiki/spaces/:id/tree", { id }).catch(() => []);
        state.templates = await q<Array<SpaceTemplate>>("GET", "/wiki/spaces/:id/templates", { id }).catch(() => []);
        await loadHome(id);
    };
    const loadHome = async (id: number) => {
        state.home = await q<Home>("GET", "/wiki/spaces/:id/home", { id }).catch(() => null);
        state.homeQ = "";
        state.hits = null;
    };
    const keyOf = (r: Record<string, string>) => `${r.id ?? ""}|${r.space ?? ""}|${r.comment ?? ""}`;
    const loadComments = async () => {
        const id = state.page?.id;
        if (!id) return;
        const r = await q<{ threads: Array<WikiThread>; following: boolean }>("GET", "/wiki/pages/:id/comments", { id }).catch(() => null);
        if (!r || state.page?.id != id) return;
        state.cm.threads = r.threads;
        state.cm.following = r.following;
        m.redraw();
    };
    const loadNotes = async () => {
        const r = await q<{ unread: number; entries: Array<WikiNote> }>("GET", "/wiki/notifications").catch(() => null);
        if (!r) return;
        state.cm.unread = r.unread;
        state.cm.notes = r.entries;
        m.redraw();
    };
    const loadSuggestions = async () => {
        const id = state.page?.id;
        if (!id) return;
        const r = await q<SgList>("GET", "/wiki/pages/:id/suggestions", { id }).catch(() => null);
        if (!r || state.page?.id != id) return;
        state.sg.list = r;
        m.redraw();
    };
    const resetSuggest = () => {
        state.sg.review = "";
        state.sg.suggesting = false;
        state.sg.sent = false;
        state.sg.compare = null;
        state.sg.pick = [];
    };
    const startSuggest = () => {
        if (!state.page) return;
        resetSuggest();
        state.sg.base = state.page.version;
        state.sg.suggesting = true;
        state.panel = "";
        m.redraw();
    };
    const follow = async (on: boolean) => {
        if (!state.page) return;
        await q("PUT", "/wiki/pages/:id/follow", { id: state.page.id }, { following: on });
        state.cm.following = on;
        say(on ? "Following this page" : "Unfollowed this page");
        m.redraw();
    };
    /** a polite announcement for screen readers (reply added, thread resolved, following) */
    const say = (t: string) => {
        state.cm.said = "";
        m.redraw();
        setTimeout(() => ((state.cm.said = t), m.redraw()), 50);
    };
    const openNote = async (n: WikiNote) => {
        await q("POST", "/wiki/notifications/read", undefined, { id: n.id }).catch(() => null);
        await loadNotes();
        m.route.set("/workiq/wiki/page/:id", n.threadId ? { id: n.pageId, comment: n.threadId } : { id: n.pageId });
    };
    /** Wraps every open thread's quoted passage in <mark> (the dashed underline is the non-colour marker); runs only when threads change. */
    const applyMarks = (root: HTMLElement) => {
        const sig = JSON.stringify([state.page?.id, state.page?.version, state.cm.active, state.cm.threads.map((t) => [t.id, t.quote, t.resolved, t.offset])]);
        if (sig == state.cm.sig) return;
        state.cm.sig = sig;
        root.querySelectorAll("mark[data-wiki-cm-mark]").forEach((el) => {
            const parent = el.parentNode!;
            while (el.firstChild) parent.insertBefore(el.firstChild, el);
            parent.removeChild(el);
            parent.normalize();
        });
        for (const t of state.cm.threads) {
            if (t.resolved || !t.quote) continue;
            const { text, where } = squashed(root);
            const needle = t.quote.replace(/\s+/g, "");
            if (!needle) continue;
            // a repeated phrase: take the match whose surrounding text agrees with the saved context, nearest the saved offset
            const pre = (t.prefix ?? "").replace(/\s+/g, "");
            const suf = (t.suffix ?? "").replace(/\s+/g, "");
            let at = -1;
            let best = -1;
            for (let i = text.indexOf(needle); i >= 0; i = text.indexOf(needle, i + 1)) {
                const score =
                    (pre && text.slice(Math.max(0, i - pre.length), i) == pre ? 2 : 0) +
                    (suf && text.slice(i + needle.length, i + needle.length + suf.length) == suf ? 2 : 0) +
                    (t.offset != null && t.offset == i ? 1 : 0);
                const nearer = t.offset != null && at >= 0 && score == best && Math.abs(i - t.offset) < Math.abs(at - t.offset);
                if (score > best || nearer) ((best = score), (at = i));
            }
            if (at < 0) continue;
            const spans = new Map<Text, [number, number]>();
            for (let i = at; i < at + needle.length; i++) {
                const [node, off] = where[i]!;
                const s = spans.get(node);
                if (s) s[1] = off + 1;
                else spans.set(node, [off, off + 1]);
            }
            for (const [node, [s, e]] of [...spans].reverse()) {
                const range = document.createRange();
                range.setStart(node, s);
                range.setEnd(node, e);
                const mark = document.createElement("mark");
                mark.setAttribute("data-wiki-cm-mark", t.id);
                mark.setAttribute("data-active", String(state.cm.active == t.id));
                range.surroundContents(mark);
            }
        }
        if (state.cm.scrollTo && state.cm.active) {
            const mark = root.querySelector(`mark[data-wiki-cm-mark="${state.cm.active}"]`);
            if (mark) ((state.cm.scrollTo = false), mark.scrollIntoView({ block: "center", behavior: "smooth" }));
        }
    };
    const jumpTo = (t: WikiThread) => {
        state.cm.active = t.id;
        const mark = document.querySelector(`[data-wiki-content] mark[data-wiki-cm-mark="${t.id}"]`);
        mark?.scrollIntoView({ block: "center", behavior: "smooth" });
    };
    /** the passage selected in the page's text (with a little context), kept while the Comment button is used */
    const rememberSelection = () => {
        const sel = window.getSelection();
        const root = document.querySelector("[data-wiki-content]");
        if (!sel || !root || sel.rangeCount == 0) return;
        const range = sel.getRangeAt(0);
        if (!root.contains(range.commonAncestorContainer)) return;
        if (sel.isCollapsed) return void (state.cm.lastSel = null);
        const quote = sel.toString().replace(/\s+/g, " ").trim().slice(0, 600);
        if (!quote) return void (state.cm.lastSel = null);
        const before = document.createRange();
        before.setStart(root, 0);
        before.setEnd(range.startContainer, range.startOffset);
        const after = document.createRange();
        after.setStart(range.endContainer, range.endOffset);
        after.setEnd(root, root.childNodes.length);
        state.cm.lastSel = {
            quote,
            prefix: before.toString().replace(/\s+/g, " ").slice(-40),
            suffix: after.toString().replace(/\s+/g, " ").slice(0, 40),
            offset: before.toString().replace(/\s+/g, "").length,
        };
    };
    const startComment = () => {
        if (state.editing || !state.page) return;
        state.cm.anchor = state.cm.lastSel;
        state.cm.compose = Date.now();
        state.panel = "comments";
        m.redraw();
    };
    const load = async () => {
        const r = route();
        state.key = keyOf(r);
        state.loading = true;
        if (unsaved()) await saveDraft(); // moving to another page: typed text is sent first
        endEdit();
        state.panel = "";
        resetSuggest();
        state.sg.list = null;
        state.cm.sig = "";
        m.redraw();
        await loadSpaces();
        if (r.id) {
            try {
                state.page = await q<Page>("GET", "/wiki/pages/:id", { id: Number(r.id) });
                if (state.space?.id != state.page.spaceId || !state.tree.length) await openSpace(state.page.spaceId);
                document.title = `${state.page.title} - ${state.page.spaceName}`;
                state.cm.threads = [];
                await loadComments();
                if (r.comment) {
                    // a link from a notification: the page opens at the highlighted passage with the thread focused
                    state.panel = "comments";
                    state.cm.active = r.comment;
                    state.cm.scrollTo = true;
                    state.cm.compose = 0;
                    await q("POST", "/wiki/notifications/read", undefined, { pageId: state.page.id, threadId: r.comment }).catch(() => null);
                }
                void loadNotes();
                void loadSuggestions();
            } catch {
                state.page = null;
            }
        } else if (r.space) {
            // a space opens on its home: pinned, recently updated, due for review and my drafts
            await openSpace(Number(r.space));
            document.title = state.space?.name ?? document.title;
            state.page = null;
        } else {
            state.page = null;
            state.space = null;
        }
        state.loading = false;
        m.redraw();
    };
    const go = (id: number) => m.route.set("/workiq/wiki/page/:id", { id });
    const reloadTree = async () =>
        state.space && (state.tree = await q<Array<TreeItem>>("GET", "/wiki/spaces/:id/tree", { id: state.space.id }));
    const canEdit = () => ["owner", "editor"].includes(state.page?.role ?? state.space?.role ?? "");
    const canManage = () => (state.page?.role ?? state.space?.role) == "owner";

    // ---------- actions ----------
    const newPage = async (tpl: (typeof TEMPLATES)[number]) => {
        if (!state.space) return;
        const p = await q<Page>(
            "POST",
            "/wiki/spaces/:id/pages",
            { id: state.space.id },
            {
                parentId: state.newParent,
                title: tpl.id == "blank" ? $L.l2308 : tpl.title,
                type: tpl.type,
                html: tpl.html,
            },
        );
        state.panel = "";
        await reloadTree();
        m.route.set("/workiq/wiki/page/:id", { id: p.id, edit: 1 });
    };
    // ---------- organisation: pins, own templates, search in the space, move and copy, export ----------
    const fail = (e: any) =>
        $U.toast.open({ type: "warning", message: e?.response?.message ?? e?.message ?? "That did not work. Nothing was changed." });
    /** Moves keyboard focus to a tree row once it is on the screen (after a dialog closes or a page moved). */
    const focusTree = (id: number) => {
        state.treeStop = id;
        state.focusRow = id;
        m.redraw();
    };
    const isPinned = (id: number) => !!state.home?.pinned.some((p) => p.id == id);
    const searchHome = async () => {
        const text = state.homeQ.trim();
        if (text.length < 2 || !state.space) {
            state.hits = null;
            return;
        }
        state.hits = await q<Array<Hit>>("GET", "/wiki/spaces/:id/search", { id: state.space.id, q: text }).catch(() => []);
        state.cm.said = `${state.hits.length} ${state.hits.length == 1 ? "page matches" : "pages match"} in this space`;
        m.redraw();
    };
    const pin = async (id: number, on: boolean) => {
        try {
            const h = await q<Home>("PUT", "/wiki/pages/:id/pin", { id }, { on });
            if (h.spaceId == state.space?.id) state.home = h;
            say(on ? "Pinned to the space home" : "Unpinned from the space home");
            m.redraw();
        } catch (e) {
            fail(e);
        }
    };
    const saveTemplate = async (id: number, title: string) => {
        const name = await WorkIqDialog.ask({ title: "Save as template", value: title });
        if (!name) return;
        try {
            await q("POST", "/wiki/pages/:id/template", { id }, { name });
            state.templates = await q<Array<SpaceTemplate>>("GET", "/wiki/spaces/:id/templates", { id: state.space!.id });
            $U.toast.open({ type: "success", message: `Template “${name}” saved in this space.` });
            say(`Template ${name} saved`);
        } catch (e) {
            fail(e);
        }
    };
    const deleteTemplate = async (t: SpaceTemplate) => {
        if (!(await WorkIqDialog.confirm({ title: "Delete template", message: `Delete the template “${t.name}”? Pages made from it stay.`, ok: "Delete", danger: true }))) return;
        try {
            await q("DELETE", "/wiki/spaces/:id/templates/:tid", { id: state.space!.id, tid: t.id });
            state.templates = state.templates.filter((x) => x.id != t.id);
            say(`Template ${t.name} deleted`);
        } catch (e) {
            fail(e);
        }
        m.redraw();
    };
    const exportPage = async (id: number, title: string, format: "pdf" | "md", subtree: boolean) => {
        try {
            const res = await fetch(`${$V.api.endpoints.root}/wiki/pages/${id}/export?format=${format}&subtree=${subtree}`, { credentials: "include" });
            if (!res.ok) throw new Error((await res.json().catch(() => null))?.message ?? res.statusText);
            const blob = await res.blob();
            const a = document.createElement("a");
            a.href = URL.createObjectURL(blob);
            a.download = `${title.replace(/[^\p{L}\p{N}\- _]+/gu, "").trim() || "page"}.${format == "pdf" ? "pdf" : "zip"}`;
            a.click();
            setTimeout(() => URL.revokeObjectURL(a.href), 2000);
            $U.toast.open({ type: "success", message: format == "pdf" ? "PDF exported." : "Markdown zip exported." });
            say("Export finished");
        } catch (e) {
            fail(e);
        }
    };
    /** Every page action, for the tree row's menu and the page's menu (the keyboard keys M and C open the same dialogs). */
    const pageActions = (id: number, title: string): Array<any> => [
        canEdit() && {
            label: isPinned(id) ? "Unpin from space home" : "Pin to space home",
            icon: "vp:i-[solar--pin-linear]",
            run: () => pin(id, !isPinned(id)),
        },
        canEdit() && { label: "Move to…", icon: "vp:i-[solar--move-to-folder-linear]", run: () => openReloc(id, false) },
        canEdit() && { label: "Copy to…", icon: "vp:i-[solar--copy-linear]", run: () => openReloc(id, true) },
        canEdit() && { label: "Save as template", icon: "vp:i-[solar--bookmark-linear]", run: () => saveTemplate(id, title) },
        "divider",
        { label: "Export as PDF", icon: "vp:i-[solar--file-download-linear]", run: () => exportPage(id, title, "pdf", true) },
        { label: "Export as Markdown (zip)", icon: "vp:i-[solar--file-download-linear]", run: () => exportPage(id, title, "md", true) },
    ];
    const relocSpaces = () => state.spaces.filter((x) => ["owner", "editor"].includes(x.role));
    const previewReloc = async () => {
        const r = state.reloc;
        if (!r) return;
        r.busy = true;
        r.error = "";
        r.preview = null;
        m.redraw();
        try {
            r.preview = await q<Preview>("POST", "/wiki/pages/:id/move-preview", { id: r.id }, {
                targetSpaceId: r.space,
                parentId: r.parent,
                copy: r.copy,
                withChildren: r.withChildren,
            });
        } catch (e: any) {
            r.error = e?.response?.message ?? "This can't be checked right now. Nothing was changed.";
        } finally {
            r.busy = false;
            m.redraw();
        }
    };
    const openReloc = async (id: number, copy: boolean) => {
        const t = state.tree.find((x) => x.id == id);
        if (!t || !state.space || !canEdit()) return;
        state.reloc = {
            id,
            title: t.title,
            copy,
            space: state.space.id,
            parent: null,
            withChildren: true,
            tree: state.tree,
            preview: null,
            busy: false,
            error: "",
        };
        state.panel = "relocate";
        m.redraw();
        await previewReloc();
    };
    const relocSpace = async (id: number) => {
        const r = state.reloc!;
        r.space = id;
        r.parent = null;
        r.tree = id == state.space?.id ? state.tree : await q<Array<TreeItem>>("GET", "/wiki/spaces/:id/tree", { id }).catch(() => []);
        await previewReloc();
    };
    const closeReloc = () => {
        const id = state.reloc?.id;
        state.reloc = null;
        state.panel = "";
        if (id) focusTree(id);
        else m.redraw();
    };
    const runReloc = async () => {
        const r = state.reloc;
        if (!r?.preview || r.busy) return;
        r.busy = true;
        r.error = "";
        m.redraw();
        const body = { targetSpaceId: r.space, parentId: r.parent, withChildren: r.withChildren, confirm: r.preview.audienceChanges };
        const pagesWord = (n: number) => `${n} ${n == 1 ? "page" : "pages"}`;
        try {
            if (r.copy) {
                const res = await q<{ pages: number; spaceName: string; pageId: number }>("POST", "/wiki/pages/:id/copy", { id: r.id }, body);
                state.reloc = null;
                state.panel = "";
                say(`Copied ${pagesWord(res.pages)} to ${res.spaceName}`);
                $U.toast.open({ type: "success", message: `Copied ${pagesWord(res.pages)} to ${res.spaceName}.` });
                await loadSpaces();
                await reloadTree();
                focusTree(res.pageId);
                go(res.pageId);
            } else {
                const res = await q<{ pages: number; spaceId: number; spaceName: string; pageId: number; tree: Array<TreeItem> }>(
                    "POST",
                    "/wiki/pages/:id/move-to",
                    { id: r.id },
                    body,
                );
                state.reloc = null;
                state.panel = "";
                say(`Moved ${pagesWord(res.pages)} to ${res.spaceName}`);
                $U.toast.open({ type: "success", message: `Moved ${pagesWord(res.pages)} to ${res.spaceName}.` });
                await loadSpaces();
                focusTree(res.pageId);
                if (res.spaceId == state.space?.id) state.tree = res.tree;
                else go(res.pageId); // the page opens in its new space, and its row takes the focus there
            }
        } catch (e: any) {
            if (state.reloc) {
                state.reloc.busy = false;
                state.reloc.error = e?.response?.message ?? "That did not work. Nothing was changed.";
            }
        }
        m.redraw();
    };
    /** Tree keys (the tree-view pattern): arrows move and open or close, Enter opens, M / C move or copy, Alt+Shift+Up/Down reorder. */
    const treeKey = async (e: KeyboardEvent) => {
        const li = e.target as HTMLElement;
        if (li.getAttribute("role") != "treeitem") return; // a key inside a button belongs to the button
        const id = Number(li.dataset.treeId);
        const t = state.tree.find((x) => x.id == id);
        if (!t) return;
        const items = [...(li.closest("[data-wiki-tree]")?.querySelectorAll<HTMLElement>('[role="treeitem"]') ?? [])];
        const i = items.indexOf(li);
        const kids = children(id);
        const open = !state.collapsed.has(id) || !!state.filter;
        const to = (el?: HTMLElement) => {
            if (!el) return;
            e.preventDefault();
            state.treeStop = Number(el.dataset.treeId);
            el.focus();
            m.redraw();
        };
        if (e.altKey && e.shiftKey && (e.key == "ArrowUp" || e.key == "ArrowDown")) {
            e.preventDefault();
            if (!canEdit()) return;
            const sibs = children(t.parentId ?? null);
            const at = sibs.findIndex((x) => x.id == id);
            const next = at + (e.key == "ArrowUp" ? -1 : 1);
            if (next < 0 || next >= sibs.length) return say(next < 0 ? `${t.title} is already first` : `${t.title} is already last`);
            try {
                await move(id, t.parentId ?? null, next);
                say(`Moved ${t.title} ${e.key == "ArrowUp" ? "up" : "down"}, position ${next + 1} of ${sibs.length}`);
                focusTree(id);
            } catch (err) {
                fail(err);
            }
            return;
        }
        if (e.ctrlKey || e.metaKey || e.altKey) return;
        switch (e.key) {
            case "ArrowDown":
                return to(items[i + 1]);
            case "ArrowUp":
                return to(items[i - 1]);
            case "Home":
                return to(items[0]);
            case "End":
                return to(items[items.length - 1]);
            case "ArrowRight":
                if (kids.length && !open) (e.preventDefault(), state.collapsed.delete(id), m.redraw());
                else if (kids.length) to(li.parentElement?.querySelector<HTMLElement>('ul [role="treeitem"]') ?? undefined);
                return;
            case "ArrowLeft":
                if (kids.length && open) (e.preventDefault(), state.collapsed.add(id), m.redraw());
                else to((li.closest('ul[role="group"]')?.previousElementSibling as HTMLElement | null) ?? undefined);
                return;
            case "Enter":
            case " ":
                e.preventDefault();
                return go(id);
            case "m":
            case "M":
                if (canEdit()) (e.preventDefault(), void openReloc(id, false));
                return;
            case "c":
            case "C":
                if (canEdit()) (e.preventDefault(), void openReloc(id, true));
                return;
        }
    };
    // ---------- private draft: autosave, who is editing, publish with merge ----------
    const unsaved = () => state.editing && (state.save == "dirty" || state.save == "saving" || state.save == "error");
    /** Closing the tab with typed text that is not yet autosaved raises the browser's own warning. */
    const warnLeave = (e: BeforeUnloadEvent) => {
        if (!unsaved()) return;
        e.preventDefault();
        e.returnValue = "";
    };
    const draftBody = () => ({
        title: state.draft.title,
        html: editor?.getHTML() ?? latestHtml,
        settings: JSON.stringify({
            type: state.draft.type,
            category: state.draft.category,
            summary: state.draft.summary,
            reviewBy: state.draft.reviewBy ? new Date(state.draft.reviewBy).toISOString() : null,
            clearReview: !state.draft.reviewBy,
        }),
        baseVersion: state.baseVersion,
    });
    const saveDraft = async () => {
        clearTimeout(autosaveTimer);
        const pageId = state.page?.id;
        if (!pageId || !state.editing) return;
        state.save = "saving";
        m.redraw();
        try {
            await q("PUT", "/wiki/pages/:id/draft", { id: pageId }, draftBody());
            // typing during the request leaves it dirty again
            if (state.save == "saving") state.save = "saved";
        } catch {
            state.save = "error";
            autosaveTimer = setTimeout(saveDraft, 5000);
        }
        m.redraw();
    };
    /** Typing (or changing a setting): the draft is sent about three seconds after the last change. */
    const touched = () => {
        if (!state.editing) return;
        state.save = "dirty";
        clearTimeout(autosaveTimer);
        autosaveTimer = setTimeout(saveDraft, 3000);
    };
    const beat = async () => {
        const id = state.page?.id;
        if (!id || !state.editing) return;
        try {
            const r = await q<Array<{ userId: number; name: string }>>("POST", "/wiki/pages/:id/editing", { id });
            state.others = r.map((x) => x.name);
            m.redraw();
        } catch {
            /* offline: the next beat tries again */
        }
    };
    /** The edit is over (published, discarded, left): timers stop and this person stops being listed. */
    const endEdit = (leave = true) => {
        clearTimeout(autosaveTimer);
        clearInterval(beatTimer);
        beatTimer = undefined;
        window.removeEventListener("beforeunload", warnLeave);
        const id = state.page?.id;
        if (state.editing && leave && id) q("DELETE", "/wiki/pages/:id/editing", { id }).catch(() => {});
        state.editing = false;
        state.save = "idle";
        state.others = [];
        state.conflicts = null;
        state.choices = {};
        state.restored = false;
    };
    const startEdit = async () => {
        const p = state.page!;
        const mine = await q<{
            baseVersion: number;
            title: string;
            html: string;
            settings?: string | null;
        } | null>("GET", "/wiki/pages/:id/draft", { id: p.id }).catch(() => null);
        state.draft = {
            title: p.title,
            type: p.type,
            category: p.category ?? "",
            summary: p.summary ?? "",
            reviewBy: p.reviewBy?.slice(0, 10) ?? "",
        };
        state.editContent = p.contentHtml;
        latestHtml = p.contentHtml;
        state.baseVersion = p.version;
        state.restored = false;
        state.conflicts = null;
        state.choices = {};
        if (mine) {
            // a draft came back (reload, closed tab): its text, title and settings, started from the version it was made on
            state.draft.title = mine.title;
            try {
                const s = JSON.parse(mine.settings ?? "{}");
                state.draft.type = s.type ?? state.draft.type;
                state.draft.category = s.category ?? state.draft.category;
                state.draft.summary = s.summary ?? state.draft.summary;
                state.draft.reviewBy = s.reviewBy ? String(s.reviewBy).slice(0, 10) : "";
            } catch {
                /* settings stay as published */
            }
            state.editContent = mine.html;
            latestHtml = mine.html;
            state.baseVersion = mine.baseVersion;
            state.restored = true;
        }
        state.save = mine ? "saved" : "idle";
        state.editing = true;
        window.addEventListener("beforeunload", warnLeave);
        clearInterval(beatTimer);
        beatTimer = setInterval(beat, 10000);
        beat();
        m.redraw();
    };
    const discard = async () => {
        const p = state.page!;
        if (!(await WorkIqDialog.confirm({ title: $L.l14146, message: $L.l14158, ok: $L.l14146, danger: true }))) return;
        clearTimeout(autosaveTimer);
        await q("DELETE", "/wiki/pages/:id/draft", { id: p.id });
        endEdit();
        m.redraw();
    };
    /** Sends the draft (so nothing typed is lost), then publishes it; overlapping changes open the conflict screen. */
    const save = async () => {
        const p = state.page!;
        if (state.publishing) return;
        state.publishing = true;
        try {
            if (!state.conflicts) await saveDraft(); // while settling conflicts the draft is already saved
            if (state.save == "error") return;
            const r = await q<{
                status: "published" | "merged" | "conflicts";
                page?: Page;
                conflicts?: Array<{ id: string; baseHtml: string; mineHtml: string; theirsHtml: string }>;
            }>("POST", "/wiki/pages/:id/draft/publish", { id: p.id }, { resolutions: state.conflicts ? state.choices : null });
            if (r.status == "conflicts") {
                // the editor leaves the page while conflicts are settled; "Back to editing" brings the same text back
                state.editContent = editor?.getHTML() ?? latestHtml;
                state.conflicts = r.conflicts ?? [];
                state.choices = {};
                return;
            }
            state.page = r.page!;
            endEdit(false);
            await reloadTree();
            await loadComments();
            $U.toast.open({ type: "success", message: r.status == "merged" ? $L.l14149 : $L.l1989 });
        } finally {
            state.publishing = false;
            m.redraw();
        }
    };
    const verify = async (on: boolean) => {
        state.page = await q<Page>("PUT", "/wiki/pages/:id/verify", { id: state.page!.id }, { on });
        await reloadTree();
    };
    const remove = async () => {
        if (!(await WorkIqDialog.confirm({ title: $L.l1973, message: $L.l2309, ok: $L.l1973, danger: true }))) return;
        const p = state.page!;
        await q("DELETE", "/wiki/pages/:id", { id: p.id });
        await reloadTree();
        p.parentId ? go(p.parentId) : m.route.set("/workiq/wiki", { space: p.spaceId });
    };
    const move = async (id: number, parentId: number | null, position: number) => {
        state.tree = await q<Array<TreeItem>>("PUT", "/wiki/pages/:id/move", { id }, { parentId, position });
        m.redraw();
    };
    const showVersions = async () => {
        state.panel = "versions";
        state.versions = await q("GET", "/wiki/pages/:id/versions", { id: state.page!.id });
        m.redraw();
    };
    const restore = async (v: number) => {
        state.page = await q<Page>("POST", "/wiki/pages/:id/versions/:v/restore", { id: state.page!.id, v });
        await showVersions();
    };
    const showMembers = async () => {
        state.panel = "members";
        state.members = await q("GET", "/wiki/spaces/:id/members", { id: state.space!.id });
        m.redraw();
    };
    const clearSearch = (e: Event) => {
        state.people = [];
        state.groups = [];
        const input = (e.currentTarget as HTMLElement).closest("div")?.querySelector("input");
        if (input) input.value = "";
    };
    /** Adds, changes or (role null) removes a person, or with groupRoleId a role used as a group. */
    const setMember = async (userId: number, role: string | null, groupRoleId?: number | null) => {
        state.members = await q(
            "PUT",
            "/wiki/spaces/:id/members",
            { id: state.space!.id },
            { userId, role, groupRoleId: groupRoleId ?? null },
        );
        m.redraw();
    };
    const saveSpace = async (id?: number) => {
        const d = state.spaceDraft;
        const s = await q<Space>(
            id ? "PUT" : "POST",
            id ? "/wiki/spaces/:id" : "/wiki/spaces",
            id ? { id } : undefined,
            d,
        );
        state.panel = "";
        await loadSpaces();
        id ? await openSpace(id) : m.route.set("/workiq/wiki", { space: s.id });
        m.redraw();
    };
    /** Space settings → Archive (owners and admins): hidden from every list, search and PulseIQ (DELETE archives it). */
    const archiveSpace = async () => {
        const sp = state.space;
        if (!sp) return;
        const ok = await WorkIqDialog.confirm({
            title: $L.l6400,
            message: $L.l6401.replace("%name%", sp.name),
            ok: $L.l6400,
            danger: true,
        });
        if (!ok) return;
        await q("DELETE", "/wiki/spaces/:id", { id: sp.id });
        state.panel = "";
        state.space = null;
        state.page = null;
        state.tree = [];
        await loadSpaces();
        $U.toast.open({ type: "success", message: $L.l6402 });
        m.route.set("/workiq/wiki");
    };
    /** PulseIQ's reply as page HTML: replies that slipped into markdown ("- item", "## Heading") become real lists and headings */
    const toWikiHtml = (reply: string) => {
        const t = (reply ?? "").trim().replace(/^```(?:html|markdown|md)?\s*|```$/g, "");
        const looksMarkdown = !/<(p|h[1-6]|ul|ol|li|table|div)\b/i.test(t) || /^\s*(?:[-*]\s|#{1,3}\s|\d+\.\s)/m.test(stripTags(t));
        return dashLists(looksMarkdown ? (marked.parse(t.replace(/<\/?p>/gi, "\n")) as string) : t);
    };
    /** runs of <p>- item</p> (pasted markdown) shown as a real bulleted list */
    const dashLists = (html: string) =>
        html.replace(/(?:<p>\s*[-•*]\s+[\s\S]*?<\/p>\s*){2,}/g, (run) =>
            "<ul>" + [...run.matchAll(/<p>\s*[-•*]\s+([\s\S]*?)<\/p>/g)].map((x) => `<li>${x[1]}</li>`).join("") + "</ul>");
    /** PulseIQ as a co-author: writes at the cursor (or replaces the selected text), in the wiki's style */
    const askPulse = async (ask?: string) => {
        const prompt = (ask ?? state.pulse).trim();
        if (!prompt || !state.page) return;
        if (!state.editing) {
            startEdit();
            for (let i = 0; i < 40 && !editor; i++) await new Promise((r) => setTimeout(r, 100));
        }
        const ed = editor;
        if (!ed) return;
        const { from, to } = ed.state.selection;
        const scoped = from < to && state.onlySel;
        const selection = scoped ? ed.state.doc.textBetween(from, to, "\n") : "";
        state.pulsing = true;
        state.aiLog.unshift({ ask: prompt, status: "busy" });
        m.redraw();
        try {
            const r = await q<{ html: string }>(
                "POST",
                "/wiki/pages/:id/assist",
                { id: state.page.id },
                {
                    prompt: selection
                        ? `${prompt}\n\nThe reply replaces this selected text, so give only its new version:\n"""${selection}"""`
                        : prompt,
                    html: ed.getHTML(),
                },
            );
            // not scoped to the selection: write after it instead of replacing it
            (scoped || from == to ? ed.chain().focus() : ed.chain().focus().setTextSelection(to))
                .insertContent(toWikiHtml(r.html))
                .run();
            state.aiLog[0]!.status = "done";
            if (!ask) state.pulse = "";
        } catch (e: any) {
            // it used to spin forever on a failed request
            state.aiLog[0]!.status = "error";
            state.aiLog[0]!.summary = e?.response?.message ?? e?.message ?? "";
        } finally {
            state.pulsing = false;
            m.redraw();
        }
    };
    const copyLink = async () => {
        await navigator.clipboard.writeText(location.href.split("?")[0]!).catch(() => undefined);
        $U.toast.open({ type: "success", message: $L.l2001 });
    };

    // ---------- tree ----------
    const children = (parent: number | null) =>
        state.tree.filter((t) => (t.parentId ?? null) == parent).sort((a, b) => a.order - b.order);
    const matches = (t: TreeItem): boolean =>
        !state.filter || t.title.toLowerCase().includes(state.filter.toLowerCase()) || children(t.id).some(matches);
    /** Exactly one row is in the tab order (roving tabindex): the last focused row, else the open page, else the first. */
    const fixTabStop = () => {
        const ids: Array<number> = [];
        const walk = (p: number | null) =>
            children(p)
                .filter(matches)
                .forEach((t) => {
                    ids.push(t.id);
                    if (!state.collapsed.has(t.id) || state.filter) walk(t.id);
                });
        walk(null);
        if (!ids.includes(state.treeStop)) state.treeStop = (state.page && ids.includes(state.page.id) ? state.page.id : ids[0]) ?? 0;
        return null;
    };
    const node = (t: TreeItem, depth: number): m.Children => {
        const kids = children(t.id),
            open = !state.collapsed.has(t.id) || !!state.filter;
        if (!matches(t)) return null;
        return (
            <li role="none">
                <div
                    role="treeitem"
                    data-tree-id={t.id}
                    aria-label={`${t.title}${t.verified ? ", verified" : ""}${t.stale ? ", due for review" : ""}`}
                    aria-level={depth + 1}
                    aria-expanded={kids.length ? open : undefined}
                    aria-selected={state.page?.id == t.id}
                    tabindex={state.treeStop == t.id ? 0 : -1}
                    onfocus={(e: FocusEvent) => {
                        if (e.target == e.currentTarget) state.treeStop = t.id;
                    }}
                    data-tree-row
                    data-active={state.page?.id == t.id}
                    data-drop={!!state.dragging && state.dragging != t.id}
                    style={{ paddingLeft: `${0.5 + depth * 0.9}rem` }}
                    draggable={canEdit()}
                    ondragstart={(e: DragEvent) => (
                        (state.dragging = t.id),
                        e.dataTransfer?.setData("text/plain", String(t.id))
                    )}
                    ondragend={() => (state.dragging = 0)}
                    ondragover={(e: DragEvent) => state.dragging && state.dragging != t.id && e.preventDefault()}
                    ondrop={(e: DragEvent) => {
                        e.preventDefault();
                        const id = state.dragging;
                        state.dragging = 0;
                        // drop on the upper half: before this page; lower half: inside it
                        const r = (e.currentTarget as HTMLElement).getBoundingClientRect();
                        if (e.clientY < r.top + r.height / 2) move(id, t.parentId ?? null, t.order);
                        else move(id, t.id, kids.length);
                    }}
                    onclick={(e: Event) => {
                        if (!(e.target as HTMLElement).closest("button")) go(t.id);
                    }}
                >
                    {kids.length ? (
                        <button
                            type="button"
                            data-twisty
                            aria-label={open ? `Collapse ${t.title}` : `Expand ${t.title}`}
                            tabindex={-1}
                            onclick={(e: Event) => (
                                e.stopPropagation(),
                                state.collapsed.has(t.id) ? state.collapsed.delete(t.id) : state.collapsed.add(t.id)
                            )}
                        >
                            <i
                                class={
                                    open
                                        ? "vp:i-[solar--alt-arrow-down-linear]"
                                        : "vp:i-[solar--alt-arrow-right-linear]"
                                }
                            />
                        </button>
                    ) : (
                        <span data-twisty />
                    )}
                    <i class={typeIcon(t.type)} />
                    <span class="vp:grow vp:truncate">{t.title}</span>
                    {t.verified && <i class="vp:i-[solar--verified-check-bold] vp:text-success" title={$L.l2310} />}
                    {t.stale && <i class="vp:i-[solar--danger-triangle-linear] vp:text-warning" title={$L.l2311} />}
                    {canEdit() && (
                        <button
                            type="button"
                            data-add
                            title={$L.l2312}
                            aria-label={`${$L.l2312}: ${t.title}`}
                            tabindex={state.treeStop == t.id ? 0 : -1}
                            onclick={(e: Event) => (
                                e.stopPropagation(),
                                (state.newParent = t.id),
                                (state.panel = "templates")
                            )}
                        >
                            <i class="vp:i-[solar--add-circle-linear]" />
                        </button>
                    )}
                    {m(FloatingPopper, {
                        options: { placement: "bottom-end" },
                        anchor: (
                            <button
                                type="button"
                                data-row-menu
                                aria-label={`Actions for ${t.title}`}
                                title="Actions"
                                tabindex={state.treeStop == t.id ? 0 : -1}
                            >
                                <i class="vp:i-[solar--menu-dots-bold] vp:rotate-90" aria-hidden="true" />
                            </button>
                        ),
                        content: (close: () => void) =>
                            m(WorkIqMenu, { close, flip: true, items: pageActions(t.id, t.title) }),
                    })}
                </div>
                {open && kids.length > 0 && <ul role="group">{kids.map((k) => node(k, depth + 1))}</ul>}
            </li>
        );
    };

    // ---------- page pieces ----------
    const toc = () => {
        const html = state.page?.contentHtml ?? "";
        return [...html.matchAll(/<(h2|h3)[^>]*>(.*?)<\/\1>/gi)].map((x, i) => ({
            level: x[1]!.toLowerCase(),
            text: stripTags(x[2]),
            i,
        }));
    };
    const withAnchors = (html: string) => {
        let i = 0;
        return dashLists(html).replace(/<(h2|h3)([^>]*)>/gi, (_, t, a) => `<${t}${a} id="wiki-h-${i++}">`);
    };
    const card = (t: TreeItem, label?: string) => (
        <a data-page-card onclick={() => go(t.id)}>
            {label && <small>{label}</small>}
            <span>
                <i class={typeIcon(t.type)} /> {t.title}
                {t.verified && <i class="vp:i-[solar--verified-check-bold] vp:text-success" />}
            </span>
        </a>
    );

    const sidePanel = () => {
        if (state.panel == "suggestions" && state.page)
            return m(SuggestionsPanel, {
                list: state.sg.list,
                onOpen: (id: string) => {
                    resetSuggest();
                    state.sg.review = id;
                },
                onClose: () => (state.panel = ""),
            });
        if (state.panel == "comments" && state.page)
            return m(WikiComments, {
                pageId: state.page.id,
                threads: state.cm.threads,
                reload: loadComments,
                anchor: () => state.cm.anchor,
                compose: state.cm.compose,
                active: state.cm.active,
                setActive: (id: string) => (state.cm.active = id),
                jump: jumpTo,
                close: () => ((state.panel = ""), (state.cm.compose = 0)),
            });
        if (state.panel == "ai") {
            const title = state.page?.title ?? "this page";
            const starts: Array<[string, string, string]> = [
                ["solar--document-add-linear", "Draft this page", `Draft the page "${title}" for the team: purpose, the main sections with headings, steps as a numbered list, and who owns it. Use the data products and definitions the page links to.`],
                ["solar--pen-linear", "Continue writing", "Continue the page from my cursor: the next section it needs, in the same voice."],
                ["solar--magic-stick-3-linear", "Improve the selection", "Rewrite the selected text so it is clearer and shorter, keeping its meaning and structure."],
                ["solar--checklist-minimalistic-linear", "Turn into steps", "Turn the selected text into a numbered list of steps, one action per step."],
                ["solar--notes-linear", "Summarize at the top", "Write a two-sentence summary of this page: what it is for and who it helps."],
                ["solar--list-check-linear", "Suggest an outline", "Suggest the headings this page should have, as a short outline with one line under each."],
            ];
            return m(AssistantPanel, {
                context: $L.l6354,
                onClose: () => (state.panel = ""),
                intro: $L.l6359,
                suggestions: starts.map(([icon, label, ask]) => ({
                    icon: `vp:i-[${icon}]`,
                    label,
                    disabled: state.pulsing,
                    onclick: () => askPulse(ask),
                })),
                log: state.aiLog.slice(0, 6),
                composer: {
                    value: state.pulse,
                    onInput: (v) => (state.pulse = v),
                    onSend: () => askPulse(),
                    busy: state.pulsing,
                    placeholder: $L.l6358,
                    selection: state.hasSel
                        ? { label: $L.l6352, on: state.onlySel, toggle: () => (state.onlySel = !state.onlySel) }
                        : null,
                },
            });
        }
        if (state.panel == "relocate" && state.reloc) return relocPanel();
        if (state.panel == "templates")
            return (
                <aside data-wiki-panel>
                    <header>
                        <b>{$L.l2313}</b>
                        <button type="button" onclick={() => (state.panel = "")}>
                            <i class="vp:i-[solar--close-circle-linear]" />
                        </button>
                    </header>
                    <div data-template-list>
                        {state.templates.length > 0 && <b data-space-templates-title>This space's templates</b>}
                        {state.templates.map((t) => (
                            <div data-space-template style={{ display: "flex", alignItems: "center", gap: "0.25rem" }}>
                                <button
                                    type="button"
                                    class="vp:grow"
                                    data-space-template-use
                                    onclick={() =>
                                        newPage({
                                            id: `space-${t.id}`,
                                            title: t.name,
                                            type: "guide",
                                            html: t.html,
                                            icon: "vp:i-[solar--bookmark-linear]",
                                        })
                                    }
                                >
                                    <i class="vp:i-[solar--bookmark-linear]" aria-hidden="true" />
                                    <span>
                                        {t.name}
                                        {t.description && <small class="vp:block vp:opacity-70">{t.description}</small>}
                                    </span>
                                </button>
                                {canManage() && (
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-ghost vp:btn-xs vp:btn-circle"
                                        aria-label={`Delete template ${t.name}`}
                                        onclick={() => deleteTemplate(t)}
                                    >
                                        <i class="vp:i-[solar--trash-bin-trash-linear]" aria-hidden="true" />
                                    </button>
                                )}
                            </div>
                        ))}
                        {state.templates.length > 0 && <b data-space-templates-title>Starting points</b>}
                        {TEMPLATES.map((t) => (
                            <button type="button" onclick={() => newPage(t)}>
                                <i class={t.icon} />
                                {t.title}
                            </button>
                        ))}
                    </div>
                </aside>
            );
        if (state.panel == "versions")
            return (
                <aside data-wiki-panel>
                    <header>
                        <b>{$L.l2140}</b>
                        <button type="button" onclick={() => (state.panel = "")}>
                            <i class="vp:i-[solar--close-circle-linear]" />
                        </button>
                    </header>
                    <div data-sg-compare-bar class="vp:flex vp:items-center vp:gap-2 vp:px-3">
                        <button
                            type="button"
                            class="vp:btn vp:rounded-full vp:btn-primary vp:btn-xs"
                            data-sg-compare
                            disabled={state.sg.pick.length != 2}
                            onclick={() => {
                                const [a, b] = [...state.sg.pick].sort((x, y) => x - y);
                                resetSuggest();
                                state.sg.compare = { from: a!, to: b! };
                            }}
                        >
                            Compare
                        </button>
                        <small>{state.sg.pick.length == 2 ? "Two versions chosen" : "Tick two versions to compare"}</small>
                    </div>
                    <ol>
                        {state.versions.map((v) => (
                            <li data-current={v.current}>
                                <input
                                    type="checkbox"
                                    data-sg-pick
                                    aria-label={`Compare version ${v.version}`}
                                    checked={state.sg.pick.includes(v.version)}
                                    disabled={state.sg.pick.length >= 2 && !state.sg.pick.includes(v.version)}
                                    onchange={(e: Event) => {
                                        const on = (e.target as HTMLInputElement).checked;
                                        state.sg.pick = on ? [...state.sg.pick, v.version].slice(-2) : state.sg.pick.filter((x) => x != v.version);
                                    }}
                                />
                                <span class="vp:grid vp:grow">
                                    <b>
                                        {$L.l2087} {v.version} {v.current && <em>{$L.l2236}</em>}
                                    </b>
                                    <small>
                                        {utc(v.createdDate).toLocaleString([], { dateStyle: "medium", timeStyle: "short" })} · {v.by || "—"}{" "}
                                        {v.note && v.note != "saved" ? `· ${v.note}` : ""}
                                    </small>
                                </span>
                                {!v.current && canEdit() && (
                                    <button
                                        type="button"
                                        class="vp:btn vp:rounded-full vp:btn-outline vp:btn-xs"
                                        onclick={() => restore(v.version)}
                                    >
                                        {$L.l1972}
                                    </button>
                                )}
                            </li>
                        ))}
                    </ol>
                </aside>
            );
        if (state.panel == "import" && state.space)
            return (
                <aside data-wiki-panel data-import-panel aria-label="Import pages">
                    <header>
                        <b>Import pages</b>
                        <button type="button" aria-label="Close" onclick={() => (state.panel = "")}>
                            <i class="vp:i-[solar--close-circle-linear]" />
                        </button>
                    </header>
                    {m(WikiImport, {
                        spaceId: state.space.id,
                        canUndoAny: canManage(),
                        onChanged: async () => {
                            await loadSpaces();
                            await reloadTree();
                            m.redraw();
                        },
                        onClose: () => (state.panel = ""),
                    })}
                </aside>
            );
        if (state.panel == "members" && state.space)
            return (
                <aside data-wiki-panel>
                    <header>
                        <b>{$L.l2314}</b>
                        <button type="button" onclick={() => (state.panel = "")}>
                            <i class="vp:i-[solar--close-circle-linear]" />
                        </button>
                    </header>
                    <p class="vp:px-4 vp:text-xs vp:opacity-70">
                        {state.space.visibility == "company" ? $L.l2315 : $L.l2316}
                    </p>
                    {canManage() && (
                        <div class="vp:grid vp:gap-1 vp:px-4">
                            <input
                                class="vp:input vp:w-full vp:input-sm"
                                placeholder={$L.l2442}
                                oninput={async (e: Event) => {
                                    const v = (e.target as HTMLInputElement).value;
                                    [state.people, state.groups] = v
                                        ? await Promise.all([
                                              WorkIq.api.people(v).catch(() => []),
                                              q<Array<Group>>("GET", "/wiki/groups", { q: v }).catch(() => []),
                                          ])
                                        : [[], []];
                                    m.redraw();
                                }}
                            />
                            {state.groups
                                .filter((g) => !state.members.some((x) => x.kind == "group" && x.groupId == g.id))
                                .map((g) => (
                                    <button
                                        type="button"
                                        class="vp:btn vp:justify-start vp:btn-ghost vp:btn-sm"
                                        data-group-suggestion
                                        onclick={(e: Event) => (clearSearch(e), setMember(0, "viewer", g.id))}
                                    >
                                        <span data-avatar data-group>
                                            <i class="vp:i-[solar--users-group-rounded-bold]" />
                                        </span>
                                        <span class="vp:grow vp:text-left">{g.name}</span>
                                        <small class="vp:opacity-60">
                                            {$L.l2440} · {g.people} {g.people == 1 ? $L.l2443 : $L.l2441}
                                        </small>
                                    </button>
                                ))}
                            {state.people
                                .filter((p) => !state.members.some((x) => x.userId == p.id))
                                .map((p) => (
                                    <button
                                        type="button"
                                        class="vp:btn vp:justify-start vp:btn-ghost vp:btn-sm"
                                        onclick={(e: Event) => (clearSearch(e), setMember(p.id, "editor"))}
                                    >
                                        <span data-avatar>{initials(p.name)}</span> {p.name}
                                    </button>
                                ))}
                        </div>
                    )}
                    <ol>
                        {state.members.map((x) => (
                            <li data-member-kind={x.kind ?? "user"}>
                                {x.kind == "group" ? (
                                    <span data-avatar data-group>
                                        <i class="vp:i-[solar--users-group-rounded-bold]" />
                                    </span>
                                ) : (
                                    <span data-avatar>{initials(x.name)}</span>
                                )}
                                <span class="vp:grid vp:min-w-0 vp:grow">
                                    <b class="vp:truncate">{x.name}</b>
                                    <small class="vp:truncate">
                                        {x.kind == "group"
                                            ? `${$L.l2440} · ${x.people ?? 0} ${x.people == 1 ? $L.l2443 : $L.l2441}`
                                            : x.email}
                                    </small>
                                </span>
                                {canManage() && x.role != "owner" ? (
                                    <select
                                        class="vp:select vp:w-auto vp:select-xs"
                                        onchange={(e: Event) =>
                                            setMember(
                                                x.userId,
                                                (e.target as HTMLSelectElement).value || null,
                                                x.kind == "group" ? x.groupId : null,
                                            )
                                        }
                                    >
                                        {(x.kind == "group" ? ["editor", "viewer"] : ["owner", "editor", "viewer"]).map(
                                            (r) => (
                                                <option value={r} selected={x.role == r}>
                                                    {r == "owner" ? $L.l2040 : r == "editor" ? $L.l1999 : $L.l1997}
                                                </option>
                                            ),
                                        )}
                                        <option value="">{$L.l2046}</option>
                                    </select>
                                ) : (
                                    <small>
                                        {x.role == "owner" ? $L.l2040 : x.role == "editor" ? $L.l1999 : $L.l1997}
                                    </small>
                                )}
                            </li>
                        ))}
                    </ol>
                </aside>
            );
        if (state.panel == "space")
            return (
                <aside data-wiki-panel>
                    <header>
                        <b>{state.editingSpace ? $L.l2317 : $L.l2318}</b>
                        <button type="button" onclick={() => (state.panel = "")}>
                            <i class="vp:i-[solar--close-circle-linear]" />
                        </button>
                    </header>
                    <div class="vp:grid vp:gap-3 vp:px-4">
                        <input
                            class="vp:input vp:w-full vp:input-sm"
                            placeholder={$L.l1964}
                            value={state.spaceDraft.name}
                            oninput={(e: Event) => (state.spaceDraft.name = (e.target as HTMLInputElement).value)}
                        />
                        <textarea
                            class="vp:textarea vp:w-full vp:textarea-sm"
                            rows={3}
                            placeholder={$L.l2319}
                            value={state.spaceDraft.description}
                            oninput={(e: Event) =>
                                (state.spaceDraft.description = (e.target as HTMLTextAreaElement).value)
                            }
                        />
                        <div class="vp:flex vp:gap-2">
                            {["#5B8DEF", "#22A06B", "#E2B203", "#F87168", "#9F8FEF", "#2898BD", "#36454F"].map((c) => (
                                <button
                                    type="button"
                                    data-swatch
                                    data-on={state.spaceDraft.color == c}
                                    style={{ background: c }}
                                    onclick={() => (state.spaceDraft.color = c)}
                                />
                            ))}
                        </div>
                        <select
                            class="vp:select vp:w-full vp:select-sm"
                            onchange={(e: Event) =>
                                (state.spaceDraft.visibility = (e.target as HTMLSelectElement).value)
                            }
                        >
                            <option value="company" selected={state.spaceDraft.visibility == "company"}>
                                {$L.l2320}
                            </option>
                            <option value="restricted" selected={state.spaceDraft.visibility == "restricted"}>
                                {$L.l2321}
                            </option>
                        </select>
                        <button
                            type="button"
                            class="vp:btn vp:rounded-full vp:btn-primary vp:btn-sm"
                            disabled={!state.spaceDraft.name.trim()}
                            onclick={() => saveSpace(state.editingSpace && state.space ? state.space.id : undefined)}
                        >
                            {$L.l047}
                        </button>
                        {state.editingSpace && state.space && canManage() && (
                            <button
                                type="button"
                                data-wiki-archive-space
                                class="vp:btn vp:rounded-full vp:btn-ghost vp:btn-sm vp:text-error"
                                onclick={archiveSpace}
                            >
                                <i class="vp:i-[solar--archive-linear]" />
                                {$L.l6400}
                            </button>
                        )}
                    </div>
                </aside>
            );
        return null;
    };

    /** "Move to…" and "Copy to…": rights are checked on both spaces by the server; the preview says who gains and loses access. */
    const relocPanel = () => {
        const r = state.reloc!;
        const pv = r.preview;
        const word = r.copy ? "Copy" : "Move";
        // a page can't go under itself or its own pages
        const banned = new Set<number>();
        if (r.space == state.space?.id) {
            const walk = (id: number) => (banned.add(id), children(id).forEach((k) => walk(k.id)));
            walk(r.id);
        }
        const people = (a: Array<Audience>) => a.reduce((n, g) => n + g.people, 0);
        return (
            <aside
                data-wiki-panel
                data-reloc-panel
                role="dialog"
                aria-labelledby="wiki-reloc-title"
                onkeydown={(e: KeyboardEvent) => {
                    if (e.key == "Escape") closeReloc();
                }}
            >
                <header>
                    <b id="wiki-reloc-title">
                        {word} “{r.title}” to…
                    </b>
                    <button type="button" aria-label="Close" onclick={closeReloc}>
                        <i class="vp:i-[solar--close-circle-linear]" aria-hidden="true" />
                    </button>
                </header>
                <div data-reloc>
                    <label>
                        <span>Space</span>
                        <select
                            data-reloc-space
                            oncreate={({ dom }: { dom: Element }) => (dom as HTMLElement).focus()}
                            onchange={(e: Event) => relocSpace(Number((e.target as HTMLSelectElement).value))}
                        >
                            {relocSpaces().map((s) => (
                                <option value={String(s.id)} selected={s.id == r.space}>
                                    {s.name}
                                </option>
                            ))}
                        </select>
                    </label>
                    <label>
                        <span>Place under</span>
                        <select
                            data-reloc-parent
                            onchange={(e: Event) => {
                                const v = (e.target as HTMLSelectElement).value;
                                r.parent = v ? Number(v) : null;
                                void previewReloc();
                            }}
                        >
                            <option value="" selected={r.parent == null}>
                                Top level of the space
                            </option>
                            {r.tree
                                .filter((t) => !banned.has(t.id))
                                .map((t) => (
                                    <option value={String(t.id)} selected={r.parent == t.id}>
                                        {t.title}
                                    </option>
                                ))}
                        </select>
                    </label>
                    {r.copy && (
                        <label style={{ display: "flex", alignItems: "center", gap: "0.5rem" }}>
                            <input
                                type="checkbox"
                                checked={r.withChildren}
                                onchange={(e: Event) => {
                                    r.withChildren = (e.target as HTMLInputElement).checked;
                                    void previewReloc();
                                }}
                            />
                            <span>Include the pages below it</span>
                        </label>
                    )}
                    <div data-reloc-preview aria-live="polite">
                        {r.busy && !pv && <p>Checking who can read the pages…</p>}
                        {r.error && (
                            <p role="alert" data-reloc-error>
                                {r.error}
                            </p>
                        )}
                        {pv && (
                            <>
                                <p>
                                    <b>{countWord(pv.pages, "page", "pages")}</b> {r.copy ? "will be copied" : "will move"} from {pv.sourceSpace}
                                    {pv.sameSpace ? "" : ` to ${pv.targetSpace}`}.
                                </p>
                                {pv.audienceChanges ? (
                                    <div data-reloc-warn data-audience-changes>
                                        <b>Who can read these pages changes</b>
                                        <ul>
                                            {pv.gain.length > 0 && (
                                                <li data-gain>
                                                    {countWord(people(pv.gain), "person gains", "people gain")} access ({audienceText(pv.gain)})
                                                </li>
                                            )}
                                            {pv.lose.length > 0 && (
                                                <li data-lose>
                                                    {countWord(people(pv.lose), "person loses", "people lose")} access ({audienceText(pv.lose)})
                                                    {r.copy ? " to the copy" : ""}
                                                </li>
                                            )}
                                        </ul>
                                    </div>
                                ) : (
                                    <p>Nobody gains or loses access.</p>
                                )}
                                {pv.dataBlockPages > 0 && (
                                    <p>
                                        {countWord(pv.dataBlockPages, "page has", "pages have")} live data blocks. Each reader sees the data their own access allows.
                                    </p>
                                )}
                                {!r.copy && pv.linkedFrom > 0 && (
                                    <p>Links from {countWord(pv.linkedFrom, "other page", "other pages")} keep working.</p>
                                )}
                                {r.copy && <p>The copy has no comments, is not verified and starts at version 1.</p>}
                            </>
                        )}
                    </div>
                    <footer>
                        <button type="button" class="vp:btn vp:btn-ghost vp:btn-sm" data-reloc-cancel onclick={closeReloc}>
                            Cancel
                        </button>
                        <button
                            type="button"
                            class="vp:btn vp:btn-primary vp:btn-sm"
                            data-reloc-go
                            disabled={!pv || r.busy || !!r.error}
                            onclick={runReloc}
                        >
                            {pv?.audienceChanges ? `${word} anyway` : word}
                        </button>
                    </footer>
                </div>
            </aside>
        );
    };

    const homeList = (key: string, title: string, items: Array<HomeItem>, hint: string, kind: "updated" | "review" | "none") => (
        <section aria-labelledby={`wiki-home-${key}`} data-home-section={key}>
            <h2 id={`wiki-home-${key}`}>{title}</h2>
            {items.length == 0 ? (
                <p data-hint>{hint}</p>
            ) : (
                <ul>
                    {items.map((it) => (
                        <li>
                            {m(m.route.Link, { href: `/workiq/wiki/page/${it.id}` }, it.title)}
                            {kind == "updated" && <small>{new Date(it.updatedDate).toLocaleDateString()}</small>}
                            {kind == "review" && it.reviewBy && (
                                <small>
                                    {it.stale ? "overdue since " : "due "}
                                    {new Date(it.reviewBy).toLocaleDateString()}
                                </small>
                            )}
                            {key == "pinned" && state.home?.canPin && (
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-ghost vp:btn-xs"
                                    aria-label={`Unpin ${it.title}`}
                                    onclick={() => pin(it.id, false)}
                                >
                                    Unpin
                                </button>
                            )}
                        </li>
                    ))}
                </ul>
            )}
        </section>
    );

    /** A space opens here: pinned pages, recently updated, due for review, my drafts, and a search inside the space. */
    const spaceHome = () => {
        const s = state.space!;
        const h = state.home;
        return (
            <div data-space-home>
                <header>
                    <h1>{s.name}</h1>
                    {s.description && <p class="vp:opacity-70">{s.description}</p>}
                </header>
                <form
                    data-home-search
                    role="search"
                    onsubmit={(e: Event) => {
                        e.preventDefault();
                        void searchHome();
                    }}
                >
                    <i class="vp:i-[solar--magnifer-linear]" aria-hidden="true" />
                    <input
                        type="search"
                        aria-label="Search this space"
                        placeholder="Search this space"
                        value={state.homeQ}
                        oninput={(e: Event) => {
                            state.homeQ = (e.target as HTMLInputElement).value;
                            if (state.homeQ.trim().length < 2) state.hits = null;
                        }}
                    />
                    <button type="submit" class="vp:btn vp:btn-ghost vp:btn-sm">
                        Search
                    </button>
                </form>
                {state.hits && (
                    <section data-search-hits aria-labelledby="wiki-home-hits">
                        <h2 id="wiki-home-hits">Search results</h2>
                        {state.hits.length == 0 ? (
                            <p data-hint>No page in this space matches “{state.homeQ.trim()}”.</p>
                        ) : (
                            <ul>
                                {state.hits.map((hit) => (
                                    <li>
                                        {m(m.route.Link, { href: `/workiq/wiki/page/${hit.id}` }, hit.title)}
                                        <span data-snippet>{m.trust(hit.snippetHtml)}</span>
                                    </li>
                                ))}
                            </ul>
                        )}
                    </section>
                )}
                {h ? (
                    <div data-home-sections>
                        {homeList("pinned", "Pinned", h.pinned, h.canPin ? "Nothing is pinned yet. Use a page's menu to pin it here." : "Nothing is pinned in this space.", "none")}
                        {homeList("recent", "Recently updated", h.recent, "No pages yet.", "updated")}
                        {homeList("due", "Due for review", h.due, "Nothing is due for review.", "review")}
                        {homeList("drafts", "My drafts", h.drafts, "You have no drafts in this space.", "updated")}
                    </div>
                ) : (
                    <div class="vp:h-40 vp:skeleton vp:rounded-xl" />
                )}
            </div>
        );
    };

    const spacesHome = () => (
        <div data-wiki-home>
            <header>
                <div>
                    <h1>{$L.l2322}</h1>
                    <p>{$L.l2323}</p>
                </div>
                <button
                    type="button"
                    class="vp:btn vp:rounded-full vp:btn-primary"
                    hidden={!WorkIq.can("workiqWikiSpaceCreate")}
                    onclick={() => (
                        (state.spaceDraft = { name: "", description: "", color: "#5B8DEF", visibility: "company" }),
                        (state.editingSpace = false),
                        (state.panel = "space")
                    )}
                >
                    <i class="vp:i-[solar--add-circle-linear]" />
                    {$L.l2318}
                </button>
            </header>
            {!state.spaces.length ? (
                <div data-workiq-empty>
                    <i class="vp:i-[solar--book-bookmark-bold-duotone]" />
                    <b>{$L.l2324}</b>
                </div>
            ) : (
                <div data-space-cards>
                    {state.spaces.map((s) => (
                        <a onclick={() => m.route.set("/workiq/wiki", { space: s.id })}>
                            <span data-space-icon style={{ background: `${s.color}22`, color: s.color }}>
                                <i class="vp:i-[solar--book-bookmark-bold-duotone]" />
                            </span>
                            <b>{s.name}</b>
                            <small>{s.description}</small>
                            <footer>
                                <span>
                                    {s.pages} {$L.l2325}
                                </span>
                                <span>
                                    <i
                                        class={
                                            s.visibility == "company"
                                                ? "vp:i-[solar--buildings-2-linear]"
                                                : "vp:i-[solar--lock-keyhole-linear]"
                                        }
                                    />{" "}
                                    {s.visibility == "company" ? $L.l2320 : $L.l2321}
                                </span>
                            </footer>
                        </a>
                    ))}
                </div>
            )}
        </div>
    );

    const pageView = () => {
        const p = state.page!;
        const contents = toc();
        /** suggest edit, review of one suggestion, or comparing two versions: shown in place of the page text */
        const special = state.sg.suggesting
            ? m(SuggestEditor, {
                  pageId: p.id,
                  content: p.contentHtml,
                  baseVersion: state.sg.base,
                  onDone: (sent: boolean) => {
                      state.sg.suggesting = false;
                      state.sg.sent = sent;
                      if (sent) {
                          $U.toast.open({ type: "success", message: "Suggestion sent. The editors will review it." });
                          say("Suggestion sent. The editors will review it.");
                      }
                      void loadSuggestions();
                      m.redraw();
                  },
              })
            : state.sg.review
              ? m(ReviewView, {
                    pageId: p.id,
                    suggestionId: state.sg.review,
                    verified: () => !!state.page?.verified,
                    onPage: (page: Page) => {
                        state.page = page;
                        void reloadTree();
                        void loadComments();
                    },
                    onChanged: () => void loadSuggestions(),
                    onClose: () => {
                        state.sg.review = "";
                        m.redraw();
                    },
                })
              : state.sg.compare
                ? m(CompareView, {
                      pageId: p.id,
                      from: state.sg.compare.from,
                      to: state.sg.compare.to,
                      onClose: () => {
                          state.sg.compare = null;
                          m.redraw();
                      },
                  })
                : null;
        return (
            <article data-wiki-article>
                <nav data-wiki-crumbs>
                    <a onclick={() => m.route.set("/workiq/wiki", {})}>{$L.l2322}</a>
                    <i class="vp:i-[solar--alt-arrow-right-linear]" />
                    <a onclick={() => m.route.set("/workiq/wiki", { space: p.spaceId })}>{p.spaceName}</a>
                    {p.breadcrumbs.map((b) => [
                        <i class="vp:i-[solar--alt-arrow-right-linear]" />,
                        <a onclick={() => go(b.id)}>{b.title}</a>,
                    ])}
                </nav>
                {p.stale && !state.editing && (
                    <div data-wiki-stale>
                        <i class="vp:i-[solar--danger-triangle-linear]" /> {reviewPast(p.reviewBy) ? $L.l2326 : $L.l6780} {reviewWhen(p.reviewBy)}.
                        {p.ownerUserId != null && canEdit() && (
                            <button type="button" class="vp:btn vp:rounded-full vp:btn-xs" onclick={() => verify(true)}>
                                {$L.l2327}
                            </button>
                        )}
                    </div>
                )}
                <header>
                    {state.editing ? (
                        <input
                            data-title-input
                            value={state.draft.title}
                            oninput={(e: Event) => ((state.draft.title = (e.target as HTMLInputElement).value), touched())}
                        />
                    ) : (
                        <h1>{p.title}</h1>
                    )}
                    <div data-wiki-meta>
                        <span data-type-badge>
                            <i class={typeIcon(p.type)} /> {typeLabel(p.type)}
                        </span>
                        {p.category && <span data-cat>{p.category}</span>}
                        {p.verified ? (
                            <span data-verified title={`${$L.l2328} ${p.verifiedBy ?? ""} · ${when(p.verifiedAt)}`}>
                                <i class="vp:i-[solar--verified-check-bold]" /> {$L.l2310}
                            </span>
                        ) : (
                            canEdit() && (
                                <button
                                    type="button"
                                    class="vp:btn vp:rounded-full vp:btn-ghost vp:btn-xs"
                                    onclick={() => verify(true)}
                                >
                                    <i class="vp:i-[solar--verified-check-linear]" /> {$L.l2327}
                                </button>
                            )
                        )}
                        <span>
                            <span data-avatar>{initials(p.owner == "me" ? ($V.user.me?.name ?? "") : p.owner)}</span>{" "}
                            {$L.l2040}: {p.owner}
                        </span>
                        <span class="vp:opacity-60">
                            {$L.l2329} {when(p.updatedDate)} {p.updatedBy ? `· ${p.updatedBy}` : ""} · v{p.version}
                        </span>
                        {!state.editing && (
                            <button
                                type="button"
                                data-wiki-follow
                                class="vp:btn vp:rounded-full vp:btn-ghost vp:btn-xs"
                                aria-pressed={state.cm.following}
                                title={state.cm.following ? "Stop getting notifications for this page" : "Get notified about replies and updates"}
                                onclick={() => follow(!state.cm.following)}
                            >
                                <i
                                    class={state.cm.following ? "vp:i-[solar--bell-bold]" : "vp:i-[solar--bell-linear]"}
                                    aria-hidden="true"
                                />{" "}
                                {state.cm.following ? "Following" : "Follow"}
                            </button>
                        )}
                    </div>
                    {!state.editing && p.summary && <p data-summary>{p.summary}</p>}
                </header>
                {state.editing && (state.others.length > 0 || state.restored || state.baseVersion != p.version) && (
                    <div data-wiki-editors role="status">
                        {state.others.length > 0 && (
                            <span data-editing-others>
                                <i class="vp:i-[solar--users-group-rounded-linear]" />{" "}
                                {$L.l14148.replace("%n%", state.others.join(", "))}
                            </span>
                        )}
                        {state.restored && (
                            <span data-draft-restored>
                                <i class="vp:i-[solar--history-linear]" /> {$L.l14147}
                            </span>
                        )}
                        {state.baseVersion != p.version && <span data-draft-behind>{$L.l14160}</span>}
                    </div>
                )}
                {state.sg.sent && !special && (
                    <div data-sg-sent role="status">
                        <i class="vp:i-[solar--check-circle-linear]" aria-hidden="true" /> Suggestion sent. The editors will review it; the page has not changed.
                        <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs" onclick={() => (state.sg.sent = false)}>
                            Dismiss
                        </button>
                    </div>
                )}
                {special ? (
                    special
                ) : state.editing && state.conflicts ? (
                    <div
                        data-wiki-conflicts
                        role="region"
                        aria-label={$L.l14150}
                        tabindex={-1}
                        oncreate={({ dom }) => (dom as HTMLElement).focus()}
                    >
                        <p>{$L.l14150}</p>
                        {state.conflicts.map((c, i) => (
                            <fieldset data-conflict key={c.id}>
                                <legend>
                                    {$L.l14156.replace("%n%", String(i + 1)).replace("%m%", String(state.conflicts!.length))}
                                </legend>
                                <div data-conflict-sides>
                                    <section
                                        data-conflict-mine
                                        tabindex={0}
                                        aria-label={$L.l14151}
                                        data-picked={state.choices[c.id] == "mine" || state.choices[c.id] == "both"}
                                    >
                                        <b>{$L.l14151}</b>
                                        {c.mineHtml ? m.trust(c.mineHtml) : <em>{$L.l14161}</em>}
                                    </section>
                                    <section
                                        data-conflict-theirs
                                        tabindex={0}
                                        aria-label={$L.l14152}
                                        data-picked={state.choices[c.id] == "theirs" || state.choices[c.id] == "both"}
                                    >
                                        <b>{$L.l14152}</b>
                                        {c.theirsHtml ? m.trust(c.theirsHtml) : <em>{$L.l14161}</em>}
                                    </section>
                                </div>
                                <div data-conflict-choices role="group" aria-label={$L.l14156.replace("%n%", String(i + 1)).replace("%m%", String(state.conflicts!.length))}>
                                    {(
                                        [
                                            ["mine", $L.l14153],
                                            ["theirs", $L.l14154],
                                            ["both", $L.l14155],
                                        ] as const
                                    ).map(([v, label]) => (
                                        <button
                                            type="button"
                                            class="vp:btn vp:btn-sm vp:rounded-full"
                                            data-choice={v}
                                            aria-pressed={state.choices[c.id] == v}
                                            onclick={() => (state.choices[c.id] = v)}
                                        >
                                            {label}
                                        </button>
                                    ))}
                                </div>
                            </fieldset>
                        ))}
                        <div data-conflict-actions>
                            <button type="button" class="vp:btn vp:btn-sm vp:rounded-full" data-conflict-back onclick={() => (state.conflicts = null)}>
                                {$L.l14157}
                            </button>
                            <button
                                type="button"
                                class="vp:btn vp:btn-sm vp:btn-primary vp:rounded-full"
                                data-editor-save
                                disabled={state.publishing || state.conflicts.some((c) => !state.choices[c.id])}
                                onclick={save}
                            >
                                {$L.l14145}
                            </button>
                            {state.conflicts.some((c) => !state.choices[c.id]) && (
                                <span role="status" class="vp:text-xs vp:opacity-70">
                                    {$L.l14159}
                                </span>
                            )}
                        </div>
                    </div>
                ) : state.editing ? (
                    <div data-wiki-editing>
                        {m(EditorText, {
                            content: state.editContent,
                            onMount: (e: Editor) => {
                                editor = e;
                                latestHtml = e.getHTML();
                                // typing: remembered, and sent as the private draft a few seconds after the last key
                                e.on("update", () => {
                                    latestHtml = e.getHTML();
                                    touched();
                                    m.redraw();
                                });
                                // the PulseIQ composer's "Only the selected text" chip shows while text is selected
                                e.on("selectionUpdate", () => {
                                    const has = !e.state.selection.empty;
                                    if (has != state.hasSel) (state.hasSel = has), has && (state.onlySel = true), m.redraw();
                                });
                            },
                            onUnmount: () => (editor = null),
                            extensions: [DataBlockNode],
                            inserts: [{ label: "Data block", icon: "vp:i-[solar--database-linear]", run: insertDataBlock }],
                            className: "WikiEditor",
                            controls: () => (
                                <div>
                                    <span data-save-state data-state={state.save} role="status" aria-live="polite">
                                        {state.save == "saving"
                                            ? $L.l14142
                                            : state.save == "saved"
                                              ? $L.l14143
                                              : state.save == "error"
                                                ? $L.l14144
                                                : ""}
                                    </span>
                                    <button data-editor-cancel onclick={discard}>
                                        {$L.l14146}
                                    </button>
                                    <button data-editor-save disabled={state.publishing} onclick={save}>
                                        {$L.l14145}
                                    </button>
                                </div>
                            ),
                        })}
                        <aside data-wiki-settings>
                            <b>{$L.l2330}</b>
                            <label>
                                <span>{$L.l1980}</span>
                                <select
                                    class="vp:select vp:select-sm"
                                    onchange={(e: Event) => ((state.draft.type = (e.target as HTMLSelectElement).value), touched())}
                                >
                                    {TYPES.map(([v, t]) => (
                                        <option value={v} selected={state.draft.type == v}>
                                            {t}
                                        </option>
                                    ))}
                                </select>
                            </label>
                            <label>
                                <span>{$L.l2331}</span>
                                <input
                                    class="vp:input vp:input-sm"
                                    value={state.draft.category}
                                    oninput={(e: Event) =>
                                        ((state.draft.category = (e.target as HTMLInputElement).value), touched())
                                    }
                                />
                            </label>
                            <label>
                                <span>{$L.l2332}</span>
                                <textarea
                                    class="vp:textarea vp:textarea-sm"
                                    rows={2}
                                    value={state.draft.summary}
                                    oninput={(e: Event) =>
                                        ((state.draft.summary = (e.target as HTMLTextAreaElement).value), touched())
                                    }
                                />
                            </label>
                            <label>
                                <span>{$L.l2333}</span>
                                <input
                                    type="date"
                                    class="vp:input vp:input-sm"
                                    value={state.draft.reviewBy}
                                    oninput={(e: Event) =>
                                        ((state.draft.reviewBy = (e.target as HTMLInputElement).value), touched())
                                    }
                                />
                            </label>
                            {/* PulseIQ lives in one place: the side panel (a second box here asked the same thing differently) */}
                            {WorkIq.can("workiqAIAssist") && (
                                <div class="vp:mt-2">
                                    {m(AssistantToggle, {
                                        open: state.panel == "ai",
                                        onclick: () => (state.panel = state.panel == "ai" ? "" : "ai"),
                                    })}
                                </div>
                            )}
                            <b class="vp:mt-2">
                                <i class="vp:i-[solar--database-bold-duotone] vp:text-primary" /> {$L.l2458}
                            </b>
                            <input
                                class="vp:input vp:input-sm"
                                placeholder={$L.l2459}
                                oninput={async (e: Event) => {
                                    const v = (e.target as HTMLInputElement).value.trim();
                                    state.dataHits =
                                        v.length < 2
                                            ? []
                                            : await q<
                                                  Array<{
                                                      type: string;
                                                      name: string;
                                                      route: string;
                                                      description?: string;
                                                  }>
                                              >("POST", "/workiq/search", undefined, { query: v, scope: "catalog" })
                                                  .then((r) =>
                                                      r.filter((h) => /^\/(products|repository)\//.test(h.route)),
                                                  )
                                                  .catch(() => []);
                                    m.redraw();
                                }}
                            />
                            {state.dataHits.slice(0, 8).map((h) => (
                                <button
                                    type="button"
                                    class="vp:btn vp:justify-start vp:btn-ghost vp:text-left vp:btn-xs"
                                    title={h.description ?? ""}
                                    onclick={() => {
                                        // a link to the product / table: saved as the page's lineage ("built on this")
                                        editor
                                            ?.chain()
                                            .focus()
                                            .insertContent(
                                                `<a href="${h.route.split("?")[0]}">${h.name.replace(/</g, "&lt;")}</a> `,
                                            )
                                            .run();
                                        state.dataHits = [];
                                    }}
                                >
                                    <i
                                        class={
                                            h.route.startsWith("/products/")
                                                ? "vp:i-[solar--box-linear]"
                                                : "vp:i-[solar--database-linear]"
                                        }
                                    />
                                    <span class="vp:truncate">{h.name}</span>
                                </button>
                            ))}
                        </aside>
                    </div>
                ) : (
                    <div data-wiki-body>
                        {m(CodeMapBanner, { pageId: p.id })}
                        <div
                            class="vp:sh-prose"
                            data-wiki-content
                            oncreate={({ dom }) => {
                                mountDataBlocks(dom as HTMLElement);
                                state.cm.sig = "";
                                applyMarks(dom as HTMLElement);
                                // a citation in a PulseIQ answer opens the page at its heading (?h=<index of the h2/h3>)
                                const h = new URLSearchParams(location.search).get("h");
                                if (h != null && /^\d+$/.test(h)) {
                                    const target = (dom as HTMLElement).querySelector<HTMLElement>(`#wiki-h-${h}`);
                                    target?.scrollIntoView({ block: "start" });
                                    target?.setAttribute("data-cited", "");
                                    target?.setAttribute("tabindex", "-1");
                                    target?.focus({ preventScroll: true });
                                }
                            }}
                            onupdate={({ dom }) => (mountDataBlocks(dom as HTMLElement), applyMarks(dom as HTMLElement))}
                            onclick={(e: MouseEvent) => {
                                // a highlighted passage opens its thread
                                const mark = (e.target as HTMLElement).closest("mark[data-wiki-cm-mark]");
                                if (mark) {
                                    state.cm.active = mark.getAttribute("data-wiki-cm-mark") ?? "";
                                    state.panel = "comments";
                                    state.cm.compose = 0;
                                }
                                // links to data products / tables / boards (the page's lineage) open in the app
                                const href = (e.target as HTMLElement).closest("a")?.getAttribute("href") ?? "";
                                if (/^\/(products|repository|bi)\//.test(href))
                                    (e.preventDefault(), WorkIq.openRoute(href));
                            }}
                        >
                            {m.trust(withAnchors(p.contentHtml || `<p class="vp:opacity-60">${$L.l2336}</p>`))}
                        </div>
                        {contents.length > 1 && (
                            <nav data-wiki-toc>
                                <b>{$L.l2337}</b>
                                {contents.map((h) => (
                                    <a
                                        data-level={h.level}
                                        onclick={() =>
                                            document
                                                .getElementById(`wiki-h-${h.i}`)
                                                ?.scrollIntoView({ behavior: "smooth", block: "start" })
                                        }
                                    >
                                        {h.text}
                                    </a>
                                ))}
                            </nav>
                        )}
                    </div>
                )}
                {!state.editing && !special && (
                    <footer>
                        {!!p.children.length && (
                            <section>
                                <h3>{$L.l2338}</h3>
                                <div data-page-cards>{p.children.map((c) => card(c))}</div>
                            </section>
                        )}
                        {(p.prev || p.next) && (
                            <div data-prev-next>
                                {p.prev ? card(p.prev, `← ${$L.l2339}`) : <span />}
                                {p.next ? card(p.next, `${$L.l2340} →`) : <span />}
                            </div>
                        )}
                        {!!p.backlinks.length && (
                            <section>
                                <h3>{$L.l2341}</h3>
                                <div data-page-cards>{p.backlinks.map((c) => card(c))}</div>
                            </section>
                        )}
                    </footer>
                )}
            </article>
        );
    };

    const onSelection = () => rememberSelection();
    const onKey = (e: KeyboardEvent) => {
        // Ctrl/Cmd + Alt + M: comment on the selected text
        if ((e.ctrlKey || e.metaKey) && e.altKey && e.key.toLowerCase() == "m") (e.preventDefault(), startComment());
    };
    let poll = 0;
    return {
        oninit: () => {
            document.addEventListener("selectionchange", onSelection);
            document.addEventListener("keydown", onKey);
            poll = window.setInterval(() => {
                if (document.hidden || state.editing) return;
                void loadNotes();
                void loadComments();
                void loadSuggestions();
            }, 20000);
            return load();
        },
        onremove: () => {
            document.removeEventListener("selectionchange", onSelection);
            document.removeEventListener("keydown", onKey);
            clearInterval(poll);
            // the page is closed (menu, another module): this person stops being listed as editing
            endEdit();
        },
        onupdate: () => {
            const r = route();
            if (keyOf(r) != state.key) load();
            if (r.edit == "1" && state.page && !state.editing && !state.loading) {
                startEdit();
                m.route.set("/workiq/wiki/page/:id", { id: state.page.id }, { replace: true });
            }
        },
        view: () => {
            const s = state.space;
            return m(
                PageWrapper,
                { className: "WikiPage" },
                <section data-wiki data-panel={!!state.panel}>
                    {/** Wiki's own left menu: spaces, page tree */}
                    <aside data-wiki-sidebar>
                        <a data-wiki-back onclick={() => m.route.set($V.routes.list.workiq)}>
                            <i class="vp:i-[solar--arrow-left-linear]" /> {$L.l1947}
                        </a>
                        {m(FloatingPopper, {
                            options: { placement: "bottom-start" },
                            anchor: (
                                <button type="button" data-space-switch>
                                    <span
                                        data-space-icon
                                        style={{
                                            background: `${s?.color ?? "#5B8DEF"}22`,
                                            color: s?.color ?? "#5B8DEF",
                                        }}
                                    >
                                        <i class="vp:i-[solar--book-bookmark-bold-duotone]" />
                                    </span>
                                    <span class="vp:grid vp:min-w-0 vp:grow vp:text-left">
                                        <b class="vp:truncate">{s?.name ?? $L.l2322}</b>
                                        <small class="vp:opacity-60">
                                            {s
                                                ? s.visibility == "company"
                                                    ? $L.l2320
                                                    : $L.l2321
                                                : `${state.spaces.length} ${$L.l2342}`}
                                        </small>
                                    </span>
                                    <i class="vp:i-[solar--alt-arrow-down-linear]" />
                                </button>
                            ),
                            content: (close: () => void) =>
                                m(WorkIqMenu, {
                                    close,
                                    className: "vp:min-w-64",
                                    items: [
                                        {
                                            label: $L.l2322,
                                            icon: "vp:i-[solar--home-2-linear]",
                                            run: () => m.route.set("/workiq/wiki", {}),
                                        },
                                        "divider",
                                        ...state.spaces.map((x) => ({
                                            label: x.name,
                                            icon: "vp:i-[solar--book-bookmark-linear]",
                                            run: () => m.route.set("/workiq/wiki", { space: x.id }),
                                        })),
                                        "divider",
                                        !!s &&
                                            canManage() && {
                                                label: $L.l2317,
                                                icon: "vp:i-[solar--settings-linear]",
                                                run: () => {
                                                    state.spaceDraft = {
                                                        name: s!.name,
                                                        description: s!.description ?? "",
                                                        color: s!.color,
                                                        visibility: s!.visibility,
                                                    };
                                                    state.editingSpace = true;
                                                    state.panel = "space";
                                                },
                                            },
                                        WorkIq.can("workiqWikiSpaceCreate") && {
                                            label: $L.l2318,
                                            icon: "vp:i-[solar--add-circle-linear]",
                                            run: () => (
                                                (state.spaceDraft = {
                                                    name: "",
                                                    description: "",
                                                    color: "#5B8DEF",
                                                    visibility: "company",
                                                }),
                                                (state.editingSpace = false),
                                                (state.panel = "space")
                                            ),
                                        },
                                    ],
                                }),
                        })}
                        {s && (
                            <>
                                <label data-wiki-filter>
                                    <i class="vp:i-[solar--magnifer-linear]" />
                                    <input
                                        placeholder={$L.l2343}
                                        value={state.filter}
                                        oninput={(e: Event) => (state.filter = (e.target as HTMLInputElement).value)}
                                    />
                                </label>
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-ghost vp:btn-sm vp:justify-start"
                                    data-wiki-space-home
                                    aria-current={!state.page ? "page" : undefined}
                                    onclick={() => m.route.set("/workiq/wiki", { space: s.id })}
                                >
                                    <i class="vp:i-[solar--home-2-linear]" aria-hidden="true" /> Space home
                                </button>
                                <ul
                                    data-wiki-tree
                                    role="tree"
                                    aria-label={`Pages in ${s.name}`}
                                    onkeydown={treeKey}
                                    onupdate={({ dom }: { dom: Element }) => {
                                        // a requested row takes the focus once it is drawn
                                        if (state.focusRow) {
                                            const el = [...dom.querySelectorAll<HTMLElement>('[role="treeitem"]')].find(
                                                (r) => Number(r.dataset.treeId) == state.focusRow,
                                            );
                                            if (el) {
                                                state.focusRow = 0;
                                                el.focus();
                                            }
                                        }
                                    }}
                                >
                                    {fixTabStop()}
                                    {children(null).map((t) => node(t, 0))}
                                </ul>
                                <div data-wiki-sidebar-actions>
                                    {canEdit() && (
                                        <button
                                            type="button"
                                            class="vp:btn vp:rounded-full vp:btn-primary vp:btn-sm"
                                            onclick={() => ((state.newParent = null), (state.panel = "templates"))}
                                        >
                                            <i class="vp:i-[solar--add-circle-linear]" /> {$L.l2312}
                                        </button>
                                    )}
                                    <button
                                        type="button"
                                        class="vp:btn vp:rounded-full vp:btn-ghost vp:btn-sm"
                                        onclick={showMembers}
                                    >
                                        <i class="vp:i-[solar--users-group-rounded-linear]" /> {$L.l2314}
                                    </button>
                                    {["owner", "editor"].includes(s.role) && (
                                        <button
                                            type="button"
                                            class="vp:btn vp:rounded-full vp:btn-ghost vp:btn-sm"
                                            data-wiki-import
                                            onclick={() => (state.panel = "import")}
                                        >
                                            <i class="vp:i-[solar--import-linear]" /> Import
                                        </button>
                                    )}
                                    {canManage() && (
                                        <button
                                            type="button"
                                            class="vp:btn vp:rounded-full vp:btn-ghost vp:btn-sm"
                                            onclick={() => {
                                                state.spaceDraft = {
                                                    name: s.name,
                                                    description: s.description ?? "",
                                                    color: s.color,
                                                    visibility: s.visibility,
                                                };
                                                state.editingSpace = true;
                                                state.panel = "space";
                                            }}
                                        >
                                            <i class="vp:i-[solar--settings-linear]" /> {$L.l2317}
                                        </button>
                                    )}
                                </div>
                            </>
                        )}
                    </aside>
                    {/** Main */}
                    <div data-wiki-main>
                        {state.page && (
                            <div data-wiki-actions>
                                {canEdit() &&
                                    WorkIq.can("workiqAIAssist") &&
                                    m(AssistantToggle, {
                                        open: state.panel == "ai",
                                        marks: { "data-ask-pulseiq": "" },
                                        onclick: () => {
                                            state.panel = state.panel == "ai" ? "" : "ai";
                                            if (state.panel == "ai" && !state.editing) startEdit();
                                        },
                                    })}
                                {!state.editing && canEdit() && (
                                    <button
                                        type="button"
                                        class="vp:btn vp:rounded-full vp:btn-primary vp:btn-sm"
                                        data-wiki-edit
                                        onclick={startEdit}
                                    >
                                        <i class="vp:i-[solar--pen-new-square-linear]" /> {$L.l2227}
                                    </button>
                                )}
                                {!state.editing && !state.sg.suggesting && !canEdit() && (
                                    <button
                                        type="button"
                                        class="vp:btn vp:rounded-full vp:btn-primary vp:btn-sm"
                                        data-wiki-suggest
                                        onclick={startSuggest}
                                    >
                                        <i class="vp:i-[solar--pen-new-square-linear]" aria-hidden="true" /> Suggest edit
                                    </button>
                                )}
                                {(state.sg.list?.canReview || (state.sg.list?.suggestions.length ?? 0) > 0) && (
                                    <button
                                        type="button"
                                        data-wiki-suggestions
                                        class="vp:btn vp:rounded-full vp:btn-ghost vp:btn-sm"
                                        aria-pressed={state.panel == "suggestions"}
                                        aria-label={
                                            state.sg.list?.canReview
                                                ? `Suggestions, ${state.sg.list.openCount} open`
                                                : "Your suggestions"
                                        }
                                        onclick={() => {
                                            state.panel = state.panel == "suggestions" ? "" : "suggestions";
                                            void loadSuggestions();
                                        }}
                                    >
                                        <i class="vp:i-[solar--pen-2-linear] vp:text-lg" aria-hidden="true" />
                                        {state.sg.list?.canReview ? "Suggestions" : "My suggestions"}
                                        {state.sg.list?.canReview && state.sg.list.openCount > 0 && (
                                            <span data-count data-sg-count aria-hidden="true">
                                                {state.sg.list.openCount}
                                            </span>
                                        )}
                                    </button>
                                )}
                                {!state.editing && (
                                    <button
                                        type="button"
                                        data-wiki-comment
                                        class="vp:btn vp:rounded-full vp:btn-ghost vp:btn-sm"
                                        title="Comment on the selected text (Ctrl+Alt+M)"
                                        onmousedown={(e: Event) => e.preventDefault()}
                                        onclick={startComment}
                                    >
                                        <i class="vp:i-[solar--chat-round-line-linear] vp:text-lg" aria-hidden="true" /> Comment
                                    </button>
                                )}
                                <button
                                    type="button"
                                    data-wiki-comments-toggle
                                    class="vp:btn vp:btn-circle vp:btn-ghost vp:btn-sm vp:relative"
                                    aria-label={`Comments, ${state.cm.threads.filter((t) => !t.resolved).length} open`}
                                    aria-pressed={state.panel == "comments"}
                                    onclick={() => {
                                        state.panel = state.panel == "comments" ? "" : "comments";
                                        state.cm.compose = 0;
                                    }}
                                >
                                    <i class="vp:i-[solar--chat-square-linear] vp:text-lg" aria-hidden="true" />
                                    {state.cm.threads.some((t) => !t.resolved) && (
                                        <span data-count aria-hidden="true">
                                            {state.cm.threads.filter((t) => !t.resolved).length}
                                        </span>
                                    )}
                                </button>
                                {m(FloatingPopper, {
                                    options: { placement: "bottom-end" },
                                    anchor: (
                                        <button
                                            type="button"
                                            data-wiki-bell
                                            class="vp:btn vp:btn-circle vp:btn-ghost vp:btn-sm vp:relative"
                                            aria-label={`Notifications, ${state.cm.unread} unread`}
                                            onclick={() => loadNotes()}
                                        >
                                            <i class="vp:i-[solar--bell-linear] vp:text-lg" aria-hidden="true" />
                                            {state.cm.unread > 0 && (
                                                <span data-count data-unread aria-hidden="true">
                                                    {state.cm.unread}
                                                </span>
                                            )}
                                        </button>
                                    ),
                                    content: (close: () => void) => (
                                        <div data-wiki-notify role="region" aria-label="Wiki notifications">
                                            {state.cm.notes.length == 0 && <p class="vp:p-3 vp:text-sm">No notifications.</p>}
                                            {state.cm.notes.map((n) => (
                                                <button
                                                    type="button"
                                                    data-entry
                                                    data-unread={!n.read}
                                                    onclick={() => (close(), openNote(n))}
                                                >
                                                    <span>
                                                        {n.actor} {n.text}
                                                        {n.count > 1 && n.kind != "update" ? ` (${n.count})` : ""}
                                                    </span>
                                                    <small>
                                                        {n.pageTitle} · {n.spaceName}
                                                    </small>
                                                </button>
                                            ))}
                                        </div>
                                    ),
                                })}
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-circle vp:btn-ghost vp:btn-sm"
                                    title={$L.l2140}
                                    onclick={showVersions}
                                >
                                    <i class="vp:i-[solar--history-linear] vp:text-lg" />
                                </button>
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-circle vp:btn-ghost vp:btn-sm"
                                    title={$L.l2000}
                                    onclick={copyLink}
                                >
                                    <i class="vp:i-[solar--link-round-linear] vp:text-lg" />
                                </button>
                                {m(FloatingPopper, {
                                    options: { placement: "bottom-end" },
                                    anchor: (
                                        <button type="button" class="vp:btn vp:btn-circle vp:btn-ghost vp:btn-sm">
                                            <i class="vp:i-[solar--menu-dots-bold] vp:rotate-90" />
                                        </button>
                                    ),
                                    content: (close: () => void) =>
                                        m(WorkIqMenu, {
                                            close,
                                            flip: true,
                                            items: [
                                                canEdit() && {
                                                    label: "Suggest an edit",
                                                    icon: "vp:i-[solar--pen-2-linear]",
                                                    run: startSuggest,
                                                },
                                                canEdit() && {
                                                    label: $L.l2312,
                                                    icon: "vp:i-[solar--add-circle-linear]",
                                                    run: () => (
                                                        (state.newParent = state.page!.id),
                                                        (state.panel = "templates")
                                                    ),
                                                },
                                                state.page!.verified &&
                                                    canEdit() && {
                                                        label: $L.l2344,
                                                        icon: "vp:i-[solar--verified-check-linear]",
                                                        run: () => verify(false),
                                                    },
                                                "divider",
                                                ...pageActions(state.page!.id, state.page!.title),
                                                "divider",
                                                {
                                                    label: $L.l161,
                                                    icon: "vp:i-[solar--routing-3-linear]",
                                                    run: async () =>
                                                        WorkIq.openLineage(
                                                            await WorkIq.api
                                                                .pageSources(state.page!.id)
                                                                .catch(() => []),
                                                        ),
                                                },
                                                canEdit() && {
                                                    label: $L.l1973,
                                                    icon: "vp:i-[solar--trash-bin-trash-linear]",
                                                    danger: true,
                                                    run: remove,
                                                },
                                            ],
                                        }),
                                })}
                            </div>
                        )}
                        <div class="vp:sr-only" role="status" aria-live="polite">
                            {state.cm.said}
                        </div>
                        {state.loading && !state.page ? (
                            <div class="vp:m-6 vp:h-60 vp:skeleton vp:rounded-xl" />
                        ) : state.page ? (
                            pageView()
                        ) : s ? (
                            spaceHome()
                        ) : (
                            spacesHome()
                        )}
                    </div>
                    {sidePanel()}
                </section>,
            );
        },
    };
};
