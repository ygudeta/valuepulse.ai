import { describe, test, expect, vi, afterEach } from "vitest";
import { $U } from "@core/utilities";
import { mayShowQuery, widgetProvenance } from "@modules/bi/BIWidgetSource";

const widget: any = {
    id: "w1",
    type: "kpi",
    query: "SELECT COUNT(*) AS n FROM salaries WHERE grade = 7",
    option: { value: "12" },
    metrics: { single: [{ id: "m", name: "n", label: "Headcount", expression: "COUNT(*)" }] },
};
const board = (): any => ({ key: "b1", sources: [{ from: "product", entity: { id: 7, name: "People" } }], filters: [] });

describe("PulseBI query access", () => {
    afterEach(() => vi.restoreAllMocks());

    test("is refused until the server allows the widget, and stays refused for others", async () => {
        const query = vi.spyOn($U.http, "query").mockResolvedValue({ widgets: ["w1"] } as any),
            loaded = board();
        expect(mayShowQuery(loaded, widget)).toBe(false);
        await Promise.resolve();
        await Promise.resolve();
        expect(mayShowQuery(loaded, widget)).toBe(true);
        expect(mayShowQuery(loaded, { id: "w2" } as any)).toBe(false);
        expect(query).toHaveBeenCalledTimes(1);
    });

    test("a withheld widget names no table, condition, formula or SQL", () => {
        vi.spyOn($U.auth, "can").mockReturnValue(true);
        const p = widgetProvenance(widget, board(), undefined, true);
        expect(p.tables).toEqual([]);
        expect(p.filters).toEqual([]);
        expect(p.filtersKnown).toBe(false);
        expect(p.sql).toBeUndefined();
        expect(p.metrics![0].formula).toBeUndefined();
        expect(p.rowCount).toBeUndefined();
    });

    test("a withheld widget still lists what the viewer picked on the board, and nothing from its query", () => {
        const can = vi.spyOn($U.auth, "can").mockReturnValue(true);
        const filtered: any = { ...widget, queryTemplate: `${widget.query} AND ({{f1_ACTIVE}} = 0 OR region IN ({{f1_VALUES}}))` };
        const saved = { ...board(), filters: [{ id: "f1", type: "select", label: "Region", value: ["EU"] }] };
        const p = widgetProvenance(filtered, saved, { f1: ["US"] }, true);
        expect(p.filters).toEqual(["Region = US"]);
        expect(p.filtersKnown).toBe(false);
        // the board's saved value is not the viewer's pick
        expect(widgetProvenance(filtered, saved, undefined, true).filters).toEqual([]);
        can.mockReturnValue(false);
        expect(widgetProvenance(filtered, saved, { f1: ["US"] }, true).filters).toEqual([]);
    });
});
