import m from "mithril";
import { describe, test, expect, afterEach } from "vitest";
import { flushRedraw } from "../../helpers/render";
import {
    TraceableNumber,
    TRACE_SHOW_EVENT,
    isTraceable,
    isAnswerFigure,
    matchCells,
    quotedCells,
    isMeasureColumn,
    plainText,
    provenanceRows,
    traceTextFigures,
} from "@modules/aichats/TraceableNumber";

const provenance: VPTypeAIChats.Provenance = {
    product: "US Airline Operations 360",
    tables: ["flights"],
    filters: ["year = 2025", "cancelled = 1"],
    filtersKnown: true,
    metrics: [{ name: "Cancelled flights", kind: "business", formula: "COUNT(*)", certification: "Certified" }],
    rowCount: 4821,
    rowCountLabel: "rows aggregated",
    sql: "SELECT COUNT(*) FROM flights WHERE year = 2025 AND cancelled = 1",
    measureColumns: ["cancelled_flights"],
};

let root: HTMLElement | undefined;
const mount = (p: VPTypeAIChats.Provenance, onShow?: (v: "sql" | "lineage") => void) => {
    root = document.createElement("div");
    document.body.appendChild(root);
    m.mount(root, { view: () => m(TraceableNumber, { provenance: p, text: "4,821", onShow }, m("b", "4,821")) });
    return root;
};
const number = () => root!.querySelector("[data-traceable-number]") as HTMLElement;
const popover = () => root!.querySelector("[data-traceable-popover]") as HTMLElement | null;

afterEach(() => {
    if (root) {
        m.mount(root, null);
        root.remove();
        root = undefined;
    }
});

describe("TraceableNumber", () => {
    test("the number is focusable and says source details are available", () => {
        mount(provenance);
        expect(number().getAttribute("tabindex")).toBe("0");
        expect(number().getAttribute("aria-label")).toBe("4,821, source details available");
        expect(number().getAttribute("aria-expanded")).toBe("false");
        expect(popover()).toBeNull();
    });

    test("focus opens the popover with product, tables, filters, calculation, rows and links; aria ties it to the number", async () => {
        mount(provenance);
        number().focus();
        number().dispatchEvent(new FocusEvent("focusin", { bubbles: true }));
        await flushRedraw();
        const pop = popover()!;
        expect(pop).not.toBeNull();
        expect(pop.getAttribute("role")).toBe("dialog");
        expect(number().getAttribute("aria-expanded")).toBe("true");
        expect(number().getAttribute("aria-describedby")).toBe(pop.id);
        const text = pop.textContent!;
        for (const part of ["US Airline Operations 360", "flights", "year = 2025", "cancelled = 1", "Cancelled flights", "COUNT(*)", "Certified", "4,821 rows aggregated", "View SQL", "Lineage"])
            expect(text).toContain(part);
    });

    test("hover opens it and it closes after the pointer leaves", async () => {
        mount(provenance);
        root!.firstElementChild!.dispatchEvent(new PointerEvent("pointerenter", { pointerType: "mouse" }));
        await flushRedraw();
        expect(popover()).not.toBeNull();
        root!.firstElementChild!.dispatchEvent(new PointerEvent("pointerleave", { pointerType: "mouse" }));
        await new Promise((r) => setTimeout(r, 250));
        await flushRedraw();
        expect(popover()).toBeNull();
    });

    test("Escape closes the popover and keeps focus on the number", async () => {
        mount(provenance);
        number().focus();
        number().dispatchEvent(new FocusEvent("focusin", { bubbles: true }));
        await flushRedraw();
        number().dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }));
        await flushRedraw();
        expect(popover()).toBeNull();
        expect(document.activeElement).toBe(number());
    });

    test("View SQL asks the answer to show its SQL tab and closes the popover", async () => {
        const seen: Array<string> = [];
        const listener = (e: Event) => seen.push((e as CustomEvent).detail.view);
        document.addEventListener(TRACE_SHOW_EVENT, listener);
        mount(provenance);
        number().dispatchEvent(new MouseEvent("click", { bubbles: true }));
        await flushRedraw();
        (popover()!.querySelector("button") as HTMLButtonElement).click();
        await flushRedraw();
        document.removeEventListener(TRACE_SHOW_EVENT, listener);
        expect(seen).toEqual(["sql"]);
        expect(popover()).toBeNull();
    });

    test("an open popover follows its number when the page scrolls or is resized", async () => {
        mount(provenance);
        let top = 100;
        number().getBoundingClientRect = () => ({ left: 40, right: 80, top, bottom: top + 20, width: 40, height: 20 }) as DOMRect;
        number().dispatchEvent(new MouseEvent("click", { bubbles: true }));
        await flushRedraw();
        expect(popover()!.style.top).toBe("126px");
        top = 60;
        document.dispatchEvent(new Event("scroll"));
        expect(popover()!.style.top).toBe("86px");
        top = 30;
        window.dispatchEvent(new Event("resize"));
        expect(popover()!.style.top).toBe("56px");
    });

    test("a detail that is not known reads Not available, never a guess", async () => {
        const rows = provenanceRows({ tables: ["flights"], filtersKnown: false });
        const by = Object.fromEntries(rows.map((r) => [r.key, r]));
        expect(by.tables.known).toBe(true);
        expect(by.rows.known).toBe(false);
        expect(by.filters.known).toBe(false);
        expect(by.calculation.known).toBe(false);
        mount({ tables: ["flights"] });
        number().dispatchEvent(new MouseEvent("click", { bubbles: true }));
        await flushRedraw();
        expect(popover()!.textContent).toContain("Not available");
        expect(popover()!.textContent).not.toContain("View SQL");
    });

    test("no certification line unless the metric carries one", () => {
        const rows = provenanceRows({ tables: ["t"], metrics: [{ name: "Delay", kind: "composed", formula: "AVG(delay)" }] });
        const calc = rows.find((r) => r.key == "calculation")!;
        expect(calc.values[0]).toBe("Delay: AVG(delay)");
        expect(calc.values[0]).not.toContain("ertified");
    });

    test("known filters with none read No filters", () => {
        const rows = provenanceRows({ tables: ["t"], filters: [], filtersKnown: true });
        expect(rows.find((r) => r.key == "filters")!.values).toEqual(["No filters"]);
    });

    test("a filter list that is not the whole story is marked incomplete", () => {
        const rows = provenanceRows({ tables: ["t"], filters: ["year = 2025"], filtersKnown: false });
        expect(rows.find((r) => r.key == "filters")!.values).toEqual(["year = 2025", "(may be incomplete)"]);
        const whole = provenanceRows({ tables: ["t"], filters: ["year = 2025"], filtersKnown: true });
        expect(whole.find((r) => r.key == "filters")!.values).toEqual(["year = 2025"]);
    });

    test("a number with nothing to trace is not traceable", () => {
        expect(isTraceable(undefined)).toBe(false);
        expect(isTraceable({})).toBe(false);
        expect(isTraceable({ tables: ["t"] })).toBe(true);
    });
});

