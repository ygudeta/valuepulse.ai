import cronstrue from "cronstrue";
import { $L } from "@core/locales";


/**
 * One schedule model for every scheduled thing in ValuePulse (connection refresh, dashboard refresh, data-quality
 * reports, jobs). It is stored as a 5-field cron plus an IANA time zone; the picker edits it as
 * "Every [hour|day|week|month] …" and keeps cron only for what that can't say. A paused schedule keeps its cron and
 * zone (so Resume brings it back as it was) but nothing runs on its own until it is resumed; manual runs still work.
 */
export type StoredSchedule = {
    cron?: string | null;
    timezone?: string | null;
    /** "simple" | "syntax" ("off" from older saves reads as paused) */
    mode?: string | null;
    paused?: boolean | null;
};
export type Frequency = "hour" | "day" | "week" | "month" | "custom";
export type SimpleSchedule = {
    freq: Exclude<Frequency, "custom">;
    minute: number;
    hour: number;
    /** days of the week, 0 = Sunday (week only) */
    days: Array<number>;
    /** day of the month (month only) */
    dom: number;
};

const NICKNAMES: Record<string, string> = {
    "@hourly": "0 * * * *",
    "@daily": "0 0 * * *",
    "@midnight": "0 0 * * *",
    "@weekly": "0 0 * * 0",
    "@monthly": "0 0 1 * *",
    "@yearly": "0 0 1 1 *",
    "@annually": "0 0 1 1 *",
};
const DOW_NAMES = ["sun", "mon", "tue", "wed", "thu", "fri", "sat"];

export const browserZone = () => {
    try {
        return Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC";
    } catch {
        return "UTC";
    }
};

const int = (s: string | undefined, min: number, max: number) =>
    s != null && /^\d+$/.test(s) && +s >= min && +s <= max ? +s : null;

/** day-of-week field ("1,4", "1-5", "MON,THU", "7") → [1,4] … or null */
const parseDays = (field: string): Array<number> | null => {
    const out = new Set<number>();
    for (const part of field.toLowerCase().split(",")) {
        const one = (s: string) => {
            const n = DOW_NAMES.indexOf(s.slice(0, 3));
            return n >= 0 ? n : int(s, 0, 7);
        };
        const [a, b] = part.split("-");
        const from = one(a ?? ""),
            to = b == null ? from : one(b);
        if (from == null || to == null || to < from) return null;
        for (let d = from; d <= to; d++) out.add(d % 7);
    }
    return out.size ? [...out].sort((x, y) => x - y) : null;
};

/** A cron the simple picker can show, or null (then it's "custom"). */
export const parseCron = (cron?: string | null): SimpleSchedule | null => {
    let c = String(cron ?? "").trim();
    if (!c) return null;
    c = NICKNAMES[c.toLowerCase()] ?? c;
    const parts = c.split(/\s+/);
    if (parts.length != 5) return null;
    const [mi, h, dom, mon, dow] = parts as [string, string, string, string, string];
    const minute = int(mi, 0, 59);
    if (minute == null || mon != "*") return null;
    if (h == "*" && dom == "*" && dow == "*") return { freq: "hour", minute, hour: 0, days: [], dom: 1 };
    const hour = int(h, 0, 23);
    if (hour == null) return null;
    if (dom == "*" && dow == "*") return { freq: "day", minute, hour, days: [], dom: 1 };
    if (dom == "*") {
        const days = parseDays(dow);
        return days ? { freq: "week", minute, hour, days, dom: 1 } : null;
    }
    const d = int(dom, 1, 31);
    return d != null && dow == "*" ? { freq: "month", minute, hour, days: [], dom: d } : null;
};

export const buildCron = (s: SimpleSchedule) => {
    switch (s.freq) {
        case "hour":
            return `${s.minute} * * * *`;
        case "day":
            return `${s.minute} ${s.hour} * * *`;
        case "week":
            return `${s.minute} ${s.hour} * * ${(s.days.length ? s.days : [1]).join(",")}`;
        case "month":
            return `${s.minute} ${s.hour} ${s.dom} * *`;
    }
};

export const isValidCron = (cron?: string | null) => {
    const c = String(cron ?? "").trim();
    if (!c) return false;
    if (NICKNAMES[c.toLowerCase()]) return true;
    if (c.split(/\s+/).length != 5) return false;
    try {
        cronstrue.toString(c, { throwExceptionOnParseError: true });
        return true;
    } catch {
        return false;
    }
};

