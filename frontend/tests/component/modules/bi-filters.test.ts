import { describe, test, expect } from "vitest";
import { filterKind, toFilterBody } from "@modules/bi/BIWidgetsFilter";

const days = (n: number) =>
    Array.from({ length: n }, (_, i) => {
        const d = new Date(Date.UTC(2024, 0, 1 + i)).toISOString().slice(0, 10);
        return { id: d, label: d };
    });

describe("BI filter bar", () => {
    test("date columns are date ranges, including old boards that stored a list of days", () => {
        expect(filterKind({ id: "d", type: "range", mode: "date", label: "Flight Date" } as any)).toBe("dates");
        expect(filterKind({ id: "d", type: "select", label: "Flight Date", options: days(250) } as any)).toBe("dates");
        expect(filterKind({ id: "d", type: "date", label: "Day" } as any)).toBe("dates");
        expect(filterKind({ id: "r", type: "range", label: "Delay" } as any)).toBe("numbers");
        expect(
            filterKind({ id: "a", type: "select", label: "Airport", options: [{ id: "ATL", label: "ATL" }] } as any),
        ).toBe("list");
        // month buckets stay a list
        expect(
            filterKind({
                id: "m",
                type: "select",
                label: "Month",
                options: [{ id: "2024-01", label: "2024-01" }],
            } as any),
        ).toBe("list");
    });

    test("request body: lists as values, ranges as >= / <= bounds, inactive filters left out", () => {
        expect(
            toFilterBody({
                flight_date: { min: "2026-03-01", max: "2026-03-31", preset: "lm" },
                from_only: { min: "2026-01-01", max: null },
                airport: ["ATL", "JFK"],
                status: [],
                untouched: { min: null, max: null },
                single_day: "2026-02-14",
                nothing: null,
            }),
        ).toEqual({
            flight_date: [">=2026-03-01", "<=2026-03-31"],
            from_only: [">=2026-01-01"],
            airport: ["ATL", "JFK"],
            single_day: [">=2026-02-14", "<=2026-02-14"],
        });
    });
});
