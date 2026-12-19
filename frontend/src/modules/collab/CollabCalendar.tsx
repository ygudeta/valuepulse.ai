import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import type { Collab } from "./collab";
import { collabApi, clock, dayKey, hue, initials, zone } from "./collab";
import { inviteStatus, joinMeeting, meetNow, openThread } from "./CollabMeetings";
import { Recipients } from "./CollabMail";
import { RepeatField } from "./CollabRepeat";
import { CollabPolls, FindATime } from "./CollabFindTime";
import { AgentReceipts } from "@elements/AgentReceipts";

const tx = (s: string) => s;

const PEOPLE_COLORS = ["#ea580c", "#0891b2", "#9333ea", "#65a30d", "#e11d48", "#0d9488"];
type Overlay = {
    id: number;
    name: string;
    color: string;
    busy: Array<{ start: string; end: string; title: string; shared: boolean }>;
};

const HOUR = 52; // px per hour
const SNAP = 15; // minutes

type View = "day" | "week" | "month" | "schedule";
type CalKey = "mine" | "invited" | "other" | "holidays";
const CALS: Array<[CalKey, string, string]> = [
    ["mine", $L.l3502, "#4f46e5"],
    ["invited", $L.l3460, "#0d9488"],
    ["other", $L.l3503, "#d97706"],
    ["holidays", $L.l3504, "#16a34a"],
];
const calOf = (e: Collab.CalEvent): CalKey => (e.source == "calendar" ? "other" : e.isOrganizer ? "mine" : "invited");

/** US holidays (shown in the all-day row) */
const HOLIDAYS: Record<string, string> = {
    "2026-01-01": "New Year's Day",
    "2026-01-19": "Martin Luther King Jr. Day",
    "2026-02-16": "Presidents' Day",
    "2026-05-25": "Memorial Day",
    "2026-06-19": "Juneteenth",
    "2026-07-03": "Independence Day (observed)",
    "2026-07-04": "Independence Day",
    "2026-09-07": "Labor Day",
    "2026-10-12": "Columbus Day",
    "2026-11-11": "Veterans Day",
    "2026-11-26": "Thanksgiving Day",
    "2026-11-27": "Day after Thanksgiving",
    "2026-12-24": "Christmas Eve",
    "2026-12-25": "Christmas Day",
    "2026-12-31": "New Year's Eve",
    "2027-01-01": "New Year's Day",
    "2027-01-18": "Martin Luther King Jr. Day",
    "2027-02-15": "Presidents' Day",
    "2027-05-31": "Memorial Day",
    "2027-06-18": "Juneteenth (observed)",
    "2027-07-05": "Independence Day (observed)",
    "2027-09-06": "Labor Day",
    "2027-11-11": "Veterans Day",
    "2027-11-25": "Thanksgiving Day",
    "2027-12-24": "Christmas Day (observed)",
};

const day0 = (d: Date) => new Date(d.getFullYear(), d.getMonth(), d.getDate());
const addDays = (d: Date, n: number) => new Date(d.getFullYear(), d.getMonth(), d.getDate() + n);
const startOfWeek = (d: Date) => addDays(day0(d), -d.getDay()); // Sunday, like Google Calendar
const startOfMonthGrid = (d: Date) => startOfWeek(new Date(d.getFullYear(), d.getMonth(), 1));
const minutesOf = (d: Date) => d.getHours() * 60 + d.getMinutes();
const at = (d: Date, minutes: number) => new Date(d.getFullYear(), d.getMonth(), d.getDate(), 0, minutes);
const times = [...Array(96)].map((_, i) => i * 15);
const label = (mins: number) => clock(at(new Date(2000, 0, 1), mins));

/** Events of one day laid out side by side when they overlap. */
const layout = (events: Array<Collab.CalEvent>) => {
    const sorted = [...events].sort(
        (a, b) => +new Date(a.start) - +new Date(b.start) || +new Date(b.end) - +new Date(a.end),
    );
    const out: Array<{ e: Collab.CalEvent; col: number; cols: number }> = [];
    let group: typeof out = [],
        groupEnd = 0;
    const flush = () => {
        const cols = Math.max(1, ...group.map((g) => g.col + 1));
        group.forEach((g) => (g.cols = cols));
        group = [];
    };
    for (const e of sorted) {
        const st = +new Date(e.start),
            en = +new Date(e.end);
        if (st >= groupEnd) (flush(), (groupEnd = 0));
        const used = new Set(group.filter((g) => +new Date(g.e.end) > st).map((g) => g.col));
        let col = 0;
        while (used.has(col)) col++;
        const item = { e, col, cols: 1 };
        group.push(item);
        out.push(item);
        groupEnd = Math.max(groupEnd, en);
    }
    flush();
    return out;
};

// ---- the quick editor (create, or edit a meeting you organize): a popover like Google Calendar's ----

type Editing = {
    id?: string;
    title: string;
    date: string;
    start: number;
    end: number;
    guests: Array<string>;
    agenda: string;
    video: boolean;
    /** the date & time controls are open (otherwise a one-line summary, as in Google Calendar) */
    whenOpen?: boolean;
    /** repeat rule (FREQ=…), "" = doesn't repeat (new meetings only) */
    rule: string;
    /** an existing occurrence's series label */
    series?: string | null;
    x: number;
    y: number;
    saving: boolean;
};

