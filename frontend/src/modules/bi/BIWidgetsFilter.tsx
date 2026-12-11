import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";
import { filtersOnPage, isPageFilter } from "@modules/bi/BIBoardPages";

type BoardFilter = VPTypeApp.FilterSelect | VPTypeApp.FilterRange | VPTypeApp.FilterDate;

interface BIFilterBar {
    board: VPTypeBI.BoardFull;
    /** Live filter values by filter id: select -> ids, date -> ISO date, range -> {min, max}. */
    payload: Record<string, any>;
    busy?: boolean;
    /** A value changed: re-run the board. */
    onChange: () => void;
    /** Back to the unfiltered board. */
    onReset: () => void;
    /** Page (tab) shown: its own filters appear after the all-pages ones. */
    page?: string;
}

const filled = (v: any) => v !== null && v !== undefined && v !== "";

/**
 * The filter endpoint takes a string list per filter; inactive filters are left out. A range (date or number)
 * goes as bounds, [">=2026-01-01", "<=2026-03-31"], which the backend turns into BETWEEN.
 */
export const toFilterBody = (payload: Record<string, any>) => {
    const body: Record<string, Array<string>> = {};
    Object.entries(payload).forEach(([key, value]) => {
        const list = Array.isArray(value)
            ? value.filter(filled).map(String)
            : value && typeof value == "object"
              ? [filled(value.min) && `>=${value.min}`, filled(value.max) && `<=${value.max}`].filter(Boolean)
              : filled(value)
                ? [`>=${value}`, `<=${value}`]
                : [];
        list.length && (body[key] = list as Array<string>);
    });
    return body;
};

const ISO_DAY = /^\d{4}-\d{2}-\d{2}/;

/**
 * How a filter is shown. A date column is a date range; boards built before date ranges stored it as a list of
 * days, which is shown as a date range too (those values are ISO dates).
 */
export const filterKind = (filter: BoardFilter): "list" | "dates" | "numbers" =>
    filter.type == "date" || (filter.type == "range" && filter.mode == "date")
        ? "dates"
        : filter.type == "range"
          ? "numbers"
          : filter.options?.length && filter.options.every((o) => ISO_DAY.test(String(o.id)))
            ? "dates"
            : "list";

/** Earliest / latest data date for a date filter (a list of days was capped at 250, so its end is unknown). */
const dateBounds = (filter: BoardFilter): { min?: string; max?: string } => {
    if (filter.type == "select") {
        const days = filter.options.map((o) => String(o.id).slice(0, 10)).sort();
        return { min: days[0], max: days.length < 250 ? days[days.length - 1] : undefined };
    }
    const f = filter as VPTypeApp.FilterRange;
    return {
        min: f.min ? String(f.min).slice(0, 10) : undefined,
        max: f.max ? String(f.max).slice(0, 10) : undefined,
    };
};

const DAY = 864e5,
    toIso = (t: number) => new Date(t).toISOString().slice(0, 10),
    fromIso = (iso: string) => Date.UTC(+iso.slice(0, 4), +iso.slice(5, 7) - 1, +iso.slice(8, 10)),
    fmtDay = (iso: string) =>
        new Date(fromIso(iso)).toLocaleDateString(undefined, {
            month: "short",
            day: "numeric",
            year: "numeric",
            timeZone: "UTC",
        });

/** Quick ranges, counted back from the latest data (not today: a feed can end months before today). */
const datePresets = (anchor: string) => {
    const a = fromIso(anchor),
        d = new Date(a),
        y = d.getUTCFullYear(),
        mo = d.getUTCMonth();
    return [
        { id: "7d", label: $L.l1107, min: toIso(a - 6 * DAY) },
        { id: "30d", label: $L.l1108, min: toIso(a - 29 * DAY) },
        { id: "90d", label: $L.l1109, min: toIso(a - 89 * DAY) },
        { id: "mtd", label: $L.l1110, min: toIso(Date.UTC(y, mo, 1)) },
        { id: "lm", label: $L.l1111, min: toIso(Date.UTC(y, mo - 1, 1)), max: toIso(Date.UTC(y, mo, 0)) },
        { id: "qtd", label: $L.l1112, min: toIso(Date.UTC(y, mo - (mo % 3), 1)) },
        { id: "ytd", label: $L.l1113, min: toIso(Date.UTC(y, 0, 1)) },
        { id: "12m", label: $L.l1114, min: toIso(Date.UTC(y - 1, mo, d.getUTCDate() + 1)) },
    ].map((p) => ({ ...p, max: p.max ?? anchor }));
};