describe("which numbers are traceable", () => {
    test("only the measure columns of a result", () => {
        expect(isMeasureColumn("Cancelled Flights", provenance)).toBe(true);
        expect(isMeasureColumn("<b>cancelled_flights</b>", provenance)).toBe(true);
        expect(isMeasureColumn("Carrier", provenance)).toBe(false);
        expect(isMeasureColumn("Date", provenance)).toBe(false);
    });

    test("summary numbers that are the answer's own figures", () => {
        const context = { assets: [], concepts: [], stages: [], provenance, basis: { figures: { measure: "x", format: "number", rows: 12, total: 4821, max: 900 } } } as any;
        expect(isAnswerFigure("4,821", context)).toBe(true);
        expect(isAnswerFigure("900", context)).toBe(true);
        expect(isAnswerFigure("12", context)).toBe(true);
        expect(isAnswerFigure("777", context)).toBe(false);
    });

    test("a summary number equal to a cell of the result's measure column is traceable", () => {
        const context = { assets: [], concepts: [], stages: [], provenance: { ...provenance, measureCells: [{ column: "cancelled_flights", format: "number", values: [165, 155] }] } } as any;
        expect(isAnswerFigure("165", context)).toBe(true);
        expect(isAnswerFigure("155", context)).toBe(true);
        expect(isAnswerFigure("134", context)).toBe(false);
    });

    test("traceTextFigures mounts a popover only on the matching figure of the summary", async () => {
        const host = document.createElement("div");
        document.body.appendChild(host);
        host.innerHTML = "<p>There were <strong data-figure>4,821</strong> cancellations, <strong data-figure>777</strong> of them in May.</p>";
        const context = { assets: [], concepts: [], stages: [], provenance, basis: { figures: { measure: "x", format: "number", rows: 12, total: 4821 } } } as any;
        traceTextFigures(host, context);
        await flushRedraw();
        const figures = host.querySelectorAll("strong[data-figure]");
        expect(figures[0].querySelector("[data-traceable-number]")).not.toBeNull();
        expect(figures[1].querySelector("[data-traceable-number]")).toBeNull();
        traceTextFigures(host, undefined);
        host.remove();
    });

    test("HTML summary text without markup: its own figures are wrapped and traced, the note and other numbers are not", async () => {
        const host = document.createElement("div");
        document.body.appendChild(host);
        host.innerHTML = "The airports were Chicago (165) and Denver (155), 777 in all.<br><small>Counts 165 flights.</small>";
        const context = { assets: [], concepts: [], stages: [], provenance: { ...provenance, measureCells: [{ column: "cancelled_flights", format: "number", values: [165, 155] }] } } as any;
        traceTextFigures(host, context);
        await flushRedraw();
        const traced = [...host.querySelectorAll("strong[data-figure]")].map((e) => e.textContent);
        expect(traced).toEqual(["165", "155"]);
        expect(host.querySelector("small strong")).toBeNull();
        expect(host.querySelectorAll("[data-traceable-number]").length).toBe(2);
        traceTextFigures(host, undefined);
        host.remove();
    });
});