const timeText = (hour: number, minute: number) =>
    new Date(2026, 0, 5, hour, minute).toLocaleTimeString([], { hour: "numeric", minute: "2-digit" });
const dayName = (d: number, style: "long" | "short" = "long") =>
    new Date(2026, 0, 4 + d).toLocaleDateString([], { weekday: style });
const list = (items: Array<string>) =>
    items.length <= 1 ? (items[0] ?? "") : `${items.slice(0, -1).join(", ")} ${$L.l1506} ${items[items.length - 1]}`;

/** "Toronto" for America/Toronto; "" for the viewer's own zone */
export const zoneName = (tz?: string | null) =>
    !tz || tz == browserZone() ? "" : (tz.split("/").pop() ?? tz).replace(/_/g, " ");

/** "Every day at 6:00 AM", "Every Monday and Thursday at 9:00 AM (London time)", "Every hour at :15" … */
export const scheduleText = (cron?: string | null, tz?: string | null) => {
    const s = parseCron(cron);
    let text: string;
    if (!String(cron ?? "").trim()) return $L.l1680;
    if (s) {
        const at = timeText(s.hour, s.minute);
        if (s.freq == "hour")
            text = s.minute ? `${$L.l3705} :${String(s.minute).padStart(2, "0")}` : $L.l3706;
        else if (s.freq == "day") text = `${$L.l3707} ${at}`;
        else if (s.freq == "week")
            text =
                s.days.join() == "1,2,3,4,5"
                    ? `${$L.l3708} ${at}`
                    : s.days.length == 7
                      ? `${$L.l3707} ${at}`
                      : `${$L.l3674} ${list(s.days.map((d) => dayName(d)))} ${$L.l1681} ${at}`;
        else text = `${$L.l3611} ${s.dom} ${$L.l1681} ${at}`;
    } else
        try {
            text = cronstrue.toString(String(cron), { throwExceptionOnParseError: true, use24HourTimeFormat: false });
        } catch {
            return $L.l3709;
        }
    const zone = zoneName(tz);
    return zone && !(s?.freq == "hour") ? `${text} (${zone} ${$L.l3710})` : text;
};

/** minutes that `date` is ahead of UTC in `tz` */
const offsetMinutes = (date: Date, tz: string) => {
    const p = Object.fromEntries(
        new Intl.DateTimeFormat("en-US", {
            timeZone: tz,
            hourCycle: "h23",
            year: "numeric",
            month: "numeric",
            day: "numeric",
            hour: "numeric",
            minute: "numeric",
        })
            .formatToParts(date)
            .map((x) => [x.type, x.value]),
    );
    const wall = Date.UTC(+p.year!, +p.month! - 1, +p.day!, +p.hour! % 24, +p.minute!);
    return Math.round((wall - Math.floor(date.getTime() / 60000) * 60000) / 60000);
};
/** the instant when the wall clock in `tz` shows y-m-d h:mi */
const wallToDate = (y: number, mo: number, d: number, h: number, mi: number, tz: string) => {
    const guess = Date.UTC(y, mo, d, h, mi);
    let t = guess - offsetMinutes(new Date(guess), tz) * 60000;
    t = guess - offsetMinutes(new Date(t), tz) * 60000;
    return new Date(t);
};

/** The next run of a simple schedule after `from` (null for custom crons). */
export const nextRun = (cron?: string | null, tz?: string | null, from = new Date()): Date | null => {
    const s = parseCron(cron);
    if (!s) return null;
    const zone = tz || browserZone();
    let today: Date;
    try {
        const p = Object.fromEntries(
            new Intl.DateTimeFormat("en-US", { timeZone: zone, year: "numeric", month: "numeric", day: "numeric" })
                .formatToParts(from)
                .map((x) => [x.type, x.value]),
        );
        today = new Date(Date.UTC(+p.year!, +p.month! - 1, +p.day!));
    } catch {
        return null;
    }
    for (let i = 0; i < 400; i++) {
        const day = new Date(today.getTime() + i * 86400000);
        const y = day.getUTCFullYear(),
            mo = day.getUTCMonth(),
            d = day.getUTCDate(),
            dow = day.getUTCDay();
        if (s.freq == "week" && !s.days.includes(dow)) continue;
        if (s.freq == "month" && d != s.dom) continue;
        for (const h of s.freq == "hour" ? [...Array(24).keys()] : [s.hour]) {
            const at = wallToDate(y, mo, d, h, s.minute, zone);
            if (at > from) return at;
        }
    }
    return null;
};

