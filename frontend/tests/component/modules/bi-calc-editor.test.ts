import m from "mithril";
import { describe, test, expect, afterEach, vi } from "vitest";
import { cleanupComponent, flushRedraw, renderComponent } from "../../helpers/render";
import { $U } from "@core/utilities";
import { BICalcEditor, calcAsField, calcId, calcUsers, removeCalc, replaceCalc } from "@modules/bi/BICalcEditor";

const board: any = {
    id: "b1",
    calculations: [{ id: "calc:cancellation-rate", name: "Cancellation rate" }],
    semantics: [
        {
            id: "flights",
            name: "Flight Operations",
            columns: [],
            dimensions: [
                { id: "status", name: "status", label: "Status", flag: "dimension" },
                { id: "route_code", name: "route_code", label: "Route", flag: "dimension" },
            ],
        },
    ],
};

describe("calculated field editor", () => {
    let root: HTMLElement | undefined;
    afterEach(() => {
        root && cleanupComponent(root);
        vi.restoreAllMocks();
    });

    test("insert a field, check on the data, save as a measure", async () => {
        const query = vi.spyOn($U.http, "query").mockImplementation((() =>
            Promise.resolve({ ok: true, kind: "measure", value: 0.05235, sql: "SUM(CASE WHEN status = 'Cancelled' THEN 1 ELSE 0 END) / COUNT(*)" })) as any);
        vi.spyOn($U.dialog, "close").mockImplementation((() => undefined) as any);
        const saved: Array<any> = [];
        const attrs: any = { _screen: {}, _status: {}, board, semantic: "flights", onSave: (c: any) => saved.push(c) };
        root = renderComponent(BICalcEditor, attrs);
        const rerender = () => m.render(root!, m(BICalcEditor, attrs));
        const name = root.querySelector("[data-calc-name] input") as HTMLInputElement;
        name.value = "Cancellation rate";
        name.dispatchEvent(new Event("input"));
        const area = root.querySelector("[data-calc-main] textarea") as HTMLTextAreaElement;
        area.value = "SUM(IIF(";
        area.dispatchEvent(new Event("input"));
        area.setSelectionRange(area.value.length, area.value.length);
        rerender();
        // fields list: label shown, [name] inserted
        const status = [...root.querySelectorAll("[data-calc-fields] button")].find((b) => b.textContent?.includes("Status")) as HTMLButtonElement;
        status.click();
        rerender();
        expect((root.querySelector("[data-calc-main] textarea") as HTMLTextAreaElement).value).toContain("[status]");

        (root.querySelector("[data-calc-check]") as HTMLButtonElement).click();
        await flushRedraw();
        rerender();
        const check = query.mock.calls.map(([o]: any) => o).find((o: any) => o.url == "/bi/b1/calculations/check");
        expect(check.body).toMatchObject({ semantic: "flights", kind: null });
        expect(root.querySelector("[data-calc-result][data-ok]")?.textContent).toContain("0.0524");

        (root.querySelector("[data-calc-body]") as HTMLFormElement).dispatchEvent(new Event("submit"));
        await flushRedraw();
        expect(saved).toHaveLength(1);
        // a name already used on the board gets its own id
        expect(saved[0]).toMatchObject({ id: "calc:cancellation-rate-2", name: "Cancellation rate", kind: "measure", semantic: "flights" });
        expect(saved[0].sql).toContain("SUM(CASE WHEN");
    });

    test("a database error is shown and nothing is saved", async () => {
        vi.spyOn($U.http, "query").mockImplementation((() => Promise.resolve({ ok: false, error: "CAST_INVALID_INPUT" })) as any);
        const saved: Array<any> = [];
        const attrs: any = { _screen: {}, _status: {}, board, semantic: "flights", onSave: (c: any) => saved.push(c) };
        root = renderComponent(BICalcEditor, attrs);
        const name = root.querySelector("[data-calc-name] input") as HTMLInputElement;
        name.value = "Bad";
        name.dispatchEvent(new Event("input"));
        const area = root.querySelector("[data-calc-main] textarea") as HTMLTextAreaElement;
        area.value = "SUM([status])";
        area.dispatchEvent(new Event("input"));
        (root.querySelector("[data-calc-body]") as HTMLFormElement).dispatchEvent(new Event("submit"));
        await flushRedraw();
        m.render(root!, m(BICalcEditor, attrs));
        expect(saved).toHaveLength(0);
        expect(root.querySelector("[data-calc-result]")?.textContent).toContain("CAST_INVALID_INPUT");
    });

    test("Describe it fills the formula, its kind and the check from the assistant", async () => {
        const query = vi.spyOn($U.http, "query").mockImplementation((() =>
            Promise.resolve({
                ok: true,
                name: "Cancellation rate",
                formula: "SUM(IIF([status] = 'Cancelled', 1, 0)) / COUNT(*)",
                kind: "measure",
                format: "percent",
                explanation: "Share of flights whose status is Cancelled.",
                check: { ok: true, kind: "measure", value: 0.05235, sql: "SUM(CASE WHEN status = 'Cancelled' THEN 1 ELSE 0 END) / COUNT(*)" },
            })) as any);
        const attrs: any = { _screen: {}, _status: {}, board, semantic: "flights", onSave: () => undefined };
        root = renderComponent(BICalcEditor, attrs);
        const ask = root.querySelector("[data-calc-ask] textarea") as HTMLTextAreaElement;
        ask.value = "share of flights that were cancelled";
        ask.dispatchEvent(new Event("input"));
        m.render(root!, m(BICalcEditor, attrs));
        (root.querySelector("[data-calc-describe]") as HTMLButtonElement).click();
        await flushRedraw();
        m.render(root!, m(BICalcEditor, attrs));
        const call = query.mock.calls.map(([o]: any) => o).find((o: any) => o.url == "/bi/b1/calculations/suggest");
        expect(call.body).toEqual({ semantic: "flights", ask: "share of flights that were cancelled" });
        expect((root.querySelector("[data-calc-name] input") as HTMLInputElement).value).toBe("Cancellation rate");
        expect((root.querySelector("[data-calc-main] textarea") as HTMLTextAreaElement).value).toContain("[status] = 'Cancelled'");
        expect(root.querySelector("[data-calc-explain]")?.textContent).toContain("Share of flights");
        expect(root.querySelector("[data-calc-result][data-ok]")?.textContent).toContain("5.24%");
    });

    test("a field travels to the widget with its SQL", () => {
        const f: any = calcAsField({ id: "calc:x", name: "X", formula: "COUNTD([a])", sql: "COUNT(DISTINCT a)", kind: "measure", semantic: "s" });
        expect(f).toMatchObject({ id: "calc:x", flag: "measure", expression: "COUNT(DISTINCT a)", type: "numeric" });
        expect(calcId({ calculations: [] } as any, "Load factor %")).toBe("calc:load-factor");
    });
});

