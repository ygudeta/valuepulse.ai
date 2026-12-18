import { describe, test, expect, vi, afterEach } from "vitest";
import { $U } from "@core/utilities";
import { widgetProvenance } from "@modules/bi/BIWidgetSource";

const board: any = { sources: [], filters: [] };
const known = (query: string) => widgetProvenance({ id: "w1", type: "kpi", query } as any, board).filtersKnown;

describe("PulseBI filters outside the WHERE", () => {
    afterEach(() => vi.restoreAllMocks());

    test("a HAVING, a set operation or a filtering JOIN ON makes the filters incomplete", () => {
        vi.spyOn($U.auth, "can").mockReturnValue(true);
        expect(known("SELECT COUNT(*) AS n FROM flights f JOIN airports a ON a.code = f.origin AND a.state = 'TX'")).toBe(false);
        expect(known("SELECT COUNT(*) AS n FROM flights f LEFT JOIN airports a ON a.code = f.origin AND f.cancelled = 1 WHERE f.year = 2025")).toBe(false);
        expect(known("SELECT origin, COUNT(*) AS n FROM flights GROUP BY origin HAVING COUNT(*) > 100")).toBe(false);
        expect(known("SELECT COUNT(*) AS n FROM flights_2024 UNION ALL SELECT COUNT(*) FROM flights_2025")).toBe(false);
    });

    test("a condition after a bracketed join, a number compared in a join, or QUALIFY also makes them incomplete", () => {
        vi.spyOn($U.auth, "can").mockReturnValue(true);
        expect(known("SELECT COUNT(*) AS n FROM flights f JOIN airports a ON (a.code = f.origin) AND a.state = 'TX'")).toBe(false);
        expect(known("SELECT COUNT(*) AS n FROM flights f JOIN airports a ON (a.code = f.origin) OR a.hub = f.dest")).toBe(false);
        expect(known("SELECT COUNT(*) AS n FROM flights f JOIN airports a ON a.code = f.origin AND a.rate = 1.5")).toBe(false);
        expect(known("SELECT origin, COUNT(*) AS n FROM flights GROUP BY origin, day QUALIFY ROW_NUMBER() OVER (ORDER BY day) = 1")).toBe(false);
        expect(known("SELECT COUNT(*) AS n FROM flights f JOIN airports a ON (a.code = f.origin AND a.year = f.year) WHERE f.year = 2025")).toBe(true);
    });

    test("a join that only matches columns is not a filter", () => {
        vi.spyOn($U.auth, "can").mockReturnValue(true);
        expect(known("SELECT COUNT(*) AS n FROM flights f JOIN airports a ON a.code = f.origin")).toBe(true);
        expect(known("WITH c AS (SELECT f.id FROM flights f JOIN airports a ON a.code = f.origin) SELECT COUNT(*) AS n FROM c")).toBe(true);
        expect(known("SELECT COUNT(*) AS n FROM flights WHERE note = 'having a union on board'")).toBe(true);
    });
});
