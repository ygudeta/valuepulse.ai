import { describe, test, expect } from "vitest";
import { boardTooltip, grainsOf } from "@modules/bi/BIWidgetsGrid";

const widget = (name: string, rows: Array<[string, number]>, measure = "value", format?: string) =>
    ({
        name,
        type: "bar",
        view: { dataset: { dimensions: [{ name: "county" }, { name: measure, format }], source: rows } },
    }) as any;

describe("board tooltip (viz in tooltip from the board's data)", () => {
    test("lists the hovered category from the other widgets that have it", () => {
        const sat = widget("Average SAT", [
            ["Tulare", 470],
            ["Marin", 548],
        ]);
        const meals = widget(
            "Free meal share",
            [
                ["Tulare", 0.699],
                ["Marin", 0.12],
            ],
            "share",
            "percent",
        );
        const other = widget("Unrelated", [["X", 1]]);
        const tip = boardTooltip({ widgets: [sat, meals, other] } as any, sat)!;
        const html = tip({
            name: "Tulare",
            seriesName: "Average SAT",
            value: ["Tulare", 470],
            encode: { y: [1] },
            marker: "",
        });
        expect(html).toContain("<b>Tulare</b>");
        expect(html).toContain("Average SAT: <b>470</b>");
        expect(html).toContain("Free meal share: <b>");
        expect(html).not.toContain("Unrelated");
    });
    test("no shared categories: the chart keeps its own tooltip", () => {
        const a = widget("A", [["a", 1]]);
        expect(boardTooltip({ widgets: [a, widget("B", [["b", 2]])] } as any, a)).toBeNull();
    });
});

describe("date drill levels", () => {
    test("monthly data offers month, quarter and year; categories offer none", () => {
        const monthly = {
            type: "line",
            view: {
                dataset: {
                    dimensions: [{ name: "m" }, { name: "v" }],
                    source: [
                        ["2024-01-01", 1],
                        ["2024-02-01", 2],
                        ["2024-03-01", 3],
                    ],
                },
            },
        } as any;
        expect(grainsOf(monthly).map((g) => g.id)).toEqual(["auto", "month", "quarter", "year"]);
        expect(
            grainsOf(
                widget("A", [
                    ["a", 1],
                    ["b", 2],
                    ["c", 3],
                ]),
            ),
        ).toEqual([]);
    });
});
