import { describe, test, expect } from "vitest";
import { $U } from "@core/utilities";
import { chartFit, displayBefore, effectiveFormat, goalInDataUnits } from "@core/chartDisplay";

const airports = [
    ["ATL", 7.4],
    ["BOS", 7.9],
    ["ORD", 8.9],
    ["SFO", 7.1],
    ["DEN", 8.4],
    ["JFK", 8.1],
    ["LAX", 7.2],
    ["SEA", 7.7],
    ["SLC", 7.3],
];
const view = (source: Array<Array<any>>, valueName = "avg_delay_minutes", format = "number") =>
    ({
        type: "bar",
        dataset: {
            dimensions: [{ name: "departure_airport" }, { name: valueName, displayName: "Avg Delay (min)", format }],
            source,
        },
    }) as any;
const t = { noCoords: "coords", timeNoSlices: "time", tooMany: "%n% slices", rates: "rates", lineNeedsOrder: "order" };

describe("widget display settings", () => {
    test("top N keeps the largest by default; an explicit order wins", () => {
        const top = displayBefore(view(airports), { top: 3 }).dataset.source.map((r: any) => r[0]);
        expect(top).toEqual(["ORD", "DEN", "JFK"]);
        const smallest = displayBefore(view(airports), { top: 2, sort: "asc" }).dataset.source.map((r: any) => r[0]);
        expect(smallest).toEqual(["SFO", "LAX"]);
        const az = displayBefore(view(airports), { sort: "label" }).dataset.source.map((r: any) => r[0]);
        expect(az.slice(0, 3)).toEqual(["ATL", "BOS", "DEN"]);
    });

    test("time axes are never re-sorted or cut", () => {
        const months = [
            ["2026-01", 5],
            ["2026-02", 9],
            ["2026-03", 1],
        ];
        const out = displayBefore(view(months), { sort: "desc", top: 1 }).dataset.source;
        expect(out).toEqual(months);
    });

    test("the original widget data is not changed", () => {
        const v = view(airports.map((r) => [...r]));
        displayBefore(v, { top: 2 });
        expect(v.dataset.source.length).toBe(airports.length);
        expect(v.dataset.dimensions[1].format).toBe("number");
    });

    test("number format and decimals", () => {
        expect(effectiveFormat("percent100", { decimals: 2 })).toBe("percent100|2");
        expect(effectiveFormat("number", { format: "percent" }, [0.81, 0.79])).toBe("percent");
        expect(effectiveFormat("number", { format: "percent" }, [81, 79])).toBe("percent100");
        expect(effectiveFormat("number", { format: "number" })).toBe("exact");
        expect($U.number.formatted(0.81234, "percent|1")).toBe("81.2%");
        expect($U.number.formatted(81.2, "percent100|0")).toBe("81%");
        expect($U.number.formatted(117834, "exact")).toBe((117834).toLocaleString());
        // unchanged when nothing was chosen
        expect($U.number.formatted(0.818, "percent")).toBe("81.8%");
    });

    test("a goal typed as 85 on a 0-1 percentage chart means 0.85", () => {
        expect(goalInDataUnits(85, "percent")).toBe(0.85);
        expect(goalInDataUnits(85, "percent100")).toBe(85);
        expect(goalInDataUnits(7.5, "number")).toBe(7.5);
    });

    test("chart fit: bars for categories, no pie for averages or many slices, map only with coordinates", () => {
        const fit = chartFit({ type: "bar", view: view(airports) } as any, t);
        expect(fit.best).toContain("bar");
        expect(fit.warn.pie).toBe("9 slices");
        expect(fit.warn.map).toBe("coords");
        const few = chartFit({ type: "bar", view: view(airports.slice(0, 4)) } as any, t);
        expect(few.warn.donut).toBe("rates");
        const counts = chartFit({ type: "bar", view: view(airports.slice(0, 4), "flights") } as any, t);
        expect(counts.best).toContain("donut");
        const trend = chartFit(
            {
                type: "line",
                view: view([
                    ["2026-01", 1],
                    ["2026-02", 2],
                ]),
            } as any,
            t,
        );
        expect(trend.best[0]).toBe("line");
        expect(trend.warn.pie).toBe("time");
    });
});
