/**
 * Form Schedule: the one schedule picker used everywhere (connection refresh, dashboard refresh, data-quality reports,
 * jobs). An item can have several schedules ("every day at 6:00 AM" and "every Monday at 9:00 AM"); each row has a
 * Status (Active | Paused), "Every [Hour | Day | Week | Month | Custom] at [time]", weekday chips for a week, "on day N"
 * for a month, a time zone, one sentence saying when it runs next, and Delete. "+ Add schedule" adds a row; with no
 * rows the item runs only when someone starts it.
 *
 * Stored as `schedules: [{ id, cron, timezone, mode, paused }]` on the target; the older single `schedule` field is
 * read as a one-item list and kept as the first active schedule for readers that only know one.
 */

import m from "mithril";
import { $L } from "@core/locales";
import { $A } from "@core/associatives";
import { RequiredField } from "@elements/RequiredField";
import {
    browserZone,
    buildCron,
    isPaused,
    isValidCron,
    newScheduleId,
    nextRun,
    parseCron,
    primarySchedule,
    readSchedules,
    scheduleText,
    type Frequency,
    type ScheduleItem,
    type SimpleSchedule,
} from "@core/schedule";

interface FormSchedule {
    title?: string;
    description?: string;
    target?: Record<string, any>;
    /** the single (older) schedule field; the list lives in `${field}s` */
    field?: string;
    required?: boolean;
    className?: string;
    /** the cron a new item's first schedule starts with (default: every day at 6:00 AM) */
    initial?: string;
    /** kept for older callers; the picker is inline now */
    placement?: unknown;
    arrow?: boolean;
}

type Row = ScheduleItem & { cron: string; timezone: string; mode: string };

const WEEK = [1, 2, 3, 4, 5, 6, 0];
const MINUTES = [0, 5, 10, 15, 20, 25, 30, 35, 40, 45, 50, 55];
/** what "+ Add schedule" starts with: every Monday at 9:00 AM */
const ADDED = "0 9 * * 1";

let zones: Array<string> | null = null;
const allZones = () =>
    (zones ??= (() => {
        try {
            const list = (Intl as any).supportedValuesOf?.("timeZone") as Array<string> | undefined;
            if (list?.length) return list.includes("UTC") ? list : ["UTC", ...list];
        } catch {
            /* older browsers */
        }
        return ["UTC", browserZone()];
    })());

const pad = (n: number) => String(n).padStart(2, "0");

/** a row as the picker edits it: a cron, a zone, a mode; an older "off" save reads as paused */
const normalize = (s: ScheduleItem, initial: string): Row => {
    if (s.mode == "off") (s.paused = true), (s.mode = "simple");
    if (!s.cron) s.cron = initial;
    if (!s.timezone) s.timezone = "UTC"; // the server has always read an empty zone as UTC
    if (!s.mode) s.mode = "simple";
    return s as Row;
};

