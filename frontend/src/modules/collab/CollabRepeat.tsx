import m from "mithril";
import { $L } from "@core/locales";

// Repeating meetings, as Google Calendar offers them. The value is an iCalendar rule (FREQ=…), "" = doesn't repeat;
// the server expands it in the meeting's time zone.

const CODES = ["SU", "MO", "TU", "WE", "TH", "FR", "SA"];
const DAY_NAMES = () =>
    [...Array(7)].map((_, i) => new Date(2023, 0, 1 + i).toLocaleDateString([], { weekday: "long" }));
const ORD = ["", $L.l3669, $L.l3670, $L.l3671, $L.l3672, $L.l3673];

/** which week of the month a date is in (4 = fourth Sunday), -1 when it's also the last one */
const nthOf = (d: Date) => Math.floor((d.getDate() - 1) / 7) + 1;
const isLast = (d: Date) => d.getDate() + 7 > new Date(d.getFullYear(), d.getMonth() + 1, 0).getDate();

type Parsed = { freq: string; interval: number; days: Array<number>; nth?: number; count?: number; until?: string };
export const parseRule = (rule: string): Parsed | null => {
    if (!rule) return null;
    const p = Object.fromEntries(rule.split(";").map((x) => x.split("=") as [string, string]));
    const days: Array<number> = [];
    let nth: number | undefined;
    for (const d of (p.BYDAY ?? "").split(",").filter(Boolean)) {
        days.push(CODES.indexOf(d.slice(-2)));
        if (d.length > 2) nth = Number(d.slice(0, -2));
    }
    return {
        freq: p.FREQ ?? "WEEKLY",
        interval: Number(p.INTERVAL ?? 1),
        days,
        nth,
        count: p.COUNT ? Number(p.COUNT) : undefined,
        until: p.UNTIL,
    };
};
const build = (r: Parsed) => {
    const parts = [`FREQ=${r.freq}`];
    if (r.interval > 1) parts.push(`INTERVAL=${r.interval}`);
    if (r.freq == "WEEKLY" && r.days.length)
        parts.push(
            `BYDAY=${[...r.days]
                .sort()
                .map((d) => CODES[d])
                .join(",")}`,
        );
    if (r.freq == "MONTHLY" && r.nth != null && r.days.length) parts.push(`BYDAY=${r.nth}${CODES[r.days[0]!]}`);
    if (r.count) parts.push(`COUNT=${r.count}`);
    else if (r.until) parts.push(`UNTIL=${r.until}`);
    return parts.join(";");
};

/** "Weekly on Monday, Wednesday", "Monthly on the fourth Sunday", ", 10 times" … */
export const ruleLabel = (rule: string, start: Date) => {
    const r = parseRule(rule);
    if (!r) return $L.l3606;
    const names = DAY_NAMES();
    const every = (one: string, many: string) => (r.interval == 1 ? one : `${$L.l3674} ${r.interval} ${many}`);
    let text: string;
    if (r.freq == "DAILY") text = every($L.l3607, $L.l1510);
    else if (r.freq == "WEEKLY") {
        const days = r.days.length ? [...r.days].sort() : [start.getDay()];
        text =
            r.interval == 1 && days.join() == "1,2,3,4,5"
                ? $L.l3608
                : `${every($L.l3615, $L.l3675)} ${$L.l3676} ${days.map((d) => names[d]).join(", ")}`;
    } else if (r.freq == "MONTHLY")
        text =
            r.nth != null && r.days.length
                ? `${every($L.l3617, $L.l3677)} ${$L.l3678} ${r.nth == -1 ? $L.l3679 : ORD[r.nth]} ${names[r.days[0]!]}`
                : `${every($L.l3617, $L.l3677)} ${$L.l3680} ${start.getDate()}`;
    else
        text = `${every($L.l3681, $L.l3682)} ${$L.l3676} ${start.toLocaleDateString([], { month: "long", day: "numeric" })}`;
    if (r.count) text += `, ${r.count} ${$L.l3612}`;
    else if (r.until) {
        const u = r.until;
        text += `, ${$L.l3683} ${new Date(+u.slice(0, 4), +u.slice(4, 6) - 1, +u.slice(6, 8)).toLocaleDateString([], { month: "short", day: "numeric", year: "numeric" })}`;
    }
    return text;
};

