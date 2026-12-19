import m from "mithril";
import { api, avatar, blockedNote, cardBody, kindMark, moment, pointsChip, priorityChip, progressBar, shortDay, sprintChip, STATUS_ICON, waitingNote } from "./cards";
import { BacklogView, SprintBar } from "./Sprints";
import { ReportView } from "./Reports";
import { AddToReleaseMenu, ReleaseSelect, ReleasesView } from "./Releases";
import { WorkAnswer } from "./WorkAnswer";
import { WorkImport } from "./WorkImport";
import { WorkShell } from "./WorkShell";
import { MyWork } from "./MyWork";
import { Inbox } from "./Inbox";
import { changed, openShortcuts, remember } from "./global";
import {
    canConfirmShift, CHIPS, clashText, describeEvent, effortChange, label, linkHref, LINK_KINDS, mentionAt, monthGrid, overdue, parentChoices, PRIORITIES, rankBetween,
    POINTS, REACTIONS, REPEATS, shiftDates, shiftPayload, STATUSES, TYPES,
    type Comment, type Detail, type Event, type Item, type Project, type ShiftLine, type Who,
} from "./model";

/** Work (/workiq/work): the work of people and AI agents as a board, list, table or calendar, with a panel per item. */

const value = (e: globalThis.Event) => (e.target as HTMLInputElement).value;
const badge = (who?: Who | null) => (who?.kind === "agent" ? <span data-agent-badge>AI agent</span> : null);
const person = (who?: Who | null) => (who ? [<span>{who.name}</span>, badge(who)] : <span data-muted>Unassigned</span>);
const emptyItem = (status = "Backlog") => ({ title: "", type: "Task", status, priority: "Medium", assigneeId: "0", labels: "", dueDate: "", description: "", epicId: "0", projectId: "", startDate: "", effortHours: "", repeat: "None" });
const emptySubtask = () => ({ title: "", assigneeId: "0", dueDate: "" });
const emptyLink = () => ({ kind: "PullRequest", url: "", title: "", targetId: "" });
const splitLabels = (s: string) => s.split(",").map((x) => x.trim()).filter(Boolean);
const PARAMS = ["project", "view", "item", "q", "group", "assignee", "sprint", ...CHIPS.map(([k]) => k)];
const VIEWS: Array<[string, string]> = [["board", "Board"], ["list", "List"], ["table", "Table"], ["calendar", "Calendar"]];
const BACKLOG: [string, string] = ["backlog", "Backlog"];
const REPORT: [string, string] = ["report", "Report"];
const RELEASES: [string, string] = ["releases", "Releases"];
// views that are not lists of items: no bulk bar, no item filters
const PLANNING_VIEWS = ["backlog", "report", "releases"];
const COLUMNS: Array<[string, string]> = [
    ["key", "Key"], ["title", "Title"], ["status", "Status"], ["priority", "Priority"], ["assignee", "Assignee"],
    ["start", "Start"], ["due", "Due"], ["effort", "Effort (h)"], ["updated", "Updated"],
];
const COLLAPSED = "vp_work_collapsed";
const stored = (): Array<string> => {
    try {
        const list = JSON.parse(localStorage.getItem(COLLAPSED) || "[]");
        return Array.isArray(list) ? list : [];
    } catch {
        return [];
    }
};

