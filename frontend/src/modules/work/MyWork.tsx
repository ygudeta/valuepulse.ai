import m from "mithril";
import { api, priorityChip, shortDay } from "./cards";
import { changeItem, localToday } from "./global";
import { GROUPS, groupFor, label, overdue, rescheduleTo, type Item } from "./model";

/** My work: every open item assigned to me across projects, in four groups, with a quick reschedule. */
export const MyWork: m.ClosureComponent<{ onopen: (i: Item) => void }> = () => {
    let rows: Array<{ group: string; item: Item }> = [],
        canWrite = false,
        loaded = false,
        error = "",
        status = "",
        queue: Promise<unknown> = Promise.resolve();

    const load = () =>
        api<{ canWrite: boolean; items: typeof rows }>(`/work-tracker/my?today=${localToday()}`)
            .then((r) => {
                rows = r.items;
                canWrite = r.canWrite;
            })
            .catch((e) => (error = e?.response?.message || "Something went wrong. Try again."))
            .finally(() => ((loaded = true), m.redraw()));
    const reload = () => void (queue = queue.then(load));

    const reschedule = (row: (typeof rows)[number], due: string) => {
        const { item } = row,
            was = { due: item.dueDate, group: row.group };
        item.dueDate = due || null; // shown at once; put back if the save is refused
        row.group = groupFor(due, row.group, localToday());
        error = "";
        status = `${item.key} ${due ? `due ${shortDay(due)}` : "has no due date"}, in ${GROUPS.find(([g]) => g === row.group)![1]}`;
        queue = queue
            .then(() => changeItem(item, { dueDate: due }))
            .then(load)
            .catch((e) => {
                item.dueDate = was.due;
                row.group = was.group;
                status = "";
                error = e?.response?.message || "The date wasn't changed. Try again.";
                m.redraw();
            });
    };

    const line = (row: (typeof rows)[number]) => {
        const i = row.item;
        return (
            <li key={i.id} data-kb-row data-kb-item={i.id} data-kb-key={i.key} data-kb-write={String(canWrite)} data-row={i.key} tabindex="0">
                <span data-key>{i.key}</span>
                <button type="button" data-kb-open data-link onclick={() => attrsOpen(i)}>
                    {i.title}
                </button>
                <span data-muted>{i.projectName}</span>
                <span data-chip data-status={i.status}>
                    {label(i.status)}
                </span>
                {priorityChip(i.priority)}
                <span data-chip data-due data-overdue={overdue(i, localToday()) ? "true" : undefined}>
                    {i.dueDate ? shortDay(i.dueDate) : "No date"}
                </span>
                {canWrite && (
                    <span data-reschedule>
                        <select
                            class="vp:select vp:select-sm"
                            aria-label={`Reschedule ${i.key}`}
                            value=""
                            onchange={(e: Event) => {
                                const el = e.target as HTMLSelectElement,
                                    choice = el.value;
                                el.value = "";
                                if (choice) reschedule(row, rescheduleTo(choice, localToday()));
                            }}
                        >
                            <option value="">Reschedule…</option>
                            <option value="today">Today</option>
                            <option value="tomorrow">Tomorrow</option>
                            <option value="nextWeek">Next week</option>
                            <option value="none">No date</option>
                        </select>
                        <input
                            type="date"
                            class="vp:input vp:input-sm"
                            aria-label={`Pick a date for ${i.key}`}
                            value={i.dueDate ?? ""}
                            onchange={(e: Event) => reschedule(row, (e.target as HTMLInputElement).value)}
                        />
                    </span>
                )}
            </li>
        );
    };

    let attrsOpen: (i: Item) => void;
    return {
        oninit: () => {
            reload();
            window.addEventListener("work:changed", reload);
        },
        onremove: () => window.removeEventListener("work:changed", reload),
        view: ({ attrs }) => {
            attrsOpen = attrs.onopen;
            return (
                <section data-my-work aria-busy={loaded ? "false" : "true"}>
                    <p role="status" data-live>
                        {status}
                    </p>
                    {error && (
                        <p data-error role="alert">
                            {error}
                        </p>
                    )}
                    {!loaded ? (
                        <p class="vp:h-24 vp:skeleton" />
                    ) : !rows.length ? (
                        !error && <p data-muted>Nothing is assigned to you. Press Q to add an item.</p>
                    ) : (
                        GROUPS.map(([group, name]) => {
                            const inside = rows.filter((r) => r.group === group);
                            return (
                                <section key={group} data-group={group} aria-label={name}>
                                    <h2>
                                        {name} <span data-column-count>{inside.length}</span>
                                    </h2>
                                    {inside.length ? <ul>{inside.map(line)}</ul> : <p data-muted>Nothing here.</p>}
                                </section>
                            );
                        })
                    )}
                </section>
            );
        },
    };
};
