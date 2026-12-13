import m from "mithril";
import { $U } from "@core/utilities";
import { PageWrapper } from "@elements/PageWrapper";
import { describeEvent, label, linkHref, LINK_KINDS, PRIORITIES, STATUSES, TYPES, type Comment, type Detail, type Event, type Item, type Project, type Who } from "./model";

/** Work (/work): projects and work items for people and AI agents, as a board or a list, with each item's history. */

const api = <T,>(url: string, method = "GET", body?: unknown): Promise<T> =>
    $U.http.query<any>({ url, method, ...(body !== undefined ? { body } : {}), background: true } as any) as Promise<T>;
const value = (e: globalThis.Event) => (e.target as HTMLInputElement).value;
const badge = (who?: Who | null) => (who?.kind === "agent" ? <span data-agent-badge>AI agent</span> : null);
const person = (who?: Who | null) => (who ? [<span>{who.name}</span>, badge(who)] : <span data-muted>Unassigned</span>);
const when = (at: string) => new Date(at).toLocaleString(undefined, { dateStyle: "medium", timeStyle: "short" });
const emptyItem = () => ({ title: "", type: "Task", priority: "Medium", assigneeId: "0", labels: "", dueDate: "", description: "" });
const emptyLink = () => ({ kind: "PullRequest", url: "", title: "", targetId: "" });
const splitLabels = (s: string) => s.split(",").map((x) => x.trim()).filter(Boolean);

