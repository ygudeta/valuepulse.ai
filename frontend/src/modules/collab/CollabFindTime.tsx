import m from "mithril";
import { $U } from "@core/utilities";
import type { Collab } from "./collab";
import { collabApi, zone } from "./collab";

const tx = (s: string) => s;

const when = (iso: string, end?: string) => {
    const a = new Date(iso);
    const day = a.toLocaleDateString([], { weekday: "short", month: "short", day: "numeric" });
    const t = (d: Date) => d.toLocaleTimeString([], { hour: "numeric", minute: "2-digit" });
    return `${day}, ${t(a)}${end ? ` – ${t(new Date(end))}` : ""}`;
};

const hm = (mins: number) => `${String(Math.floor(mins / 60)).padStart(2, "0")}:${String(mins % 60).padStart(2, "0")}`;
const mins = (v: string) => {
    const [h, mi] = v.split(":").map(Number);
    return (h ?? 0) * 60 + (mi ?? 0);
};
// Monday first
const DAY_ORDER = [1, 2, 3, 4, 5, 6, 0];
const DAY_NAMES = ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"];

type Attrs = {
    guests: Array<string>;
    minutes: number;
    title: string;
    /** the organizer picked a slot: fill the form */
    onpick: (start: Date) => void;
    /** a poll was sent */
    onpolled: () => void;
};

/**
 * Find a time (in the meeting form): the best five times when everybody is free, from free/busy only, with each
 * person's own local time. When nothing fits it says who blocks which hours and offers a poll for company members.
 */
