import { describe, expect, it } from "vitest";
import { keepKpiLook, needsQuery, rememberApplied } from "@modules/bi/widgetApply";

/** A KPI pinned from an answer: it has a query and a value, but no fields of its own. */
const pinned = () => ({
    type: "kpi",
    name: "Total flights",
    metrics: { x: [], y: [], single: [] } as any,
    option: { value: 18402, symbol: "plane", color: "#ff0000" },
    display: {} as any,
    instruction: undefined as string | undefined,
    semantic: undefined as string | undefined,
    _temp: {} as any,
});

describe("Apply in the widget editor", () => {
    it("does not rewrite the query after a rename, number format or colour change", () => {
        const widget = pinned();
        rememberApplied(widget);
        widget.name = "Total number of flights operated across every route and aircraft type";
        widget.display = { format: { kind: "exact" } };
        widget.option.color = "#00ff00";
        expect(needsQuery(widget)).toBe(false);
        // the editor redraws after the edit and pressing Apply again must not count it as sent
        rememberApplied(widget);
        expect(needsQuery(widget)).toBe(false);
    });

    it("ignores a dataset the editor filled in by itself", () => {
        const widget = pinned();
        rememberApplied(widget);
        widget.semantic = "flights";
        expect(needsQuery(widget)).toBe(false);
    });

    it("runs the query when what the data is built from changed", () => {
        const changes: Array<(w: ReturnType<typeof pinned>) => void> = [
            (w) => (w.type = "bar"),
            (w) => w.metrics.single.push({ id: "flights" }),
            (w) => (w.instruction = "only 2024"),
            (w) => (w.display = { map: { layer: "regions" } }),
            (w) => (w.semantic = "bookings"),
        ];
        for (const change of changes) {
            const widget = pinned();
            widget.semantic = "flights";
            rememberApplied(widget);
            change(widget);
            expect(needsQuery(widget)).toBe(true);
        }
    });

    it("always runs a new widget, an edited SQL query and a widget it has not seen", () => {
        const widget = pinned();
        expect(needsQuery(widget)).toBe(true);
        rememberApplied(widget);
        expect(needsQuery(widget, true)).toBe(true);
        widget._temp.new = true;
        expect(needsQuery(widget)).toBe(true);
    });

    it("starts over from what the server answered", () => {
        const widget = pinned();
        rememberApplied(widget);
        widget.type = "bar";
        rememberApplied(widget, true);
        expect(needsQuery(widget)).toBe(false);
    });

    it("keeps the card's icon and colour across a re-run", () => {
        const response = () => ({ type: "kpi", option: { value: 5, symbol: "pi", color: "#008000" } });
        expect(keepKpiLook(pinned(), response()).option).toEqual({ value: 5, symbol: "plane", color: "#ff0000" });
        // asking the AI for another look wins
        expect(keepKpiLook(pinned(), response(), "make it green").option.color).toBe("#008000");
    });
});
