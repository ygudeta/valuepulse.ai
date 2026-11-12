/**
 * Form Schedule
 * minute   =>  Minute
 * hour     =>  Hour
 * day      =>  Day of month
 * month    =>  Month
 * week     =>  Day of week
 */

import m from "mithril";
import cronstrue from "cronstrue";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { FormInput } from "@elements/FormInput";
import { FormRadios } from "@elements/FormRadios";
import { FormSelect } from "@elements/FormSelect";
import { EntityPick } from "@elements/EntityPick";
import type { Placement } from "@floating-ui/dom";
import { RequiredField } from "@elements/RequiredField";
import { FloatingPopper } from "@elements/FloatingPopper";

type TypeCronPart = "month" | "day" | "week" | "hour" | "minute";

interface IRange {
    range?: boolean;
}

interface FormSchedule {
    title?: string;
    target?: Record<string, any>;
    field?: string;
    arrow?: boolean;
    required?: boolean;
    className?: string;
    placement?: Placement;
}

//const cronFallback = "6-12 11-12 9-13 6-9 Wed-Sat",//To test long cron
const cronFallback = "0 0 * * 7",
    scheduleFallback = { cron: cronFallback, timezone: "", mode: "simple" },
    TimeSection: m.Component<{ section: string }> = {
        view: ({ attrs }) => {
            const [main, sub] = attrs.section.split(":");
            return (
                <>
                    <span>{main}</span>
                    <small>{sub}</small>
                </>
            );
        },
    },
    TimeModes = [
        { id: "only", name: $L.l362 },
        { id: "every", name: $L.l363 },
        { id: "range", name: $L.l364 },
    ],
    TimeListings = [
        { id: "name", name: $L.l374 },
        { id: "index", name: $L.l375 },
    ],
    TimeNicknames = new Map($A.time.nicknames.map((nick) => [nick.id, nick.cron])),
    getMode = (token: string) => {
        if (token.includes("-")) return "range";
        if (token.includes("*") || token.includes("/")) return "every";
        return "only";
    },
    parseCron = (cron: string) => {
        if (TimeNicknames.has(cron.toLocaleLowerCase())) cron = TimeNicknames.get(cron) as string;
        const [minute, hour, day, month, week] = cron.split(/\s+/);
        return { minute, hour, day, month, week };
    },
    getSafeSchedule = (target: Record<string, any> = {}, field = "") => {
        let schedule = target[field];
        schedule ? $U.object.merge(schedule, scheduleFallback) : (schedule = $U.object.clone(scheduleFallback));
        return (target[field] = schedule as VPTypeJobs.Schedule);
    };

/**
 * Static option pools, allocated once at module load instead of on every redraw.
 * Mithril redraws app-wide on every event, so reusing these frozen arrays avoids
 * re-creating hundreds of option descriptors per render.
 * Ranges follow cron semantics: hours 0-23, minutes 0-59, days of month 1-31.
 */
const STAR_ITEM: { value: string; text?: string; id?: string } = { value: "*" },
    HOUR_ITEMS = Array.from({ length: 24 }, (_, i) => ({ value: String(i) })),
    HOUR_ITEMS_STAR = [STAR_ITEM, ...HOUR_ITEMS],
    MINUTE_ITEMS = Array.from({ length: 60 }, (_, i) => ({ value: String(i) })),
    MINUTE_ITEMS_STAR = [STAR_ITEM, ...MINUTE_ITEMS],
    DAY_ITEMS = Array.from({ length: 31 }, (_, i) => ({ value: String(i + 1) })),
    DAY_ITEMS_STAR = [STAR_ITEM, ...DAY_ITEMS],
    MONTH_META = $A.time.months.map((month, i) => ({ text: month.slice(0, 3), id: String(i + 1) })),
    WEEK_META = $A.time.days.map((day, i) => ({ text: day.slice(0, 3), id: String(i + 1) }));