/** Google Calendar's quick choices for a start date */
export const quickRules = (start: Date): Array<[string, string]> => {
    const dow = start.getDay();
    const out: Array<[string, string]> = [
        ["", $L.l3606],
        ["FREQ=DAILY", ""],
        [`FREQ=WEEKLY;BYDAY=${CODES[dow]}`, ""],
        [`FREQ=MONTHLY;BYDAY=${nthOf(start) > 4 ? -1 : nthOf(start)}${CODES[dow]}`, ""],
    ];
    if (isLast(start) && nthOf(start) == 4) out.push([`FREQ=MONTHLY;BYDAY=-1${CODES[dow]}`, ""]);
    out.push(["FREQ=YEARLY", ""], ["FREQ=WEEKLY;BYDAY=MO,TU,WE,TH,FR", ""]);
    return out.map(([v, l]) => [v, l || ruleLabel(v, start)]);
};

/**
 * The repeat field: a select with the quick choices, the current custom rule, and "Custom…" (every N days/weeks/
 * months/years, which days, ends never / on a date / after N).
 */
export const RepeatField: m.ClosureComponent<{ start: Date; value: string; onchange: (rule: string) => void }> = () => {
    let custom: null | (Parsed & { ends: "never" | "on" | "after"; untilDate: string; monthMode: "day" | "nth" }) =
        null;
    const openCustom = (start: Date, value: string) => {
        const r = parseRule(value) ?? { freq: "WEEKLY", interval: 1, days: [start.getDay()] };
        const plus3m = new Date(start.getFullYear(), start.getMonth() + 3, start.getDate());
        custom = {
            ...r,
            days: r.days.length ? r.days : [start.getDay()],
            ends: r.count ? "after" : r.until ? "on" : "never",
            count: r.count ?? 13,
            untilDate: r.until
                ? `${r.until.slice(0, 4)}-${r.until.slice(4, 6)}-${r.until.slice(6, 8)}`
                : `${plus3m.getFullYear()}-${String(plus3m.getMonth() + 1).padStart(2, "0")}-${String(plus3m.getDate()).padStart(2, "0")}`,
            monthMode: r.nth != null ? "nth" : "day",
        };
    };
    const done = (start: Date, onchange: (rule: string) => void) => {
        const c = custom!;
        const r: Parsed = { freq: c.freq, interval: Math.max(1, Math.min(99, c.interval || 1)), days: [] };
        if (c.freq == "WEEKLY") r.days = c.days.length ? c.days : [start.getDay()];
        if (c.freq == "MONTHLY" && c.monthMode == "nth")
            ((r.days = [start.getDay()]), (r.nth = nthOf(start) > 4 ? -1 : nthOf(start)));
        if (c.ends == "after") r.count = Math.max(1, Math.min(400, c.count || 1));
        if (c.ends == "on") r.until = c.untilDate.replace(/-/g, "");
        onchange(build(r));
        custom = null;
    };
    return {
        view: ({ attrs: { start, value, onchange } }) => {
            const quick = quickRules(start);
            const known = quick.some(([v]) => v == value);
            const names = DAY_NAMES();
            return (
                <span data-repeat-field>
                    <select
                        value={known ? value : "custom-current"}
                        onchange={(e: Event) => {
                            const v = (e.target as HTMLSelectElement).value;
                            if (v == "custom") return openCustom(start, value);
                            if (v != "custom-current") onchange(v);
                        }}
                    >
                        {quick.map(([v, l]) => (
                            <option value={v}>{l}</option>
                        ))}
                        {!known && <option value="custom-current">{ruleLabel(value, start)}</option>}
                        <option value="custom">{$L.l3684}</option>
                    </select>
                    {custom && (
                        <div
                            data-repeat-custom
                            onclick={(e: Event) => e.stopPropagation()}
                            onkeydown={(e: KeyboardEvent) => e.stopPropagation()}
                        >
                            <h4>{$L.l3685}</h4>
                            <div data-row>
                                <span>{$L.l3686}</span>
                                <input
                                    type="number"
                                    min="1"
                                    max="99"
                                    value={String(custom.interval)}
                                    oninput={(e: Event) =>
                                        (custom!.interval = Number((e.target as HTMLInputElement).value))
                                    }
                                />
                                <select
                                    value={custom.freq}
                                    onchange={(e: Event) => (custom!.freq = (e.target as HTMLSelectElement).value)}
                                >
                                    <option value="DAILY">{custom.interval > 1 ? $L.l1510 : $L.l3687}</option>
                                    <option value="WEEKLY">{custom.interval > 1 ? $L.l3675 : $L.l3688}</option>
                                    <option value="MONTHLY">{custom.interval > 1 ? $L.l3677 : $L.l3689}</option>
                                    <option value="YEARLY">{custom.interval > 1 ? $L.l3682 : $L.l3690}</option>
                                </select>
                            </div>
                            {custom.freq == "WEEKLY" && (
                                <div data-row data-col>
                                    <span>{$L.l3691}</span>
                                    <div data-days>
                                        {names.map((n, i) => (
                                            <button
                                                type="button"
                                                title={n}
                                                data-on={custom!.days.includes(i)}
                                                onclick={() =>
                                                    (custom!.days = custom!.days.includes(i)
                                                        ? custom!.days.filter((d) => d != i)
                                                        : [...custom!.days, i])
                                                }
                                            >
                                                {n[0]}
                                            </button>
                                        ))}
                                    </div>
                                </div>
                            )}
                            {custom.freq == "MONTHLY" && (
                                <div data-row>
                                    <select
                                        value={custom.monthMode}
                                        onchange={(e: Event) =>
                                            (custom!.monthMode = (e.target as HTMLSelectElement).value as "day" | "nth")
                                        }
                                    >
                                        <option value="day">
                                            {$L.l3611} {start.getDate()}
                                        </option>
                                        <option value="nth">
                                            {$L.l3692} {nthOf(start) > 4 ? $L.l3679 : ORD[nthOf(start)]}{" "}
                                            {names[start.getDay()]}
                                        </option>
                                    </select>
                                </div>
                            )}
                            <div data-row data-col>
                                <span>{$L.l3693}</span>
                                <label>
                                    <input
                                        type="radio"
                                        name="ends"
                                        checked={custom.ends == "never"}
                                        onchange={() => (custom!.ends = "never")}
                                    />
                                    {$L.l3694}
                                </label>
                                <label>
                                    <input
                                        type="radio"
                                        name="ends"
                                        checked={custom.ends == "on"}
                                        onchange={() => (custom!.ends = "on")}
                                    />
                                    {$L.l3579}
                                    <input
                                        type="date"
                                        value={custom.untilDate}
                                        disabled={custom.ends != "on"}
                                        oninput={(e: Event) =>
                                            (custom!.untilDate = (e.target as HTMLInputElement).value)
                                        }
                                    />
                                </label>
                                <label>
                                    <input
                                        type="radio"
                                        name="ends"
                                        checked={custom.ends == "after"}
                                        onchange={() => (custom!.ends = "after")}
                                    />
                                    {$L.l3695}
                                    <input
                                        type="number"
                                        min="1"
                                        max="400"
                                        value={String(custom.count)}
                                        disabled={custom.ends != "after"}
                                        oninput={(e: Event) =>
                                            (custom!.count = Number((e.target as HTMLInputElement).value))
                                        }
                                    />
                                    {$L.l3696}
                                </label>
                            </div>
                            <footer>
                                <button type="button" data-plain onclick={() => (custom = null)}>
                                    {$L.l2733}
                                </button>
                                <button type="button" data-primary onclick={() => done(start, onchange)}>
                                    {$L.l2049}
                                </button>
                            </footer>
                        </div>
                    )}
                </span>
            );
        },
    };
};