export const WorkPage: m.ClosureComponent<{ page?: "my" | "inbox" }> = (initial) => {
    // My work and Inbox are the same page with another body, so the item panel behaves the same everywhere
    const page = initial.attrs?.page;
    const base = page ? `/workiq/work/${page}` : "/workiq/work";
    let caret = 0;
    let projects: Array<Project> = [],
        people: Array<Who> = [],
        items: Array<Item> = [],
        epics: Array<Item> = [],
        activity: Array<Event> = [],
        history: Array<Event> = [],
        detail: Detail | null = null,
        canWrite = false,
        canAdmin = false,
        loaded = false,
        error = "",
        status = "",
        agentLog = false,
        tab: "details" | "history" = "details",
        dialog: "" | "project" | "item" | "import" = "",
        busy = false,
        comment = "",
        opener = "",
        dragged = "",
        over = "",
        picked: { id: string; status: string; index: number } | null = null,
        menu = "",
        asking = false,
        question = "",
        asked = "",
        search = "",
        total = 0,
        searchTimer: any,
        sort: { by: string; up: boolean } = { by: "key", up: true },
        month = new Date().getMonth(),
        year = new Date().getFullYear();
    const collapsed = new Set(stored()),
        closedLanes = new Set<string>(),
        selected = new Set<string>();
    let projectForm = { name: "", key: "" },
        itemForm = emptyItem(),
        linkForm = emptyLink(),
        blockForm = { reason: "", unblockerId: "0" },
        subForm = emptySubtask(),
        blockerKey = "",
        homeId = "0",
        shifting: Array<ShiftLine> | null = null,
        files: Array<{ id: string; name: string }> | null = null,
        fileId = "",
        targets: Array<{ id: string; name: string }> = [];

    // ---------------------------------------------------------------- the address holds what is shown
    let params: Record<string, string> = {};
    const readRoute = () => Object.fromEntries(PARAMS.map((k) => [k, String(m.route.param(k) ?? "")]).filter(([, v]) => v && v !== "undefined"));
    const projectId = () => params.project || projects[0]?.id || "all";
    // sprints are opt-in: only a project that chose them shows the Backlog tab and the sprint filter
    const planning = () => projectId() !== "all" && !!projects.find((p) => p.id === projectId())?.sprints;
    const views = () => (planning() ? [...VIEWS, BACKLOG, REPORT, RELEASES] : VIEWS);
    const view = () => (views().some(([v]) => v === params.view) ? params.view : "board");
    const norm = (p: Record<string, string>) => JSON.stringify(PARAMS.map((k) => p[k] ?? ""));
    let seenRoute = ""; // the address as last read, so a later change to it (a link, Back) is noticed
    const go = (change: Record<string, string>) => {
        const next: Record<string, string> = { ...(page ? {} : { project: projectId() }), ...params, ...change };
        for (const k of Object.keys(next)) if (!next[k] || (page && k !== "item")) delete next[k];
        m.route.set(base, next, { replace: true });
        apply(next);
    };

    // only the server's own wording is shown: a failure with no body would otherwise read "null"
    const fail = (e: any) => (error = e?.response?.message || "Something went wrong. Try again.");

    // Controls stay enabled while saving (disabling the focused one drops keyboard focus), so requests run one at a time.
    let pending = 0,
        queue: Promise<unknown> = Promise.resolve(),
        focusKey = "";
    const focusCard = (key: string) =>
        document.querySelector<HTMLElement>(`[data-card="${key}"], [data-row="${key}"] [data-link], [data-kb-key="${key}"]`);
    /** A redraw can remove the focused element (a card moves column, a link is removed): put focus back nearby. */
    const keepFocus = () => {
        const active = document.activeElement;
        if (active && active !== document.body && active.isConnected) return;
        const open = document.querySelector<HTMLElement>("[data-work] [data-panel]");
        if (open) open.focus();
        else if (focusKey) focusCard(focusKey)?.focus();
    };
    const run = (fn: () => Promise<void>): Promise<boolean> => {
        if (!pending++) error = "";
        busy = true;
        const next = queue.then(async () => {
            try {
                await fn();
                return true;
            } catch (e) {
                fail(e);
                return false;
            } finally {
                busy = --pending > 0;
                m.redraw.sync();
                keepFocus();
                if (!busy) focusKey = "";
            }
        });
        queue = next;
        return next;
    };

    // A form is sent once until its save lands. A save waits behind whatever is still loading; it is never dropped.
    let saving = false;
    const submit = (fn: () => Promise<void>) => {
        if (saving) return;
        saving = true;
        run(fn).finally(() => ((saving = false), m.redraw()));
    };

    // ---------------------------------------------------------------- loading
    const PAGE = 200; // the server's page of workspace history
    let moreActivity = false;
    const loadActivity = async (before?: string) => {
        const page = await api<Array<Event>>(`/work-tracker/history?actorKind=agent${before ? `&before=${before}` : ""}`);
        activity = before ? [...activity, ...page] : page;
        moreActivity = page.length === PAGE;
    };
    const query = (filters: boolean) => {
        const q = new URLSearchParams();
        if (projectId() !== "all") q.set("project", projectId());
        if (filters) for (const k of ["q", "assignee", "sprint", ...CHIPS.map(([c]) => c)]) if (params[k]) q.set(k, k === "q" || k === "assignee" || k === "sprint" ? params[k] : "true");
        return q.toString();
    };
    // One page (the server sends at most 100 items a page) is loaded first; the next page arrives when the user asks ("Show more").
    let nextPage = 2,
        loadingMore = false;
    const fetchPage = (filters: boolean, page: number, more = "") =>
        api<{ total: number; items: Array<Item> }>(`/work-tracker/items?${query(filters)}${more}&page=${page}`);
    const loadItems = async () => {
        if (agentLog) return loadActivity();
        const wanted = query(true),
            r = await fetchPage(true, 1);
        if (wanted !== query(true)) return; // the filters moved on while this was loading
        items = r.items;
        total = r.total;
        nextPage = 2;
        for (const id of [...selected]) if (!items.some((i) => i.id === id)) selected.delete(id);
        // epics to pick from, whatever the filters hide (one page of epics, not every item)
        epics = (await fetchPage(false, 1, "&type=Epic")).items.filter((i) => i.type === "Epic");
    };
    const loadMore = () => {
        if (loadingMore || items.length >= total) return;
        loadingMore = true;
        const wanted = query(true);
        void run(async () => {
            try {
                const r = await fetchPage(true, nextPage);
                if (wanted !== query(true)) return; // the filters moved on while this was loading
                const known = new Set(items.map((i) => i.id));
                items = [...items, ...r.items.filter((i) => !known.has(i.id))];
                total = r.total;
                nextPage++;
            } finally {
                loadingMore = false;
                m.redraw();
            }
        });
    };
    /** Under the items: how many are shown, and the button for the next page (the page never draws more than was asked for). */
    const moreFooter = () =>
        agentLog || items.length >= total ? null : (
            <div data-more-items>
                <p role="status" data-muted>
                    Showing {items.length} of {total} items
                </p>
                <button type="button" class="vp:btn vp:btn-sm" aria-disabled={loadingMore ? "true" : undefined} aria-busy={loadingMore ? "true" : undefined} onclick={loadMore}>
                    {loadingMore ? "Loading…" : "Show more"}
                </button>
            </div>
        );
    const openDetail = async (id: string) => {
        detail = await api<Detail>(`/work-tracker/items/${encodeURIComponent(id)}`);
        history = await api<Array<Event>>(`/work-tracker/items/${detail.item.id}/history`);
    };
    const isOpen = (ref: string) => !!detail && (detail.item.id === ref || detail.item.key === ref.toUpperCase());
    const syncItem = () => {
        const ref = params.item;
        if (!ref) {
            detail = null;
            return;
        }
        if (isOpen(ref)) return;
        tab = "details";
        comment = "";
        drafts = {};
        linkForm = emptyLink();
        blockForm = { reason: "", unblockerId: "0" };
        (subForm = emptySubtask()), (blockerKey = ""), (homeId = "0"), (shifting = null), (files = null), (fileId = "");
        run(async () => {
            await openDetail(items.find((i) => i.key === ref)?.id ?? ref);
            // an old address holds the id: show the key, which can be shared
            if (params.item === ref && ref !== detail!.item.key) go({ item: detail!.item.key });
        });
    };
    let listKey = "";
    const apply = (next: Record<string, string>) => {
        if (norm(next) === norm(params)) return;
        params = next;
        if (!loaded) return;
        if (query(true) !== listKey) {
            listKey = query(true);
            run(loadItems);
        }
        if ((params.q ?? "") !== search.trim()) search = params.q ?? "";
        syncItem();
        m.redraw();
    };
    const load = () =>
        run(async () => {
            const r = await api<{ projects: Array<Project>; canWrite: boolean; canAdmin: boolean }>("/work-tracker/projects");
            projects = r.projects;
            canWrite = r.canWrite;
            canAdmin = r.canAdmin;
            people = await api<Array<Who>>("/work-tracker/assignees?limit=500");
            params = readRoute();
            seenRoute = norm(params);
            // without a project in the address, an item's own project is shown
            if (params.item && !params.project && !page) {
                await openDetail(params.item);
                params.project = detail!.item.projectId;
            }
            search = params.q ?? "";
            listKey = query(true);
            await loadItems();
        }).finally(() => ((loaded = true), syncItem(), m.redraw()));

    // ---------------------------------------------------------------- changing things
    const openItem = (i: Item) => {
        opener = i.key;
        go({ item: i.key });
    };
    const close = () => {
        const key = opener || detail?.item.key;
        dialog = "";
        drafts = {};
        if (detail) {
            detail = null;
            go({ item: "" });
        }
        requestAnimationFrame(() => key && focusCard(key)?.focus());
        m.redraw();
    };
    const reload = async (id: string) => {
        await loadItems();
        if (detail?.item.id === id) await openDetail(id);
    };
    const patch = (item: Item, change: Record<string, unknown>) =>
        run(async () => {
            let saved: { undoBatch?: string } | undefined;
            try {
                saved = await api(`/work-tracker/items/${item.id}`, "PATCH", change);
            } catch (e) {
                await loadItems(); // a refused move puts the card back
                throw e;
            }
            remember([saved?.undoBatch], `${item.key} changed`);
            await reload(item.id);
            changed("page");
        });
    // something changed elsewhere on the page (undo, quick add, the inbox)
    const onChanged = (e: globalThis.Event) => {
        if ((e as CustomEvent).detail === "page" || !loaded) return;
        run(async () => {
            await loadItems();
            if (detail) await openDetail(detail.item.id);
        });
    };
    const move = (item: Item, next: string, rank?: number) => {
        if (item.status === next && (rank === undefined || rank === item.rank)) return Promise.resolve(true);
        status = `${item.key} moved to ${label(next)}`;
        focusKey = item.key;
        const change: Record<string, unknown> = {};
        if (item.status !== next) change.status = next;
        if (rank !== undefined) change.rank = rank;
        item.status = next; // shown at once; reloaded after the save
        if (rank !== undefined) item.rank = rank;
        items.sort((a, b) => (a.rank ?? 0) - (b.rank ?? 0));
        return patch(item, change);
    };
    const column = (s: string, without = "") => items.filter((i) => i.status === s && i.id !== without);
    const moveTo = (item: Item, s: string, index: number) => {
        const list = column(s, item.id);
        const at = Math.max(0, Math.min(index, list.length));
        return move(item, s, rankBetween(list[at - 1]?.rank, list[at]?.rank, item.rank));
    };

    const bulk = (change: Record<string, unknown>) =>
        run(async () => {
            const chosen = items.filter((i) => selected.has(i.id)).slice(0, 100),
                refused: Array<string> = [],
                batches: Array<string | undefined> = []; // one Undo reverses the whole bulk change
            for (const i of chosen) {
                try {
                    batches.push((await api<{ undoBatch?: string }>(`/work-tracker/items/${i.id}`, "PATCH", change))?.undoBatch);
                    selected.delete(i.id);
                } catch (e: any) {
                    refused.push(`${i.key}: ${e?.response?.message || "not changed"}`);
                }
            }
            await loadItems();
            status = `${chosen.length - refused.length} of ${chosen.length} items changed`;
            remember(batches, status);
            if (refused.length) error = `Not changed. ${refused.join(" ")}`;
        });
    const toggle = (id: string) => (selected.has(id) ? selected.delete(id) : selected.add(id));

    // ---------------------------------------------------------------- keyboard moves
    const announce = (item: Item) => {
        const size = column(picked!.status, item.id).length + 1;
        status = `${item.key}: ${label(picked!.status)}, position ${picked!.index + 1} of ${size}`;
    };
    const cardKeys = (e: KeyboardEvent, i: Item) => {
        if (e.target !== e.currentTarget) return;
        if (e.key === "Enter") return void (e.preventDefault(), openItem(i));
        if (!canWrite) return;
        if (e.key.toLowerCase() === "x" && !e.metaKey && !e.ctrlKey) return void (e.preventDefault(), toggle(i.id));
        if (e.key === " ") {
            e.preventDefault();
            if (picked?.id === i.id) {
                const to = picked;
                picked = null;
                status = `${i.key} dropped in ${label(to.status)}`;
                moveTo(i, to.status, to.index);
            } else {
                picked = { id: i.id, status: i.status, index: Math.max(0, column(i.status).findIndex((x) => x.id === i.id)) };
                status = `${i.key} picked up. Arrows move it, Space drops it, Escape cancels.`;
            }
            return;
        }
        if (!picked || picked.id !== i.id) return;
        if (e.key === "Escape") {
            picked = null;
            status = `${i.key} not moved`;
            return void e.preventDefault();
        }
        const col = STATUSES.indexOf(picked.status);
        if (e.key === "ArrowUp") picked.index = Math.max(0, picked.index - 1);
        else if (e.key === "ArrowDown") picked.index = Math.min(column(picked.status, i.id).length, picked.index + 1);
        else if (e.key === "ArrowLeft") picked.status = STATUSES[Math.max(0, col - 1)];
        else if (e.key === "ArrowRight") picked.status = STATUSES[Math.min(STATUSES.length - 1, col + 1)];
        else return;
        e.preventDefault();
        picked.index = Math.min(picked.index, column(picked.status, i.id).length);
        announce(i);
    };

    // ---------------------------------------------------------------- forms
    // what the person picked or typed in the item panel, shown until the save lands so a redraw can't overwrite it
    let drafts: Record<string, string> = {};
    const edit = (name: string, saved: string, save: (v: string) => Promise<boolean>, keepOnFailure = false) => ({
        name,
        value: drafts[name] ?? saved,
        oninput: (e: globalThis.Event) => (drafts[name] = value(e)),
        onchange: (e: globalThis.Event) => {
            const sent = (drafts[name] = value(e));
            save(sent).then((ok) => {
                if (drafts[name] === sent && (ok || !keepOnFailure)) {
                    delete drafts[name];
                    m.redraw();
                }
            });
        },
    });
    const loadTargets = (kind: string) => {
        targets = []; // at once: the other kind's list must not stay pickable while this one loads
        return run(async () => {
            let found: typeof targets = [];
            if (kind === "CollabThread") found = (await api<Array<{ id: string; name: string }>>("/collab/chat/channels")).map((c) => ({ id: c.id, name: c.name }));
            if (kind === "WorkDocument" || kind === "Cover")
                found = (await api<{ items: Array<{ id: string; name: string; kind: string }> }>("/workiq/files?view=recent")).items.filter(
                    (f) => f.kind !== "folder" && (kind !== "Cover" || /\.(png|jpe?g|gif|webp)$/i.test(f.name)),
                );
            if (linkForm.kind === kind) targets = found;
        });
    };

    const assigneeOptions = () => [
        <optgroup label="AI agents">
            {people.filter((p) => p.kind === "agent").map((p) => (
                <option value={p.id}>{p.name}</option>
            ))}
        </optgroup>,
        <optgroup label="People">
            {people.filter((p) => p.kind === "person").map((p) => (
                <option value={p.id}>{p.name}</option>
            ))}
        </optgroup>,
    ];
    const epicOptions = (project: string, self = "") => [
        <option value="0">No epic</option>,
        ...epics.filter((e) => e.projectId === project && e.id !== self).map((e) => <option value={e.id}>{e.title}</option>),
    ];
    const field = (name: string, control: m.Children) => (
        <label data-field>
            <span>{name}</span>
            {control}
        </label>
    );
    const options = (values: Array<string>) => values.map((v) => <option value={v}>{label(v)}</option>);
    const select = (current: string, values: m.Children, onchange: (v: string) => void, attrs: Record<string, unknown> = {}) =>
        m("select.vp:select.vp:select-sm", { ...attrs, value: current, onchange: (e: globalThis.Event) => onchange(value(e)) }, values);
    const button = (text: m.Children, onclick: () => void, attrs: Record<string, unknown> = {}) => m("button.vp:btn.vp:btn-sm", { type: "button", onclick, ...attrs }, text);

    const addItem = (itemStatus = "Backlog") => {
        opener = "";
        error = "";
        itemForm = { ...emptyItem(itemStatus), projectId: projectId() === "all" ? (projects[0]?.id ?? "") : projectId() };
        dialog = "item";
    };

    // ---------------------------------------------------------------- board
    const card = (i: Item) => (
        <li
            key={i.id}
            data-card={i.key}
            tabindex="0"
            aria-label={`${i.key} ${i.title}${i.blocked ? ", blocked" : ""}`}
            data-selected={selected.has(i.id) ? "true" : undefined}
            data-picked={picked?.id === i.id ? "true" : undefined}
            data-over={over === i.id ? "true" : undefined}
            // set as an attribute: Mithril would set the DOM property, where the string "false" counts as true
            oncreate={(v: m.VnodeDOM) => v.dom.setAttribute("draggable", String(canWrite))}
            onupdate={(v: m.VnodeDOM) => v.dom.setAttribute("draggable", String(canWrite))}
            onclick={(e: MouseEvent) => {
                if ((e.target as HTMLElement).closest("[data-card-tools]")) return;
                if (canWrite && (e.metaKey || e.ctrlKey || e.shiftKey)) toggle(i.id);
                else openItem(i);
            }}
            onkeydown={(e: KeyboardEvent) => cardKeys(e, i)}
            ondragstart={(e: DragEvent) => ((dragged = i.id), e.dataTransfer?.setData("text/plain", i.id))}
            ondragover={(e: DragEvent) => {
                if (!canWrite) return;
                e.preventDefault();
                over = i.id;
            }}
            ondragend={() => ((dragged = ""), (over = ""))}
            ondrop={(e: DragEvent) => {
                if (!canWrite) return;
                e.preventDefault();
                e.stopPropagation();
                over = "";
                const item = items.find((x) => x.id === dragged);
                if (!item || item.id === i.id) return;
                const box = (e.currentTarget as HTMLElement).getBoundingClientRect(),
                    list = column(i.status, item.id),
                    at = list.findIndex((x) => x.id === i.id);
                moveTo(item, i.status, e.clientY > box.top + box.height / 2 ? at + 1 : at);
            }}
        >
            {canWrite && (
                <span data-card-tools>
                    <input type="checkbox" class="vp:checkbox vp:checkbox-xs" aria-label={`Select ${i.key}`} checked={selected.has(i.id)} onchange={() => toggle(i.id)} />
                    <button type="button" aria-label={`Move ${i.key}`} aria-expanded={menu === i.id ? "true" : "false"} onclick={() => (menu = menu === i.id ? "" : i.id)}>
                        <i class="vp:i-[solar--menu-dots-bold]" />
                    </button>
                    {menu === i.id && (
                        <span data-move-menu role="group" aria-label={`Move ${i.key} to`}>
                            <small>Move to…</small>
                            {STATUSES.filter((s) => s !== i.status).map((s) => (
                                <button type="button" onclick={() => ((menu = ""), moveTo(i, s, column(s).length))}>
                                    {label(s)}
                                </button>
                            ))}
                            {projects.find((p) => p.id === i.projectId)?.sprints &&
                                m(AddToReleaseMenu, {
                                    projectId: i.projectId,
                                    itemId: i.id,
                                    ondone: (message: string) => {
                                        menu = "";
                                        status = message;
                                        m.redraw();
                                    },
                                })}
                        </span>
                    )}
                </span>
            )}
            {cardBody(i)}
        </li>
    );

    const columns = (list: Array<Item>, lane = "") => (
        <div data-board>
            {STATUSES.map((s) => {
                const cards = list.filter((i) => i.status === s),
                    shut = collapsed.has(s);
                return (
                    <section
                        data-column={s}
                        data-collapsed={shut ? "true" : undefined}
                        aria-label={`${label(s)}, ${cards.length} items`}
                        ondragover={(e: DragEvent) => canWrite && e.preventDefault()}
                        ondrop={(e: DragEvent) => {
                            e.preventDefault();
                            over = "";
                            const item = items.find((i) => i.id === dragged);
                            if (item && canWrite) moveTo(item, s, column(s).length);
                        }}
                    >
                        <header>
                            <i class={STATUS_ICON[s]} aria-hidden="true" />
                            <h2>{label(s)}</h2>
                            <span data-column-count>{cards.length}</span>
                            {canWrite && !shut && (
                                <button type="button" aria-label={`Add item to ${label(s)}`} onclick={() => addItem(s)}>
                                    <i class="vp:i-[solar--add-circle-linear]" />
                                </button>
                            )}
                            <button
                                type="button"
                                data-collapse
                                aria-label={`${shut ? "Expand" : "Collapse"} ${label(s)}`}
                                aria-expanded={shut ? "false" : "true"}
                                onclick={() => {
                                    shut ? collapsed.delete(s) : collapsed.add(s);
                                    try {
                                        localStorage.setItem(COLLAPSED, JSON.stringify([...collapsed]));
                                    } catch {}
                                }}
                            >
                                <i class={shut ? "vp:i-[solar--alt-arrow-right-linear]" : "vp:i-[solar--alt-arrow-left-linear]"} />
                            </button>
                        </header>
                        {!shut && <ul aria-label={`${label(s)} cards${lane ? ` of ${lane}` : ""}`}>{cards.map(card)}</ul>}
                        {!shut && canWrite && (
                            <button type="button" data-add-here onclick={() => addItem(s)}>
                                + Add item
                            </button>
                        )}
                    </section>
                );
            })}
        </div>
    );

    const lanes = () => {
        const groups = new Map<string, { title: string; who?: Who | null; epic?: Item; items: Array<Item> }>();
        for (const i of items) {
            if (params.group === "epic") {
                if (i.type === "Epic") continue;
                const id = i.epic?.id ?? "";
                if (!groups.has(id)) groups.set(id, { title: i.epic?.title ?? "No epic", epic: epics.find((e) => e.id === id), items: [] });
                groups.get(id)!.items.push(i);
            } else {
                const id = i.assignee?.id ?? "";
                if (!groups.has(id)) groups.set(id, { title: i.assignee?.name ?? "Unassigned", who: i.assignee, items: [] });
                groups.get(id)!.items.push(i);
            }
        }
        return [...groups.entries()]
            .sort(([a, x], [b, y]) => (!a ? 1 : !b ? -1 : x.title.localeCompare(y.title)))
            .map(([id, g]) => {
                const shut = closedLanes.has(id);
                return (
                    <section data-lane={g.title} key={`lane-${id}`}>
                        <h2>
                            <button type="button" aria-expanded={shut ? "false" : "true"} onclick={() => (shut ? closedLanes.delete(id) : closedLanes.add(id))}>
                                <i class={shut ? "vp:i-[solar--alt-arrow-right-linear]" : "vp:i-[solar--alt-arrow-down-linear]"} aria-hidden="true" />
                                {params.group === "assignee" && avatar(g.who)}
                                <span>{g.title}</span>
                                <span data-column-count>{g.items.length}</span>
                            </button>
                        </h2>
                        {g.epic?.members?.length ? <span data-faces>{g.epic.members.map(avatar)}</span> : null}
                        {g.epic?.progress && progressBar(g.epic.progress)}
                        {!shut && columns(g.items, g.title)}
                    </section>
                );
            });
    };

    // ---------------------------------------------------------------- list, table, calendar
    const link = (i: Item) => (
        <button type="button" data-link onclick={() => openItem(i)}>
            {i.title}
        </button>
    );
    const check = (i: Item) =>
        canWrite && <input type="checkbox" class="vp:checkbox vp:checkbox-xs" aria-label={`Select ${i.key}`} checked={selected.has(i.id)} onchange={() => toggle(i.id)} />;

    const list = () => (
        <ul
            data-work-list
            onkeydown={(e: KeyboardEvent) => {
                // arrows, Page Up/Down, Home and End move between rows while a row itself has focus (j/k keep working)
                const row = e.target as HTMLElement;
                if (!row.matches?.("[data-kb-row]") || e.metaKey || e.ctrlKey || e.altKey) return;
                const step = { ArrowDown: 1, ArrowUp: -1, PageDown: 10, PageUp: -10 }[e.key] as number | undefined,
                    all = [...(e.currentTarget as HTMLElement).querySelectorAll<HTMLElement>("[data-kb-row]")],
                    at = all.indexOf(row),
                    to = e.key === "Home" ? 0 : e.key === "End" ? all.length - 1 : step === undefined ? -1 : Math.max(0, Math.min(all.length - 1, at + step));
                if (to < 0) return;
                e.preventDefault();
                all[to]?.focus();
            }}
        >
            {items.map((i, n) => (
                <li key={i.id} aria-setsize={total} aria-posinset={n + 1} data-row={i.key} data-kb-row data-kb-item={i.id} data-kb-key={i.key} data-kb-write={String(canWrite)} tabindex="-1">
                    {check(i)}
                    <span data-key>
                        {kindMark(i)}
                        {i.key}
                    </span>
                    {link(i)}
                    {i.subtasks && (
                        <span data-chip data-subtasks>
                            {i.subtasks.done}/{i.subtasks.total}
                            <span data-sr> subtasks done</span>
                        </span>
                    )}
                    <span data-chip data-status={i.status}>
                        {label(i.status)}
                    </span>
                    {priorityChip(i.priority)}
                    {pointsChip(i)}
                    {sprintChip(i)}
                    {avatar(i.assignee)}
                    {blockedNote(i)}
                    {waitingNote(i)}
                </li>
            ))}
        </ul>
    );

    const sortValue = (i: Item): string | number => {
        if (sort.by === "key") return Number(i.key.split("-").pop());
        if (sort.by === "title") return i.title.toLowerCase();
        if (sort.by === "status") return STATUSES.indexOf(i.status);
        if (sort.by === "priority") return PRIORITIES.indexOf(i.priority);
        if (sort.by === "assignee") return i.assignee?.name ?? "￿";
        if (sort.by === "due") return i.dueDate ?? "￿";
        if (sort.by === "start") return i.startDate ?? "￿";
        if (sort.by === "effort") return i.effortHours ?? Number.MAX_VALUE;
        return i.updatedAt ?? "";
    };
    const table = () => (
        <div data-table-scroll tabindex="0" role="region" aria-label="Work items table">
            <table data-work-table>
                <thead>
                    <tr>
                        {canWrite && (
                            <th scope="col">
                                <span data-sr>Select</span>
                            </th>
                        )}
                        {COLUMNS.map(([key, title]) => (
                            <th scope="col" aria-sort={sort.by === key ? (sort.up ? "ascending" : "descending") : "none"}>
                                <button type="button" onclick={() => (sort = { by: key, up: sort.by === key ? !sort.up : true })}>
                                    {title}
                                    {sort.by === key ? (sort.up ? " ↑" : " ↓") : ""}
                                </button>
                            </th>
                        ))}
                    </tr>
                </thead>
                <tbody>
                    {[...items]
                        .sort((a, b) => (sortValue(a) < sortValue(b) ? -1 : sortValue(a) > sortValue(b) ? 1 : 0) * (sort.up ? 1 : -1))
                        .map((i) => (
                            <tr key={i.id} data-row={i.key}>
                                {canWrite && <td>{check(i)}</td>}
                                <td>
                                    {kindMark(i)} {i.key}
                                </td>
                                <td>
                                    {link(i)} {waitingNote(i)}
                                </td>
                                <td>{label(i.status)}</td>
                                <td>{priorityChip(i.priority)}</td>
                                <td>{person(i.assignee)}</td>
                                <td>{i.startDate && shortDay(i.startDate)}</td>
                                <td>{i.dueDate && shortDay(i.dueDate)}</td>
                                <td>{i.effortHours ?? ""}</td>
                                <td>{i.updatedAt && moment(i.updatedAt)}</td>
                            </tr>
                        ))}
                </tbody>
            </table>
        </div>
    );

    const calendar = () => {
        const undated = items.filter((i) => !i.dueDate).length;
        const shift = (by: number) => {
            const d = new Date(year, month + by, 1);
            (month = d.getMonth()), (year = d.getFullYear());
        };
        return (
            <section data-calendar aria-label="Calendar">
                <header>
                    {button("‹", () => shift(-1), { "aria-label": "Previous month" })}
                    <h2>{new Date(year, month, 1).toLocaleDateString(undefined, { month: "long", year: "numeric" })}</h2>
                    {button("›", () => shift(1), { "aria-label": "Next month" })}
                    <p data-muted>{undated === 1 ? "1 item has no due date." : `${undated} items have no due date.`}</p>
                </header>
                <div data-month>
                    {["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"].map((d) => (
                        <b>{d}</b>
                    ))}
                    {monthGrid(year, month)
                        .flat()
                        .map((day) => (
                            <div data-day={day ?? undefined}>
                                {day && <small>{Number(day.slice(8))}</small>}
                                {day &&
                                    items
                                        .filter((i) => i.dueDate === day)
                                        .map((i) => (
                                            <button type="button" data-due-item={i.key} data-overdue={overdue(i) ? "true" : undefined} onclick={() => openItem(i)}>
                                                {kindMark(i)} {i.key} {i.title}
                                            </button>
                                        ))}
                            </div>
                        ))}
                </div>
            </section>
        );
    };

    const eventList = (events: Array<Event>, withKey: boolean) => (
        <ol data-history>
            {events.map((e) => (
                <li key={e.id} data-event={e.type}>
                    <p>
                        {withKey && e.itemKey && <b>{e.itemKey} </b>}
                        <b>{e.actor.name}</b> {e.actor.kind === "agent" ? badge(e.actor) : <span data-kind>{e.actor.kind}</span>} {describeEvent(e)}
                    </p>
                    <small>
                        {moment(e.at)} · {label(e.credential)}
                    </small>
                    {e.undoChangeId &&
                        button(
                            "Undo",
                            () =>
                                run(async () => {
                                    await api(`/work-tracker/changes/${e.undoChangeId}/undo`, "POST");
                                    status = "Change undone";
                                    await reload(e.itemId!);
                                    changed("page");
                                }),
                            { "aria-label": `Undo: ${e.actor.name} ${describeEvent(e)}`, "data-undo-change": true },
                        )}
                </li>
            ))}
        </ol>
    );

    // ---------------------------------------------------------------- dialogs and the item panel
    const escape = (e: KeyboardEvent) => {
        if (e.key !== "Escape") return;
        e.stopPropagation();
        e.preventDefault();
        const field = (e.target as HTMLElement).closest("input, textarea, select") as HTMLElement | null;
        // the first press leaves a field being edited (what was typed is kept and saved), the next one closes
        if (field) (e.currentTarget as HTMLElement).focus();
        else close();
    };
    const panel = (title: string, body: m.Children, tools?: m.Children) => (
        // Braces matter: Mithril cancels the event when a handler returns false, which would block typing and submit.
        <div
            data-backdrop
            onclick={(e: MouseEvent) => {
                if (e.target === e.currentTarget) close();
            }}
        >
            <section
                data-panel
                role="dialog"
                aria-modal="true"
                aria-label={title}
                tabindex={-1}
                oncreate={(v: m.VnodeDOM) => (v.dom as HTMLElement).focus()}
                onkeydown={(e: KeyboardEvent) => {
                    escape(e);
                }}
            >
                <header>
                    <h2>{title}</h2>
                    <span>
                        {tools}
                        {button("Close", close)}
                    </span>
                </header>
                {error && (
                    <p data-error role="alert">
                        {error}
                    </p>
                )}
                {body}
            </section>
        </div>
    );

    const input = (form: any, key: string, attrs: Record<string, unknown> = {}, tag = "input.vp:input.vp:input-sm") =>
        m(tag, { name: key, value: form[key], oninput: (e: globalThis.Event) => (form[key] = value(e)), ...attrs });
    const send = (label_: string) => (
        <button type="submit" class="vp:btn vp:btn-sm vp:btn-primary" aria-disabled={saving ? "true" : "false"}>
            {label_}
        </button>
    );
    const onsubmit = (fn: () => Promise<void>) => (e: globalThis.Event) => {
        e.preventDefault();
        submit(fn);
    };

    const projectDialog = () =>
        panel(
            "New project",
            <form
                onsubmit={onsubmit(async () => {
                    const p = await api<Project>("/work-tracker/projects", "POST", projectForm);
                    projects = [...projects, p];
                    dialog = "";
                    go({ project: p.id });
                })}
            >
                {field("Name", input(projectForm, "name", { required: true, maxlength: 120 }))}
                {field("Key", <input class="vp:input vp:input-sm" required maxlength="10" value={projectForm.key} oninput={(e: globalThis.Event) => (projectForm.key = value(e).toUpperCase())} />)}
                {send("Create project")}
            </form>,
        );

    const importDialog = () => {
        const project = projects.find((p) => p.id === projectId());
        return panel(
            "Import work items from a CSV",
            project ? m(WorkImport, { projectId: project.id, projectName: project.name, onChanged: () => run(loadItems), onClose: close }) : <p>Choose a project first.</p>,
        );
    };

    const itemDialog = () =>
        panel(
            "New work item",
            <form
                onsubmit={onsubmit(async () => {
                    const { projectId: project, assigneeId, epicId, labels, effortHours, ...rest } = itemForm;
                    await api("/work-tracker/items", "POST", {
                        ...rest, projectId: Number(project), assigneeId: Number(assigneeId), epicId: Number(epicId), labels: splitLabels(labels),
                        effortHours: effortHours === "" ? undefined : Number(effortHours),
                    });
                    await loadItems();
                    close();
                })}
            >
                {field("Title", input(itemForm, "title", { required: true, maxlength: 200 }))}
                {field("Project", select(itemForm.projectId, projects.map((p) => <option value={p.id}>{p.name}</option>), (v) => ((itemForm.projectId = v), (itemForm.epicId = "0")), { name: "project" }))}
                {field("Status", select(itemForm.status, options(STATUSES), (v) => (itemForm.status = v), { name: "status" }))}
                {field("Type", select(itemForm.type, options(TYPES), (v) => (itemForm.type = v), { name: "type" }))}
                {field("Priority", select(itemForm.priority, options(PRIORITIES), (v) => (itemForm.priority = v), { name: "priority" }))}
                {field("Assignee", select(itemForm.assigneeId, [<option value="0">Unassigned</option>, assigneeOptions()], (v) => (itemForm.assigneeId = v), { name: "assignee" }))}
                {itemForm.type !== "Epic" && field("Epic", select(itemForm.epicId, epicOptions(itemForm.projectId), (v) => (itemForm.epicId = v), { name: "epic" }))}
                {field("Labels (comma separated)", input(itemForm, "labels"))}
                {itemForm.type !== "Milestone" && field("Start date", input(itemForm, "startDate", { type: "date" }))}
                {field("Due date", input(itemForm, "dueDate", { type: "date" }))}
                {itemForm.type !== "Milestone" && field("Effort (hours)", input(itemForm, "effortHours", { type: "number", min: "0", max: "1000", step: "0.25" }))}
                {field("Repeat", select(itemForm.repeat, options(REPEATS), (v) => (itemForm.repeat = v), { name: "repeat" }))}
                {field("Description", input(itemForm, "description", { rows: 4 }, "textarea.vp:textarea.vp:textarea-sm"))}
                {send("Create work item")}
            </form>,
        );

    const linksSection = (d: Detail) => (
        <section data-links aria-label="Evidence and links">
            <h3>Evidence and links</h3>
            <ul>
                {d.links.filter((l) => l.kind !== "Attachment").map((l) => {
                    const href = linkHref(l.kind === "Cover" ? { ...l, kind: "WorkDocument" } : l);
                    return (
                        <li key={l.id} data-item-link={l.kind}>
                            <span data-label>{label(l.kind)}</span>
                            {!href ? (
                                <span data-muted>{l.title}</span>
                            ) : href.startsWith("/") ? (
                                m(m.route.Link, { href }, l.title)
                            ) : (
                                <a href={href} target="_blank" rel="noopener noreferrer">
                                    {l.title}
                                </a>
                            )}
                            {d.canEdit &&
                                button(
                                    "Remove",
                                    () =>
                                        run(async () => {
                                            await api(`/work-tracker/items/${d.item.id}/links/${l.id}`, "DELETE");
                                            await reload(d.item.id);
                                        }),
                                    { "aria-label": `Remove link ${l.title}` },
                                )}
                        </li>
                    );
                })}
            </ul>
            {d.canEdit && (
                <form
                    data-add-link
                    onsubmit={onsubmit(async () => {
                        await api(`/work-tracker/items/${d.item.id}/links`, "POST", linkForm);
                        linkForm = { ...emptyLink(), kind: linkForm.kind };
                        await reload(d.item.id);
                    })}
                >
                    {field("Kind", select(linkForm.kind, options(LINK_KINDS), (v) => ((linkForm = { ...emptyLink(), kind: v }), (error = ""), loadTargets(v)), { name: "kind" }))}
                    {["CollabThread", "WorkDocument", "Cover"].includes(linkForm.kind)
                        ? field(
                              label(linkForm.kind),
                              select(linkForm.targetId, [<option value="">Choose…</option>, targets.map((t) => <option value={t.id}>{t.name}</option>)], (v) => (linkForm.targetId = v), {
                                  name: "target",
                                  required: true,
                              }),
                          )
                        : [
                              field("Web address (https)", input(linkForm, "url", { required: true })),
                              field("Title (optional)", input(linkForm, "title")),
                          ]}
                    <button type="submit" class="vp:btn vp:btn-sm" aria-disabled={saving ? "true" : "false"}>
                        Add link
                    </button>
                </form>
            )}
        </section>
    );

    // ---------------------------------------------------------------- structure: subtasks, dependencies, projects, files
    const openRow = (x: Item, extra?: m.Children) => (
        <li key={x.id} data-related={x.key}>
            <button type="button" onclick={() => openItem(x)} aria-label={`Open ${x.key} ${x.title}`}>
                {kindMark(x)} {x.key} {x.title}
            </button>
            <span data-chip data-status={x.status}>
                {label(x.status)}
            </span>
            {avatar(x.assignee)}
            {x.dueDate && <small>due {shortDay(x.dueDate)}</small>}
            {extra}
        </li>
    );

    const subtasksSection = (d: Detail) => {
        const i = d.item;
        return (
            <section data-subtasks aria-label="Subtasks">
                <h3>Subtasks</h3>
                {i.parent && (
                    <p data-meta>
                        Subtask of <button type="button" onclick={() => go({ item: i.parent!.key })}>{i.parent.key} {i.parent.title}</button>
                    </p>
                )}
                {i.subtasks ? <p data-subtask-count>{i.subtasks.done}/{i.subtasks.total} done</p> : <p data-muted>No subtasks.</p>}
                <ul>{(d.subtasks ?? []).map((x) => openRow(x))}</ul>
                {d.canEdit && (
                    <form
                        data-add-subtask
                        onsubmit={onsubmit(async () => {
                            await api("/work-tracker/items", "POST", {
                                projectId: Number(i.projectId), parentId: Number(i.id), title: subForm.title,
                                assigneeId: Number(subForm.assigneeId), dueDate: subForm.dueDate,
                            });
                            subForm = emptySubtask();
                            await reload(i.id);
                        })}
                    >
                        {field("Subtask title", input(subForm, "title", { required: true, maxlength: 200 }))}
                        {field("Assignee", select(subForm.assigneeId, [<option value="0">Unassigned</option>, assigneeOptions()], (v) => (subForm.assigneeId = v), { name: "subtask-assignee" }))}
                        {field("Due date", input(subForm, "dueDate", { type: "date" }))}
                        {send("Add subtask")}
                    </form>
                )}
            </section>
        );
    };

    const previewShift = (i: Item) =>
        run(async () => {
            shifting = (await api<{ items: Array<ShiftLine> }>(`/work-tracker/items/${i.id}/shift`)).items;
            if (!shifting.length) status = "Nothing needs to move.";
        });
    const confirmShift = (i: Item) =>
        run(async () => {
            const r = await api<{ moved: number; undoBatch?: string }>(`/work-tracker/items/${i.id}/shift`, "POST", shiftPayload(shifting!));
            shifting = null;
            remember([r.undoBatch], `${r.moved} items moved`);
            status = `${r.moved} items moved`;
            await reload(i.id);
            changed("page");
        });

    const shiftSection = (d: Detail) =>
        shifting && shifting.length > 0 ? (
            <div data-shift role="group" aria-label="Shift the items that wait on this one">
                <p>These items will move so that each starts when {d.item.key} is due:</p>
                <ul>
                    {shifting.map((l) => (
                        <li key={l.id}>
                            <b>{l.key}</b> {l.title} <small>({l.owner?.name ?? "Unassigned"})</small>
                            <span data-dates>{shiftDates(l, shortDay)}</span>
                            {!l.canChange && <small data-refused> You can't change this item, so nothing can move.</small>}
                        </li>
                    ))}
                </ul>
                {button("Confirm", () => confirmShift(d.item), { class: "vp:btn-primary", disabled: !canConfirmShift(shifting), "data-shift-confirm": true })}
                {button("Cancel", () => (shifting = null), { "data-shift-cancel": true })}
            </div>
        ) : null;

    const dependenciesSection = (d: Detail) => {
        const i = d.item;
        const remove = (x: Item) =>
            button(
                "Remove",
                () =>
                    run(async () => {
                        await api(`/work-tracker/items/${i.id}/blockers/${x.id}`, "DELETE");
                        await reload(i.id);
                    }),
                { "aria-label": `Remove dependency on ${x.key}` },
            );
        return (
            <section data-dependencies aria-label="Dependencies">
                <h3>Dependencies</h3>
                {waitingNote(i)}
                {(d.clashes ?? []).map((c) => (
                    <p data-clash role="alert">
                        <i class="vp:i-[solar--danger-triangle-linear]" aria-hidden="true" />
                        <b>Date clash</b> {clashText(c, shortDay)}
                    </p>
                ))}
                <h4>Blocked by</h4>
                {d.blockedBy?.length ? (
                    <ul data-blocked-by>
                        {d.blockedBy.map((x) => openRow(x, d.canEdit && remove(x)))}
                    </ul>
                ) : (
                    <p data-muted>Waits on nothing.</p>
                )}
                <h4>Blocking</h4>
                {d.blocking?.length ? <ul data-blocking>{d.blocking.map((x) => openRow(x))}</ul> : <p data-muted>Blocks nothing.</p>}
                {d.canEdit && d.blocking?.length ? button("Shift them too", () => previewShift(i), { "data-shift-open": true }) : null}
                {shiftSection(d)}
                {d.canEdit && (
                    <form
                        data-add-blocker
                        onsubmit={onsubmit(async () => {
                            await api(`/work-tracker/items/${i.id}/blockers`, "POST", { blocker: blockerKey });
                            blockerKey = "";
                            await reload(i.id);
                            changed("page");
                        })}
                    >
                        {field("Blocked by (item key, for example AIF-3)", <input class="vp:input vp:input-sm" name="blocker" required maxlength="20" value={blockerKey} oninput={(e: globalThis.Event) => (blockerKey = value(e))} />)}
                        {send("Add blocker")}
                    </form>
                )}
            </section>
        );
    };

    const projectsSection = (d: Detail) => {
        const i = d.item,
            here = new Set([i.projectId, ...(i.otherProjects ?? []).map((p) => p.id)]);
        return (
            <section data-projects aria-label="Projects">
                <h3>Projects</h3>
                <p data-meta>Home: {i.projectName}</p>
                <ul>
                    {(i.otherProjects ?? []).map((p) => (
                        <li key={p.id} data-also-in={p.key}>
                            Also in {p.name}
                            {d.canEdit &&
                                button(
                                    "Remove",
                                    () =>
                                        run(async () => {
                                            await api(`/work-tracker/items/${i.id}/projects/${p.id}`, "DELETE");
                                            await reload(i.id);
                                        }),
                                    { "aria-label": `Remove from ${p.name}` },
                                )}
                        </li>
                    ))}
                </ul>
                {d.canEdit && (
                    <form
                        data-add-project
                        onsubmit={onsubmit(async () => {
                            await api(`/work-tracker/items/${i.id}/projects/${homeId}`, "PUT");
                            homeId = "0";
                            await reload(i.id);
                        })}
                    >
                        {field("Add to project", select(homeId, [<option value="0">Choose…</option>, projects.filter((p) => !here.has(p.id) && !p.archived).map((p) => <option value={p.id}>{p.name}</option>)], (v) => (homeId = v), { name: "extra-project", required: true }))}
                        {send("Add to project")}
                    </form>
                )}
            </section>
        );
    };

    const attachmentsSection = (d: Detail) => {
        const i = d.item;
        return (
            <section data-attachments aria-label="Attached files">
                <h3>Attached files</h3>
                <ul>
                    {d.links
                        .filter((l) => l.kind === "Attachment")
                        .map((l) => {
                            const href = linkHref(l);
                            return (
                                <li key={l.id} data-attachment>
                                    {href ? m(m.route.Link, { href }, l.title) : <span data-muted>{l.title}</span>}
                                    {d.canEdit &&
                                        button(
                                            "Remove",
                                            () =>
                                                run(async () => {
                                                    await api(`/work-tracker/items/${i.id}/links/${l.id}`, "DELETE");
                                                    await reload(i.id);
                                                }),
                                            { "aria-label": `Remove file ${l.title}` },
                                        )}
                                </li>
                            );
                        })}
                </ul>
                {d.canEdit &&
                    (files === null ? (
                        button("Attach file", () =>
                            run(async () => {
                                files = (await api<{ items: Array<{ id: string; name: string; kind: string }> }>("/workiq/files?view=recent")).items.filter((f) => f.kind !== "folder");
                            }),
                        )
                    ) : (
                        <form
                            data-attach
                            onsubmit={onsubmit(async () => {
                                await api(`/work-tracker/items/${i.id}/links`, "POST", { kind: "Attachment", targetId: fileId });
                                files = null;
                                fileId = "";
                                await reload(i.id);
                            })}
                        >
                            {field("WorkIQ file", select(fileId, [<option value="">Choose…</option>, files.map((f) => <option value={f.id}>{f.name}</option>)], (v) => (fileId = v), { name: "file", required: true }))}
                            {send("Attach")}
                            {button("Cancel", () => ((files = null), (fileId = "")))}
                        </form>
                    ))}
            </section>
        );
    };

    const shortWho = (name: string) => name.replace(/\s*\(ai agent\)$/i, "");
    const mentions = () => {
        const typed = mentionAt(comment, caret);
        if (typed === null) return [];
        const t = typed.toLowerCase();
        // a finished name (with its trailing space) is no longer a search
        if (people.some((p) => `${shortWho(p.name).toLowerCase()} ` === t)) return [];
        return people.filter((p) => shortWho(p.name).toLowerCase().startsWith(t)).slice(0, 6);
    };
    const mention = (p: Who) => {
        const at = comment.lastIndexOf("@", caret - 1),
            text = `@${shortWho(p.name)} `;
        comment = comment.slice(0, at) + text + comment.slice(caret);
        caret = at + text.length;
        requestAnimationFrame(() => {
            const box = document.querySelector<HTMLTextAreaElement>("[data-comments] textarea");
            box?.focus();
            box?.setSelectionRange(caret, caret);
        });
    };
    const react = (c: Comment, emoji: string) =>
        run(async () => {
            const r = await api<{ reactions: Comment["reactions"] }>(`/work-tracker/comments/${c.id}/reactions`, "PUT", { emoji });
            c.reactions = r.reactions;
        });
    const reactionsRow = (d: Detail, c: Comment) => (
        <div data-reactions>
            {(c.reactions ?? []).map((r) => (
                <button
                    type="button"
                    data-reaction={r.emoji}
                    aria-pressed={r.mine ? "true" : "false"}
                    aria-label={`${r.emoji} ${r.count}: ${r.names.join(", ")}`}
                    title={r.names.join(", ")}
                    disabled={!d.canComment}
                    onclick={() => react(c, r.emoji)}
                >
                    {r.emoji} {r.count}
                </button>
            ))}
            {d.canComment && (
                <select
                    class="vp:select vp:select-xs"
                    aria-label="Add reaction"
                    value=""
                    onchange={(e: globalThis.Event) => {
                        const el = e.target as HTMLSelectElement,
                            emoji = el.value;
                        el.value = "";
                        if (emoji) react(c, emoji);
                    }}
                >
                    <option value="">React…</option>
                    {REACTIONS.filter((x) => !c.reactions?.some((r) => r.emoji === x && r.mine)).map((x) => (
                        <option value={x}>{x}</option>
                    ))}
                </select>
            )}
        </div>
    );
    const decisionSection = (d: Detail) => {
        const i = d.item;
        if (i.type !== "Approval") return null;
        const decide = (decision: string) =>
            run(async () => {
                await api(`/work-tracker/items/${i.id}/decision`, "POST", { decision });
                delete drafts.status;
                await reload(i.id);
                changed("page");
            });
        return (
            <section data-decision aria-label="Approval">
                <h3>Approval</h3>
                <p>{i.decision ? <span data-chip>{i.decision}</span> : <span data-muted>Waiting for {i.assignee?.name ?? "someone to be assigned"}.</span>}</p>
                {d.decided && (
                    <p data-decided data-meta>
                        Decided by {person(d.decided.by)} <small>{moment(d.decided.at)}</small>
                    </p>
                )}
                {d.canDecide && (
                    <span data-decisions>
                        {button("Approve", () => decide("approve"), { class: "vp:btn-primary" })}
                        {button("Request changes", () => decide("changes"))}
                        {button("Reject", () => decide("reject"))}
                    </span>
                )}
            </section>
        );
    };

    const commentsSection = (d: Detail) => (
        <section data-comments aria-label="Comments">
            <h3>Comments</h3>
            <ul>
                {d.comments.map((c: Comment) => (
                    <li key={c.id}>
                        <p data-meta>
                            {person(c.author)} <small>{moment(c.createdAt)}</small>
                        </p>
                        <p data-text>{c.text}</p>
                        {reactionsRow(d, c)}
                    </li>
                ))}
            </ul>
            {d.canComment && (
                <form
                    onsubmit={onsubmit(async () => {
                        const sent = comment;
                        await api(`/work-tracker/items/${d.item.id}/comments`, "POST", { text: sent });
                        if (comment === sent) comment = ""; // keep anything typed while it was saving
                        await reload(d.item.id);
                    })}
                >
                    {field(
                        "Add a comment (type @ to mention)",
                        <textarea
                            class="vp:textarea vp:textarea-sm"
                            name="comment"
                            rows="3"
                            maxlength="4000"
                            required
                            value={comment}
                            oninput={(e: globalThis.Event) => {
                                comment = value(e);
                                caret = (e.target as HTMLTextAreaElement).selectionStart;
                            }}
                            onkeyup={(e: KeyboardEvent) => (caret = (e.target as HTMLTextAreaElement).selectionStart)}
                            onclick={(e: MouseEvent) => (caret = (e.target as HTMLTextAreaElement).selectionStart)}
                            onkeydown={(e: KeyboardEvent) => {
                                const first = mentions()[0];
                                // Enter or Tab takes the first name offered; the others are reached with Tab and picked with Enter
                                if (e.key === "Enter" && first && !e.shiftKey) (e.preventDefault(), mention(first));
                            }}
                        />,
                    )}
                    {mentions().length > 0 && (
                        <ul data-mentions aria-label="Mention">
                            {mentions().map((p) => (
                                <li key={p.id}>
                                    <button type="button" onclick={() => mention(p)}>
                                        {avatar(p)} {p.name}
                                    </button>
                                </li>
                            ))}
                        </ul>
                    )}
                    {send("Comment")}
                </form>
            )}
        </section>
    );

    const blockSection = (d: Detail) => {
        const i = d.item;
        return (
            <section data-block aria-label="Blocked">
                <h3>Blocked</h3>
                {i.blocked ? (
                    [
                        blockedNote(i),
                        <p data-meta>Marked by {person(i.blocked.by)}</p>,
                        d.canEdit &&
                            button("Unblock", () =>
                                run(async () => {
                                    await api(`/work-tracker/items/${i.id}/blocked`, "DELETE");
                                    await reload(i.id);
                                }),
                            ),
                    ]
                ) : d.canEdit && i.status !== "Done" ? (
                    <form
                        data-block-form
                        onsubmit={onsubmit(async () => {
                            await api(`/work-tracker/items/${i.id}/blocked`, "PUT", { reason: blockForm.reason, unblockerId: Number(blockForm.unblockerId) });
                            blockForm = { reason: "", unblockerId: "0" };
                            await reload(i.id);
                        })}
                    >
                        {field("Reason", input(blockForm, "reason", { required: true, maxlength: 200 }))}
                        {field("Who can unblock (optional)", select(blockForm.unblockerId, [<option value="0">Nobody named</option>, assigneeOptions()], (v) => (blockForm.unblockerId = v), { name: "unblocker" }))}
                        <button type="submit" class="vp:btn vp:btn-sm" aria-disabled={saving ? "true" : "false"}>
                            Mark blocked
                        </button>
                    </form>
                ) : (
                    <p data-muted>Not blocked.</p>
                )}
            </section>
        );
    };

    const itemPanel = (d: Detail) => {
        const i = d.item,
            off = !d.canEdit;
        const copy = button("Copy link", () => {
            const url = `${location.origin}/workiq/work?project=${i.projectId}&item=${i.key}`;
            navigator.clipboard?.writeText(url).then(
                () => ((status = "Link copied"), m.redraw()),
                () => ((error = "The link couldn't be copied. It is in the address bar."), m.redraw()),
            );
        });
        return panel(
            `${i.key} ${i.title}`,
            [
                <div role="tablist" data-tabs>
                    {(["details", "history"] as const).map((t) => (
                        <button type="button" role="tab" aria-selected={tab === t ? "true" : "false"} onclick={() => (tab = t)}>
                            {t === "details" ? "Details" : "History"}
                        </button>
                    ))}
                </div>,
                tab === "history" ? (
                    eventList(history, false)
                ) : (
                    <div role="tabpanel" aria-busy={busy ? "true" : "false"}>
                        {field("Title", <input class="vp:input vp:input-sm" maxlength="200" disabled={off} {...edit("title", i.title, (v) => patch(i, { title: v }), true)} />)}
                        <div data-fields>
                            {field("Status", m("select.vp:select.vp:select-sm", { ...edit("status", i.status, (v) => move(i, v)), disabled: off }, options(STATUSES)))}
                            {field("Priority", m("select.vp:select.vp:select-sm", { ...edit("priority", i.priority, (v) => patch(i, { priority: v })), disabled: off }, options(PRIORITIES)))}
                            {field("Type", m("select.vp:select.vp:select-sm", { ...edit("type", i.type, (v) => patch(i, { type: v })), disabled: off }, options(TYPES)))}
                            {(i.points != null || projects.find((p) => p.id === i.projectId)?.sprints) &&
                                field(
                                    "Story points",
                                    m(
                                        "select.vp:select.vp:select-sm",
                                        { ...edit("points", i.points == null ? "" : String(i.points), (v) => patch(i, v === "" ? { clearPoints: true } : { points: Number(v) })), disabled: off },
                                        [<option value="">Not estimated</option>, ...POINTS.map((p) => <option value={String(p)}>{p}</option>)],
                                    ),
                                )}
                            {i.sprint && <p data-item-sprint>Sprint: {i.sprint.name}</p>}
                            {projects.find((p) => p.id === i.projectId)?.sprints && field("Release", m(ReleaseSelect, { projectId: i.projectId, itemId: i.id, disabled: off }))}
                            {field(
                                "Assignee",
                                m("select.vp:select.vp:select-sm", { ...edit("assignee", i.assignee?.id ?? "0", (v) => patch(i, { assigneeId: Number(v) })), disabled: off }, [
                                    <option value="0">Unassigned</option>,
                                    assigneeOptions(),
                                ]),
                            )}
                            {i.type !== "Epic" &&
                                field("Epic", m("select.vp:select.vp:select-sm", { ...edit("epic", i.epic?.id ?? "0", (v) => patch(i, { epicId: Number(v) })), disabled: off }, epicOptions(i.projectId, i.id)))}
                            {i.type !== "Milestone" && field("Start date", <input class="vp:input vp:input-sm" type="date" disabled={off} {...edit("start", i.startDate ?? "", (v) => patch(i, { startDate: v }), true)} />)}
                            {field(i.type === "Milestone" ? "Date" : "Due date", <input class="vp:input vp:input-sm" type="date" disabled={off} {...edit("due", i.dueDate ?? "", (v) => patch(i, { dueDate: v }), true)} />)}
                            {i.type !== "Milestone" &&
                                field("Effort (hours)", <input class="vp:input vp:input-sm" type="number" min="0" max="1000" step="0.25" disabled={off} {...edit("effort", i.effortHours == null ? "" : String(i.effortHours), (v) => patch(i, effortChange(v)), true)} />)}
                            {field("Repeat", m("select.vp:select.vp:select-sm", { ...edit("repeat", i.repeat ?? "None", (v) => patch(i, { repeat: v })), disabled: off }, options(REPEATS)))}
                            {field(
                                "Parent",
                                m("select.vp:select.vp:select-sm", { ...edit("parent", i.parent?.id ?? "0", (v) => patch(i, { parentId: Number(v) })), disabled: off }, [
                                    <option value="0">No parent</option>,
                                    parentChoices(items, i).map((x) => <option value={x.id}>{x.key} {x.title}</option>),
                                ]),
                            )}
                            {field("Labels", <input class="vp:input vp:input-sm" disabled={off} {...edit("labels", i.labels.join(", "), (v) => patch(i, { labels: splitLabels(v) }), true)} />)}
                        </div>
                        <p data-meta>
                            Assigned to {person(i.assignee)}
                            {i.assignee && m(m.route.Link, { href: `/workiq/work/people/${i.assignee.id}`, "data-profile-link": true }, "Work profile")}
                        </p>
                        {i.progress && progressBar(i.progress)}
                        {decisionSection(d)}
                        {field("Description", <textarea class="vp:textarea vp:textarea-sm" rows="3" disabled={off} {...edit("description", i.description ?? "", (v) => patch(i, { description: v }), true)} />)}
                        {subtasksSection(d)}
                        {dependenciesSection(d)}
                        {blockSection(d)}
                        {projectsSection(d)}
                        {attachmentsSection(d)}
                        {d.source && (
                            <p data-item-source>
                                <i class="vp:i-[solar--link-round-linear]" aria-hidden="true" />{" "}
                                <a href={d.source.kind === "recording" ? `/collab/recordings?r=${d.source.recordingId}&t=${d.source.second ?? 0}` : `/collab/chat?c=${d.source.channelId}&m=${d.source.messageId}`}>
                                    {d.source.label}
                                </a>
                            </p>
                        )}
                        {linksSection(d)}
                        {commentsSection(d)}
                    </div>
                ),
            ],
            [
                d.following !== undefined &&
                    button(
                        d.following ? "Unfollow" : "Follow",
                        () =>
                            run(async () => {
                                const r = await api<{ following: boolean }>(`/work-tracker/items/${i.id}/follow`, "PUT", { following: !d.following });
                                d.following = r.following;
                                status = r.following ? `Following ${i.key}` : `No longer following ${i.key}`;
                            }),
                        { "data-follow": true },
                    ),
                copy,
            ],
        );
    };

    // ---------------------------------------------------------------- Ask PulseIQ beside the board
    const askPanel = () => (
        <aside data-ask-panel aria-label="Ask PulseIQ">
            <header>
                <h2>Ask PulseIQ</h2>
                {button("Close", () => (asking = false), { "aria-label": "Close Ask PulseIQ" })}
            </header>
            <form
                onsubmit={(e: globalThis.Event) => {
                    e.preventDefault();
                    asked = question.trim();
                }}
            >
                {field("Ask about work", <input class="vp:input vp:input-sm" name="question" value={question} placeholder="Who is working on…?" oninput={(e: globalThis.Event) => (question = value(e))} />)}
                <button type="submit" class="vp:btn vp:btn-sm vp:btn-primary">
                    Ask
                </button>
            </form>
            <p data-suggestions>
                {["What is blocked?", "Which items need me?"].map((q) => button(q, () => ((question = q), (asked = q))))}
            </p>
            {asked &&
                m(WorkAnswer, {
                    question: asked,
                    onopen: (i: Item) => {
                        opener = i.key;
                        go({ project: i.projectId, item: i.key });
                    },
                    onanswer: (found: boolean) => {
                        if (!found) window.location.assign(`/?ask=${encodeURIComponent(asked)}`);
                    },
                })}
        </aside>
    );

    // ---------------------------------------------------------------- page
    const head = () => {
        const project = projects.find((p) => p.id === projectId());
        return (
            <header data-head>
                <h1>{projectId() === "all" ? "All projects" : (project?.name ?? "Work")}</h1>
                <div role="group" aria-label="View" data-views>
                    {views().map(([v, name]) => (
                        <button type="button" aria-pressed={view() === v ? "true" : "false"} onclick={() => go({ view: v === "board" ? "" : v })}>
                            {name}
                        </button>
                    ))}
                </div>
                <span data-spacer />
                <input
                    type="search"
                    class="vp:input vp:input-sm"
                    name="search"
                    aria-label="Search work items"
                    placeholder="Search key, title, text, comments"
                    value={search}
                    oninput={(e: globalThis.Event) => {
                        search = value(e);
                        clearTimeout(searchTimer);
                        searchTimer = setTimeout(() => go({ q: search.trim() }), 200);
                    }}
                />
                {canWrite && project && !project.sprints && button("Plan sprints", () => planSprints(project), { "data-plan-sprints": true })}
                {canAdmin && project && button("Import CSV", () => ((opener = ""), (error = ""), (dialog = "import")), { "data-import-csv": true })}
                {canAdmin && button("New project",() => ((opener = ""), (error = ""), (projectForm = { name: "", key: "" }), (dialog = "project")))}
                {canWrite && button("New work item", () => addItem(), { class: "vp:btn-primary", disabled: !projects.length })}
                {button("Ask PulseIQ", () => (asking = !asking), { "aria-pressed": asking ? "true" : "false", "data-ask-work": true })}
            </header>
        );
    };
    const planSprints = (project: Project) =>
        run(async () => {
            await api(`/work-tracker/projects/${project.id}/sprints/enable`, "POST");
            project.sprints = true;
            status = `Sprints are on for ${project.name}`;
            go({ view: "backlog" });
        });
    const filtered = () => !!(params.q || params.assignee || params.sprint || CHIPS.some(([k]) => params[k]));
    const filters = () => (
        <div data-filters role="group" aria-label="Quick filters">
            {CHIPS.map(([key, name]) => (
                <button type="button" data-filter-chip={key} aria-pressed={params[key] ? "true" : "false"} onclick={() => go({ [key]: params[key] ? "" : "1" })}>
                    {name}
                </button>
            ))}
            {params.assignee &&
                button(`Assignee: ${people.find((p) => p.id === params.assignee)?.name ?? params.assignee} ✕`, () => go({ assignee: "" }), { "data-filter-chip": "assignee" })}
            {view() === "board" && (
                <label data-group-by>
                    <span>Group by</span>
                    {select(params.group ?? "", [<option value="">None</option>, <option value="assignee">Assignee</option>, <option value="epic">Epic</option>], (v) => go({ group: v }), { name: "group" })}
                </label>
            )}
            {canAdmin && (
                <label data-check>
                    <input type="checkbox" class="vp:checkbox vp:checkbox-sm" checked={agentLog} onchange={(e: globalThis.Event) => ((agentLog = (e.target as HTMLInputElement).checked), run(loadItems))} />
                    <span>Agent actions only</span>
                </label>
            )}
        </div>
    );
    // My work and Inbox: their own heading and body around the same panel
    const personal = () => (
        <div data-work-main>
            <header data-head>
                <h1>{page === "my" ? "My work" : "Inbox"}</h1>
                <span data-spacer />
                {canWrite && button("New work item", () => addItem(), { class: "vp:btn-primary", disabled: !projects.length })}
                {button("Shortcuts (?)", openShortcuts)}
            </header>
            <p role="status" data-live>
                {status}
            </p>
            {error && !detail && !dialog && (
                <p data-error role="alert">
                    {error}
                </p>
            )}
            {page === "my" ? m(MyWork, { onopen: openItem }) : m(Inbox, { onopen: openItem })}
        </div>
    );
    const bulkBar = () =>
        canWrite &&
        selected.size > 0 && (
            <div data-bulk role="group" aria-label="Change selected items">
                <b>{selected.size} selected</b>
                {select("", [<option value="">Set status…</option>, options(STATUSES)], (v) => v && bulk({ status: v }), { name: "bulk-status", "aria-label": "Set status of selected" })}
                {select("", [<option value="">Set assignee…</option>, <option value="0">Unassigned</option>, assigneeOptions()], (v) => v && bulk({ assigneeId: Number(v) }), { name: "bulk-assignee", "aria-label": "Set assignee of selected" })}
                {button("Clear selection", () => selected.clear())}
            </div>
        );

    return {
        oninit: () => {
            document.title = page === "my" ? "My work" : page === "inbox" ? "Inbox" : "Work";
            window.addEventListener("work:changed", onChanged);
            load();
        },
        onremove: () => window.removeEventListener("work:changed", onChanged),
        onupdate: () => {
            const now = readRoute();
            if (!loaded || norm(now) === seenRoute) return;
            seenRoute = norm(now);
            apply(now);
        },
        view: () =>
            m(
                WorkShell,
                { projects, current: page ?? (loaded ? projectId() : "") },
                <section data-work data-asking={asking ? "true" : undefined}>
                    {page ? (
                        personal()
                    ) : (
                    <div data-work-main>
                        {head()}
                        {filters()}
                        <p role="status" data-live>
                            {status}
                        </p>
                        {error && !detail && !dialog && (
                            <p data-error role="alert">
                                {error}
                            </p>
                        )}
                        {view() === "board" && planning() && !agentLog && m(SprintBar, { projectId: projectId(), value: params.sprint ?? "", onselect: (v: string) => go({ sprint: v }) })}
                        {!PLANNING_VIEWS.includes(view()) && bulkBar()}
                        {!loaded ? (
                            <p class="vp:h-24 vp:skeleton" />
                        ) : agentLog ? (
                            activity.length ? (
                                [
                                    eventList(activity, true),
                                    moreActivity && button("Show older activity", () => !busy && run(() => loadActivity(activity[activity.length - 1].id)), { "data-older": true }),
                                ]
                            ) : (
                                <p data-muted>No agent actions yet.</p>
                            )
                        ) : !projects.length ? (
                            !error && <p data-muted>{canAdmin ? "No projects yet. Create one to start tracking work." : "No projects yet."}</p>
                        ) : view() === "backlog" ? (
                            m(BacklogView, { projectId: projectId(), onopen: openItem, onstarted: (id: string) => go({ view: "", sprint: id }) })
                        ) : view() === "report" ? (
                            m(ReportView, { projectId: projectId(), onopen: openItem })
                        ) : view() === "releases" ? (
                            m(ReleasesView, { projectId: projectId(), onopen: openItem })
                        ) : !total && filtered() && !busy ? (
                            <p data-empty>No work items match. Try other words or turn off a filter.</p>
                        ) : view() === "list" ? (
                            [list(), moreFooter()]
                        ) : view() === "table" ? (
                            [table(), moreFooter()]
                        ) : view() === "calendar" ? (
                            [calendar(), moreFooter()]
                        ) : params.group === "assignee" || params.group === "epic" ? (
                            [<div data-lanes>{lanes()}</div>, moreFooter()]
                        ) : (
                            [columns(items), moreFooter()]
                        )}
                    </div>
                    )}
                    {asking && askPanel()}
                    {dialog === "project" ? projectDialog() : dialog === "import" ? importDialog() : dialog === "item" ? itemDialog() : detail ? itemPanel(detail) : null}
                </section>,
            ),
    };
};

export const MyWorkPage: m.Component = { view: () => m(WorkPage, { page: "my", key: "my" } as any) };
export const InboxPage: m.Component = { view: () => m(WorkPage, { page: "inbox", key: "inbox" } as any) };