/** "Mar 1 – 31, 2024", "Mar 1 – Apr 15, 2024", "Dec 1, 2023 – Jan 31, 2024" */
const fmtSpan = (min: string, max: string) => {
    if (min == max) return fmtDay(min);
    const opts = (o: Intl.DateTimeFormatOptions) =>
        new Intl.DateTimeFormat(undefined, { ...o, timeZone: "UTC" }) as Intl.DateTimeFormat & {
            formatRange?: (a: Date, b: Date) => string;
        };
    const f = opts({ month: "short", day: "numeric", year: "numeric" });
    return f.formatRange
        ? f.formatRange(new Date(fromIso(min)), new Date(fromIso(max)))
        : `${fmtDay(min)} – ${fmtDay(max)}`;
};

const rangeOf = (value: any): { min?: string | null; max?: string | null; preset?: string } =>
    value && typeof value == "object" && !Array.isArray(value)
        ? value
        : typeof value == "string" && value
          ? { min: value, max: value }
          : {};

/** Re-runs the board with these filter values (empty ones dropped); resolves to the filtered board. */
export const applyBoardFilters = (
    board: VPTypeBI.BoardFull,
    payload: Record<string, any>,
    status?: { busy: boolean },
): Promise<VPTypeBI.BoardFull> =>
    $U.http
        .query({
            method: "POST",
            url: $V.api.endpoints.bi.documentFilter,
            params: { id: board.id },
            status,
            body: toFilterBody(payload),
        })
        .then((response: any) => (response?.data || response) as VPTypeBI.BoardFull);

const isActive = (filter: BoardFilter, value: any) => {
    if (filterKind(filter) == "list") return Array.isArray(value) && value.length > 0;
    const r = rangeOf(value);
    return filled(r.min) || filled(r.max);
};

/** What the chip says: "All", the one value, or "first +2". */
const summarize = (filter: BoardFilter, value: any) => {
    const kind = filterKind(filter);
    if (!isActive(filter, value)) return kind == "dates" ? $L.l1115 : $L.l1098;
    if (kind != "list") {
        const { min, max, preset } = rangeOf(value),
            show = (v: any) => (kind == "dates" ? fmtDay(String(v)) : String($U.number.formatted(Number(v))));
        if (preset) return datePresets(String(max)).find((p) => p.id == preset)?.label ?? preset;
        return filled(min) && filled(max)
            ? kind == "dates"
                ? fmtSpan(String(min), String(max))
                : min == max
                  ? show(min)
                  : `${show(min)} – ${show(max)}`
            : filled(min)
              ? `≥ ${show(min)}`
              : `≤ ${show(max)}`;
    }
    const ids: Array<string> = value,
        first = $U.chart.readable(
            (filter as VPTypeApp.FilterSelect).options.find((o) => String(o.id) == String(ids[0]))?.label ?? ids[0],
        );
    return ids.length > 1 ? `${first} +${ids.length - 1}` : String(first);
};

/** Shown above the list once it is long enough to need it. */
const SEARCH_FROM = 8;

/**
 * Board filters as a row of chips under the title (Databricks / Looker style): every filter is visible with its
 * current value, one click opens just that filter, and a change applies straight away (no Apply step). An active
 * filter is highlighted and has its own clear button; "Reset all" appears once anything is filtered. Clicking a
 * chart value (click-to-filter) sets the same filter, so it shows up here too.
 */
