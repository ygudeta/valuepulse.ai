import m from "mithril";
import { describe, test, expect, vi, afterEach } from "vitest";
import { $U } from "@core/utilities";
import { $L } from "@core/locales";
import { BIWidgetSql, widgetProvenance } from "@modules/bi/BIWidgetSource";

// the code editor does not run in the test DOM; only the note around the SQL is under test
vi.mock("@elements/SyntaxHighlighter", () => ({ SyntaxHighlighter: { view: (v: any) => m("pre", v.attrs.value) } }));

const board: any = {
    sources: [{ from: "product", entity: { id: 7, name: "US Airline Operations 360" } }],
    filters: [{ id: "f1", type: "select", label: "Departure Airport", options: [{ id: "ATL", label: "ATL" }] }],
};
const template = "SELECT COUNT(*) AS n FROM flights WHERE ({{f1_ACTIVE}} = 0 OR origin IN ({{f1_VALUES}}))";
const widget = (more: object): any => ({ id: "w1", name: "Flights", type: "kpi", query: template, queryTemplate: template, option: { value: "12" }, ...more });
const live = { _temp: { live: { table: "bi_w1", columns: ["n"] } } };

describe("View SQL of a widget on a filtered board", () => {
    afterEach(() => vi.restoreAllMocks());
    const allow = () => vi.spyOn($U.auth, "can").mockReturnValue(true);

    test("rows loaded live: the picked filters are reported as missing from the saved SQL", () => {
        allow();
        expect(widgetProvenance(widget(live), board, { f1: ["ATL"] }).sqlOmits).toEqual(["Departure Airport = ATL"]);
    });

    test("nothing picked: nothing is missing", () => {
        allow();
        expect(widgetProvenance(widget(live), board, { f1: [] }).sqlOmits).toEqual([]);
    });

    test("a board filtered as a whole returns the executed SQL, so no note", () => {
        allow();
        const executed = widget({ query: "SELECT COUNT(*) AS n FROM flights WHERE (1 = 0 OR origin IN ('ATL'))" });
        expect(widgetProvenance(executed, board, { f1: ["ATL"] }).sqlOmits).toBeUndefined();
    });

    test("the dialog says which picked filters its SQL does not contain", () => {
        // a dialog gets its attributes once, when it opens: each case is a fresh dialog
        const open = (omits: Array<string>) => {
            const host = document.createElement("div");
            m.render(host, m(BIWidgetSql as any, { _screen: {}, title: "Flights", sql: "SELECT 1", omits }));
            return host.querySelector("[data-sql-omits]");
        };
        const note = open(["Departure Airport = ATL"])!;
        expect(note.textContent).toContain($L.l6919);
        expect(note.textContent).toContain("Departure Airport = ATL");
        expect(open([])).toBeNull();
    });
});
