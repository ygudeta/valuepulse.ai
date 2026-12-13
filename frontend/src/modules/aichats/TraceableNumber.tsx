import m from "mithril";
import { $L } from "@core/locales";
import { formatFigure } from "@modules/aichats/AnswerContext";

/**
 * A number that shows where it came from. Hover, focus or tap it: a small popover lists the data product and tables,
 * the filters, the calculation (with the metric's certification as stored), the row count, and links to the SQL and the
 * lineage. Everything is read from the answer's provenance (built on the server); a detail that is not known reads
 * "Not available", never a guess. A number with nothing to trace is not wrapped at all.
 */

/** Asks the answer card that holds this number to show its SQL or lineage tab. */
export const TRACE_SHOW_EVENT = "vp-trace-show";

/** A number can be traced when the answer knows at least one table, its product or its SQL. */
export const isTraceable = (p?: VPTypeAIChats.Provenance | null): p is VPTypeAIChats.Provenance =>
    !!p && (!!p.tables?.length || !!p.product || !!p.sql);

/** What a cell reads as: result cells and headers may hold markup. The browser's parser does it; nothing is run or shown. */
export const plainText = (html: string) =>
    /[<&]/.test(html) ? (new DOMParser().parseFromString(html, "text/html").body.textContent ?? "") : html;

const bare = (s: string) => plainText(s).replace(/[\s_]+/g, "").toLowerCase();

/** A result column holds the answer's measure (the server names them); dimensions, ids and dates do not. */
export const isMeasureColumn = (header: string, p: VPTypeAIChats.Provenance) => {
    const name = bare(header);
    return !!name && (p.measureColumns ?? []).some((c) => bare(c) == name);
};

/** The figures of the answer the summary may quote: its total, average, highest, lowest and row counts. */
const knownFigures = (context: VPTypeAIChats.AnswerContext): Array<{ value: number; format: string }> => {
    const b = context.basis,
        f = b?.figures,
        out: Array<{ value: number; format: string }> = [];
    const add = (value: number | undefined | null, format = "number") => value != null && isFinite(value) && out.push({ value, format });
    if (f) {
        [f.total, f.average, f.min, f.max].forEach((v) => add(v, f.format));
        add(f.rows);
        add(f.top5Share, "percent");
    }
    add(b?.total);
    add(b?.shown);
    add(context.provenance?.rowCount);
    return out;
};

export type Cell = { column: string; row: number; value: number; format: string };

const squash = (s: string) => s.replace(/\s+/g, "");

/** The ways a summary may write a cell, following its column's format and rounding. */
const cellTexts = (v: number, format: string): Array<string> => {
    const rounded = (n: number) => [0, 1, 2].map((d) => n.toLocaleString(undefined, { maximumFractionDigits: d }));
    if (format == "percent" || format == "percent100") {
        const n = format == "percent" ? v * 100 : v;
        return [String(v), ...[0, 1, 2].map((d) => `${n.toFixed(d)}%`), ...rounded(n).map((t) => `${t}%`)];
    }
    const plain = [String(v), v.toLocaleString(), formatFigure(v, "number"), ...rounded(v)];
    return format == "currency" ? [...plain, ...plain.map((t) => `$${t}`)] : plain;
};

const indexes = new WeakMap<object, Map<string, Array<Cell>>>();

/** Every result cell that reads as this text, with its column and row. */
export const matchCells = (text: string, p?: VPTypeAIChats.Provenance | null): Array<Cell> => {
    const columns = p?.measureCells;
    if (!columns?.length) return [];
    let index = indexes.get(columns);
    if (!index) {
        index = new Map();
        for (const { column, format, values } of columns)
            for (let row = 0; row < values.length; row++) {
                const value = values[row];
                if (value == null) continue;
                for (const key of new Set(cellTexts(value, format).map(squash))) {
                    const cell = { column, row, value, format },
                        at = index.get(key);
                    at ? at.push(cell) : index.set(key, [cell]);
                }
            }
        indexes.set(columns, index);
    }
    return index.get(squash(text)) ?? [];
};

/**
 * True when the text also reads as a total, average or row count: of the answer's figures, or the sum or average of a
 * measure column. With one row the cell is the result itself, so there is nothing to confuse it with.
 */