export const FindATime: m.ClosureComponent<Attrs> = () => {
    const s = {
        open: false,
        loading: false,
        days: 7,
        res: null as Collab.FindResult | null,
        error: "",
        active: 0,
        hours: null as Collab.WorkingHours | null,
        hoursOpen: false,
        savingHours: false,
        poll: null as null | { title: string; picked: Set<string>; sending: boolean },
        sent: false,
    };
    let key = "";

    const attendees = (a: Attrs) => a.guests;
    const run = async (a: Attrs) => {
        if (!attendees(a).length) {
            s.res = null;
            s.error = tx("Add at least one guest first.");
            return;
        }
        s.loading = true;
        s.error = "";
        key = JSON.stringify([a.guests, a.minutes, s.days]);
        try {
            s.res = await collabApi.findTime({ attendees: a.guests, minutes: a.minutes, days: s.days, timeZone: zone() });
            s.active = 0;
        } catch {
            s.res = null;
            s.error = tx("Couldn't look up availability. Try again.");
        }
        s.loading = false;
        m.redraw();
    };
    const toggle = (a: Attrs) => {
        s.open = !s.open;
        if (s.open) {
            run(a);
            if (!s.hours) collabApi.workingHours(zone()).then((h) => ((s.hours = h), m.redraw())).catch(() => {});
        }
    };

    const personLine = (p: Collab.FoundPerson) => (
        <li data-free={p.free}>
            <b>{p.name}</b>
            <span>
                {p.free ? tx("free") : tx("busy")} · {p.local} · {p.offset}
                {p.clocksChange ? ` · ${tx("clocks change")}` : ""}
            </span>
        </li>
    );

    const slotRows = (a: Attrs, slots: Array<Collab.FoundSlot>) => (
        <ul
            data-find-slots
            aria-label={tx("Suggested times")}
            onkeydown={(ev: KeyboardEvent) => {
                const buttons = Array.from((ev.currentTarget as HTMLElement).querySelectorAll<HTMLButtonElement>("button[data-slot]"));
                const at = buttons.indexOf(document.activeElement as HTMLButtonElement);
                if (at < 0 || !["ArrowDown", "ArrowUp", "Home", "End"].includes(ev.key)) return;
                ev.preventDefault();
                const next = ev.key == "Home" ? 0 : ev.key == "End" ? buttons.length - 1 : Math.max(0, Math.min(buttons.length - 1, at + (ev.key == "ArrowDown" ? 1 : -1)));
                s.active = next;
                buttons[next]!.focus();
            }}
        >
            {slots.map((slot, i) => (
                <li>
                    <button
                        type="button"
                        data-slot
                        data-free-all={slot.free == slot.total}
                        tabindex={i == s.active ? 0 : -1}
                        aria-label={`${when(slot.start, slot.end)}, ${slot.free} of ${slot.total} free`}
                        aria-describedby={`find-slot-${i}`}
                        onfocus={() => (s.active = i)}
                        onclick={() => {
                            a.onpick(new Date(slot.start));
                            s.open = false;
                        }}
                    >
                        <strong>{when(slot.start, slot.end)}</strong>
                        <em>
                            {slot.free} of {slot.total} free
                        </em>
                        <ul id={`find-slot-${i}`} data-find-people>
                            {slot.people.map(personLine)}
                        </ul>
                    </button>
                </li>
            ))}
        </ul>
    );

    const startPoll = (a: Attrs) => {
        const r = s.res;
        if (!r) return;
        const seen = new Set<string>();
        const chosen = [...r.nearMisses, ...r.slots].filter((x) => (seen.has(x.start) ? false : (seen.add(x.start), true))).slice(0, 10);
        s.poll = { title: a.title.trim() || tx("Meeting"), picked: new Set(chosen.map((x) => x.start)), sending: false };
        s.sent = false;
    };

    const pollForm = (a: Attrs) => {
        const p = s.poll!;
        const r = s.res!;
        const seen = new Set<string>();
        const options = [...r.nearMisses, ...r.slots].filter((x) => (seen.has(x.start) ? false : (seen.add(x.start), true))).slice(0, 10);
        return (
            <form
                data-find-poll
                onsubmit={async (ev: Event) => {
                    ev.preventDefault();
                    if (!p.picked.size || p.sending) return;
                    p.sending = true;
                    try {
                        await collabApi.createPoll({
                            title: p.title.trim(),
                            minutes: a.minutes,
                            timeZone: zone(),
                            attendees: a.guests,
                            slots: [...p.picked],
                        });
                        $U.toast.open({ type: "success", message: tx("Poll sent. People answer in Calendar › Polls.") });
                        s.poll = null;
                        s.open = false;
                        a.onpolled();
                    } catch {
                        p.sending = false;
                    }
                    m.redraw();
                }}
            >
                <h4>{tx("Ask people to vote")}</h4>
                <p>{tx("Only company members get the poll. They answer yes, maybe or no for each time you pick.")}</p>
                <label>
                    {tx("Title")}
                    <input type="text" value={p.title} oninput={(ev: Event) => (p.title = (ev.target as HTMLInputElement).value)} />
                </label>
                <fieldset>
                    <legend>{tx("Times to offer (up to 10)")}</legend>
                    {options.length == 0 && <p>{tx("No candidate times in this window. Widen the window and try again.")}</p>}
                    {options.map((o) => (
                        <label data-option>
                            <input
                                type="checkbox"
                                checked={p.picked.has(o.start)}
                                onchange={(ev: Event) => ((ev.target as HTMLInputElement).checked ? p.picked.add(o.start) : p.picked.delete(o.start))}
                            />
                            {when(o.start, o.end)} <small>({o.free} of {o.total} free)</small>
                        </label>
                    ))}
                </fieldset>
                <div data-find-actions>
                    <button type="submit" data-primary disabled={!p.picked.size || !p.title.trim() || p.sending}>
                        {p.sending ? tx("Sending…") : tx("Send poll")}
                    </button>
                    <button type="button" data-link onclick={() => (s.poll = null)}>
                        {tx("Back")}
                    </button>
                </div>
            </form>
        );
    };

    const hoursEditor = (a: Attrs) => {
        const h = s.hours;
        if (!h) return null;
        return (
            <form
                data-find-hours
                onsubmit={async (ev: Event) => {
                    ev.preventDefault();
                    s.savingHours = true;
                    try {
                        s.hours = await collabApi.saveWorkingHours({ timeZone: h.timeZone, days: h.days, start: h.start, end: h.end });
                        $U.toast.open({ type: "success", message: tx("Working hours saved.") });
                        s.hoursOpen = false;
                        run(a);
                    } catch {
                        /* the error is shown by the request layer */
                    }
                    s.savingHours = false;
                    m.redraw();
                }}
            >
                <fieldset>
                    <legend>{tx("Your working days")}</legend>
                    {DAY_ORDER.map((d) => (
                        <label>
                            <input
                                type="checkbox"
                                checked={h.days.includes(d)}
                                onchange={(ev: Event) => (h.days = (ev.target as HTMLInputElement).checked ? [...h.days, d] : h.days.filter((x) => x != d))}
                            />
                            {DAY_NAMES[d]!.slice(0, 3)}
                        </label>
                    ))}
                </fieldset>
                <label>
                    {tx("From")}
                    <input type="time" step="900" value={hm(h.start)} onchange={(ev: Event) => (h.start = mins((ev.target as HTMLInputElement).value))} />
                </label>
                <label>
                    {tx("Until")}
                    <input type="time" step="900" value={hm(h.end)} onchange={(ev: Event) => (h.end = mins((ev.target as HTMLInputElement).value))} />
                </label>
                <label>
                    {tx("Time zone")}
                    <input type="text" value={h.timeZone} onchange={(ev: Event) => (h.timeZone = (ev.target as HTMLInputElement).value.trim())} />
                </label>
                <div data-find-actions>
                    <button type="submit" data-primary disabled={s.savingHours || !h.days.length || h.end <= h.start}>
                        {tx("Save working hours")}
                    </button>
                </div>
            </form>
        );
    };

    const empty = (a: Attrs, r: Collab.FindResult) => (
        <div data-find-empty role="status">
            <h4>{tx("No time works for everyone")}</h4>
            <p>
                {tx("No slot of")} {r.minutes} {tx("minutes inside everyone's working hours is free in the next")} {r.days} {tx("days.")}
            </p>
            {r.blockers.length > 0 && (
                <ul>
                    {r.blockers.map((b) => (
                        <li>{b.text}</li>
                    ))}
                </ul>
            )}
            <p>{tx("What would help: a shorter meeting, a wider window, or a vote.")}</p>
            <div data-find-actions>
                <button type="button" data-primary onclick={() => startPoll(a)}>
                    {tx("Ask people to vote")}
                </button>
                <button
                    type="button"
                    data-link
                    onclick={() => {
                        s.days = Math.min(30, s.days * 2);
                        run(a);
                    }}
                    disabled={s.days >= 30}
                >
                    {tx("Look further ahead")}
                </button>
            </div>
        </div>
    );

    return {
        view: ({ attrs: a }) => {
            const now = JSON.stringify([a.guests, a.minutes, s.days]);
            if (s.open && !s.loading && key && key != now) key = now; // the form changed; the list stays until asked again
            const r = s.res;
            return (
                <div data-find-a-time>
                    <button type="button" data-find-open aria-expanded={s.open} onclick={() => toggle(a)}>
                        <i class="vp:i-[solar--calendar-search-linear]" /> {tx("Find a time")}
                    </button>
                    {s.open && (
                        <section data-find-panel aria-label={tx("Find a time")}>
                            <div data-find-bar>
                                <label>
                                    {tx("Look")}
                                    <select
                                        value={String(s.days)}
                                        onchange={(ev: Event) => {
                                            s.days = Number((ev.target as HTMLSelectElement).value);
                                            run(a);
                                        }}
                                    >
                                        <option value="7">{tx("7 days ahead")}</option>
                                        <option value="14">{tx("14 days ahead")}</option>
                                        <option value="30">{tx("30 days ahead")}</option>
                                    </select>
                                </label>
                                <button type="button" data-link onclick={() => run(a)}>
                                    {tx("Refresh")}
                                </button>
                                <button type="button" data-link aria-expanded={s.hoursOpen} onclick={() => (s.hoursOpen = !s.hoursOpen)}>
                                    {tx("My working hours")}
                                </button>
                            </div>
                            {s.hoursOpen && hoursEditor(a)}
                            {s.loading && <p role="status">{tx("Looking for a time…")}</p>}
                            {s.error && <p role="alert">{s.error}</p>}
                            {!s.loading && r && s.poll == null && (
                                <>
                                    {r.skipped.length > 0 && (
                                        <p data-find-note>
                                            {tx("Not checked (not company members):")} {r.skipped.join(", ")}
                                        </p>
                                    )}
                                    {r.slots.length > 0 ? (
                                        <>
                                            <p data-find-note>
                                                {tx("Best times when everyone is free. Arrow keys move, Enter picks.")} {tx("Times shown in your time zone")} ({zone()}).
                                            </p>
                                            {slotRows(a, r.slots)}
                                            <div data-find-actions>
                                                <button type="button" data-link onclick={() => startPoll(a)}>
                                                    {tx("None of these? Ask people to vote")}
                                                </button>
                                            </div>
                                        </>
                                    ) : (
                                        empty(a, r)
                                    )}
                                </>
                            )}
                            {s.poll && r && pollForm(a)}
                        </section>
                    )}
                </div>
            );
        },
    };
};

