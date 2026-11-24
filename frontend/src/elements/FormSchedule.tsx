/**
 * Form Schedule: the one schedule picker used everywhere (connection refresh, dashboard refresh, data-quality reports,
 * jobs). Inline, no popover: "Every [Hour | Day | Week | Month | Custom] at [time]", weekday chips for a week,
 * "on day N" for a month, a time zone, and one sentence saying when it runs next. Stored as { cron, timezone, mode }.
 */

import m from "mithril";
import { $L } from "@core/locales";
import { RequiredField } from "@elements/RequiredField";
import {
    browserZone,
    buildCron,
    isValidCron,
    nextRun,
    parseCron,
    scheduleText,
    type Frequency,
    type SimpleSchedule,
} from "@core/schedule";


interface FormSchedule {
    title?: string;
    description?: string;
    target?: Record<string, any>;
    field?: string;
    required?: boolean;
    className?: string;
    /** the cron a new schedule starts with (default: every day at 6:00 AM) */
    initial?: string;
    /** kept for older callers; the picker is inline now */
    placement?: unknown;
    arrow?: boolean;
}

const WEEK = [1, 2, 3, 4, 5, 6, 0];
const MINUTES = [0, 5, 10, 15, 20, 25, 30, 35, 40, 45, 50, 55];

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

export const FormSchedule: m.ClosureComponent<FormSchedule> = () => {
    /** the custom cron being typed (kept even while it's invalid) */
    let draft: string | null = null;
    let lastSimple: SimpleSchedule = { freq: "day", minute: 0, hour: 6, days: [1], dom: 1 };

    const ensure = (target: Record<string, any>, field: string, initial: string) => {
        let s = target[field];
        if (!s || typeof s != "object") s = target[field] = { cron: initial, timezone: browserZone(), mode: "simple" };
        if (!s.cron) s.cron = initial;
        if (!s.timezone) s.timezone = "UTC"; // the server has always read an empty zone as UTC
        return s as { cron: string; timezone: string; mode: string };
    };

    return {
        view: ({
            attrs: {
                title,
                description,
                target = {},
                field = "schedule",
                required,
                className = "",
                initial = "0 6 * * *",
            },
        }) => {
            const schedule = ensure(target, field, initial);
            const parsed = draft == null ? parseCron(schedule.cron) : null;
            if (parsed) lastSimple = { ...lastSimple, ...parsed, days: parsed.days.length ? parsed.days : lastSimple.days };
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
            const next = invalid ? null : nextRun(schedule.cron, schedule.timezone);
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
                <div class={`FormControl ${className}`.trim()} data-schedule data-freq={freq} data-invalid={invalid}>
                    {title && (
                        <span>
                            {title} {required && m(RequiredField)}
                        </span>
                    )}
                    {description && <small class="vp:text-xs vp:opacity-60">{description}</small>}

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
                                    onchange={(e: Event) => set({ minute: Number((e.target as HTMLSelectElement).value) })}
                                >
                                    {(MINUTES.includes(s.minute) ? MINUTES : [...MINUTES, s.minute].sort((a, b) => a - b)).map(
                                        (mi) => (
                                            <option value={mi} selected={s.minute == mi}>
                                                :{pad(mi)}
                                            </option>
                                        ),
                                    )}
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
                                        {new Date(2026, 0, 4 + d).toLocaleDateString([], { weekday: "short" }).slice(0, 2)}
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

                    <p data-schedule-summary>
                        {invalid ? (
                            <span data-error>{$L.l3720}</span>
                        ) : (
                            <>
                                <b>{scheduleText(schedule.cron, schedule.timezone)}</b>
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