export const CollabCalendar: m.ClosureComponent = () => {
    // calendar events that are ceremonies (by their meeting), so they can open the ceremony's own page
    const ceremonies: Record<string, number> = {};
    $U.http
        .query<Array<{ id: number; meetingId: string }>>({ method: "GET", url: "/collab/ceremonies", background: true } as any)
        .then((rows) => (rows.forEach((r) => (ceremonies[r.meetingId] = r.id)), m.redraw()))
        .catch(() => {});
    const s = {
        view: ((): View => {
            try {
                return (localStorage.getItem("vp.collab.calView") as View) || "week";
            } catch {
                return "week";
            }
        })(),
        date: day0(new Date()),
        events: null as Array<Collab.CalEvent> | null,
        mailbox: undefined as string | null | undefined,
        open: null as Collab.CalEvent | null,
        hidden: new Set<CalKey>(),
        now: new Date(),
        edit: null as Editing | null,
        /** Calendar › Polls (opened from the menu, or from a poll notification with ?poll=…) */
        polls: ((): { open: string | null } | null => {
            const id = new URLSearchParams(location.search).get("poll");
            return id ? { open: id } : null;
        })(),
        viewMenu: false,
        createMenu: false,
        miniMonth: new Date(new Date().getFullYear(), new Date().getMonth(), 1),
        cancelAsk: null as null | { e: Collab.CalEvent; scope: "one" | "all" },
        prep: {} as Record<
            string,
            "loading" | { brief: Collab.MeetingBrief; sources: { notes: number; chat: number; emails: number } }
        >,
        weekEvents: null as null | { key: string; events: Array<Collab.CalEvent> },
        people: [] as Array<Overlay>,
        peopleQ: "",
        everyone: [] as Array<Collab.Person>,
        drag: null as null | {
            e: Collab.CalEvent;
            mode: "move" | "resize";
            dayIndex: number;
            start: number;
            end: number;
            moved: boolean;
        },
    };
    let grid: HTMLElement | null = null,
        justDragged = false; // the click that ends a drag isn't a click on an empty slot

    const range = (): [Date, Date] => {
        if (s.view == "day") return [s.date, addDays(s.date, 1)];
        if (s.view == "week") return [startOfWeek(s.date), addDays(startOfWeek(s.date), 7)];
        if (s.view == "month") return [startOfMonthGrid(s.date), addDays(startOfMonthGrid(s.date), 42)];
        return [s.date, addDays(s.date, 30)];
    };
    const days = () => {
        const [a] = range();
        return [...Array(s.view == "day" ? 1 : 7)].map((_, i) => addDays(a, i));
    };
    const load = async () => {
        const [a, b] = range();
        try {
            const out = await collabApi.calendar(a, b);
            s.events = out.events;
            s.mailbox = out.mailbox;
            s.weekEvents = null; // Time insights re-read the week too
            loadPeople();
            if (s.open) s.open = s.events.find((e) => e.id == s.open!.id) ?? null;
        } catch {
            s.events = [];
        }
        m.redraw();
    };
    /** other people's calendars laid over yours (titles where they share them, "Busy" otherwise) */
    const loadPeople = async () => {
        const [a, b] = range();
        await Promise.all(
            s.people.map(async (p) => {
                try {
                    p.busy = await collabApi.personCalendar(p.id, a, b);
                } catch {
                    p.busy = [];
                }
            }),
        );
        m.redraw();
    };
    const addPerson = (p: Collab.Person) => {
        if (s.people.some((x) => x.id == p.id)) return;
        const used = new Set(s.people.map((x) => x.color));
        s.people.push({
            id: p.id,
            name: p.name,
            color: PEOPLE_COLORS.find((c) => !used.has(c)) ?? PEOPLE_COLORS[0]!,
            busy: [],
        });
        s.peopleQ = "";
        loadPeople();
    };
    const busyOn = (d: Date) =>
        s.people.flatMap((p) => p.busy.filter((b) => dayKey(new Date(b.start)) == dayKey(d)).map((b) => ({ ...b, p })));
    const setView = (v: View) => {
        s.view = v;
        s.viewMenu = false;
        try {
            localStorage.setItem("vp.collab.calView", v);
        } catch {
            /* fine */
        }
        load();
    };
    const go = (dir: number | null) => {
        if (dir == null) s.date = day0(new Date());
        else if (s.view == "day") s.date = addDays(s.date, dir);
        else if (s.view == "week") s.date = addDays(s.date, 7 * dir);
        else if (s.view == "month") s.date = new Date(s.date.getFullYear(), s.date.getMonth() + dir, 1);
        else s.date = addDays(s.date, 30 * dir);
        s.miniMonth = new Date(s.date.getFullYear(), s.date.getMonth(), 1);
        s.open = null;
        load();
    };
    // like Google Calendar, cancelled meetings leave the calendar (they stay in Meetings › Past)
    const visible = (e: Collab.CalEvent) => e.status != "cancelled" && !s.hidden.has(calOf(e));
    const eventsOn = (d: Date) => (s.events ?? []).filter((e) => visible(e) && dayKey(new Date(e.start)) == dayKey(d));

    // ---- create / edit ----
    const startCreate = (d: Date, minutes: number, x: number, y: number) => {
        s.open = null;
        s.edit = {
            title: "",
            date: dayKey(d),
            start: minutes,
            end: minutes + 30,
            guests: [],
            agenda: "",
            video: true,
            rule: "",
            x,
            y,
            saving: false,
        };
    };
    const startEdit = (e: Collab.CalEvent, x: number, y: number) => {
        const st = new Date(e.start),
            en = new Date(e.end);
        s.edit = {
            id: e.meetingId!,
            title: e.title,
            date: dayKey(st),
            start: minutesOf(st),
            end: minutesOf(en) || 24 * 60,
            guests: e.attendees.map((a) => (a.name ? `${a.name} <${a.email}>` : a.email)),
            agenda: e.agenda ?? "",
            series: e.repeat,
            video: true,
            rule: "",
            x,
            y,
            saving: false,
        };
    };
    const save = async () => {
        const e = s.edit;
        if (!e || e.saving) return;
        if (!e.title.trim()) return $U.toast.open({ type: "warning", message: $L.l3505 } as any);
        if (e.end <= e.start) return $U.toast.open({ type: "warning", message: $L.l3506 } as any);
        e.saving = true;
        const [yy, mm, dd] = e.date.split("-").map(Number);
        const startsAt = new Date(yy!, mm! - 1, dd!, 0, e.start).toISOString();
        const body = {
            title: e.title.trim(),
            agenda: e.agenda.trim() || null,
            startsAt,
            minutes: e.end - e.start,
            timeZone: zone(),
            attendees: e.guests,
            replaceAttendees: true,
            ...(e.id || !e.rule ? {} : { rule: e.rule }),
        };
        try {
            const out = e.id ? await collabApi.updateMeeting(e.id, body) : await collabApi.createMeeting(body);
            $U.toast.open({
                type: "success",
                message: `${e.id ? $L.l2329 : $L.l3199}: ${out.title}. ${inviteStatus(out.inviteLog) ?? ""}`.trim(),
            });
            s.edit = null;
            load();
        } catch {
            e.saving = false;
            m.redraw();
        }
    };
    const respond = async (e: Collab.CalEvent, r: string) => {
        if (!e.meetingId) return;
        await collabApi.respond(e.meetingId, r);
        $U.toast.open({ type: "success", message: r == "accepted" ? $L.l2993 : r == "declined" ? $L.l3287 : $L.l3288 });
        load();
    };
    const cancel = async (e: Collab.CalEvent, scope?: "one" | "all") => {
        if (!e.meetingId) return;
        // ask in the page (the same dialog a repeating event uses), not with the browser's confirm()
        if (!scope) return void (s.cancelAsk = { e, scope: "one" });
        await collabApi.cancelMeeting(e.meetingId, e.seriesId ? scope : undefined);
        s.cancelAsk = null;
        s.open = null;
        load();
    };
    const cancelDialog = () => {
        const a = s.cancelAsk!;
        return (
            <div
                data-pop-backdrop
                data-center
                onclick={(ev: MouseEvent) => void (ev.target == ev.currentTarget && (s.cancelAsk = null))}
            >
                <section data-cancel-ask role="dialog" aria-modal="true">
                    <h3>{a.e.seriesId ? $L.l3597 : `${$L.l3293}?`}</h3>
                    {!a.e.seriesId && (
                        <small>
                            "{a.e.title}" {$L.l3507}
                        </small>
                    )}
                    {!!a.e.seriesId && (<>
                    <label>
                        <input
                            type="radio"
                            name="scope"
                            checked={a.scope == "one"}
                            onchange={() => (a.scope = "one")}
                        />
                        {$L.l3598}
                    </label>
                    <label>
                        <input
                            type="radio"
                            name="scope"
                            checked={a.scope == "all"}
                            onchange={() => (a.scope = "all")}
                        />
                        {$L.l3599}
                    </label>
                    <small>{$L.l3600}</small>
                    </>)}
                    <footer>
                        <button type="button" data-plain onclick={() => (s.cancelAsk = null)}>
                            {a.e.seriesId ? $L.l2733 : $L.l6155}
                        </button>
                        <button type="button" data-primary onclick={() => cancel(a.e, a.scope)}>
                            {a.e.seriesId ? $L.l3601 : $L.l3212}
                        </button>
                    </footer>
                </section>
            </div>
        );
    };

    // ---- drag to move / resize (meetings you organize) ----
    const yToMinutes = (y: number) => Math.max(0, Math.min(24 * 60, Math.round(y / HOUR / (SNAP / 60)) * SNAP));
    const beginDrag = (ev: MouseEvent, e: Collab.CalEvent, mode: "move" | "resize", dayIndex: number) => {
        if (!e.isOrganizer || !e.meetingId || e.status == "cancelled" || ev.button != 0) return;
        ev.preventDefault();
        ev.stopPropagation();
        const st = new Date(e.start),
            en = new Date(e.end);
        const startY = ev.clientY,
            startX = ev.clientX;
        const d: NonNullable<typeof s.drag> = {
            e,
            mode,
            dayIndex,
            start: minutesOf(st),
            end: minutesOf(en) || 24 * 60,
            moved: false,
        };
        s.drag = d;
        const len = d.end - d.start;
        const cols = grid ? [...grid.querySelectorAll<HTMLElement>("[data-cal-col]")] : [];
        const move = (mv: MouseEvent) => {
            const dy = Math.round((mv.clientY - startY) / HOUR / (SNAP / 60)) * SNAP;
            if (Math.abs(mv.clientY - startY) > 4 || Math.abs(mv.clientX - startX) > 4) d.moved = true;
            if (mode == "resize")
                d.end = Math.max(d.start + SNAP, Math.min(24 * 60, minutesOf(en) + dy || 24 * 60 + dy));
            else {
                const s0 = Math.max(0, Math.min(24 * 60 - len, minutesOf(st) + dy));
                d.start = s0;
                d.end = s0 + len;
                const col = cols.findIndex((c) => {
                    const r = c.getBoundingClientRect();
                    return mv.clientX >= r.left && mv.clientX < r.right;
                });
                if (col >= 0) d.dayIndex = col;
            }
            m.redraw();
        };
        const up = async () => {
            removeEventListener("mousemove", move);
            removeEventListener("mouseup", up);
            const day = days()[d.dayIndex]!;
            if (d.moved) {
                justDragged = true;
                setTimeout(() => (justDragged = false), 0);
            }
            const changed =
                d.moved &&
                (dayKey(day) != dayKey(st) || d.start != minutesOf(st) || d.end != (minutesOf(en) || 24 * 60));
            s.drag = null;
            if (!d.moved) return void ((s.open = e), (s.edit = null), m.redraw());
            if (!changed) return m.redraw();
            const when = `${day.toLocaleDateString([], { weekday: "short", month: "short", day: "numeric" })} ${label(d.start)}–${label(d.end)}`;
            // move it on screen right away, then tell the server (guests get the updated invite)
            e.start = at(day, d.start).toISOString();
            e.end = at(day, d.end).toISOString();
            m.redraw();
            try {
                await collabApi.updateMeeting(e.meetingId!, {
                    startsAt: e.start,
                    minutes: d.end - d.start,
                    timeZone: zone(),
                });
                $U.toast.open({
                    type: "success",
                    message: `${$L.l2053} ${when}. ${e.attendees.length ? $L.l3508 : ""}`.trim(),
                });
            } catch {
                /* the request shows why */
            }
            load();
        };
        addEventListener("mousemove", move);
        addEventListener("mouseup", up);
    };

    const keys = (ev: KeyboardEvent) => {
        const el = ev.target as HTMLElement;
        if (ev.metaKey || ev.ctrlKey || ev.altKey || el.closest("input, textarea, [contenteditable], select")) return;
        const k = ev.key.toLowerCase();
        if (k == "d") setView("day");
        else if (k == "w") setView("week");
        else if (k == "m") setView("month");
        else if (k == "a") setView("schedule");
        else if (k == "t") go(null);
        else if (k == "j" || k == "n" || ev.key == "ArrowRight") go(1);
        else if (k == "k" || k == "p" || ev.key == "ArrowLeft") go(-1);
        else if (k == "c")
            startCreate(s.date, Math.ceil((minutesOf(new Date()) + 15) / 30) * 30, innerWidth / 2 - 200, 140);
        else if (k == "escape") ((s.edit = null), (s.open = null), (s.viewMenu = false));
        else return;
        ev.preventDefault();
        m.redraw();
    };

    // ---- views ----
    const title = () => {
        const [a, b] = range();
        if (s.view == "day")
            return s.date.toLocaleDateString([], { weekday: "long", month: "long", day: "numeric", year: "numeric" });
        if (s.view == "month") return s.date.toLocaleDateString([], { month: "long", year: "numeric" });
        const end = addDays(b, -1);
        return a.getMonth() == end.getMonth()
            ? a.toLocaleDateString([], { month: "long", year: "numeric" })
            : `${a.toLocaleDateString([], { month: "short" })} – ${end.toLocaleDateString([], { month: "short", year: "numeric" })}`;
    };

    const chip = (e: Collab.CalEvent, extra: object = {}) => {
        const c = CALS.find((x) => x[0] == calOf(e))![2];
        return {
            "data-response": e.response,
            "data-cancelled": e.status == "cancelled",
            "data-active": s.open?.id == e.id,
            style: `--c:${c}`,
            ...extra,
        };
    };

    const timeGrid = () => {
        const ds = days();
        const today = dayKey(new Date());
        const nowTop = (minutesOf(s.now) / 60) * HOUR;
        const allDay = ds.map((d) => HOLIDAYS[dayKey(d)]);
        return (
            <div data-cal-week data-view={s.view}>
                <div data-cal-days style={`--n:${ds.length}`}>
                    <span data-tz>{new Date().toLocaleTimeString([], { timeZoneName: "short" }).split(" ").pop()}</span>
                    {ds.map((d) => (
                        <button
                            type="button"
                            data-day-head
                            data-today={dayKey(d) == today}
                            onclick={() => ((s.date = d), setView("day"))}
                        >
                            <small>{d.toLocaleDateString([], { weekday: "short" })}</small>
                            <b>{d.getDate()}</b>
                        </button>
                    ))}
                </div>
                {(allDay.some(Boolean) || !s.hidden.has("holidays")) &&
                    allDay.some(Boolean) &&
                    !s.hidden.has("holidays") && (
                        <div data-cal-allday style={`--n:${ds.length}`}>
                            <span />
                            {allDay.map((h) => (
                                <div>{h && <em style="--c:#16a34a">{h}</em>}</div>
                            ))}
                        </div>
                    )}
                <div
                    data-cal-grid
                    style={`--n:${ds.length}`}
                    oncreate={({ dom }) => {
                        grid = dom as HTMLElement;
                        grid.scrollTop = Math.max(0, (Math.min(new Date().getHours(), 16) - 1.5) * HOUR);
                    }}
                >
                    <div data-cal-hours style={`height:${24 * HOUR}px`}>
                        {[...Array(24)].map((_, h) => (
                            <span style={`top:${h * HOUR}px`}>{h == 0 ? "" : clock(new Date(2000, 0, 1, h))}</span>
                        ))}
                    </div>
                    {ds.map((d, di) => {
                        const k = dayKey(d);
                        const evs = eventsOn(d);
                        // with other people's calendars shown, yours keep the left side and theirs the right
                        const share = busyOn(d).length ? 0.58 : 1;
                        const ghost = s.drag && s.drag.dayIndex == di && s.drag.moved ? s.drag : null;
                        return (
                            <div
                                data-cal-col
                                data-today={k == today}
                                data-past={d < day0(new Date())}
                                style={`height:${24 * HOUR}px`}
                                onclick={(ev: MouseEvent) => {
                                    if (justDragged || !(ev.target as HTMLElement).hasAttribute("data-cal-col")) return;
                                    startCreate(
                                        d,
                                        Math.floor(yToMinutes(ev.offsetY) / 30) * 30,
                                        ev.clientX,
                                        ev.clientY,
                                    );
                                }}
                            >
                                {k == today && <i data-now style={`top:${nowTop}px`} />}
                                {busyOn(d).map((b) => {
                                    const st = new Date(b.start),
                                        en = new Date(b.end);
                                    const h = Math.max(16, ((+en - +st) / 3600000) * HOUR - 2);
                                    return (
                                        <div
                                            data-person-busy
                                            style={`top:${(minutesOf(st) / 60) * HOUR}px;height:${h}px;--c:${b.p.color}`}
                                            title={`${b.p.name}: ${b.title} (${clock(st)}–${clock(en)})`}
                                        >
                                            <small>
                                                {b.p.name.split(" ")[0]}: {b.title}
                                            </small>
                                        </div>
                                    );
                                })}
                                {s.edit && !s.edit.id && s.edit.date == k && (
                                    <div
                                        data-event
                                        data-draft
                                        style={`top:${(s.edit.start / 60) * HOUR}px;height:${Math.max(18, ((s.edit.end - s.edit.start) / 60) * HOUR - 2)}px;left:2px;right:2px`}
                                    >
                                        <b>{s.edit.title || $L.l3509}</b>
                                        <small>
                                            {label(s.edit.start)} – {label(s.edit.end)}
                                        </small>
                                    </div>
                                )}
                                {ghost && (
                                    <div
                                        data-event
                                        data-ghost
                                        style={`top:${(ghost.start / 60) * HOUR}px;height:${Math.max(18, ((ghost.end - ghost.start) / 60) * HOUR - 2)}px;left:2px;right:2px;--c:#4f46e5`}
                                    >
                                        <b>{ghost.e.title}</b>
                                        <small>
                                            {label(ghost.start)} – {label(ghost.end)}
                                        </small>
                                    </div>
                                )}
                                {layout(evs).map(({ e, col, cols }) => {
                                    const st = new Date(e.start),
                                        en = new Date(e.end);
                                    const top = (minutesOf(st) / 60) * HOUR;
                                    const h = Math.max(20, ((+en - +st) / 3600000) * HOUR - 2);
                                    const dragging = s.drag?.e.id == e.id && s.drag.moved;
                                    return (
                                        <div
                                            role="button"
                                            tabindex="0"
                                            data-event
                                            data-dragging={dragging}
                                            data-movable={e.isOrganizer && e.status != "cancelled"}
                                            {...chip(e)}
                                            style={`top:${top}px;height:${h}px;left:calc(${(col / cols) * 100 * share}% + 2px);width:calc(${(100 / cols) * share}% - 4px);--c:${CALS.find((x) => x[0] == calOf(e))![2]}`}
                                            onmousedown={(ev: MouseEvent) => beginDrag(ev, e, "move", di)}
                                            onclick={() => !e.isOrganizer && ((s.open = e), (s.edit = null))}
                                            onkeydown={(ev: KeyboardEvent) => void (ev.key == "Enter" && (s.open = e))}
                                            title={`${e.title}\n${clock(st)}–${clock(en)}`}
                                        >
                                            <b>{e.title}</b>
                                            {h > 34 && (
                                                <small>
                                                    {clock(st)} – {clock(en)}
                                                </small>
                                            )}
                                            {e.isOrganizer && e.status != "cancelled" && (
                                                <i
                                                    data-resize
                                                    onmousedown={(ev: MouseEvent) => beginDrag(ev, e, "resize", di)}
                                                />
                                            )}
                                        </div>
                                    );
                                })}
                            </div>
                        );
                    })}
                </div>
            </div>
        );
    };

    const monthGrid = () => {
        const start = startOfMonthGrid(s.date);
        const cells = [...Array(42)].map((_, i) => addDays(start, i));
        const today = dayKey(new Date());
        return (
            <div data-cal-month>
                <div data-month-head>
                    {cells.slice(0, 7).map((d) => (
                        <small>{d.toLocaleDateString([], { weekday: "short" })}</small>
                    ))}
                </div>
                <div data-month-grid>
                    {cells.map((d) => {
                        const evs = eventsOn(d).sort((a, b) => +new Date(a.start) - +new Date(b.start));
                        const h = HOLIDAYS[dayKey(d)];
                        const more = evs.length - 3;
                        return (
                            <div
                                data-month-cell
                                data-other={d.getMonth() != s.date.getMonth()}
                                data-today={dayKey(d) == today}
                                onclick={(ev: MouseEvent) =>
                                    (ev.target as HTMLElement).hasAttribute("data-month-cell") &&
                                    startCreate(d, 10 * 60, ev.clientX, ev.clientY)
                                }
                            >
                                <button type="button" data-month-day onclick={() => ((s.date = d), setView("day"))}>
                                    {d.getDate() == 1
                                        ? d.toLocaleDateString([], { month: "short", day: "numeric" })
                                        : d.getDate()}
                                </button>
                                {h && !s.hidden.has("holidays") && <em data-holiday>{h}</em>}
                                {evs.slice(0, 3).map((e) => (
                                    <button
                                        type="button"
                                        data-month-event
                                        {...chip(e)}
                                        onclick={() => ((s.open = e), (s.edit = null))}
                                    >
                                        <i />
                                        <span>{clock(new Date(e.start))}</span> {e.title}
                                    </button>
                                ))}
                                {more > 0 && (
                                    <button type="button" data-more onclick={() => ((s.date = d), setView("day"))}>
                                        {more} {$L.l2970}
                                    </button>
                                )}
                            </div>
                        );
                    })}
                </div>
            </div>
        );
    };

    const schedule = () => {
        const byDay = new Map<string, Array<Collab.CalEvent>>();
        for (const e of (s.events ?? []).filter(visible).sort((a, b) => +new Date(a.start) - +new Date(b.start)))
            byDay.set(dayKey(new Date(e.start)), [...(byDay.get(dayKey(new Date(e.start))) ?? []), e]);
        const keys = [
            ...new Set([
                ...byDay.keys(),
                ...Object.keys(HOLIDAYS).filter(
                    (k) => !s.hidden.has("holidays") && k >= dayKey(range()[0]) && k < dayKey(range()[1]),
                ),
            ]),
        ].sort();
        const today = dayKey(new Date());
        return (
            <div data-cal-schedule>
                {keys.length == 0 ? (
                    <div data-collab-empty>
                        <i class="vp:i-[solar--calendar-minimalistic-bold-duotone]" />
                        <p>{$L.l3510}</p>
                    </div>
                ) : (
                    keys.map((k) => {
                        const d = new Date(k + "T00:00:00");
                        return (
                            <section data-today={k == today}>
                                <div data-sched-date>
                                    <b>{d.getDate()}</b>
                                    <small>{d.toLocaleDateString([], { month: "short", weekday: "short" })}</small>
                                </div>
                                <ul>
                                    {HOLIDAYS[k] && !s.hidden.has("holidays") && (
                                        <li data-sched-holiday>
                                            <i style="--c:#16a34a" />
                                            <span>{$L.l3511}</span>
                                            <b>{HOLIDAYS[k]}</b>
                                        </li>
                                    )}
                                    {(byDay.get(k) ?? []).map((e) => (
                                        <li>
                                            <button
                                                type="button"
                                                {...chip(e)}
                                                onclick={() => ((s.open = e), (s.edit = null))}
                                            >
                                                <i />
                                                <span>
                                                    {clock(new Date(e.start))} – {clock(new Date(e.end))}
                                                </span>
                                                <b>{e.title}</b>
                                                {e.response == "needs-action" && <em>{$L.l3512}</em>}
                                                {e.joinUrl?.startsWith("http") && e.status != "cancelled" && (
                                                    <span
                                                        data-join
                                                        onclick={(ev: Event) => {
                                                            ev.stopPropagation();
                                                            joinMeeting(e.joinUrl!);
                                                        }}
                                                    >
                                                        <i class="vp:i-[solar--videocamera-record-bold]" /> {$L.l3209}
                                                    </span>
                                                )}
                                            </button>
                                        </li>
                                    ))}
                                </ul>
                            </section>
                        );
                    })
                )}
            </div>
        );
    };

    // ---- sidebar ----
    const mini = () => {
        const first = s.miniMonth;
        const start = startOfWeek(first);
        const cells = [...Array(42)].map((_, i) => addDays(start, i));
        const [a, b] = range();
        const busy = new Set((s.events ?? []).map((e) => dayKey(new Date(e.start))));
        return (
            <div data-mini>
                <div data-mini-head>
                    <b>{first.toLocaleDateString([], { month: "long", year: "numeric" })}</b>
                    <button
                        type="button"
                        aria-label={$L.l3513}
                        onclick={() => (s.miniMonth = new Date(first.getFullYear(), first.getMonth() - 1, 1))}
                    >
                        <i class="vp:i-[solar--alt-arrow-left-linear]" />
                    </button>
                    <button
                        type="button"
                        aria-label={$L.l3514}
                        onclick={() => (s.miniMonth = new Date(first.getFullYear(), first.getMonth() + 1, 1))}
                    >
                        <i class="vp:i-[solar--alt-arrow-right-linear]" />
                    </button>
                </div>
                <div data-mini-grid>
                    {["S", "M", "T", "W", "T", "F", "S"].map((x) => (
                        <small>{x}</small>
                    ))}
                    {cells.map((d) => (
                        <button
                            type="button"
                            data-other={d.getMonth() != first.getMonth()}
                            data-today={dayKey(d) == dayKey(new Date())}
                            data-in={d >= a && d < b && s.view != "month" && s.view != "schedule"}
                            data-busy={busy.has(dayKey(d))}
                            onclick={() => {
                                s.date = d;
                                if (s.view == "month") s.date = new Date(d.getFullYear(), d.getMonth(), 1);
                                load();
                            }}
                        >
                            {d.getDate()}
                        </button>
                    ))}
                </div>
            </div>
        );
    };

    // ---- Time insights: this week's meeting load and focus time (working hours 9–5, Monday–Friday) ----
    const insights = () => {
        const wk = startOfWeek(s.date);
        const key = dayKey(wk);
        if (s.weekEvents?.key != key) {
            s.weekEvents = { key, events: [] };
            collabApi
                .calendar(wk, addDays(wk, 7))
                .then((out) => ((s.weekEvents = { key, events: out.events }), m.redraw()))
                .catch(() => {});
        }
        const days = [1, 2, 3, 4, 5].map((i) => addDays(wk, i));
        const stats = days.map((d) => {
            const dayStart = at(d, 9 * 60).getTime(),
                dayEnd = at(d, 17 * 60).getTime();
            const spans = s
                .weekEvents!.events.filter(
                    (e) =>
                        e.status != "cancelled" && e.response != "declined" && dayKey(new Date(e.start)) == dayKey(d),
                )
                .map(
                    (e) =>
                        [Math.max(dayStart, +new Date(e.start)), Math.min(dayEnd, +new Date(e.end))] as [
                            number,
                            number,
                        ],
                )
                .filter(([a, b]) => b > a && b - a < 10 * 3600e3)
                .sort((a, b) => a[0] - b[0]);
            let busy = 0,
                cursor = dayStart,
                focus = 0,
                b2b = 0,
                lastEnd = -1;
            for (const [a, b] of spans) {
                if (a - cursor >= 3600e3) focus += a - cursor;
                if (lastEnd >= 0 && a - lastEnd <= 5 * 60e3) b2b++;
                busy += Math.max(0, b - Math.max(a, cursor));
                cursor = Math.max(cursor, b);
                lastEnd = b;
            }
            if (dayEnd - cursor >= 3600e3) focus += dayEnd - cursor;
            return { d, busy: busy / 3600e3, focus: focus / 3600e3, b2b, spans };
        });
        const total = stats.reduce((a, x) => a + x.busy, 0),
            focus = stats.reduce((a, x) => a + x.focus, 0),
            b2b = stats.reduce((a, x) => a + x.b2b, 0);
        const busiest = stats.reduce((a, x) => (x.busy > a.busy ? x : a), stats[0]!);
        const h = (x: number) => (x < 1 && x > 0 ? `${Math.round(x * 60)}m` : `${Math.round(x * 10) / 10}h`);
        // the next weekday from today with the longest free stretch: offer to hold 2 hours of it
        const today = day0(new Date());
        const next = stats.filter((x) => x.d >= today).find((x) => x.focus >= 2);
        const protect = async () => {
            if (!next) return;
            let startAt = at(next.d, 9 * 60).getTime();
            for (const [a, b] of next.spans) {
                if (a - startAt >= 2 * 3600e3) break;
                startAt = Math.max(startAt, b);
            }
            if (next.d.getTime() == today.getTime())
                startAt = Math.max(startAt, Math.ceil(Date.now() / 1800e3) * 1800e3);
            await collabApi.createMeeting({
                title: tx("Focus time"),
                agenda: tx("Protected by CollabIQ Time Insights."),
                startsAt: new Date(startAt).toISOString(),
                minutes: 120,
                timeZone: zone(),
                attendees: [],
            });
            $U.toast.open({
                type: "success",
                message: `${tx("Focus time held")}: ${new Date(startAt).toLocaleString([], { weekday: "short", hour: "numeric", minute: "2-digit" })}`,
            });
            s.weekEvents = null;
            load();
        };
        const max = Math.max(4, ...stats.map((x) => x.busy));
        return (
            <section data-insights>
                <h4>
                    <i class="vp:i-[solar--chart-2-bold-duotone]" /> {tx("Time insights")}
                    <small>
                        {dayKey(wk) == dayKey(startOfWeek(new Date()))
                            ? tx("this week")
                            : `${tx("week of")} ${wk.toLocaleDateString([], { month: "short", day: "numeric" })}`}
                    </small>
                </h4>
                <div data-ins-bars>
                    {stats.map((x) => (
                        <span
                            title={`${x.d.toLocaleDateString([], { weekday: "long" })}: ${h(x.busy)} ${tx("in meetings")}, ${h(x.focus)} ${tx("focus")}`}
                            data-today={dayKey(x.d) == dayKey(today)}
                        >
                            <i style={`--v:${(x.busy / max).toFixed(3)}`} data-heavy={x.busy >= 5} />
                            <small>{x.d.toLocaleDateString([], { weekday: "narrow" })}</small>
                        </span>
                    ))}
                </div>
                <dl>
                    <div>
                        <dt>{tx("Meetings")}</dt>
                        <dd>{h(total)}</dd>
                    </div>
                    <div>
                        <dt>{tx("Focus time")}</dt>
                        <dd data-good>{h(focus)}</dd>
                    </div>
                    <div>
                        <dt>{tx("Back-to-back")}</dt>
                        <dd data-warn={b2b > 2}>{b2b}</dd>
                    </div>
                </dl>
                {total > 0 && (
                    <p>
                        {tx("Busiest")}: <b>{busiest.d.toLocaleDateString([], { weekday: "long" })}</b> (
                        {h(busiest.busy)})
                    </p>
                )}
                {next && (
                    <button type="button" data-protect onclick={protect}>
                        <i class="vp:i-[solar--shield-check-linear]" /> {tx("Protect 2h of focus on")}{" "}
                        {next.d.toLocaleDateString([], { weekday: "short" })}
                    </button>
                )}
            </section>
        );
    };

    // ---- Prep me: PulseIQ's brief for a meeting ----
    const prepFor = async (meetingId: string) => {
        s.prep[meetingId] = "loading";
        m.redraw();
        try {
            s.prep[meetingId] = await collabApi.meetingBrief(meetingId);
        } catch (e: any) {
            delete s.prep[meetingId];
            $U.toast.open({ type: "error", message: e?.message ?? tx("PulseIQ couldn't prepare that brief.") });
        }
        m.redraw();
    };
    const prepCard = (e: Collab.CalEvent) => {
        if (!e.meetingId) return null;
        const p = s.prep[e.meetingId];
        if (!p)
            return (
                <button type="button" data-prep-cta onclick={() => prepFor(e.meetingId!)}>
                    <i class="vp:i-[solar--magic-stick-3-bold-duotone]" />
                    <span>
                        <b>{tx("Prep me")}</b>
                        <small>{tx("PulseIQ reads the emails, chat and past notes with these people")}</small>
                    </span>
                </button>
            );
        if (p == "loading")
            return (
                <div data-prep data-loading>
                    <span data-spinner /> {tx("Reading emails, chat and past notes…")}
                </div>
            );
        const b = p.brief;
        return (
            <div data-prep>
                <header>
                    <i class="vp:i-[solar--magic-stick-3-bold-duotone]" />
                    <b>{tx("Your prep")}</b>
                    <small>
                        {p.sources.emails} {tx("emails")} · {p.sources.chat} {tx("chat messages")} · {p.sources.notes}{" "}
                        {tx("past notes")}
                    </small>
                </header>
                <p>{b.summary}</p>
                {(b.prep?.length ?? 0) > 0 && (
                    <>
                        <h5>{tx("Before you go")}</h5>
                        <ul>
                            {b.prep!.map((x) => (
                                <li>{x}</li>
                            ))}
                        </ul>
                    </>
                )}
                {(b.openItems?.length ?? 0) > 0 && (
                    <>
                        <h5>{tx("Open items")}</h5>
                        <ul data-open>
                            {b.openItems!.map((x) => (
                                <li>
                                    <i class="vp:i-[solar--checklist-minimalistic-linear]" /> {x.task}
                                    {x.owner && <em> · {x.owner}</em>}
                                </li>
                            ))}
                        </ul>
                    </>
                )}
                {(b.questions?.length ?? 0) > 0 && (
                    <>
                        <h5>{tx("Worth asking")}</h5>
                        <ul>
                            {b.questions!.map((x) => (
                                <li>{x}</li>
                            ))}
                        </ul>
                    </>
                )}
            </div>
        );
    };

    const peopleHits = () => {
        const q = s.peopleQ.trim().toLowerCase();
        if (!q) return [];
        const me = ($V.user.me as any)?.id;
        return s.everyone
            .filter(
                (p) =>
                    p.id != me &&
                    !s.people.some((x) => x.id == p.id) &&
                    (p.name + " " + p.email).toLowerCase().includes(q),
            )
            .slice(0, 6);
    };
    const sidebar = () => {
        const needs = (s.events ?? []).filter(
            (e) => e.response == "needs-action" && e.status != "cancelled" && new Date(e.end) > new Date(),
        );
        return (
            <aside data-cal-side>
                <div data-create-wrap>
                    <button
                        type="button"
                        data-create
                        onclick={() => startCreate(s.date, Math.ceil((minutesOf(new Date()) + 15) / 30) * 30, 320, 140)}
                    >
                        <i class="vp:i-[solar--add-circle-bold]" />
                        {$L.l2431}
                    </button>
                    <button
                        type="button"
                        data-create-more
                        aria-label={$L.l3515}
                        onclick={() => (s.createMenu = !s.createMenu)}
                    >
                        <i class="vp:i-[solar--alt-arrow-down-linear]" />
                    </button>
                    {s.createMenu && (
                        <ul data-menu>
                            <li>
                                <button
                                    type="button"
                                    onclick={() => ((s.createMenu = false), startCreate(s.date, 10 * 60, 320, 140))}
                                >
                                    <i class="vp:i-[solar--calendar-add-linear]" /> {$L.l3516}
                                </button>
                            </li>
                            <li>
                                <button type="button" onclick={() => ((s.createMenu = false), meetNow())}>
                                    <i class="vp:i-[solar--videocamera-add-linear]" /> {$L.l3217}
                                </button>
                            </li>
                            <li>
                                <button type="button" data-open-polls onclick={() => ((s.createMenu = false), (s.polls = { open: null }))}>
                                    <i class="vp:i-[solar--chart-2-linear]" /> {tx("Polls")}
                                </button>
                            </li>
                            <li>
                                <button type="button" onclick={() => m.route.set("/collab/ceremonies", { new: 1 })}>
                                    <i class="vp:i-[solar--users-group-rounded-linear]" /> Ceremony
                                </button>
                            </li>
                        </ul>
                    )}
                </div>
                {mini()}
                {needs.length > 0 && (
                    <section data-needs>
                        <h4>
                            {$L.l3517} <b>{needs.length}</b>
                        </h4>
                        <ul>
                            {needs.slice(0, 4).map((e) => (
                                <li>
                                    <button type="button" onclick={() => (s.open = e)}>
                                        <b>{e.title}</b>
                                        <small>
                                            {new Date(e.start).toLocaleDateString([], {
                                                weekday: "short",
                                                month: "short",
                                                day: "numeric",
                                            })}{" "}
                                            · {clock(new Date(e.start))}
                                        </small>
                                    </button>
                                    <span>
                                        <button type="button" title={$L.l1632} onclick={() => respond(e, "accepted")}>
                                            <i class="vp:i-[solar--check-circle-bold]" />
                                        </button>
                                        <button type="button" title={$L.l3280} onclick={() => respond(e, "declined")}>
                                            <i class="vp:i-[solar--close-circle-bold]" />
                                        </button>
                                    </span>
                                </li>
                            ))}
                        </ul>
                    </section>
                )}
                <section data-people-overlay>
                    <label data-people-search>
                        <i class="vp:i-[solar--users-group-rounded-linear]" />
                        <input
                            type="search"
                            placeholder={$L.l3602}
                            value={s.peopleQ}
                            onfocus={() =>
                                !s.everyone.length && collabApi.people().then((p) => ((s.everyone = p), m.redraw()))
                            }
                            oninput={(ev: Event) => (s.peopleQ = (ev.target as HTMLInputElement).value)}
                            onkeydown={(ev: KeyboardEvent) => {
                                const first = peopleHits()[0];
                                if (ev.key == "Enter" && first) addPerson(first);
                                if (ev.key == "Escape") s.peopleQ = "";
                            }}
                        />
                    </label>
                    {peopleHits().length > 0 && (
                        <ul data-people-hits>
                            {peopleHits().map((p) => (
                                <li>
                                    <button
                                        type="button"
                                        onmousedown={(ev: Event) => (ev.preventDefault(), addPerson(p))}
                                    >
                                        <span
                                            data-avatar
                                            data-small
                                            style={`--h:${hue(p.email)}`}
                                            data-presence={!!p.online}
                                        >
                                            {initials(p.name)}
                                        </span>
                                        <span>{p.name}</span>
                                    </button>
                                </li>
                            ))}
                        </ul>
                    )}
                    {s.people.length > 0 && (
                        <ul data-people-on>
                            {s.people.map((p, i) => (
                                <li style={`--c:${p.color}`}>
                                    <i />
                                    <span>{p.name}</span>
                                    <small>{p.busy.length ? `${p.busy.length} ${$L.l3603}` : $L.l3604}</small>
                                    <button type="button" title={$L.l3605} onclick={() => s.people.splice(i, 1)}>
                                        <i class="vp:i-[solar--close-circle-linear]" />
                                    </button>
                                </li>
                            ))}
                        </ul>
                    )}
                </section>
                {insights()}
                <section data-cals>
                    <h4>{$L.l3518}</h4>
                    <ul>
                        {CALS.map(([k, name, color]) => (
                            <li>
                                <label style={`--c:${color}`}>
                                    <input
                                        type="checkbox"
                                        checked={!s.hidden.has(k)}
                                        onchange={() => (s.hidden.has(k) ? s.hidden.delete(k) : s.hidden.add(k))}
                                    />
                                    <span>{name}</span>
                                </label>
                            </li>
                        ))}
                    </ul>
                </section>
                {s.mailbox === null && (
                    <p data-hint>
                        <i class="vp:i-[solar--info-circle-linear]" /> {$L.l3519}
                    </p>
                )}
            </aside>
        );
    };

    const dateOf = (e: Editing) => {
        const [yy, mm, dd] = e.date.split("-").map(Number);
        return new Date(yy!, mm! - 1, dd!, 0, e.start);
    };

    // ---- find a time: the guests' day, next to the time you picked ----
    const avail = {
        key: "",
        rows: [] as Array<{ p: Collab.Person; busy: Array<{ start: string; end: string; title: string }> }>,
    };
    const guestPeople = (e: Editing) => {
        const emails = e.guests.map((g) => (/<([^>]+)>/.exec(g)?.[1] ?? g).trim().toLowerCase());
        const me = ($V.user.me as any)?.id;
        return s.everyone.filter(
            (p) => p.id != me && emails.some((x) => x == p.email.toLowerCase() || x == (p.mailbox ?? "").toLowerCase()),
        );
    };
    const loadAvail = (e: Editing) => {
        const people = guestPeople(e);
        const key = e.date + "|" + people.map((p) => p.id).join(",");
        if (key == avail.key) return;
        avail.key = key;
        avail.rows = [];
        const day = dateOf(e);
        const a = new Date(day.getFullYear(), day.getMonth(), day.getDate()),
            b = addDays(a, 1);
        Promise.all(
            people.map(async (p) => ({ p, busy: await collabApi.personCalendar(p.id, a, b).catch(() => []) })),
        ).then((rows) => {
            if (avail.key != key) return;
            avail.rows = rows;
            m.redraw();
        });
    };
    const findTime = (e: Editing) => {
        if (!s.everyone.length) collabApi.people().then((p) => ((s.everyone = p), m.redraw()));
        loadAvail(e);
        if (!avail.rows.length || !guestPeople(e).length) return null;
        const day = dateOf(e);
        const base = new Date(day.getFullYear(), day.getMonth(), day.getDate()).getTime();
        const mins = (iso: string) => (new Date(iso).getTime() - base) / 60000;
        const clash = (b: { start: string; end: string }, st: number, en: number) =>
            mins(b.start) < en && mins(b.end) > st;
        // the next half hour (8am–7pm) when everyone, you included, is free for this long
        const length = e.end - e.start;
        const mine = eventsOn(day).filter((x) => x.meetingId && x.meetingId != e.id);
        const allBusy = [...avail.rows.flatMap((r) => r.busy), ...mine.map((x) => ({ start: x.start, end: x.end }))];
        let suggest: number | null = null;
        for (let t = Math.max(8 * 60, Math.ceil(e.start / 30) * 30); t + length <= 19 * 60; t += 30)
            if (!allBusy.some((b) => clash(b, t, t + length))) {
                suggest = t;
                break;
            }
        return (
            <div data-find-time>
                <ul>
                    {avail.rows.map(({ p, busy }) => {
                        const hit = busy.filter((b) => clash(b, e.start, e.end));
                        return (
                            <li data-busy-now={hit.length > 0}>
                                <span data-avatar data-small style={`--h:${hue(p.email)}`}>
                                    {initials(p.name)}
                                </span>
                                <b>{p.name}</b>
                                <small>
                                    {hit.length
                                        ? `${$L.l3697} ${clock(new Date(hit[0]!.start))}–${clock(new Date(hit[0]!.end))}${hit[0]!.title != "Busy" ? ` · ${hit[0]!.title}` : ""}`
                                        : busy.length
                                          ? `${$L.l3698} · ${busy.length} ${$L.l3699}`
                                          : $L.l3700}
                                </small>
                            </li>
                        );
                    })}
                </ul>
                <div data-find-actions>
                    {suggest != null && suggest != e.start && (
                        <button
                            type="button"
                            data-link
                            onclick={() => ((e.end = suggest! + length), (e.start = suggest!))}
                        >
                            {$L.l3701} {label(suggest)}
                        </button>
                    )}
                    <button type="button" data-link onclick={() => guestPeople(e).forEach((p) => addPerson(p))}>
                        {$L.l3702}
                    </button>
                </div>
            </div>
        );
    };

    // ---- popovers ----
    const editor = () => {
        const e = s.edit!;
        const left = Math.min(Math.max(16, e.x + 16), innerWidth - 500);
        const top = Math.min(Math.max(80, e.y - 120), innerHeight - 560);
        return (
            <div data-pop-backdrop onclick={(ev: MouseEvent) => void (ev.target == ev.currentTarget && (s.edit = null))}>
                <section
                    data-quick
                    style={`left:${left}px;top:${top}px`}
                    onkeydown={(ev: KeyboardEvent) => {
                        if (ev.key == "Escape") s.edit = null;
                        if ((ev.metaKey || ev.ctrlKey) && ev.key == "Enter") save();
                        ev.stopPropagation();
                    }}
                >
                    <header>
                        <i class="vp:i-[solar--hamburger-menu-linear]" />
                        <button type="button" aria-label={$L.l2918} onclick={() => (s.edit = null)}>
                            <i class="vp:i-[solar--close-circle-linear]" />
                        </button>
                    </header>
                    <input
                        type="text"
                        data-quick-title
                        placeholder={$L.l3520}
                        value={e.title}
                        oncreate={({ dom }) => (dom as HTMLInputElement).focus()}
                        oninput={(ev: Event) => (e.title = (ev.target as HTMLInputElement).value)}
                        onkeydown={(ev: KeyboardEvent) => void (ev.key == "Enter" && save())}
                    />
                    <div data-quick-row data-top data-when>
                        <i class="vp:i-[solar--clock-circle-linear]" />
                        <div data-when-body>
                            {e.whenOpen ? (
                                <div data-when-edit>
                                    <input
                                        type="date"
                                        value={e.date}
                                        oninput={(ev: Event) => (e.date = (ev.target as HTMLInputElement).value)}
                                    />
                                    <select
                                        value={String(e.start)}
                                        onchange={(ev: Event) => {
                                            const v = Number((ev.target as HTMLSelectElement).value);
                                            e.end = v + (e.end - e.start);
                                            e.start = v;
                                        }}
                                    >
                                        {times.map((t) => (
                                            <option value={String(t)}>{label(t)}</option>
                                        ))}
                                    </select>
                                    <span>–</span>
                                    <select
                                        value={String(e.end)}
                                        onchange={(ev: Event) =>
                                            (e.end = Number((ev.target as HTMLSelectElement).value))
                                        }
                                    >
                                        {[...times.slice(1), 24 * 60]
                                            .filter((t) => t > e.start)
                                            .map((t) => (
                                                <option value={String(t)}>
                                                    {t == 24 * 60 ? $L.l3521 : label(t)} (
                                                    {t - e.start < 60
                                                        ? `${t - e.start} min`
                                                        : `${((t - e.start) / 60).toFixed(t % 60 == e.start % 60 ? 0 : 1)} h`}
                                                    )
                                                </option>
                                            ))}
                                    </select>
                                </div>
                            ) : (
                                <button
                                    type="button"
                                    data-when-summary
                                    title={tx("Change the date and time")}
                                    onclick={() => (e.whenOpen = true)}
                                >
                                    {dateOf(e).toLocaleDateString([], {
                                        weekday: "long",
                                        month: "long",
                                        day: "numeric",
                                    })}
                                    <span>
                                        {label(e.start)} – {e.end == 24 * 60 ? $L.l3521 : label(e.end)}
                                    </span>
                                </button>
                            )}
                            <div data-when-sub>
                                {e.id ? (
                                    <small data-series>{e.series ? `${e.series} · ${$L.l3703}` : $L.l3606}</small>
                                ) : (
                                    m(RepeatField, {
                                        start: dateOf(e),
                                        value: e.rule,
                                        onchange: (r: string) => (e.rule = r),
                                    })
                                )}
                            </div>
                        </div>
                    </div>
                    <div data-quick-row data-top>
                        <i class="vp:i-[solar--users-group-rounded-linear]" />
                        <div data-quick-guests>{m(Recipients, { list: e.guests, label: "", agents: true, meetingId: e.id })}</div>
                    </div>
                    {findTime(e)}
                    {!e.id &&
                        m(FindATime, {
                            guests: e.guests,
                            minutes: e.end - e.start,
                            title: e.title,
                            onpick: (start: Date) => {
                                const len = e.end - e.start;
                                e.date = `${start.getFullYear()}-${String(start.getMonth() + 1).padStart(2, "0")}-${String(start.getDate()).padStart(2, "0")}`;
                                e.start = minutesOf(start);
                                e.end = e.start + len;
                                m.redraw();
                            },
                            onpolled: (pollId: string) => {
                                s.edit = null;
                                s.polls = { open: pollId };
                                m.redraw();
                            },
                        })}
                    <div data-quick-row>
                        <i class="vp:i-[solar--videocamera-record-linear]" style="color:#db2777" />
                        <span data-quick-video>{$L.l3522}</span>
                    </div>
                    <div data-quick-row data-top>
                        <i class="vp:i-[solar--document-text-linear]" />
                        <textarea
                            rows={2}
                            placeholder={$L.l3523}
                            value={e.agenda}
                            oninput={(ev: Event) => (e.agenda = (ev.target as HTMLTextAreaElement).value)}
                        />
                    </div>
                    <footer>
                        <small>{e.guests.length ? $L.l3524 : $L.l3525}</small>
                        <button type="button" data-primary disabled={e.saving} onclick={save}>
                            {e.saving ? $L.l1990 : e.id ? $L.l3526 : $L.l2841}
                        </button>
                    </footer>
                </section>
            </div>
        );
    };

    const personFor = (email: string) => {
        const me = ($V.user.me as any)?.id;
        return (
            s.everyone.find(
                (p) =>
                    p.id != me &&
                    (p.email.toLowerCase() == email.toLowerCase() ||
                        (p.mailbox ?? "").toLowerCase() == email.toLowerCase()),
            ) ?? null
        );
    };
    const details = (e: Collab.CalEvent) => {
        if (!s.everyone.length) collabApi.people().then((p) => ((s.everyone = p), m.redraw()));
        const st = new Date(e.start),
            en = new Date(e.end);
        const cancelled = e.status == "cancelled";
        const past = en < new Date();
        const c = CALS.find((x) => x[0] == calOf(e))!;
        return (
            <aside data-cal-details>
                <header>
                    {e.isOrganizer && !cancelled && (
                        <button
                            type="button"
                            title={$L.l2227}
                            onclick={(ev: MouseEvent) => (startEdit(e, ev.clientX - 480, ev.clientY), (s.open = null))}
                        >
                            <i class="vp:i-[solar--pen-linear]" />
                        </button>
                    )}
                    {e.isOrganizer && !cancelled && !past && (
                        <button type="button" title={$L.l3293} onclick={() => cancel(e)}>
                            <i class="vp:i-[solar--trash-bin-minimalistic-linear]" />
                        </button>
                    )}
                    {e.meetingId && (
                        <button type="button" title={$L.l3257} onclick={() => openThread(e.meetingId!)}>
                            <i class="vp:i-[solar--chat-round-dots-linear]" />
                        </button>
                    )}
                    <button type="button" aria-label={$L.l2918} onclick={() => (s.open = null)}>
                        <i class="vp:i-[solar--close-circle-linear]" />
                    </button>
                </header>
                <div data-detail-title>
                    <i style={`background:${c[2]}`} />
                    <div>
                        <h3 data-cancelled={cancelled}>{e.title}</h3>
                        <p>
                            {st.toLocaleDateString([], { weekday: "long", month: "long", day: "numeric" })} ·{" "}
                            {clock(st)} – {clock(en)}
                        </p>
                        {e.repeat && (
                            <p data-cal-repeat>
                                <i class="vp:i-[solar--repeat-linear]" /> {e.repeat}
                            </p>
                        )}
                    </div>
                </div>
                {cancelled && <p data-badge-line>{$L.l3289}</p>}
                {!cancelled && !past && e.joinUrl?.startsWith("http") && (
                    <button type="button" data-primary data-wide onclick={() => joinMeeting(e.joinUrl!)}>
                        <i class="vp:i-[solar--videocamera-record-bold]" /> {$L.l3527}
                    </button>
                )}
                {e.meetingId && ceremonies[e.meetingId] && (
                    <button type="button" data-ceremony data-wide onclick={() => m.route.set(`/collab/ceremonies/${ceremonies[e.meetingId!]}`)}>
                        <i class="vp:i-[solar--users-group-rounded-linear]" /> Open ceremony
                    </button>
                )}
                {!cancelled && !past && prepCard(e)}
                {e.attendees.length > 0 && (
                    <div data-cal-guests>
                        <b>
                            {e.attendees.length + 1} {$L.l2441}
                        </b>
                        <small>
                            {e.attendees.filter((a) => a.status == "accepted").length + 1} {$L.l3528} ·{" "}
                            {e.attendees.filter((a) => a.status == "needs-action").length} {$L.l3529}
                        </small>
                        <ul>
                            <li>
                                <span data-avatar data-small style={`--h:${hue(e.organizer ?? "")}`}>
                                    {initials(e.organizer)}
                                </span>
                                <span>{e.isOrganizer ? $L.l3398 : e.organizer}</span>
                                <small>{$L.l3530}</small>
                            </li>
                            {e.attendees.map((a) => (
                                <li>
                                    <span data-avatar data-small data-agent={!!a.agent} style={`--h:${hue(a.email)}`}>
                                        {initials(a.name ?? a.email)}
                                    </span>
                                    <span title={a.agent ? a.name ?? "" : a.email}>{a.agent ? (a.name ?? "").replace(/\s*\(AI agent\)\s*$/i, "") : a.name || a.email.split("@")[0]!.split(/[._-]+/).map((w) => w.charAt(0).toUpperCase() + w.slice(1)).join(" ")}</span>
                                    {a.agent && <small data-agent-badge>AI agent</small>}
                                    {personFor(a.email) && (
                                        <button
                                            type="button"
                                            data-plain
                                            data-show-cal
                                            title={$L.l3704}
                                            onclick={() => addPerson(personFor(a.email)!)}
                                        >
                                            <i class="vp:i-[solar--calendar-search-linear]" />
                                        </button>
                                    )}
                                    <small data-rsvp-status={a.status}>
                                        {a.status == "accepted"
                                            ? $L.l2759
                                            : a.status == "declined"
                                              ? $L.l2760
                                              : a.status == "tentative"
                                                ? $L.l3279
                                                : $L.l3292}
                                    </small>
                                </li>
                            ))}
                        </ul>
                    </div>
                )}
                {e.agenda && (
                    <div data-cal-agenda>
                        <i class="vp:i-[solar--document-text-linear]" />
                        <p>{e.agenda}</p>
                    </div>
                )}
                <p data-cal-which>
                    <i class="vp:i-[solar--calendar-linear]" /> {c[1]}
                    {e.organizer && !e.isOrganizer && ` · ${$L.l3531} ${e.organizer}`}
                </p>
                {/* where an invited AI agent's request stands */}
                {e.meetingId && m(AgentReceipts, { kind: "meeting", refId: e.meetingId })}
                {!cancelled && !e.isOrganizer && e.meetingId && (
                    <div data-rsvp>
                        <span>{$L.l3291}</span>
                        {(
                            [
                                ["accepted", $L.l2759],
                                ["tentative", $L.l3279],
                                ["declined", $L.l2760],
                            ] as const
                        ).map(([v, l]) => (
                            <button type="button" data-active={e.response == v} onclick={() => respond(e, v)}>
                                {l}
                            </button>
                        ))}
                    </div>
                )}
            </aside>
        );
    };

    let tick: number | undefined;
    return {
        oninit: () => {
            // a link to one meeting (PulseIQ "Needs your attention"): its week, with the details open to answer
            const wanted = m.route.param("event") as string | undefined;
            if (wanted)
                collabApi
                    .meeting(wanted)
                    .then(async (mt) => {
                        s.date = day0(new Date(mt.startsAt));
                        s.miniMonth = new Date(s.date.getFullYear(), s.date.getMonth(), 1);
                        await load();
                        s.open = (s.events ?? []).find((e) => e.meetingId == wanted) ?? null;
                        m.redraw();
                    })
                    .catch(() => load());
            else load();
            tick = window.setInterval(() => ((s.now = new Date()), m.redraw()), 60000);
            document.addEventListener("keydown", keys);
        },
        onremove: () => (clearInterval(tick), document.removeEventListener("keydown", keys)),
        view: () => (
            <div data-collab-app="calendar" data-details={!!s.open}>
                {sidebar()}
                <div data-cal-main>
                    <header data-app-head>
                        <div data-cal-nav>
                            <button type="button" onclick={() => go(null)} title={$L.l3532}>
                                {$L.l1983}
                            </button>
                            <button type="button" data-plain aria-label={$L.l3533} onclick={() => go(-1)}>
                                <i class="vp:i-[solar--alt-arrow-left-linear]" />
                            </button>
                            <button type="button" data-plain aria-label={$L.l3534} onclick={() => go(1)}>
                                <i class="vp:i-[solar--alt-arrow-right-linear]" />
                            </button>
                            <h2>{title()}</h2>
                        </div>
                        <div data-app-actions>
                            <div data-view-wrap>
                                <button type="button" onclick={() => (s.viewMenu = !s.viewMenu)}>
                                    {
                                        (
                                            {
                                                day: $L.l1718,
                                                week: $L.l3082,
                                                month: $L.l3083,
                                                schedule: $L.l1705,
                                            } as Record<View, string>
                                        )[s.view]
                                    }
                                    <i class="vp:i-[solar--alt-arrow-down-linear]" />
                                </button>
                                {s.viewMenu && (
                                    <ul data-menu>
                                        {(
                                            [
                                                ["day", $L.l1718, "D"],
                                                ["week", $L.l3082, "W"],
                                                ["month", $L.l3083, "M"],
                                                ["schedule", $L.l1705, "A"],
                                            ] as const
                                        ).map(([v, l, k]) => (
                                            <li>
                                                <button
                                                    type="button"
                                                    data-active={s.view == v}
                                                    onclick={() => setView(v)}
                                                >
                                                    <span>{l}</span>
                                                    <kbd>{k}</kbd>
                                                </button>
                                            </li>
                                        ))}
                                    </ul>
                                )}
                            </div>
                        </div>
                    </header>
                    <div data-cal-body>
                        {s.view == "month" ? monthGrid() : s.view == "schedule" ? schedule() : timeGrid()}
                        {s.open && details(s.open)}
                    </div>
                </div>
                {s.edit && editor()}
                {s.polls &&
                    m(CollabPolls, {
                        open: s.polls.open,
                        onclose: () => (s.polls = null),
                        onchange: () => load(),
                    })}
                {s.cancelAsk && cancelDialog()}
            </div>
        ),
    };
};