export const WorkPage: m.ClosureComponent = () => {
    let projects: Array<Project> = [],
        people: Array<Who> = [],
        items: Array<Item> = [],
        activity: Array<Event> = [],
        history: Array<Event> = [],
        detail: Detail | null = null,
        canWrite = false,
        canAdmin = false,
        loaded = false,
        error = "",
        status = "",
        projectId = "",
        view: "board" | "list" = "board",
        agentsOnly = false,
        tab: "details" | "history" = "details",
        dialog: "" | "project" | "item" = "",
        dragged = "",
        busy = false,
        comment = "",
        opener: HTMLElement | null = null;
    const filter = { status: "", assignee: "", type: "", label: "" };
    let projectForm = { name: "", key: "" },
        itemForm = emptyItem(),
        linkForm = emptyLink(),
        targets: Array<{ id: string; name: string }> = [];

    // only the server's own wording is shown: a failure with no body would otherwise read "null"
    const fail = (e: any) => (error = e?.response?.message || "Something went wrong. Try again.");

    // Controls stay enabled while saving (disabling the focused one drops keyboard focus), so requests run one at a time.
    let pending = 0,
        queue: Promise<unknown> = Promise.resolve(),
        focusKey = "";
    const focusItem = (key: string, control: string) => document.querySelector<HTMLElement>(`[data-card="${key}"] ${control}, [data-row="${key}"] ${control}`)?.focus();
    /** A redraw can remove the focused element (a card moves column, a link is removed): put focus back nearby. */
    const keepFocus = () => {
        const active = document.activeElement;
        if (active && active !== document.body && active.isConnected) return;
        const open = document.querySelector<HTMLElement>("[data-work] [data-panel]");
        if (open) open.focus();
        else if (focusKey) focusItem(focusKey, "[data-status-menu]");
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

    const PAGE = 200;// the server's page of workspace history
    let moreActivity = false;
    const loadActivity = async (before?: string) => {
        const page = await api<Array<Event>>(`/work-tracker/history?actorKind=agent${before ? `&before=${before}` : ""}`);
        activity = before ? [...activity, ...page] : page;
        moreActivity = page.length === PAGE;
    };
    const loadItems = async () => {
        if (agentsOnly) await loadActivity();
        else if (projectId) {
            const all: Array<Item> = [];
            for (let page = 1; page <= 5; page++) {
                const r = await api<{ total: number; items: Array<Item> }>(`/work-tracker/items?project=${projectId}&page=${page}`);
                all.push(...r.items);
                if (all.length >= r.total || !r.items.length) break;
            }
            items = all;
        } else items = [];
    };
    const open = async (id: string) => {
        detail = await api<Detail>(`/work-tracker/items/${id}`);
        history = await api<Array<Event>>(`/work-tracker/items/${id}/history`);
    };
    const load = () =>
        run(async () => {
            const r = await api<{ projects: Array<Project>; canWrite: boolean; canAdmin: boolean }>("/work-tracker/projects");
            projects = r.projects;
            canWrite = r.canWrite;
            canAdmin = r.canAdmin;
            people = await api<Array<Who>>("/work-tracker/assignees");
            projectId = projectId || m.route.param("project") || projects[0]?.id || "";
            await loadItems();
            const item = m.route.param("item");
            if (item) await open(item);
        }).finally(() => ((loaded = true), m.redraw()));

    const setRoute = (item?: string) => m.route.set("/work", { project: projectId, ...(item ? { item } : {}) }, { replace: true });
    const openItem = (id: string) => {
        opener = document.activeElement as HTMLElement | null;
        tab = "details";
        comment = "";
        drafts = {};
        linkForm = emptyLink();
        run(async () => {
            await open(id);
            setRoute(id);
        });
    };
    const close = () => {
        const key = detail?.item.key;
        detail = null;
        dialog = "";
        drafts = {};
        setRoute();
        // the card that opened the panel may have been drawn again in another column
        requestAnimationFrame(() => (opener?.isConnected ? opener.focus() : key && focusItem(key, "[data-card-open], [data-link]")));
    };
    const patch = (item: Item, change: Record<string, unknown>) =>
        run(async () => {
            await api(`/work-tracker/items/${item.id}`, "PATCH", change);
            await loadItems();
            if (detail?.item.id === item.id) await open(item.id);
        });
    const move = (item: Item, next: string) => {
        if (item.status === next) return Promise.resolve(true);
        status = `${item.key} moved to ${label(next)}`;
        focusKey = item.key;
        return patch(item, { status: next });
    };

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
            if (kind === "WorkDocument")
                found = (await api<{ items: Array<{ id: string; name: string; kind: string }> }>("/workiq/files?view=recent")).items.filter((f) => f.kind !== "folder");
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
    const field = (name: string, control: m.Children) => (
        <label data-field>
            <span>{name}</span>
            {control}
        </label>
    );
    const options = (values: Array<string>) => values.map((v) => <option value={v}>{label(v)}</option>);
    const select = (current: string, values: m.Children, onchange: (v: string) => void, attrs: Record<string, unknown> = {}) =>
        m("select.vp:select.vp:select-sm", { ...attrs, value: current, onchange: (e: globalThis.Event) => onchange(value(e)) }, values);

    const shown = () =>
        items.filter(
            (i) =>
                (!filter.status || i.status === filter.status) &&
                (!filter.assignee || i.assignee?.id === filter.assignee) &&
                (!filter.type || i.type === filter.type) &&
                (!filter.label || i.labels.some((l) => l.toLowerCase().includes(filter.label.toLowerCase()))),
        );

    const statusMenu = (item: Item) => select(item.status, options(STATUSES), (v) => move(item, v), { "aria-label": `Status of ${item.key}`, "data-status-menu": true, disabled: !canWrite });

    const card = (i: Item) => (
        <li
            key={i.id}
            data-card={i.key}
            // set as an attribute: Mithril would set the DOM property, where the string "false" counts as true
            oncreate={(v: m.VnodeDOM) => v.dom.setAttribute("draggable", String(canWrite))}
            onupdate={(v: m.VnodeDOM) => v.dom.setAttribute("draggable", String(canWrite))}
            ondragstart={(e: DragEvent) => ((dragged = i.id), e.dataTransfer?.setData("text/plain", i.id))}
        >
            <button type="button" data-card-open onclick={() => openItem(i.id)}>
                <small>
                    {i.key} · {i.type}
                </small>
                <b>{i.title}</b>
            </button>
            <p data-meta>
                <span data-priority={i.priority}>{i.priority}</span>
                {i.labels.map((l) => (
                    <span data-label>{l}</span>
                ))}
                {i.dueDate && <span>Due {i.dueDate}</span>}
            </p>
            <p data-meta>{person(i.assignee)}</p>
            <p data-meta>
                <span>{i.linkCount} links</span>
                <span>{i.evidenceCount} evidence</span>
                <span>{i.commentCount} comments</span>
            </p>
            {statusMenu(i)}
        </li>
    );

    const board = () => (
        <div data-board>
            {STATUSES.map((s) => {
                const column = shown().filter((i) => i.status === s);
                return (
                    <section
                        data-column={s}
                        aria-label={`${label(s)}, ${column.length} items`}
                        ondragover={(e: DragEvent) => canWrite && e.preventDefault()}
                        ondrop={(e: DragEvent) => {
                            e.preventDefault();
                            const item = items.find((i) => i.id === dragged);
                            if (item && canWrite) move(item, s);
                        }}
                    >
                        <h2>
                            {label(s)} <span>{column.length}</span>
                        </h2>
                        <ul>{column.map(card)}</ul>
                    </section>
                );
            })}
        </div>
    );

    const list = () => (
        <table data-work-table>
            <thead>
                <tr>
                    {["Key", "Title", "Status", "Priority", "Assignee", "Labels", "Due"].map((h) => (
                        <th scope="col">{h}</th>
                    ))}
                </tr>
            </thead>
            <tbody>
                {shown().map((i) => (
                    <tr key={i.id} data-row={i.key}>
                        <td>{i.key}</td>
                        <td>
                            <button type="button" data-link onclick={() => openItem(i.id)}>
                                {i.title}
                            </button>
                        </td>
                        <td>{statusMenu(i)}</td>
                        <td>{i.priority}</td>
                        <td>{person(i.assignee)}</td>
                        <td>{i.labels.join(", ")}</td>
                        <td>{i.dueDate}</td>
                    </tr>
                ))}
            </tbody>
        </table>
    );

    const eventList = (events: Array<Event>, withKey: boolean) => (
        <ol data-history>
            {events.map((e) => (
                <li key={e.id} data-event={e.type}>
                    <p>
                        {withKey && e.itemKey && <b>{e.itemKey} </b>}
                        <b>{e.actor.name}</b> {e.actor.kind === "agent" ? badge(e.actor) : <span data-kind>{e.actor.kind}</span>} {describeEvent(e)}
                    </p>
                    <small>
                        {when(e.at)} · {label(e.credential)}
                    </small>
                </li>
            ))}
        </ol>
    );

    const panel = (title: string, body: m.Children) => (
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
                    if (e.key !== "Escape") return;
                    e.stopPropagation();
                    close();
                }}
            >
                <header>
                    <h2>{title}</h2>
                    <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={close}>
                        Close
                    </button>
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

    const projectDialog = () =>
        panel(
            "New project",
            <form
                onsubmit={(e: globalThis.Event) => {
                    e.preventDefault();
                    submit(async () => {
                        const p = await api<Project>("/work-tracker/projects", "POST", projectForm);
                        projects = [...projects, p];
                        projectId = p.id;
                        await loadItems();
                        close();
                    });
                }}
            >
                {field("Name", <input class="vp:input vp:input-sm" required maxlength="120" value={projectForm.name} oninput={(e: globalThis.Event) => (projectForm.name = value(e))} />)}
                {field("Key", <input class="vp:input vp:input-sm" required maxlength="10" value={projectForm.key} oninput={(e: globalThis.Event) => (projectForm.key = value(e).toUpperCase())} />)}
                <button type="submit" class="vp:btn vp:btn-sm vp:btn-primary" aria-disabled={saving ? "true" : "false"}>
                    Create project
                </button>
            </form>,
        );

    const itemDialog = () =>
        panel(
            "New work item",
            <form
                onsubmit={(e: globalThis.Event) => {
                    e.preventDefault();
                    submit(async () => {
                        await api("/work-tracker/items", "POST", { ...itemForm, projectId: Number(projectId), assigneeId: Number(itemForm.assigneeId), labels: splitLabels(itemForm.labels) });
                        await loadItems();
                        close();
                    });
                }}
            >
                {field("Title", <input class="vp:input vp:input-sm" name="title" required maxlength="200" value={itemForm.title} oninput={(e: globalThis.Event) => (itemForm.title = value(e))} />)}
                {field("Type", select(itemForm.type, options(TYPES), (v) => (itemForm.type = v), { name: "type" }))}
                {field("Priority", select(itemForm.priority, options(PRIORITIES), (v) => (itemForm.priority = v), { name: "priority" }))}
                {field("Assignee", select(itemForm.assigneeId, [<option value="0">Unassigned</option>, assigneeOptions()], (v) => (itemForm.assigneeId = v), { name: "assignee" }))}
                {badge(people.find((p) => p.id === itemForm.assigneeId))}
                {field("Labels (comma separated)", <input class="vp:input vp:input-sm" name="labels" value={itemForm.labels} oninput={(e: globalThis.Event) => (itemForm.labels = value(e))} />)}
                {field("Due date", <input class="vp:input vp:input-sm" type="date" name="due" value={itemForm.dueDate} oninput={(e: globalThis.Event) => (itemForm.dueDate = value(e))} />)}
                {field("Description", <textarea class="vp:textarea vp:textarea-sm" name="description" rows="4" value={itemForm.description} oninput={(e: globalThis.Event) => (itemForm.description = value(e))} />)}
                <button type="submit" class="vp:btn vp:btn-sm vp:btn-primary" aria-disabled={saving ? "true" : "false"}>
                    Create work item
                </button>
            </form>,
        );

    const linksSection = (d: Detail) => (
        <section data-links aria-label="Evidence and links">
            <h3>Evidence and links</h3>
            <ul>
                {d.links.map((l) => {
                    const href = linkHref(l);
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
                            {d.canEdit && (
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-xs vp:btn-ghost"
                                    aria-label={`Remove link ${l.title}`}
                                    onclick={() =>
                                        run(async () => {
                                            await api(`/work-tracker/items/${d.item.id}/links/${l.id}`, "DELETE");
                                            await open(d.item.id);
                                            await loadItems();
                                        })
                                    }
                                >
                                    Remove
                                </button>
                            )}
                        </li>
                    );
                })}
            </ul>
            {d.canEdit && (
                <form
                    data-add-link
                    onsubmit={(e: globalThis.Event) => {
                        e.preventDefault();
                        submit(async () => {
                            await api(`/work-tracker/items/${d.item.id}/links`, "POST", linkForm);
                            linkForm = { ...emptyLink(), kind: linkForm.kind };
                            await open(d.item.id);
                            await loadItems();
                        });
                    }}
                >
                    {field(
                        "Kind",
                        select(linkForm.kind, options(LINK_KINDS), (v) => ((linkForm = { ...emptyLink(), kind: v }), (error = ""), loadTargets(v)), { name: "kind" }),
                    )}
                    {linkForm.kind === "CollabThread" || linkForm.kind === "WorkDocument"
                        ? field(
                              label(linkForm.kind),
                              select(linkForm.targetId, [<option value="">Choose…</option>, targets.map((t) => <option value={t.id}>{t.name}</option>)], (v) => (linkForm.targetId = v), {
                                  name: "target",
                                  required: true,
                              }),
                          )
                        : [
                              field("Web address (https)", <input class="vp:input vp:input-sm" name="url" required value={linkForm.url} oninput={(e: globalThis.Event) => (linkForm.url = value(e))} />),
                              field("Title (optional)", <input class="vp:input vp:input-sm" name="title" value={linkForm.title} oninput={(e: globalThis.Event) => (linkForm.title = value(e))} />),
                          ]}
                    <button type="submit" class="vp:btn vp:btn-sm" aria-disabled={saving ? "true" : "false"}>
                        Add link
                    </button>
                </form>
            )}
        </section>
    );

    const commentsSection = (d: Detail) => (
        <section data-comments aria-label="Comments">
            <h3>Comments</h3>
            <ul>
                {d.comments.map((c: Comment) => (
                    <li key={c.id}>
                        <p data-meta>
                            {person(c.author)} <small>{when(c.createdAt)}</small>
                        </p>
                        <p data-text>{c.text}</p>
                    </li>
                ))}
            </ul>
            {d.canComment && (
                <form
                    onsubmit={(e: globalThis.Event) => {
                        e.preventDefault();
                        const sent = comment;
                        submit(async () => {
                            await api(`/work-tracker/items/${d.item.id}/comments`, "POST", { text: sent });
                            if (comment === sent) comment = ""; // keep anything typed while it was saving
                            await open(d.item.id);
                            await loadItems();
                        });
                    }}
                >
                    {field("Add a comment", <textarea class="vp:textarea vp:textarea-sm" name="comment" rows="3" maxlength="4000" required value={comment} oninput={(e: globalThis.Event) => (comment = value(e))} />)}
                    <button type="submit" class="vp:btn vp:btn-sm vp:btn-primary" aria-disabled={saving ? "true" : "false"}>
                        Comment
                    </button>
                </form>
            )}
        </section>
    );

    const itemPanel = (d: Detail) => {
        const i = d.item,
            off = !d.canEdit;
        return panel(`${i.key} ${i.title}`, [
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
                    <div data-fields>
                        {field("Status", m("select.vp:select.vp:select-sm", { ...edit("status", i.status, (v) => move(i, v)), disabled: off }, options(STATUSES)))}
                        {field("Priority", m("select.vp:select.vp:select-sm", { ...edit("priority", i.priority, (v) => patch(i, { priority: v })), disabled: off }, options(PRIORITIES)))}
                        {field("Type", m("select.vp:select.vp:select-sm", { ...edit("type", i.type, (v) => patch(i, { type: v })), disabled: off }, options(TYPES)))}
                        {field(
                            "Assignee",
                            m("select.vp:select.vp:select-sm", { ...edit("assignee", i.assignee?.id ?? "0", (v) => patch(i, { assigneeId: Number(v) })), disabled: off }, [
                                <option value="0">Unassigned</option>,
                                assigneeOptions(),
                            ]),
                        )}
                        {field("Due date", <input class="vp:input vp:input-sm" type="date" disabled={off} {...edit("due", i.dueDate ?? "", (v) => patch(i, { dueDate: v }), true)} />)}
                        {field("Labels", <input class="vp:input vp:input-sm" disabled={off} {...edit("labels", i.labels.join(", "), (v) => patch(i, { labels: splitLabels(v) }), true)} />)}
                    </div>
                    <p data-meta>Assigned to {person(i.assignee)}</p>
                    {field("Description", <textarea class="vp:textarea vp:textarea-sm" rows="3" disabled={off} {...edit("description", i.description ?? "", (v) => patch(i, { description: v }), true)} />)}
                    {linksSection(d)}
                    {commentsSection(d)}
                </div>
            ),
        ]);
    };

    return {
        oninit: () => {
            document.title = "Work";
            load();
        },
        view: () =>
            m(
                PageWrapper,
                { className: "WorkPage" },
                <section data-work>
                    <header data-head>
                        <h1>Work</h1>
                        {field(
                            "Project",
                            select(
                                projectId,
                                projects.map((p) => (
                                    <option value={p.id}>
                                        {p.name} ({p.key})
                                    </option>
                                )),
                                (v) => ((projectId = v), setRoute(), run(loadItems)),
                                { name: "project" },
                            ),
                        )}
                        {canAdmin && (
                            <button type="button" class="vp:btn vp:btn-sm" onclick={() => ((opener = document.activeElement as HTMLElement), (error = ""), (projectForm = { name: "", key: "" }), (dialog = "project"))}>
                                New project
                            </button>
                        )}
                        <span data-spacer />
                        <div role="group" aria-label="View" data-views>
                            {(["board", "list"] as const).map((v) => (
                                <button type="button" class="vp:btn vp:btn-sm" aria-pressed={view === v ? "true" : "false"} onclick={() => (view = v)}>
                                    {v === "board" ? "Board" : "List"}
                                </button>
                            ))}
                        </div>
                        {canWrite && (
                            <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" disabled={!projectId} onclick={() => ((opener = document.activeElement as HTMLElement), (error = ""), (itemForm = emptyItem()), (dialog = "item"))}>
                                New work item
                            </button>
                        )}
                    </header>
                    <div data-filters role="search" aria-label="Filter work items">
                        {field("Status", select(filter.status, [<option value="">All</option>, options(STATUSES)], (v) => (filter.status = v), { name: "filter-status" }))}
                        {field("Assignee", select(filter.assignee, [<option value="">Anyone</option>, assigneeOptions()], (v) => (filter.assignee = v), { name: "filter-assignee" }))}
                        {field("Type", select(filter.type, [<option value="">All</option>, options(TYPES)], (v) => (filter.type = v), { name: "filter-type" }))}
                        {field("Label", <input class="vp:input vp:input-sm" name="filter-label" value={filter.label} oninput={(e: globalThis.Event) => (filter.label = value(e))} />)}
                        {canAdmin && (
                            <label data-check>
                                <input type="checkbox" class="vp:checkbox vp:checkbox-sm" checked={agentsOnly} onchange={(e: globalThis.Event) => ((agentsOnly = (e.target as HTMLInputElement).checked), run(loadItems))} />
                                <span>Agent actions only</span>
                            </label>
                        )}
                    </div>
                    <p role="status" data-live>
                        {status}
                    </p>
                    {error && !detail && !dialog && (
                        <p data-error role="alert">
                            {error}
                        </p>
                    )}
                    {!loaded ? (
                        <p class="vp:h-24 vp:skeleton" />
                    ) : agentsOnly ? (
                        activity.length ? (
                            [
                                eventList(activity, true),
                                moreActivity && (
                                    <button type="button" class="vp:btn vp:btn-sm" data-older aria-disabled={busy ? "true" : "false"} onclick={() => !busy && run(() => loadActivity(activity[activity.length - 1].id))}>
                                        Show older activity
                                    </button>
                                ),
                            ]
                        ) : (
                            <p data-muted>No agent actions yet.</p>
                        )
                    ) : !projects.length ? (
                        !error && <p data-muted>{canAdmin ? "No projects yet. Create one to start tracking work." : "No projects yet."}</p>
                    ) : view === "board" ? (
                        board()
                    ) : (
                        list()
                    )}
                    {dialog === "project" ? projectDialog() : dialog === "item" ? itemDialog() : detail ? itemPanel(detail) : null}
                </section>,
            ),
    };
};