const readsAsAggregate = (text: string, context: VPTypeAIChats.AnswerContext) => {
    const p = context.provenance,
        columns = p?.measureCells ?? [];
    if (!columns.some((c) => c.values.length > 1)) return false;
    const b = context.basis,
        f = b?.figures,
        format = f?.format ?? "number";
    const figures: Array<[number | undefined | null, string]> = [
        [f?.total, format],
        [f?.average, format],
        [f?.rows, "number"],
        [f?.top5Share, "percent100"],
        [b?.total, "number"],
        [b?.shown, "number"],
        [p?.rowCount, "number"],
    ];
    for (const column of columns) {
        const filled = column.values.filter((v): v is number => v != null);
        if (filled.length < 2) continue;
        const sum = filled.reduce((a, v) => a + v, 0);
        figures.push([sum, column.format], [sum / filled.length, column.format]);
    }
    return figures.some(([value, as]) => value != null && isFinite(value) && cellTexts(value, as).some((t) => squash(t) == text));
};

/** The result cells a summary number is quoting: none when it could just as well be a total, average or row count. */
export const quotedCells = (text: string, context: VPTypeAIChats.AnswerContext): Array<Cell> =>
    readsAsAggregate(squash(text), context) ? [] : matchCells(text, context.provenance);

/** True when the text is one of the answer's own figures (so the number can be traced to its data). */
export const isAnswerFigure = (text: string, context: VPTypeAIChats.AnswerContext) => {
    const t = squash(text);
    if (matchCells(t, context.provenance).length) return true;
    return knownFigures(context).some(({ value, format }) =>
        [
            formatFigure(value, format),
            value.toLocaleString(),
            String(value),
            Math.round(value).toLocaleString(),
            `${(value * 100).toFixed(1)}%`,
            `${value.toFixed(1)}%`,
        ].some((candidate) => candidate.replace(/\s+/g, "") == t || "$" + candidate == t),
    );
};

const PLAIN_FIGURE = /(?<![A-Za-z0-9_.])\$?-?(?:\d{1,3}(?:,\d{3})+|\d+)(?:\.\d+)?%?(?![A-Za-z0-9_])/g;

/**
 * Summary text that came as HTML (a line plus a small note) is not marked up for figures. Wraps each number in its
 * text that is one of the answer's own figures in <strong data-figure>, so it can get the popover. Small counts and
 * years stay plain, as does the explanatory note (<small>).
 */
const tagPlainFigures = (host: HTMLElement, context: VPTypeAIChats.AnswerContext) => {
    const walker = document.createTreeWalker(host, NodeFilter.SHOW_TEXT, {
        acceptNode: (n) => (n.parentElement?.closest("strong[data-figure], small, a, button, code, pre, [data-traceable]") ? NodeFilter.FILTER_REJECT : NodeFilter.FILTER_ACCEPT),
    });
    const nodes: Array<Text> = [];
    for (let n = walker.nextNode(); n; n = walker.nextNode()) nodes.push(n as Text);
    for (const node of nodes) {
        const text = node.data;
        PLAIN_FIGURE.lastIndex = 0;
        const hits = [...text.matchAll(PLAIN_FIGURE)].filter((h) => !/^-?(\d{1,2}|(19|20)\d{2})$/.test(h[0]) && isAnswerFigure(h[0], context));
        if (!hits.length) continue;
        const frag = document.createDocumentFragment();
        let last = 0;
        for (const h of hits) {
            frag.append(text.slice(last, h.index));
            const strong = document.createElement("strong");
            strong.setAttribute("data-figure", "");
            strong.textContent = h[0];
            frag.append(strong);
            last = (h.index ?? 0) + h[0].length;
        }
        frag.append(text.slice(last));
        node.replaceWith(frag);
    }
};

/** Mounted popovers per text container, so they can be removed when the text changes or goes. */
const mounted = new WeakMap<HTMLElement, Set<HTMLElement>>();

/**
 * Numbers in the summary text that are the answer's own figures get the popover (the text is HTML from the server, so
 * the popover is mounted into each bold figure). Others stay plain: a number that can't be traced is not styled as one.
 */
export const traceTextFigures = (host: HTMLElement, context?: VPTypeAIChats.AnswerContext) => {
    const set = mounted.get(host) ?? new Set<HTMLElement>();
    mounted.set(host, set);
    for (const el of [...set])
        if (!context || !host.contains(el)) {
            m.mount(el, null);
            set.delete(el);
        }
    const p = context?.provenance;
    if (!context || !isTraceable(p)) return;
    tagPlainFigures(host, context);
    host.querySelectorAll<HTMLElement>("strong[data-figure]").forEach((el) => {
        if (set.has(el)) return;
        const text = (el.textContent ?? "").trim();
        if (!isAnswerFigure(text, context)) return;
        set.add(el);
        const cells = quotedCells(text, context);
        m.mount(el, { view: () => m(TraceableNumber, { provenance: p, text, cells }, text) });
    });
};