// ---------------------------------------------------------------- polls (Calendar › Polls)

const ANSWERS: Array<["yes" | "maybe" | "no", string]> = [
    ["yes", "Yes"],
    ["maybe", "Maybe"],
    ["no", "No"],
];

/** Calendar › Polls: the polls you asked and the ones you were asked to answer. */
export const CollabPolls: m.ClosureComponent<{ open?: string | null; onclose: () => void; onchange: () => void }> = ({ attrs }) => {
    const s = {
        rows: null as Array<Collab.PollRow> | null,
        poll: null as Collab.Poll | null,
        busy: false,
    };
    const loadRows = async () => {
        try {
            s.rows = await collabApi.polls();
        } catch {
            s.rows = [];
        }
        m.redraw();
    };
    const openPoll = async (id: string) => {
        try {
            s.poll = await collabApi.poll(id);
        } catch {
            s.poll = null;
        }
        m.redraw();
    };
    loadRows();
    if (attrs.open) openPoll(attrs.open);

    const answer = async (p: Collab.Poll, slot: Collab.PollSlot, a: "yes" | "maybe" | "no") => {
        if (s.busy) return;
        s.busy = true;
        try {
            s.poll = await collabApi.votePoll(p.id, { [slot.id]: a });
            loadRows();
        } catch {
            /* shown by the request layer */
        }
        s.busy = false;
        m.redraw();
    };
    const pick = async (p: Collab.Poll, slot: Collab.PollSlot) => {
        if (s.busy) return;
        s.busy = true;
        try {
            s.poll = await collabApi.pickPoll(p.id, slot.id);
            $U.toast.open({ type: "success", message: tx("Meeting created and invites sent.") });
            loadRows();
            attrs.onchange();
        } catch {
            /* shown by the request layer */
        }
        s.busy = false;
        m.redraw();
    };
    const close = async (p: Collab.Poll) => {
        try {
            s.poll = await collabApi.closePoll(p.id);
            loadRows();
        } catch {
            /* shown by the request layer */
        }
        m.redraw();
    };

    const voteGrid = (p: Collab.Poll) => (
        <ul data-poll-slots>
            {p.slots.map((slot) => (
                <li>
                    <span>{when(slot.start, slot.end)}</span>
                    <span role="group" aria-label={`${when(slot.start, slot.end)}: ${tx("your answer")}`} data-answers>
                        {ANSWERS.map(([a, label]) => (
                            <button
                                type="button"
                                data-answer={a}
                                aria-pressed={slot.mine == a}
                                aria-label={`${label}, ${when(slot.start, slot.end)}`}
                                disabled={p.status != "open"}
                                onclick={() => answer(p, slot, a)}
                            >
                                {label}
                            </button>
                        ))}
                    </span>
                </li>
            ))}
        </ul>
    );

    const organizerGrid = (p: Collab.Poll) => {
        const voters = p.slots[0]?.answers ?? [];
        return (
            <table data-poll-grid>
                <caption>{tx("Answers per time. Yes counts 2, maybe 1, no 0.")}</caption>
                <thead>
                    <tr>
                        <th scope="col">{tx("Person")}</th>
                        {p.slots.map((slot) => (
                            <th scope="col" data-chosen={p.chosenSlotId == slot.id}>
                                {when(slot.start, slot.end)}
                            </th>
                        ))}
                    </tr>
                </thead>
                <tbody>
                    {voters.map((v) => (
                        <tr>
                            <th scope="row">{v.name}</th>
                            {p.slots.map((slot) => {
                                const a = slot.answers?.find((x) => x.userId == v.userId)?.answer;
                                return (
                                    <td data-a={a ?? "none"}>
                                        <span>{a ? (a == "yes" ? "Yes" : a == "maybe" ? "Maybe" : "No") : "—"}</span>
                                        <span class="vp:sr-only">{a ? "" : tx("no answer yet")}</span>
                                    </td>
                                );
                            })}
                        </tr>
                    ))}
                </tbody>
                <tfoot>
                    <tr>
                        <th scope="row">{tx("Score")}</th>
                        {p.slots.map((slot) => (
                            <td>
                                <b>{slot.score}</b> <small>({slot.yes} yes · {slot.maybe} maybe · {slot.no} no)</small>
                            </td>
                        ))}
                    </tr>
                    {p.status == "open" && (
                        <tr>
                            <th scope="row">{tx("Pick")}</th>
                            {p.slots.map((slot) => (
                                <td>
                                    <button type="button" data-primary disabled={s.busy} aria-label={`${tx("Pick")} ${when(slot.start, slot.end)}`} onclick={() => pick(p, slot)}>
                                        {tx("Pick this time")}
                                    </button>
                                </td>
                            ))}
                        </tr>
                    )}
                </tfoot>
            </table>
        );
    };

    return {
        view: () => (
            <div
                data-pop-backdrop
                data-center
                onclick={(ev: MouseEvent) => void (ev.target == ev.currentTarget && attrs.onclose())}
                onkeydown={(ev: KeyboardEvent) => void (ev.key == "Escape" && attrs.onclose())}
            >
                <section data-polls role="dialog" aria-modal="true" aria-label={tx("Polls")}>
                    <header>
                        <h3>{tx("Polls")}</h3>
                        <button type="button" aria-label={tx("Close")} onclick={() => attrs.onclose()}>
                            <i class="vp:i-[solar--close-circle-linear]" />
                        </button>
                    </header>
                    <div data-polls-body>
                        <nav aria-label={tx("Your polls")}>
                            {s.rows === null && <p role="status">{tx("Loading…")}</p>}
                            {s.rows && s.rows.length == 0 && <p>{tx("No polls yet. Use Find a time › Ask people to vote.")}</p>}
                            <ul>
                                {(s.rows ?? []).map((r) => (
                                    <li>
                                        <button type="button" data-active={s.poll?.id == r.id} onclick={() => openPoll(r.id)}>
                                            <b>{r.title}</b>
                                            <small>
                                                {r.isOrganizer ? tx("You asked") : `${tx("From")} ${r.organizer}`} · {r.status == "open" ? (r.isOrganizer || r.answered ? tx("open") : tx("needs your answer")) : tx("closed")}
                                            </small>
                                        </button>
                                    </li>
                                ))}
                            </ul>
                        </nav>
                        <article data-poll-detail>
                            {!s.poll && <p>{tx("Choose a poll to see its times.")}</p>}
                            {s.poll && (
                                <>
                                    <h4>{s.poll.title}</h4>
                                    <p data-poll-meta>
                                        {s.poll.minutes} {tx("minutes")} · {tx("asked by")} {s.poll.organizer} · {s.poll.people.map((x) => x.name).join(", ")} ·{" "}
                                        {tx("times shown in your time zone")} ({zone()})
                                    </p>
                                    {s.poll.status == "closed" && (
                                        <p data-poll-closed role="status">
                                            {s.poll.chosenSlotId ? tx("Closed: the meeting was created and invites were sent.") : tx("Closed.")}
                                        </p>
                                    )}
                                    {s.poll.isOrganizer ? organizerGrid(s.poll) : voteGrid(s.poll)}
                                    {s.poll.isOrganizer && s.poll.status == "open" && (
                                        <details data-poll-mine>
                                            <summary>{tx("Your own answers")}</summary>
                                            {voteGrid(s.poll)}
                                        </details>
                                    )}
                                    {s.poll.isOrganizer && s.poll.status == "open" && (
                                        <div data-find-actions>
                                            <button type="button" data-link onclick={() => close(s.poll!)}>
                                                {tx("Close without a meeting")}
                                            </button>
                                        </div>
                                    )}
                                </>
                            )}
                        </article>
                    </div>
                </section>
            </div>
        ),
    };
};
