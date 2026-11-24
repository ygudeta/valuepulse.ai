import { describe, test, expect } from "vitest";
import { addPage, filtersOnPage, pageOf, removePage, resolvePage, widgetsOnPage } from "@modules/bi/BIBoardPages";

const board = () =>
    ({
        pages: [
            { id: "ops", name: "Flight Operations" },
            { id: "crew", name: "Crew & Disruptions" },
        ],
        widgets: [
            { id: "a", name: "Total Flights" }, // no page = first page
            { id: "b", name: "On-Time Rate", page: "ops" },
            { id: "c", name: "Crew Members", page: "crew" },
            { id: "d", name: "Orphan", page: "deleted-page" }, // unknown page = first page
        ],
    }) as any;

describe("dashboard pages", () => {
    test("a widget without a known page is on the first page", () => {
        const b = board();
        expect(widgetsOnPage(b, "ops").map((w: any) => w.id)).toEqual(["a", "b", "d"]);
        expect(widgetsOnPage(b, "crew").map((w: any) => w.id)).toEqual(["c"]);
        expect(pageOf(b, b.widgets[3])).toBe("ops");
        expect(resolvePage(b, "nope")).toBe("ops");
    });

    test("a single-page board shows everything and has no page", () => {
        const b = { widgets: [{ id: "a" }, { id: "b" }] } as any;
        expect(widgetsOnPage(b, undefined).length).toBe(2);
        expect(resolvePage(b, "x")).toBeUndefined();
    });

    test("adding a page to a single-page board keeps its widgets on Overview", () => {
        const b = { widgets: [{ id: "a" }] } as any;
        const id = addPage(b);
        expect(b.pages.map((p: any) => p.name)).toEqual(["Overview", "Page 2"]);
        expect(widgetsOnPage(b, b.pages[0].id).map((w: any) => w.id)).toEqual(["a"]);
        expect(widgetsOnPage(b, id)).toEqual([]);
        expect(addPage(b, "Page 2")).toBe("page-2-2");
    });

    test("deleting a page removes its widgets; back to one page means no tabs", () => {
        const b = board();
        expect(removePage(b, "crew")).toEqual(["c"]);
        expect(b.pages).toEqual([]);
        expect(b.widgets.map((w: any) => w.id)).toEqual(["a", "b", "d"]);
        expect(b.widgets.every((w: any) => w.page === undefined)).toBe(true);
    });

    test("a page shows the all-pages filters, then its own; other pages' filters stay off", () => {
        const b = {
            ...board(),
            filters: [
                { id: "date", label: "Flight Date", type: "range", mode: "date" },
                { id: "base", label: "Crew Base", type: "select", options: [], page: "crew" },
                { id: "airport", label: "Airport", type: "select", options: [] },
                { id: "gone", label: "Old", type: "select", options: [], page: "deleted" },
            ],
        } as any;
        expect(filtersOnPage(b, "ops").map((f: any) => f.id)).toEqual(["date", "airport"]);
        expect(filtersOnPage(b, "crew").map((f: any) => f.id)).toEqual(["date", "airport", "base"]);
    });

    test("deleting a page drops its filters; the last page's filters become board filters", () => {
        const b = {
            ...board(),
            filters: [
                { id: "date", type: "range", page: undefined },
                { id: "base", type: "select", page: "crew" },
                { id: "route", type: "select", page: "ops" },
            ],
        } as any;
        removePage(b, "crew");
        expect(b.filters.map((f: any) => [f.id, f.page])).toEqual([
            ["date", undefined],
            ["route", undefined],
        ]);
    });
});