export const FormSchedule: m.ClosureComponent<FormSchedule> = ({}) => {
    let initialized = false,
        lastCron = "",
        /** cronstrue is pure for a given cron, so memoize the last evaluation. */
        previewCron: string | undefined,
        previewText = "",
        previewError = false;
    const store = { timezone: {} } /**
         * Modes => "only", "every","range"
         */,
        modes = {
            month: "only",
            day: "only",
            week: "only",
            hour: "only",
            minute: "only",
        },
        /**
         * Listing
         * "name", "index"
         */
        listing = {
            month: "name",
            week: "name",
        },
        values = {
            month: "0",
            day: "0",
            week: "*",
            hour: "*",
            minute: "7",
        },
        initialize = (cron: string, pass?: boolean) => {
            if (!pass && initialized) return;
            for (const [key, value] of Object.entries(parseCron(cron))) {
                const field = key as TypeCronPart,
                    property = value || "*";
                /** Set values */
                values[field] = property;
                /** Set modes */
                modes[field] = getMode(property);
                /** Set listing */
                if (field == "month" || field == "week") listing[field] = /\d/.test(property) ? "index" : "name";
            }
            initialized = true;
        },
        setAdvanced = (schedule: VPTypeJobs.Schedule) => {
            for (const [key, value] of Object.entries(modes)) {
                const field = key as TypeCronPart;
                //Remove after hash (if any)
                let property = values[field].split("#")[0];
                //Remove before slash (if slash and minus occur)
                if (property.includes("/") && property.includes("-")) property = property.split("/")[1];
                const isThereSlash = property.includes("/"),
                    isThereMinus = property.includes("-"),
                    [left, right] = property.split("-"),
                    [_, slashEnd] = property.split("/");
                switch (value) {
                    case "range":
                        values[field] = isThereMinus
                            ? `${left}-${right || left}`
                            : isThereSlash
                              ? `${slashEnd}-${slashEnd}`
                              : property == "*"
                                ? "1-2"
                                : `${property}-${property}`;
                        break;
                    case "every":
                        values[field] = isThereMinus
                            ? `*/${left}`
                            : isThereSlash
                              ? property == "*"
                                  ? property
                                  : `*/${slashEnd}`
                              : property == "*"
                                ? property
                                : `*/${property}`;
                        break;
                    default:
                        values[field] = isThereMinus ? left : isThereSlash ? slashEnd : property;
                }
            }
            schedule.cron = `${values.minute} ${values.hour} ${values.day} ${values.month} ${values.week}`;
        },
        changeValue = (part: TypeCronPart, isModeRange: boolean, attrsRange?: boolean) => (event: Event) => {
            const value = (event.target as HTMLSelectElement).value;
            if (isModeRange) {
                const [left, right] = values[part].split("-");
                values[part] = attrsRange ? `${left}-${value}` : `${value}-${right}`;
            } else {
                values[part] = value;
            }
        },
        /**
         * Builds the <option> vnodes for a selector.
         * Mode resolution happens once per call instead of once per option.
         */
        buildOptions = (
            part: TypeCronPart,
            items: { value: string; text?: string; id?: string }[],
            attrsRange?: boolean,
        ) => {
            const property = values[part],
                mode = getMode(property),
                isModeRange = mode == "range",
                isModeEvery = mode == "every";
            return items.map(({ value, text, id }) => (
                <option
                    value={value}
                    selected={
                        isModeRange
                            ? attrsRange
                                ? $U.text.atLeastOneEndsWith(property, value, text, id)
                                : $U.text.atLeastOneStartsWith(property, value, text, id)
                            : isModeEvery
                              ? $U.text.atLeastOneEndsWith(property, value, text, id)
                              : property == value || property == text || property == id
                    }
                >
                    {value}
                </option>
            ));
        },
        MonthSelector: m.Component<IRange> = {
            view: ({ attrs }) => {
                const isModeRange = getMode(values.month) == "range";
                if (attrs.range && !isModeRange) return null;
                const named = listing.month == "name",
                    items = MONTH_META.map(({ text, id }) => ({ value: named ? text : id, text, id })),
                    options = isModeRange ? items : [STAR_ITEM, ...items];
                return (
                    <select class="vp:select vp:join-item" onchange={changeValue("month", isModeRange, attrs.range)}>
                        {buildOptions("month", options, attrs.range)}
                    </select>
                );
            },
        },
        DayOfMonthSelector: m.Component<IRange> = {
            view: ({ attrs }) => {
                const isModeRange = getMode(values.day) == "range";
                if (attrs.range && !isModeRange) return null;
                return (
                    <select class="vp:select vp:join-item" onchange={changeValue("day", isModeRange, attrs.range)}>
                        {buildOptions("day", isModeRange ? DAY_ITEMS : DAY_ITEMS_STAR, attrs.range)}
                    </select>
                );
            },
        },
        DayOfWeekSelector: m.Component<IRange> = {
            view: ({ attrs }) => {
                const isModeRange = getMode(values.week) == "range";
                if (attrs.range && !isModeRange) return null;
                const named = listing.week == "name",
                    items = WEEK_META.map(({ text, id }) => ({ value: named ? text : id, text, id })),
                    options = isModeRange ? items : [STAR_ITEM, ...items];
                return (
                    <select class="vp:select vp:join-item" onchange={changeValue("week", isModeRange, attrs.range)}>
                        {buildOptions("week", options, attrs.range)}
                    </select>
                );
            },
        },
        HourSelector: m.Component<IRange> = {
            view: ({ attrs }) => {
                const isModeRange = getMode(values.hour) == "range";
                if (attrs.range && !isModeRange) return null;
                return (
                    <select class="vp:select vp:join-item" onchange={changeValue("hour", isModeRange, attrs.range)}>
                        {buildOptions("hour", isModeRange ? HOUR_ITEMS : HOUR_ITEMS_STAR, attrs.range)}
                    </select>
                );
            },
        },
        MinuteSelector: m.Component<IRange> = {
            view: ({ attrs }) => {
                const isModeRange = getMode(values.minute) == "range";
                if (attrs.range && !isModeRange) return null;
                return (
                    <select class="vp:select vp:join-item" onchange={changeValue("minute", isModeRange, attrs.range)}>
                        {buildOptions("minute", isModeRange ? MINUTE_ITEMS : MINUTE_ITEMS_STAR, attrs.range)}
                    </select>
                );
            },
        };
    return {
        view: ({
            attrs: { title, target = {}, field = "", arrow = true, required = false, className = "", placement },
        }) => {
            let schedule = getSafeSchedule(target, field),
                isSyntaxError = false,
                preview = $L.l082;
            const isModeSimple = schedule.mode == "simple",
                isModeAdvanced = schedule.mode == "advanced",
                isModeSyntax = schedule.mode == "syntax";
            initialize(schedule.cron);
            isModeAdvanced && setAdvanced(schedule);
            if (schedule.cron === previewCron) {
                preview = previewText;
                isSyntaxError = previewError;
                if (!isSyntaxError) lastCron = schedule.cron;
            } else {
                try {
                    preview = cronstrue.toString(schedule.cron);
                    lastCron = schedule.cron;
                    isSyntaxError = false;
                } catch (e) {
                    preview = $L.l082;
                    isSyntaxError = true;
                }
                previewCron = schedule.cron;
                previewText = preview;
                previewError = isSyntaxError;
            }
            return (
                <div class={`FormControl ${className}`.trim()}>
                    {title && (
                        <span>
                            {title} {required && m(RequiredField)}
                        </span>
                    )}
                    {m(FloatingPopper, {
                        options: { placement, arrow },
                        anchor: (
                            <button class="vp:btn vp:overflow-hidden vp:px-2.5 vp:font-normal">
                                <i class={`${$A.icons.repository.job} vp:shrink-0`} />
                                <span class="vp:mr-auto vp:truncate">{preview}</span>
                            </button>
                        ),
                        content: (
                            <div
                                data-form-schedule={isModeAdvanced ? "advanced" : isModeSyntax ? "syntax" : "simple"}
                                data-schedule-error={isSyntaxError}
                                class={`vp:grid vp:text-sm ${isModeAdvanced ? "vp:max-w-132" : "vp:max-w-84"}`}
                            >
                                {/** Modes */}
                                <div data-schedule-modes>
                                    {/* Select modes (Simple & Advanced) */}
                                    {m(FormRadios, {
                                        target: schedule,
                                        field: "mode",
                                        options: [
                                            { id: "simple", name: $L.l372 },
                                            { id: "advanced", name: $L.l373 },
                                            { id: "syntax", name: $L.l413 },
                                        ],
                                        onChange: (value) => value == "advanced" && initialize(schedule.cron, true),
                                    })}
                                    {/** Cron Info */}
                                    {(isModeAdvanced || isModeSyntax) &&
                                        m(FloatingPopper, {
                                            options: { mode: "tooltip" },
                                            anchor: <i class={`${$A.icons.ui.info} vp:text-xs vp:opacity-40`} />,
                                            content: (
                                                <div class="vp:p-3!">
                                                    <b>
                                                        {$L.l373} / {$L.l413}
                                                    </b>
                                                    {$L.l402}
                                                </div>
                                            ),
                                        })}
                                </div>
                                {/** Form */}
                                <div class="vp:grid vp:gap-4 vp:border-y vp:border-base-content/7 vp:bg-ash/5 vp:p-4">
                                    {/** Simple */}
                                    {isModeSimple &&
                                        m(FormSelect, {
                                            placeholder: $L.l234,
                                            target: schedule,
                                            field: "cron",
                                            options: $A.time.nicknames,
                                        })}
                                    {/** Advanced */}
                                    {isModeAdvanced && (
                                        <fieldset disabled={isSyntaxError}>
                                            <table class="vp:table vp:table-sm">
                                                <thead>
                                                    <tr>
                                                        <th>{$L.l107}</th>
                                                        <th>
                                                            {$L.l371} & {$L.l312}
                                                        </th>
                                                        <th>{$L.l352}</th>
                                                    </tr>
                                                </thead>
                                                <tbody>
                                                    {/** Months */}
                                                    <tr>
                                                        <th>{m(TimeSection, { section: $L.l378 })}</th>
                                                        <td>
                                                            <div class="vp:join vp:*:flex-1">
                                                                {m(FormSelect, {
                                                                    target: modes,
                                                                    field: "month",
                                                                    options: TimeModes,
                                                                })}
                                                                {m(FormSelect, {
                                                                    target: listing,
                                                                    field: "month",
                                                                    options: TimeListings,
                                                                })}
                                                            </div>
                                                        </td>
                                                        <td>
                                                            <div class="vp:join vp:*:flex-1">
                                                                {m(MonthSelector)}
                                                                {m(MonthSelector, { range: true })}
                                                            </div>
                                                        </td>
                                                    </tr>
                                                    {/** Days of the month */}
                                                    <tr>
                                                        <th>{m(TimeSection, { section: $L.l379 })}</th>
                                                        <td>
                                                            {m(FormSelect, {
                                                                target: modes,
                                                                field: "day",
                                                                options: TimeModes,
                                                            })}
                                                        </td>
                                                        <td>
                                                            <div class="vp:join vp:*:flex-1">
                                                                {m(DayOfMonthSelector)}
                                                                {m(DayOfMonthSelector, { range: true })}
                                                            </div>
                                                        </td>
                                                    </tr>
                                                    {/** Day of the week */}
                                                    <tr>
                                                        <th>{m(TimeSection, { section: $L.l380 })}</th>
                                                        <td>
                                                            <div class="vp:join vp:*:flex-1">
                                                                {m(FormSelect, {
                                                                    target: modes,
                                                                    field: "week",
                                                                    options: TimeModes,
                                                                })}
                                                                {m(FormSelect, {
                                                                    target: listing,
                                                                    field: "week",
                                                                    options: TimeListings,
                                                                })}
                                                            </div>
                                                        </td>
                                                        <td>
                                                            <div class="vp:join vp:*:flex-1">
                                                                {m(DayOfWeekSelector)}
                                                                {m(DayOfWeekSelector, { range: true })}
                                                            </div>
                                                        </td>
                                                    </tr>
                                                    {/** Hours */}
                                                    <tr>
                                                        <th>{m(TimeSection, { section: $L.l381 })}</th>
                                                        <td>
                                                            {m(FormSelect, {
                                                                target: modes,
                                                                field: "hour",
                                                                options: TimeModes,
                                                            })}
                                                        </td>
                                                        <td>
                                                            <div class="vp:join vp:*:flex-1">
                                                                {m(HourSelector)}
                                                                {m(HourSelector, { range: true })}
                                                            </div>
                                                        </td>
                                                    </tr>
                                                    {/** Minutes */}
                                                    <tr>
                                                        <th>{m(TimeSection, { section: $L.l382 })}</th>
                                                        <td>
                                                            {m(FormSelect, {
                                                                target: modes,
                                                                field: "minute",
                                                                options: TimeModes,
                                                            })}
                                                        </td>
                                                        <td>
                                                            <div class="vp:join vp:*:flex-1">
                                                                {m(MinuteSelector)}
                                                                {m(MinuteSelector, { range: true })}
                                                            </div>
                                                        </td>
                                                    </tr>
                                                </tbody>
                                            </table>
                                        </fieldset>
                                    )}
                                    {/** Cron */}
                                    {isModeSyntax &&
                                        m(FormInput, {
                                            target: schedule,
                                            field: "cron",
                                            className:
                                                `vp:[&_label]:input-lg vp:[&_input]:text-center vp:[&_label]:text-2xl vp:font-mono ${isSyntaxError ? "vp:text-error" : ""}`.trim(),
                                        })}
                                    {/** Timezone */}
                                    {m(EntityPick, {
                                        store: store.timezone,
                                        placement: "right",
                                        path: $V.api.endpoints.enums.timezones,
                                        from: "timezone",
                                        arrow: true,
                                        anchor: (timezones) => (
                                            <button class="vp:btn vp:overflow-hidden vp:btn-sm">
                                                <span class="vp:mr-auto vp:truncate vp:text-sm vp:font-normal">
                                                    {schedule.timezone
                                                        ? timezones.find(
                                                              (timezone) => timezone.value == schedule.timezone,
                                                          )?.label || schedule.timezone
                                                        : $L.l377}
                                                </span>
                                                <i class={`${$A.icons.ui.earth} vp:shrink-0 vp:text-xs`} />
                                            </button>
                                        ),
                                        disable: (timezone) => schedule.timezone == timezone.value,
                                        profiles: {
                                            floating: {
                                                tooltip: "right",
                                                onclick: (timezone, close) => {
                                                    schedule.timezone = timezone.value;
                                                    close?.();
                                                },
                                            },
                                        },
                                    })}
                                </div>
                                {/** Preview & Fix */}
                                <div class="vp:flex vp:items-center vp:gap-2 vp:p-4 vp:font-mono vp:tracking-tighter vp:text-ash">
                                    {isSyntaxError ? (
                                        <>
                                            <span class="vp:text-error">{$L.l415}</span>
                                            <button
                                                class="vp:btn vp:btn-soft vp:btn-sm vp:btn-success"
                                                onclick={() => {
                                                    schedule.cron = lastCron || cronFallback;
                                                    initialize(schedule.cron, true);
                                                }}
                                            >
                                                <i class={$A.icons.ui.checkCircle} /> {$L.l416}
                                            </button>
                                        </>
                                    ) : (
                                        preview
                                    )}
                                </div>
                            </div>
                        ),
                    })}
                </div>
            );
        },
    };
};