/** One schedule: status, frequency, time, zone, summary and Delete. */
const ScheduleRow: m.ClosureComponent<{ schedule: Row; onDelete: () => void }> = () => {
    /** the custom cron being typed (kept even while it's invalid) */
    let draft: string | null = null;
    let lastSimple: SimpleSchedule = { freq: "day", minute: 0, hour: 6, days: [1], dom: 1 };
    let confirming = false;

    return {
        view: ({ attrs: { schedule, onDelete } }) => {
            const paused = isPaused(schedule);
            const parsed = draft == null ? parseCron(schedule.cron) : null;
            if (parsed)
                lastSimple = { ...lastSimple, ...parsed, days: parsed.days.length ? parsed.days : lastSimple.days };
            const freq: Frequency = parsed?.freq ?? "custom";
            const s = lastSimple;
            const set = (next: Partial<SimpleSchedule>) => {
                lastSimple = { ...lastSimple, ...next };
                schedule.cron = buildCron(lastSimple);
                schedule.mode = "simple";
                draft = null;
            };
            const cronText = draft ?? schedule.cron;
            const invalid = freq == "custom" && !isValidCron(cronText);
            const next = invalid || paused ? null : nextRun(schedule.cron, schedule.timezone);
            const zoneList = allZones().includes(schedule.timezone) ? allZones() : [schedule.timezone, ...allZones()];
            const time = (
                <input
                    type="time"
                    class="vp:input vp:input-sm"
                    data-schedule-time
                    value={`${pad(s.hour)}:${pad(s.minute)}`}
                    onchange={(e: Event) => {
                        const [h, mi] = (e.target as HTMLInputElement).value.split(":").map(Number);
                        if (Number.isFinite(h) && Number.isFinite(mi)) set({ hour: h!, minute: mi! });
                    }}
                />
            );

            return (
                <div data-schedule-item data-freq={freq} data-invalid={invalid} data-paused={paused}>
                    <div data-schedule-head>
                        {/** Status: paused keeps everything below (greyed out) but nothing runs on its own */}
                        <div data-schedule-status role="radiogroup" aria-label={$L.l040}>
                            {(
                                [
                                    [false, $L.l076],
                                    [true, $L.l5299],
                                ] as const
                            ).map(([value, label]) => (
                                <button
                                    type="button"
                                    role="radio"
                                    aria-checked={paused == value ? "true" : "false"}
                                    onclick={() => {
                                        if (value) schedule.paused = true;
                                        else delete schedule.paused;
                                    }}
                                >
                                    {label}
                                </button>
                            ))}
                        </div>
                        {/** Delete, with a confirm in place */}
                        {confirming ? (
                            <span data-schedule-confirm>
                                <small>{$L.l5959}</small>
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-error vp:btn-xs"
                                    onclick={() => ((confirming = false), onDelete())}
                                >
                                    {$L.l045}
                                </button>
                                <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs" onclick={() => (confirming = false)}>
                                    {$L.l080}
                                </button>
                            </span>
                        ) : (
                            <button
                                type="button"
                                class="vp:btn vp:btn-ghost vp:btn-square vp:btn-xs"
                                data-schedule-delete
                                title={$L.l5961}
                                aria-label={$L.l5961}
                                onclick={() => (confirming = true)}
                            >
                                <i class={$A.icons.ui.delete} />
                            </button>
                        )}
                    </div>

                    <fieldset data-schedule-fields disabled={paused}>
                        <div data-schedule-row>
                            {freq != "custom" && <span>{$L.l3674}</span>}
                            <select
                                class="vp:select vp:select-sm"
                                data-schedule-freq
                                aria-label={$L.l3711}
                                onchange={(e: Event) => {
                                    const v = (e.target as HTMLSelectElement).value as Frequency;
                                    if (v == "custom") {
                                        draft = schedule.cron;
                                        schedule.mode = "syntax";
                                    } else set({ freq: v });
                                }}
                            >
                                {(
                                    [
                                        ["hour", $L.l3712],
                                        ["day", $L.l1718],
                                        ["week", $L.l3082],
                                        ["month", $L.l3083],
                                        ["custom", $L.l3713],
                                    ] as const
                                ).map(([v, l]) => (
                                    <option value={v} selected={freq == v}>
                                        {l}
                                    </option>
                                ))}
                            </select>
                            {freq == "hour" && (
                                <>
                                    <span>{$L.l3714}</span>
                                    <select
                                        class="vp:select vp:select-sm"
                                        data-schedule-minute
                                        onchange={(e: Event) =>
                                            set({ minute: Number((e.target as HTMLSelectElement).value) })
                                        }
                                    >
                                        {(MINUTES.includes(s.minute)
                                            ? MINUTES
                                            : [...MINUTES, s.minute].sort((a, b) => a - b)
                                        ).map((mi) => (
                                            <option value={mi} selected={s.minute == mi}>
                                                :{pad(mi)}
                                            </option>
                                        ))}
                                    </select>
                                </>
                            )}
                            {(freq == "day" || freq == "week" || freq == "month") && (
                                <>
                                    <span>{$L.l1681}</span>
                                    {time}
                                </>
                            )}
                        </div>

                        {freq == "week" && (
                            <div data-schedule-days role="group" aria-label={$L.l3715}>
                                {WEEK.map((d) => {
                                    const on = s.days.includes(d);
                                    const name = new Date(2026, 0, 4 + d).toLocaleDateString([], { weekday: "long" });
                                    return (
                                        <button
                                            type="button"
                                            title={name}
                                            aria-label={name}
                                            aria-pressed={on ? "true" : "false"}
                                            onclick={() => {
                                                const days = on ? s.days.filter((x) => x != d) : [...s.days, d];
                                                if (days.length) set({ days: days.sort((a, b) => a - b) });
                                            }}
                                        >
                                            {new Date(2026, 0, 4 + d)
                                                .toLocaleDateString([], { weekday: "short" })
                                                .slice(0, 2)}
                                        </button>
                                    );
                                })}
                            </div>
                        )}

                        {freq == "month" && (
                            <div data-schedule-row>
                                <span>{$L.l3680}</span>
                                <select
                                    class="vp:select vp:select-sm"
                                    data-schedule-dom
                                    onchange={(e: Event) => set({ dom: Number((e.target as HTMLSelectElement).value) })}
                                >
                                    {[...Array(31).keys()].map((i) => (
                                        <option value={i + 1} selected={s.dom == i + 1}>
                                            {i + 1}
                                        </option>
                                    ))}
                                </select>
                                {s.dom > 28 && <small>{$L.l3716}</small>}
                            </div>
                        )}

                        {freq == "custom" && (
                            <div data-schedule-cron>
                                <input
                                    class="vp:input vp:input-sm"
                                    spellcheck={false}
                                    placeholder="0 6 * * 1-5"
                                    aria-label={$L.l3717}
                                    value={cronText}
                                    oninput={(e: Event) => {
                                        draft = (e.target as HTMLInputElement).value;
                                        if (isValidCron(draft)) schedule.cron = draft.trim();
                                        schedule.mode = "syntax";
                                    }}
                                    onblur={() => {
                                        // a typed cron the simple picker can show becomes simple again
                                        if (draft != null && isValidCron(draft) && parseCron(draft)) draft = null;
                                    }}
                                />
                                <small>{$L.l3718}</small>
                            </div>
                        )}

                        <label data-schedule-zone title={$L.l1720}>
                            <i class="vp:i-[hugeicons--globe-02]" />
                            <select
                                class="vp:select vp:select-sm"
                                aria-label={$L.l1720}
                                onchange={(e: Event) => (schedule.timezone = (e.target as HTMLSelectElement).value)}
                            >
                                {zoneList.map((z) => (
                                    <option value={z} selected={schedule.timezone == z}>
                                        {z.replace(/_/g, " ")}
                                        {z == browserZone() ? ` (${$L.l3719})` : ""}
                                    </option>
                                ))}
                            </select>
                        </label>
                    </fieldset>

                    <p data-schedule-summary>
                        {invalid ? (
                            <span data-error>{$L.l3720}</span>
                        ) : (
                            <>
                                <b>
                                    {paused && `${$L.l5299} · `}
                                    {scheduleText(schedule.cron, schedule.timezone)}
                                </b>
                                {paused && <span> · {$L.l5950}</span>}
                                {next && (
                                    <span>
                                        {" · "}
                                        {$L.l3721}{" "}
                                        {next.toLocaleString([], {
                                            weekday: "short",
                                            month: "short",
                                            day: "numeric",
                                            hour: "numeric",
                                            minute: "2-digit",
                                        })}
                                    </span>
                                )}
                            </>
                        )}
                    </p>
                </div>
            );
        },
    };
};

