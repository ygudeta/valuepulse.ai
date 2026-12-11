import m from "mithril";
import { describe, test, expect, afterEach, vi } from "vitest";
import { cleanupComponent, flushRedraw, renderComponent } from "../../helpers/render";
import { $U } from "@core/utilities";
import {
    OntologyAutomationsPanel,
    describe as describeAutomation,
    every,
    splitValues,
} from "@modules/products/OntologyAutomations";

const entities: any = [
    {
        key: "flight",
        name: "Flight",
        attributes: [],
        columns: [{ name: "cancellation_code" }, { name: "flight_date", type: "date" }, { name: "dep_delay", type: "integer" }],
    },
    { key: "aircraft", name: "Aircraft", attributes: [], columns: [{ name: "status" }, { name: "year_built" }] },
];
const automation = {
    _key: "a1",
    name: "Weather cancellations spike",
    enabled: true,
    entityId: "flight",
    entityName: "Flight",
    filters: [{ column: "cancellation_code", op: "=", values: ["B"] }],
    measure: "count",
    op: ">",
    threshold: 100,
    everyMinutes: 60,
    mode: "change",
    notify: [],
    state: "firing",
    lastRunAt: "2026-11-27T15:00:00Z",
    lastValue: 1289,
    lastFiredAt: "2026-11-27T15:00:00Z",
};
const run = {
    _key: "r1",
    automationId: "a1",
    at: "2026-11-27T15:00:00Z",
    trigger: "schedule",
    value: 1289,
    rows: 1289,
    met: true,
    fired: true,
    condition: "count of Flight where cancellation_code = B",
    sql: "SELECT COUNT(*) AS v, COUNT(*) AS n FROM flight WHERE cancellation_code = 'B'",
    sample: [],
    notified: ["Ann"],
    proposed: [],
    durationMs: 3021,
};

describe("Ontology automations panel", () => {
    let root: HTMLElement | undefined;
    afterEach(() => {
        root && cleanupComponent(root);
        vi.restoreAllMocks();
    });

    const open = async (canEdit = true, productId = Math.floor(Math.random() * 1e6)) => {
        const query = vi.spyOn($U.http, "query").mockImplementation(((o: any) =>
            Promise.resolve(
                o.url.endsWith("/automations") && !o.method
                    ? { automations: [automation], runs: [run] }
                    : o.url.endsWith("/actions")
                      ? { version: 1, actions: [], runs: [] }
                      : o.url == "/users"
                        ? [{ id: 3, name: "Ann", email: "ann@acme.com" }]
                        : o.url.endsWith("/preview")
                          ? { value: 12, rows: 12, met: false, sql: "SELECT 1", sample: [] }
                          : {},
            )) as any);
        vi.spyOn($U.toast, "open").mockImplementation((() => undefined) as any);
        const attrs: any = { _screen: {}, _status: {}, productId, entities, canEdit };
        root = renderComponent(OntologyAutomationsPanel, attrs);
        await flushRedraw();
        const rerender = () => m.render(root!, m(OntologyAutomationsPanel, attrs));
        rerender();
        return { query, rerender };
    };

    test("lists automations with their state, last value and condition", async () => {
        await open();
        const item = root!.querySelector("[data-automation]")!;
        expect(item.getAttribute("data-state")).toBe("firing");
        expect(item.textContent).toContain("Weather cancellations spike");
        expect(item.querySelector("[data-condition]")!.textContent).toContain("cancellation_code = B");
        expect(item.querySelector("[data-condition]")!.textContent).toContain("> 100");
        expect(item.textContent).toContain("1,289");
        expect(root!.querySelector("[data-new-automation]")).not.toBeNull();
    });

    test("readers see automations but can't run, edit or create them", async () => {
        await open(false);
        expect(root!.querySelector("[data-automation]")).not.toBeNull();
        expect(root!.querySelector("[data-run-actions]")).toBeNull();
        expect(root!.querySelector("[data-new-automation]")).toBeNull();
    });

    test("a new automation previews and saves with relative dates sent as typed", async () => {
        const { query, rerender } = await open();
        (root!.querySelector("[data-new-automation]") as HTMLButtonElement).click();
        rerender();
        const editor = root!.querySelector("[data-automation-editor]")!;
        const name = editor.querySelector("input[required]") as HTMLInputElement;
        name.value = "Late departures today";
        name.dispatchEvent(new Event("input"));
        ([...editor.querySelectorAll("[data-filters] > button")].at(-1) as HTMLButtonElement).click();
        rerender();
        const [col] = [...root!.querySelectorAll("[data-filter] select")] as Array<HTMLSelectElement>;
        col.value = "flight_date";
        col.dispatchEvent(new Event("change"));
        const value = root!.querySelector("[data-filter] input") as HTMLInputElement;
        value.value = "today";
        value.dispatchEvent(new Event("input"));
        rerender();

        const buttons = [...root!.querySelectorAll("[data-automation-editor] button")] as Array<HTMLButtonElement>;
        buttons.find((b) => b.textContent?.includes("Preview"))!.click();
        await flushRedraw();
        rerender();
        const preview = query.mock.calls.map(([o]: any) => o).find((o: any) => o.url.endsWith("/preview"));
        expect(preview.body.filters).toEqual([{ column: "flight_date", op: "=", values: ["today"] }]);
        expect(root!.querySelector("[data-preview]")?.textContent).toContain("12");

        // pick someone to email by searching, then remove and re-add
        const search = root!.querySelector("[data-notify-box] input") as HTMLInputElement;
        search.value = "ann@";
        search.dispatchEvent(new Event("input"));
        rerender();
        (root!.querySelector("[data-notify-results] button") as HTMLButtonElement).click();
        rerender();
        expect(root!.querySelector("[data-notify-box] [data-chip]")?.textContent).toContain("Ann");
        expect(root!.querySelector("[data-notify-results]")).toBeNull();

        (root!.querySelector("[data-automation-editor]") as HTMLFormElement).dispatchEvent(new Event("submit"));
        const post = query.mock.calls.map(([o]: any) => o).find((o: any) => o.method == "POST" && o.url.endsWith("/automations"));
        expect(post.body).toMatchObject({ name: "Late departures today", entityId: "flight", measure: "count", op: ">", everyMinutes: 60, notify: [3] });
    });
});

describe("automation helpers", () => {
    test("values typed in one box", () => {
        expect(splitValues("in", "B, C ,")).toEqual(["B", "C"]);
        expect(splitValues("between", "today-7, today")).toEqual(["today-7", "today"]);
        expect(splitValues("=", " today ")).toEqual(["today"]);
    });
    test("intervals read as people say them", () => {
        expect(every(15)).toBe("15 min");
        expect(every(180)).toBe("3 h");
        expect(every(1440)).toBe("1 day");
    });
    test("condition summary", () => {
        expect(
            describeAutomation({ measure: "sum", column: "dep_delay", filters: [], op: ">=", threshold: 5000, entityName: "Flight" }),
        ).toBe("sum of dep_delay >= 5,000");
    });
});