let counter = 0;
const NA = () => $L.l6798;

/** The popover's rows, as label/value pairs: the same list drives the screen and the tests. */
export const provenanceRows = (p: VPTypeAIChats.Provenance, cells: Array<Cell> = []): Array<{ key: string; label: string; values: Array<string>; known: boolean }> => {
    // a metric whose name and formula were both withheld says nothing: it is left out, never a blank line
    const metrics = (p.metrics ?? []).flatMap((x) => {
        const parts = [x.name, x.formula && x.formula != x.name ? x.formula : ""].filter(Boolean).join(": ");
        return !parts ? [] : [x.certification ? `${parts} (${x.certification})` : parts];
    });
    const rows = [
        { key: "product", label: $L.l6792, values: p.product ? [p.product] : [] },
        { key: "tables", label: $L.l6793, values: p.tables ?? [] },
        {
            key: "filters",
            label: $L.l6794,
            // a list that is not the whole story (a filter in a subquery, or a query we could not read) says so
            values: p.filtersKnown && !(p.filters ?? []).length ? [$L.l6795] : [...(p.filters ?? []), ...(!p.filtersKnown && (p.filters ?? []).length ? [$L.l6914] : [])],
        },
        { key: "calculation", label: $L.l6796, values: metrics },
        {
            key: "rows",
            label: $L.l6797,
            values: p.rowCount != null ? [`${p.rowCount.toLocaleString()}${p.rowCountLabel ? ` ${p.rowCountLabel}` : ""}`] : [],
        },
    ];
    // the cell(s) a summary number reads as: when it could be more than one measure, all are shown, none is picked
    if (cells.length) {
        const several = new Set(cells.map((c) => c.column)).size > 1,
            named = cells.slice(0, 5).map((c) => {
                const value = c.format == "number" ? c.value.toLocaleString() : formatFigure(c.value, c.format);
                // the row is named by its position only: the popover carries no row data of its own
                return `${c.column.replace(/_/g, " ")} · ${$L.l6918.replace("%n%", (c.row + 1).toLocaleString())}: ${value}`;
            });
        if (cells.length > 5) named.push($L.l6917.replace("%n%", String(cells.length - 5)));
        rows.splice(2, 0, { key: "cells", label: several ? $L.l6916 : $L.l6915, values: named });
    }
    return rows.map((r) => ({ ...r, known: r.values.length > 0 }));
};

