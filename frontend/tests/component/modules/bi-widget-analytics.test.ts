import { describe, test, expect } from "vitest";
import { $U } from "@core/utilities";
import { boardParams, displayAfter, displayBefore } from "@core/chartDisplay";

const monthly = (values: Array<number>) =>
    ({
        type: "line",
        dataset: {
            dimensions: [
                { name: "month", type: "time" },
                { name: "revenue", displayName: "Revenue", format: "currency" },
            ],
            source: values.map((v, i) => [`2026-${String(i + 1).padStart(2, "0")}-01`, v]),
        },
    }) as any;
const bars = (rows: Array<[string, number]>) =>
    ({
        type: "bar",
        dataset: { dimensions: [{ name: "region" }, { name: "sales", displayName: "Sales" }], source: rows },
    }) as any;
const col = (v: any, i = 1) => v.dataset.source.map((r: any) => r[i]);

describe("quick table calculations", () => {
    test("running total, % of total, difference and % difference", () => {
        const v = monthly([10, 20, 30, 40]);
        expect(col(displayBefore(v, { calc: "running" }))).toEqual([10, 30, 60, 100]);
        expect(col(displayBefore(v, { calc: "pctTotal" }))).toEqual([0.1, 0.2, 0.3, 0.4]);
        expect(col(displayBefore(v, { calc: "diff" }))).toEqual([null, 10, 10, 10]);
        expect(col(displayBefore(v, { calc: "pctDiff" }))).toEqual([null, 1, 0.5, 1 / 3]);
    });
    test("moving average, rank and index; the column is renamed and % calcs show as percent", () => {
        const v = monthly([10, 20, 30, 40]);
        expect(col(displayBefore(v, { calc: "movingAvg" }))).toEqual([10, 15, 20, 30]);
        expect(col(displayBefore(v, { calc: "rank" }))).toEqual([4, 3, 2, 1]);
        expect(col(displayBefore(v, { calc: "index" }))).toEqual([100, 200, 300, 400]);
        const pct = displayBefore(v, { calc: "pctTotal" }).dataset.dimensions[1] as any;
        expect(pct.displayName).toBe("Revenue (% of total)");
        expect(pct.format).toBe("percent");
    });
    test("pies and treemaps are left alone", () => {
        const pie = {
            ...bars([
                ["A", 1],
                ["B", 2],
            ]),
            type: "pie",
        };
        expect(displayBefore(pie, { calc: "running" }).dataset.source).toEqual([
            ["A", 1],
            ["B", 2],
        ]);
    });
});