describe("matching a summary number to its result cell", () => {
    const columns = (values: Array<number>, other: Array<number> = []) => ({
        ...provenance,
        measureCells: [
            { column: "cancelled_flights", format: "number", values },
            { column: "diverted_flights", format: "number", values: other },
        ],
    });

    test("a cell beyond row 200 is matched, with its column and row", () => {
        const p = columns(Array.from({ length: 450 }, (_, i) => 1000 + i));
        expect(matchCells("1,420", p)).toMatchObject([{ column: "cancelled_flights", row: 420 }]);
        const cell = provenanceRows(p, matchCells("1,420", p)).find((r) => r.key == "cells")!;
        expect(cell.label).toBe("Result cell");
        expect(cell.values).toEqual(["cancelled flights · row 421: 1,420"]);
    });

    test("a number in two measures lists both candidates", () => {
        const p = columns([165, 90], [12, 165]);
        const cell = provenanceRows(p, matchCells("165", p)).find((r) => r.key == "cells")!;
        expect(cell.label).toBe("Could be any of");
        expect(cell.values).toEqual(["cancelled flights · row 1: 165", "diverted flights · row 2: 165"]);
    });

    test("a total, average or row count that reads like a cell is not stated as that cell", () => {
        const context = (values: Array<number>, figures?: object, extra: object = {}) =>
            ({ assets: [], concepts: [], stages: [], provenance: { ...columns(values), ...extra }, basis: figures ? { figures: { measure: "x", format: "number", rows: values.length, ...figures } } : undefined }) as any;
        // the answer's own total and average
        expect(quotedCells("300", context([300, 100, 200], { total: 300 }))).toEqual([]);
        expect(quotedCells("150", context([150, 90], { average: 150.2 }))).toEqual([]);
        // the sum and mean of a column the basis does not describe
        expect(quotedCells("100", context([100, -20, 20]))).toEqual([]);
        expect(quotedCells("20", context([10, 20, 30]))).toEqual([]);
        // the row count
        expect(quotedCells("120", context([120, 7], undefined, { rowCount: 120 }))).toEqual([]);
        // any other cell is still named, and one row's cell is the result itself
        expect(quotedCells("10", context([10, 20, 30]))).toMatchObject([{ row: 0 }]);
        expect(quotedCells("3,066", context([3066], { total: 3066 }))).toMatchObject([{ row: 0 }]);
    });

    test("the summary popover of a total that equals a cell has no result cell line", async () => {
        const host = document.createElement("div");
        document.body.appendChild(host);
        host.innerHTML = "<p><strong data-figure>300</strong> in all.</p>";
        const context = { assets: [], concepts: [], stages: [], provenance: columns([300, 100, 200]), basis: { figures: { measure: "x", format: "number", rows: 3, total: 300 } } } as any;
        traceTextFigures(host, context);
        await flushRedraw();
        host.querySelector<HTMLElement>("[data-traceable-number]")!.click();
        await flushRedraw();
        const pop = host.querySelector("[data-traceable-popover]")!;
        expect(pop).not.toBeNull();
        expect(pop.textContent).not.toContain("Result cell");
        traceTextFigures(host, undefined);
        host.remove();
    });

    test("each column is read with its own format and rounding", () => {
        const p = {
            measureCells: [
                { column: "cancel_rate", format: "percent", values: [0.01234] },
                { column: "revenue", format: "currency", values: [1234567.8] },
                { column: "flights", format: "number", values: [40] },
            ],
        };
        expect(matchCells("1.2%", p)).toHaveLength(1);
        expect(matchCells("$1.2M", p)).toHaveLength(1);
        expect(matchCells("$1,234,568", p)).toHaveLength(1);
        expect(matchCells("$40", p)).toHaveLength(0);
        expect(matchCells("40%", p)).toHaveLength(0);
    });
});

describe("plainText", () => {
    test("reads a cell's markup as its text, with nothing left to run", () => {
        expect(plainText("3,066")).toBe("3,066");
        expect(plainText("<b>3,066</b>")).toBe("3,066");
        expect(plainText("R&amp;D")).toBe("R&D");
        expect(plainText("<scr<script>ipt>alert(1)</script>")).not.toContain("<script");
    });
});