export const BIFilterBar: m.ClosureComponent<BIFilterBar> = () => {
    const search: Record<string, string> = {};
    let timer: ReturnType<typeof setTimeout> | undefined;
    /** Ticking several boxes in a row runs the board once. */
    const changed = (attrs: BIFilterBar, delay = 0) => {
            clearTimeout(timer);
            timer = setTimeout(attrs.onChange, delay);
        },
        clear = (attrs: BIFilterBar, filter: BoardFilter) => {
            attrs.payload[filter.id] = filterKind(filter) == "list" ? [] : { min: null, max: null };
            changed(attrs);
        },
        selectPanel = (attrs: BIFilterBar, filter: VPTypeApp.FilterSelect, close: () => void) => {
            const multi = filter.mode != "single",
                selected: Array<string> = (attrs.payload[filter.id] ??= []),
                query = (search[filter.id] ?? "").trim().toLowerCase(),
                options = filter.options ?? [],
                visible = query
                    ? options.filter((o) => `${o.label} ${$U.chart.readable(o.label)}`.toLowerCase().includes(query))
                    : options,
                isOn = (o: { id: string }) => selected.some((id) => String(id) == String(o.id)),
                toggle = (o: { id: string }) => {
                    if (!multi) {
                        attrs.payload[filter.id] = isOn(o) ? [] : [o.id];
                        changed(attrs);
                        return close();
                    }
                    attrs.payload[filter.id] = isOn(o)
                        ? selected.filter((id) => String(id) != String(o.id))
                        : [...selected, o.id];
                    changed(attrs, 450);
                };
            return (
                <div class="BIFilterPanel">
                    <header>
                        <b>{filter.label}</b>
                        <small>
                            {selected.length
                                ? $L.l1104
                                      .replace("%n%", String(selected.length))
                                      .replace("%total%", String(options.length))
                                : $L.l1098}
                        </small>
                    </header>
                    {options.length > SEARCH_FROM && (
                        <label data-panel-search>
                            <i class={$A.icons.ui.searchLens} />
                            <input
                                type="search"
                                placeholder={$L.l1099}
                                value={search[filter.id] ?? ""}
                                oninput={(e: InputEvent) => (search[filter.id] = (e.target as HTMLInputElement).value)}
                            />
                        </label>
                    )}
                    {multi && (
                        <nav data-panel-actions>
                            <button
                                type="button"
                                onclick={() => {
                                    const ids = new Set([...selected.map(String), ...visible.map((o) => String(o.id))]);
                                    attrs.payload[filter.id] = options
                                        .filter((o) => ids.has(String(o.id)))
                                        .map((o) => o.id);
                                    changed(attrs, 450);
                                }}
                            >
                                {$L.l1100}
                            </button>
                            <button type="button" disabled={!selected.length} onclick={() => clear(attrs, filter)}>
                                {$L.l1101}
                            </button>
                        </nav>
                    )}
                    <ul role="listbox" aria-multiselectable={multi ? "true" : "false"}>
                        {visible.map((o) => (
                            <li role="option" aria-selected={isOn(o) ? "true" : "false"}>
                                <label>
                                    <input
                                        type={multi ? "checkbox" : "radio"}
                                        class={multi ? "vp:checkbox vp:checkbox-xs" : "vp:radio vp:radio-xs"}
                                        checked={isOn(o)}
                                        onchange={() => toggle(o)}
                                    />
                                    <span title={String(o.label)}>{$U.chart.readable(o.label)}</span>
                                </label>
                                {multi && (
                                    <button
                                        type="button"
                                        data-only
                                        title={$L.l1119}
                                        onclick={() => {
                                            attrs.payload[filter.id] = [o.id];
                                            changed(attrs);
                                        }}
                                    >
                                        {$L.l1119}
                                    </button>
                                )}
                            </li>
                        ))}
                        {!visible.length && <li data-panel-empty>{$L.l1103}</li>}
                    </ul>
                </div>
            );
        },
        /** Quick ranges on the left (counted back from the latest data), a custom from / to on the right. */
        datePanel = (attrs: BIFilterBar, filter: BoardFilter, close: () => void) => {
            const bounds = dateBounds(filter),
                anchor = bounds.max ?? toIso(Date.now()),
                current = rangeOf(attrs.payload[filter.id]),
                // without the latest data date (boards from before date ranges) quick ranges would count back
                // from today and could land after the data ends: offer only the custom range there
                presets = bounds.max ? datePresets(anchor) : [],
                set = (next: { min?: string | null; max?: string | null; preset?: string }) => {
                    attrs.payload[filter.id] = { min: next.min || null, max: next.max || null, preset: next.preset };
                    changed(attrs);
                },
                day = (field: "min" | "max") => (
                    <label>
                        <span>{field == "min" ? $L.l1116 : $L.l1117}</span>
                        <input
                            type="date"
                            class="vp:input vp:input-sm"
                            min={bounds.min}
                            max={bounds.max}
                            value={current[field] ?? ""}
                            onchange={(e: Event) =>
                                set({
                                    ...rangeOf(attrs.payload[filter.id]),
                                    preset: undefined,
                                    [field]: (e.target as HTMLInputElement).value,
                                })
                            }
                        />
                    </label>
                );
            return (
                <div class="BIFilterPanel" data-panel-dates>
                    <header>
                        <b>{filter.label}</b>
                        <small>{isActive(filter, current) ? summarize(filter, current) : $L.l1115}</small>
                    </header>
                    <div>
                        <ul data-presets>
                            <li>
                                <button
                                    type="button"
                                    aria-pressed={!isActive(filter, current) ? "true" : "false"}
                                    onclick={() => (clear(attrs, filter), close())}
                                >
                                    {$L.l1115}
                                </button>
                            </li>
                            {presets.map((p) => (
                                <li>
                                    <button
                                        type="button"
                                        aria-pressed={current.preset == p.id ? "true" : "false"}
                                        onclick={() => (set({ min: p.min, max: p.max, preset: p.id }), close())}
                                    >
                                        {p.label}
                                    </button>
                                </li>
                            ))}
                        </ul>
                        <section data-custom>
                            <b>{$L.l1120}</b>
                            {day("min")}
                            {day("max")}
                            <p>
                                {bounds.max
                                    ? $L.l1118.replace("%date%", fmtDay(bounds.max))
                                    : bounds.min
                                      ? $L.l1121.replace("%date%", fmtDay(bounds.min))
                                      : ""}
                            </p>
                        </section>
                    </div>
                </div>
            );
        },
        rangePanel = (attrs: BIFilterBar, filter: VPTypeApp.FilterRange) => {
            const value = (attrs.payload[filter.id] ??= { min: null, max: null }),
                input = (field: "min" | "max", placeholder: string) => (
                    <input
                        type="number"
                        class="vp:input vp:input-sm"
                        placeholder={placeholder}
                        step={filter.step as any}
                        min={filter.min as any}
                        max={filter.max as any}
                        value={value[field] ?? ""}
                        onchange={(e: Event) => {
                            value[field] = (e.target as HTMLInputElement).value || null;
                            changed(attrs, 300);
                        }}
                    />
                );
            return (
                <div class="BIFilterPanel">
                    <header>
                        <b>{filter.label}</b>
                    </header>
                    <div data-panel-range>
                        {input("min", $L.l1105)}
                        <span>–</span>
                        {input("max", $L.l1106)}
                    </div>
                </div>
            );
        };
    return {
        onremove: () => clearTimeout(timer),
        view: ({ attrs }) => {
            const filters = filtersOnPage(attrs.board, attrs.page) as Array<BoardFilter>;
            if (!filters.length) return null;
            const anyActive = filters.some((f) => isActive(f, attrs.payload[f.id])),
                firstPageFilter = filters.find((f) => isPageFilter(attrs.board, f as any));
            return (
                <div class="BIFilterBar" role="toolbar" aria-label={$L.l113} data-busy={attrs.busy ? "true" : "false"}>
                    <span data-filterbar-title>
                        <i class={attrs.busy ? $A.icons.ui.spinnerRing : $A.icons.ui.filter} />
                        {$L.l113}
                    </span>
                    {filters.map((filter) => {
                        const value = attrs.payload[filter.id],
                            active = isActive(filter, value);
                        return [
                            // the page's own filters come after the all-pages ones, under "This page"
                            filter == firstPageFilter && (
                                <span data-page-filters key={"page-divider"}>
                                    {$L.l1185}
                                </span>
                            ),
                            <div
                                data-filter-chip
                                data-active={active ? "true" : "false"}
                                data-scope={isPageFilter(attrs.board, filter as any) ? "page" : "board"}
                                key={filter.id}
                            >
                                {m(FloatingPopper, {
                                    options: { placement: "bottom-start" },
                                    anchor: (
                                        <button type="button" title={filter.note || filter.label}>
                                            {filterKind(filter) == "dates" && (
                                                <i class="vp:i-[fluent--calendar-24-regular]" />
                                            )}
                                            <span data-chip-label>{filter.label}</span>
                                            <span data-chip-value>{summarize(filter, value)}</span>
                                            <i class={$A.icons.ui.chevronDown} />
                                        </button>
                                    ),
                                    content: (close: () => void) => {
                                        const kind = filterKind(filter);
                                        return kind == "dates"
                                            ? datePanel(attrs, filter, close)
                                            : kind == "numbers"
                                              ? rangePanel(attrs, filter as VPTypeApp.FilterRange)
                                              : selectPanel(attrs, filter as VPTypeApp.FilterSelect, close);
                                    },
                                })}
                                {active && (
                                    <button
                                        type="button"
                                        data-chip-clear
                                        title={$L.l1087}
                                        aria-label={`${$L.l1087}: ${filter.label}`}
                                        onclick={() => clear(attrs, filter)}
                                    >
                                        <i class="vp:i-[hugeicons--cancel-01]" />
                                    </button>
                                )}
                            </div>,
                        ].filter(Boolean); // no holes: every child of a keyed list needs a key
                    })}
                    {anyActive && (
                        <button type="button" data-reset onclick={attrs.onReset}>
                            <i class={$A.icons.ui.reload} />
                            {$L.l1102}
                        </button>
                    )}
                </div>
            );
        },
    };
};