describe("analytics", () => {
    test("a linear trend fits a straight line exactly", () => {
        const out = displayBefore(monthly([2, 4, 6, 8, 10]), { analytics: { trend: "linear" } });
        const dim = out.dataset.dimensions[2] as any;
        expect(dim.role).toBe("trend");
        col(out, 2).forEach((v: number, i: number) => expect(v).toBeCloseTo(2 + 2 * i, 6));
    });
    test("a forecast adds future months that continue the trend and joins the last actual point", () => {
        const out = displayBefore(monthly([100, 110, 120, 130, 140, 150]), { analytics: { forecast: 3 } });
        const dates = out.dataset.source.map((r: any) => r[0]);
        expect(dates.slice(-3)).toEqual(["2026-07-01", "2026-08-01", "2026-09-01"]);
        const fc = col(out, 2);
        expect(fc.slice(0, 5)).toEqual([null, null, null, null, null]);
        expect(fc[5]).toBe(150);
        expect(fc[6]).toBeGreaterThan(150);
        expect(fc[8]).toBeGreaterThan(fc[7]);
    });
    test("plain years (seasons) forecast as years; fewer than 6 points get no forecast", () => {
        const view = (n: number) =>
            ({
                type: "line",
                dataset: {
                    dimensions: [{ name: "season" }, { name: "points" }],
                    source: Array.from({ length: n }, (_, i) => [2017 - n + 1 + i, 10 + 2 * i]),
                },
            }) as any;
        expect(displayBefore(view(4), { analytics: { forecast: 2 } }).dataset.source.length).toBe(4);
        const out = displayBefore(view(6), { analytics: { forecast: 2 } });
        expect(out.dataset.source.slice(-2).map((r: any) => r[0])).toEqual(["2018", "2019"]);
    });
    test("no forecast on categories (only time has a future)", () => {
        const out = displayBefore(
            bars([
                ["A", 1],
                ["B", 2],
                ["C", 3],
            ]),
            { analytics: { forecast: 3 } },
        );
        expect(out.dataset.source.length).toBe(3);
    });
    test("what-if applies a board parameter to the first measure", () => {
        boardParams.growth = { name: "Growth", value: 10 };
        const out = displayBefore(
            bars([
                ["A", 100],
                ["B", 200],
            ]),
            { whatIf: { param: "growth", mode: "percent" } },
        );
        expect(col(out, 2).map((v: number) => Math.round(v))).toEqual([110, 220]);
        expect((out.dataset.dimensions[2] as any).displayName).toContain("Growth +10%");
    });
    test("reference lines and bands land on the chart, and trend series become dashed lines", () => {
        const view = displayBefore(monthly([2, 4, 6, 8, 10]), {
            analytics: {
                average: true,
                median: true,
                quartiles: true,
                constant: 7,
                constantLabel: "Target",
                trend: "linear",
            },
        });
        const option = displayAfter(
            {
                yAxis: { type: "value" },
                series: [
                    { type: "line", name: "Revenue" },
                    { type: "line", name: "Trend" },
                ],
            },
            view,
            {
                analytics: {
                    average: true,
                    median: true,
                    quartiles: true,
                    constant: 7,
                    constantLabel: "Target",
                    trend: "linear",
                },
            },
            $U.number.formatted,
        );
        const names = option.series[0].markLine.data.map((d: any) => d.name);
        expect(names).toEqual(["Average", "Median", "Target"]);
        expect(option.series[0].markLine.data[0].yAxis).toBe(6);
        expect(option.series[0].markArea.data.length).toBe(1);
        expect(option.series[1].lineStyle.type).toBe("dashed");
    });
});

describe("date drill", () => {
    const daily = {
        type: "line",
        dataset: {
            dimensions: [
                { name: "day", type: "time" },
                { name: "revenue", format: "currency" },
                { name: "on_time_rate", format: "percent" },
            ],
            source: [
                ["2026-01-05", 10, 0.8],
                ["2026-01-20", 20, 0.6],
                ["2026-02-03", 30, 0.9],
                ["2026-04-10", 40, 0.7],
            ],
        },
    } as any;
    test("months add amounts and average rates", () => {
        const out = displayBefore(daily, { grain: "month" }).dataset.source;
        expect(out.map((r: any) => r[0])).toEqual(["2026-01-01", "2026-02-01", "2026-04-01"]);
        expect(out[0][1]).toBe(30);
        expect(out[0][2]).toBeCloseTo(0.7, 6);
    });
    test("quarters and years read as labels", () => {
        expect(displayBefore(daily, { grain: "quarter" }).dataset.source.map((r: any) => [r[0], r[1]])).toEqual([
            ["2026 Q1", 60],
            ["2026 Q2", 40],
        ]);
        expect(displayBefore(daily, { grain: "year" }).dataset.source.map((r: any) => r[1])).toEqual([100]);
    });
    test("weeks start on Monday; categories are left alone", () => {
        expect(displayBefore(daily, { grain: "week" }).dataset.source[0][0]).toBe("2026-01-05");
        const bars = { type: "bar", dataset: { dimensions: [{ name: "region" }, { name: "sales" }], source: [["A", 1]] } } as any;
        expect(displayBefore(bars, { grain: "month" }).dataset.source).toEqual([["A", 1]]);
    });
});