describe("saved calculated fields: edit and delete", () => {
    const make = (): any => ({
        calculations: [
            { id: "calc:band", name: "Route band", formula: "IF …", sql: "CASE WHEN a THEN 1 END", kind: "dimension", semantic: "s" },
            { id: "calc:unused", name: "Unused", formula: "SUM([a])", sql: "SUM(a)", kind: "measure", semantic: "s" },
        ],
        widgets: [
            { id: "w1", name: "Flights by band", metrics: { x: [{ id: "calc:band", name: "Route band", expression: "old" }], y: [{ id: "n" }] } },
            { id: "w2", name: "Other", metrics: { y: [{ id: "n" }] } },
        ],
    });
    test("an edit reaches every widget that uses the field", () => {
        const board = make();
        const users = replaceCalc(board, { id: "calc:band", name: "Route cancel band", formula: "{FIXED …}", sql: "CASE WHEN lod THEN 1 END", kind: "dimension", semantic: "s" });
        expect(users).toEqual(["Flights by band"]);
        expect(board.widgets[0].metrics.x[0]).toMatchObject({ id: "calc:band", name: "Route cancel band", expression: "CASE WHEN lod THEN 1 END" });
        expect(board.calculations.find((c: any) => c.id == "calc:band").name).toBe("Route cancel band");
    });
    test("a field in use isn't deleted; an unused one is", () => {
        const board = make();
        expect(removeCalc(board, "calc:band")).toEqual({ removed: false, usedBy: ["Flights by band"] });
        expect(board.calculations).toHaveLength(2);
        expect(removeCalc(board, "calc:unused")).toEqual({ removed: true, usedBy: [] });
        expect(board.calculations.map((c: any) => c.id)).toEqual(["calc:band"]);
        expect(calcUsers(board, "calc:unused")).toEqual([]);
    });
});