export const TraceableNumber: m.ClosureComponent<{
    provenance: VPTypeAIChats.Provenance;
    /** the number as text, for the accessible name */
    text: string;
    /** the result cells a summary number reads as */
    cells?: Array<Cell>;
    /** called with "sql" or "lineage"; by default the TRACE_SHOW_EVENT bubbles up to the answer card */
    onShow?: (view: "sql" | "lineage") => void;
    /** false when no lineage view can be opened for this number (the link is left out) */
    lineage?: boolean;
}> = () => {
    const id = `trace-${++counter}`;
    let open = false,
        pinned = false,
        hovering = false,
        /** Escape / a link was used: focus coming back to the number must not reopen the popover */
        dismissed = false,
        leaveTimer: number | undefined,
        root: HTMLElement | undefined,
        number: HTMLElement | undefined;

    const sync = () => {
        const was = open;
        open = pinned || hovering || (!dismissed && !!root?.contains(document.activeElement));
        listen(open);
        if (was != open) m.redraw();
    };
    // the page listeners only live while the popover is open (a table may hold hundreds of numbers)
    let listening = false;
    const listen = (on: boolean) => {
        if (on == listening) return;
        listening = on;
        const change = on ? "addEventListener" : "removeEventListener";
        document[change]("pointerdown", outside, true);
        // the popover is fixed to the viewport: it follows the number when the page scrolls or is resized
        document[change]("scroll", follow, true);
        window[change]("resize", follow);
    };
    const follow = () => {
        const pop = root?.querySelector<HTMLElement>("[data-traceable-popover]");
        if (pop) place(pop);
    };
    const outside = (event: Event) => {
        if (root && !root.contains(event.target as Node)) {
            pinned = false;
            hovering = false;
            sync();
        }
    };
    /** keeps the popover inside the viewport, above the number when there is no room below */
    const place = (pop: HTMLElement) => {
        if (!number) return;
        const a = number.getBoundingClientRect(),
            w = Math.min(pop.offsetWidth, window.innerWidth - 16),
            h = pop.offsetHeight,
            left = Math.max(8, Math.min(a.left, window.innerWidth - w - 8)),
            below = a.bottom + 6,
            top = below + h > window.innerHeight - 8 && a.top - h - 6 >= 8 ? a.top - h - 6 : below;
        pop.style.left = `${left}px`;
        pop.style.top = `${Math.max(8, top)}px`;
        pop.style.maxWidth = `${window.innerWidth - 16}px`;
    };
    const close = (refocus: boolean) => {
        pinned = false;
        hovering = false;
        dismissed = true;
        open = false;
        listen(false);
        if (refocus) number?.focus();
        m.redraw();
    };

    return {
        onremove: () => {
            listen(false);
            window.clearTimeout(leaveTimer);
        },
        view: ({ attrs: { provenance, text, cells, onShow, lineage }, children }) => {
            const rows = provenanceRows(provenance, cells),
                show = (view: "sql" | "lineage") => {
                    close(true);
                    onShow ? onShow(view) : root?.dispatchEvent(new CustomEvent(TRACE_SHOW_EVENT, { bubbles: true, detail: { view } }));
                };
            return (
                <span
                    data-traceable
                    oncreate={({ dom }) => {
                        root = dom as HTMLElement;
                        number = root.querySelector("[data-traceable-number]") as HTMLElement;
                    }}
                    onpointerenter={(e: PointerEvent) => {
                        (e as any).redraw = false;
                        if (e.pointerType == "touch") return;
                        window.clearTimeout(leaveTimer);
                        dismissed = false;
                        hovering = true;
                        sync();
                    }}
                    onpointerleave={(e: PointerEvent) => {
                        (e as any).redraw = false;
                        if (e.pointerType == "touch") return;
                        leaveTimer = window.setTimeout(() => {
                            hovering = false;
                            sync();
                        }, 150);
                    }}
                    onfocusin={(e: FocusEvent) => {
                        (e as any).redraw = false;
                        sync();
                    }}
                    onfocusout={(e: FocusEvent) => {
                        (e as any).redraw = false;
                        const to = e.relatedTarget as Node | null;
                        if (!to || !root?.contains(to)) {
                            pinned = false;
                            dismissed = false;
                            window.setTimeout(sync);
                        }
                    }}
                    onkeydown={(e: KeyboardEvent) => {
                        (e as any).redraw = false;
                        if (e.key == "Escape" && open) {
                            e.stopPropagation();
                            close(true);
                        }
                    }}
                >
                    <span
                        data-traceable-number
                        tabindex="0"
                        role="button"
                        aria-haspopup="dialog"
                        aria-expanded={open ? "true" : "false"}
                        aria-describedby={open ? id : undefined}
                        aria-label={$L.l6790.replace("%v%", text)}
                        onclick={(e: MouseEvent) => {
                            (e as any).redraw = false;
                            dismissed = false;
                            pinned = true;
                            sync();
                        }}
                        onkeydown={(e: KeyboardEvent) => {
                            if ((e.key == "Enter" || e.key == " ") && !open) {
                                e.preventDefault();
                                dismissed = false;
                                pinned = true;
                                sync();
                            }
                        }}
                    >
                        {children}
                    </span>
                    {open && (
                        <div
                            id={id}
                            data-traceable-popover
                            role="dialog"
                            popover="manual"
                            aria-label={$L.l6913.replace("%v%", text)}
                            oncreate={({ dom }) => {
                                // top layer: a card with overflow hidden or containment must not clip or hide the popover
                                (dom as any).showPopover?.();
                                place(dom as HTMLElement);
                            }}
                            onupdate={({ dom }) => {
                                const pop = dom as any;
                                if (pop.showPopover && !pop.matches(":popover-open")) pop.showPopover();
                                place(pop);
                            }}
                        >
                            <b>{$L.l6791}</b>
                            <dl>
                                {rows.map((r) => [
                                    <dt>{r.label}</dt>,
                                    <dd data-known={r.known ? "true" : "false"}>
                                        {r.known ? r.values.map((v) => <span>{v}</span>) : NA()}
                                    </dd>,
                                ])}
                            </dl>
                            <p>
                                {provenance.sql && provenance.sqlAvailable !== false && (
                                    <button type="button" data-link onclick={() => show("sql")}>
                                        {$L.l6799}
                                    </button>
                                )}
                                {!!provenance.tables?.length && lineage !== false && provenance.lineageAvailable !== false && (
                                    <button type="button" data-link onclick={() => show("lineage")}>
                                        {$L.l6911}
                                    </button>
                                )}
                            </p>
                        </div>
                    )}
                </span>
            );
        },
    };
};