export const FormSchedule: m.ClosureComponent<FormSchedule> = () => {
    /** the list this picker edits (also stored on the target) */
    let list: Array<Row> | undefined;
    /** what this picker last wrote to the single field: anything else there was set from outside (a load) */
    let mirrored: unknown = undefined;

    const seed = (initial: string): Row => ({ id: "main", cron: initial, timezone: browserZone(), mode: "simple" });

    /** keeps the target's `schedules` and single `schedule` in step with the rows */
    const sync = (target: Record<string, any>, field: string, initial: string) => {
        const listField = `${field}s`;
        if (Array.isArray(target[listField]) && target[listField] !== list) {
            // a list set from outside (a load): the item's schedules, possibly none
            list = readSchedules({ schedules: target[listField] }).map((s) => normalize(s, initial));
        } else if (!list || target[field] !== mirrored) {
            // the older single schedule (or nothing yet: a new item starts with one schedule)
            const single = target[field];
            list = single && typeof single == "object" && String(single.cron ?? "").trim()
                ? readSchedules({ schedule: single }).map((s) => normalize(s, initial))
                : [seed(initial)];
        }
        target[listField] = list;
        mirrored = target[field] = primarySchedule(list);
        return list;
    };

    return {
        view: ({
            attrs: { title, description, target = {}, field = "schedule", required, className = "", initial = "0 6 * * *" },
        }) => {
            const rows = sync(target, field, initial);
            const remove = (id: string) => {
                list = rows.filter((r) => r.id != id);
                target[`${field}s`] = list;
                mirrored = target[field] = primarySchedule(list);
            };
            return (
                <div class={`FormControl ${className}`.trim()} data-schedule data-count={rows.length}>
                    {title && (
                        <span>
                            {title} {required && m(RequiredField)}
                        </span>
                    )}
                    {description && <small class="vp:text-xs vp:opacity-60">{description}</small>}

                    {rows.map((schedule) => m(ScheduleRow, { key: schedule.id, schedule, onDelete: () => remove(schedule.id) }))}

                    {!rows.length && (
                        <p data-schedule-summary data-schedule-none>
                            <b>{$L.l1680}</b> · {$L.l5960}
                        </p>
                    )}

                    <button
                        type="button"
                        class="vp:btn vp:btn-ghost vp:btn-sm vp:w-fit"
                        data-schedule-add
                        onclick={() => {
                            const ids = new Set(rows.map((r) => r.id));
                            let id = rows.length ? newScheduleId() : "main";
                            while (ids.has(id)) id = newScheduleId();
                            list = [...rows, { id, cron: rows.length ? ADDED : initial, timezone: browserZone(), mode: "simple" }];
                            target[`${field}s`] = list;
                            mirrored = target[field] = primarySchedule(list);
                        }}
                    >
                        <i class="vp:i-[tabler--plus]" />
                        {$L.l5958}
                    </button>
                </div>
            );
        },
    };
};