/** Paused: kept, but nothing runs on its own (an older "off" mode counts too). */
export const isPaused = (schedule?: StoredSchedule | null) => !!schedule?.paused || schedule?.mode == "off";

/** Something will run on its own: a cron that isn't paused. */
export const isScheduleActive = (schedule?: StoredSchedule | null) =>
    !!schedule && !isPaused(schedule) && !!String(schedule.cron ?? "").trim();

/** The same schedule paused or resumed (cron, zone and mode kept). */
export const withPaused = <T extends StoredSchedule>(schedule: T, paused: boolean): T => {
    const next = { ...schedule, mode: schedule.mode == "off" || !schedule.mode ? "simple" : schedule.mode } as T;
    if (paused) next.paused = true;
    else delete next.paused;
    return next;
};

/** The next run of a stored schedule; null when it is paused, empty or not one the simple picker can say. */
export const nextScheduledRun = (schedule?: StoredSchedule | null, from = new Date()) =>
    isScheduleActive(schedule) ? nextRun(schedule!.cron, schedule!.timezone, from) : null;

/** A stored schedule's sentence for lists and detail pages: "Every day at 6:00 AM", "Paused · Every day at 6:00 AM". */
export const describeSchedule = (schedule?: StoredSchedule | null) => {
    if (!String(schedule?.cron ?? "").trim()) return $L.l1680;
    const text = scheduleText(schedule!.cron, schedule!.timezone);
    return isPaused(schedule) ? `${$L.l5299} · ${text}` : text;
};

/** One of an item's schedules (an item can have several, each with its own paused flag). */
export type ScheduleItem = StoredSchedule & { id: string };

export const newScheduleId = () => `s${Math.random().toString(36).slice(2, 8)}`;

/**
 * An item's schedules as a list: its `schedules` when it has them, else its single older `schedule` as a one-item
 * list (id "main", the id its existing recurring job keeps), else none.
 */
export const readSchedules = (
    item?: { schedule?: StoredSchedule | null; schedules?: Array<StoredSchedule & { id?: string }> | null } | null,
): Array<ScheduleItem> => {
    const ids = new Set<string>();
    const unique = (id: string | undefined, first: boolean) => {
        let next = id || (first ? "main" : newScheduleId());
        while (ids.has(next)) next = newScheduleId();
        ids.add(next);
        return next;
    };
    if (Array.isArray(item?.schedules))
        return item!.schedules.filter(Boolean).map((s, i) => Object.assign(s, { id: unique(s.id, i == 0) }) as ScheduleItem);
    const single = item?.schedule as (StoredSchedule & { id?: string }) | null | undefined;
    return single && String(single.cron ?? "").trim() ? [Object.assign(single, { id: unique(single.id, true) }) as ScheduleItem] : [];
};

/** The schedule older single-schedule readers see: the first active one, else the first. */
export const primarySchedule = <T extends StoredSchedule>(list: Array<T>): T | null =>
    list.find((s) => isScheduleActive(s)) ?? list[0] ?? null;

/** "Every day at 6:00 AM", "Paused · Every day at 6:00 AM", "2 schedules · 1 paused", "Not scheduled". */
export const summarizeSchedules = (list?: Array<StoredSchedule> | null) => {
    const all = (list ?? []).filter((s) => String(s?.cron ?? "").trim());
    if (!all.length) return $L.l1680;
    if (all.length == 1) return describeSchedule(all[0]);
    const paused = all.filter((s) => isPaused(s)).length;
    return `${$L.l5956.replace("%n%", String(all.length))}${paused ? ` · ${$L.l5957.replace("%n%", String(paused))}` : ""}`;
};

/** The soonest next run over an item's active schedules. */
export const nextRunOfAll = (list?: Array<StoredSchedule> | null, from = new Date()) =>
    (list ?? [])
        .map((s) => nextScheduledRun(s, from))
        .filter((d): d is Date => !!d)
        .sort((a, b) => a.getTime() - b.getTime())[0] ?? null;

