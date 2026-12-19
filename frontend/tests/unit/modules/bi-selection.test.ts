import { describe, expect, it } from "vitest";
import {
    applyPicks,
    clickFilters,
    isResolved,
    liveMarks,
    nextValues,
    notFilteredBy,
    resolvePick,
    rowSelected,
    selectionOf,
    skippedFor,
    widgetTakesFilter,
    widgetUsesColumn,
} from "@modules/bi/biSelection";
import { toFilterBody } from "@modules/bi/BIWidgetsFilter";

const board: any = {
    filters: [
        {
            id: "f-country",
            type: "select",
            label: "Country",
            options: [
                { id: "uk", label: "UK" },
                { id: "fr", label: "France" },
                { id: "de", label: "Germany" },
            ],
        },
        {
            id: "f-year",
            type: "select",
            label: "Year",
            options: [
                { id: "2020", label: "2020" },
                { id: "2021", label: "2021" },
            ],
        },
    ],
    globalFilterCandidates: [{ id: "f-country", semanticTarget: { columnName: "country_name" } }],
};

const resolved = (dimension: string, value: string) => {
    const r = resolvePick(board, undefined, { dimension, value });
    if (!isResolved(r)) throw new Error("not resolved");
    return r;
};

describe("nextValues", () => {
    it("plain click replaces the selection", () => {
        expect(nextValues(["uk"], "fr", false)).toEqual(["fr"]);
        expect(nextValues([], "fr", false)).toEqual(["fr"]);
    });
    it("plain click on the only selected value clears it", () => {
        expect(nextValues(["uk"], "uk", false)).toEqual([]);
    });
    it("plain click on one of several selected values keeps only it", () => {
        expect(nextValues(["uk", "fr"], "uk", false)).toEqual(["uk"]);
    });
    it("ctrl/cmd click adds, then removes", () => {
        expect(nextValues(["uk"], "fr", true)).toEqual(["uk", "fr"]);
        expect(nextValues(["uk", "fr"], "uk", true)).toEqual(["fr"]);
    });
});

describe("resolvePick", () => {
    it("maps a column to a board filter by its candidate column, then by label", () => {
        expect(resolved("country_name", "UK").filter.id).toBe("f-country");
        expect(resolved("Year", "2021").option.id).toBe("2021");
    });
    it("matches the value by id or label", () => {
        expect(resolved("Country", "France").option.id).toBe("fr");
    });
    it("says when there is no filter or no such value", () => {
        expect(resolvePick(board, undefined, { dimension: "driver", value: "x" })).toMatchObject({ missing: "filter" });
        expect(resolvePick(board, undefined, { dimension: "Country", value: "Spain" })).toMatchObject({
            missing: "value",
            name: "Country",
        });
    });
});

describe("resolvePick on a widget's own column names", () => {
    const sqlBoard: any = {
        filters: [{ id: "GF_Season", type: "select", label: "Season", options: [{ id: "2016", label: "2016" }] }],
        globalFilterCandidates: [{ id: "GF_Season", semanticTarget: { columnName: "year" } }],
    };
    const widget = { queryTemplate: "WHERE ({{GF_Season_ACTIVE}} = 0 OR y IN ({{GF_Season_VALUES}}))" };
    it("a column named after its table (races_race_year) maps to the filter on races.year", () => {
        const r = resolvePick(sqlBoard, undefined, { dimension: "races_race_year", value: "2016" }, widget);
        expect(isResolved(r) && r.filter.id).toBe("GF_Season");
    });
    it("a widget whose query has no placeholder for the filter cannot map to it", () => {
        const r = resolvePick(sqlBoard, undefined, { dimension: "races_race_year", value: "2016" }, { queryTemplate: "select 1" });
        expect(r).toMatchObject({ missing: "filter" });
    });
    it("a number column only maps to a filter named exactly like it (a measure never filters by accident)", () => {
        expect(resolvePick(sqlBoard, undefined, { dimension: "races_held_per_season", value: "2016", exact: true }, widget)).toMatchObject({
            missing: "filter",
        });
        const r = resolvePick(sqlBoard, undefined, { dimension: "season", value: "2016", exact: true }, widget);
        expect(isResolved(r)).toBe(true);
    });
    it("the saved query template tells which widgets take a filter", () => {
        expect(widgetTakesFilter(widget, "GF_Season")).toBe(true);
        expect(widgetTakesFilter({ queryTemplate: "select 1" }, "GF_Season")).toBe(false);
        const marks = { GF_Season: { widgetId: "w1", dimension: "races_race_year" } };
        const payload = { GF_Season: ["2016"] };
        expect(notFilteredBy(sqlBoard, marks, payload, { id: "w2", type: "bar", queryTemplate: "select 1" })).toEqual(["Season: 2016"]);
        expect(notFilteredBy(sqlBoard, marks, payload, { id: "w3", type: "bar", ...widget })).toEqual([]);
    });
});

describe("applyPicks", () => {
    it("builds the board filter payload the endpoint takes", () => {
        const payload: Record<string, any> = { "f-country": [], "f-year": [] };
        applyPicks(payload, [resolved("Country", "UK")], false);
        applyPicks(payload, [resolved("Country", "France")], true);
        expect(payload["f-country"]).toEqual(["uk", "fr"]);
        expect(toFilterBody(payload)).toEqual({ "f-country": ["uk", "fr"] });
    });
    it("a heatmap cell sets both columns and a second click on it clears both", () => {
        const payload: Record<string, any> = {};
        const cell = [resolved("Country", "UK"), resolved("Year", "2020")];
        expect(applyPicks(payload, cell, false)).toEqual(["f-country", "f-year"]);
        expect(payload).toEqual({ "f-country": ["uk"], "f-year": ["2020"] });
        applyPicks(payload, cell, false);
        expect(payload).toEqual({ "f-country": [], "f-year": [] });
    });
    it("ctrl click on a selected cell removes only that value", () => {
        const payload: Record<string, any> = { "f-country": ["uk", "fr"] };
        applyPicks(payload, [resolved("Country", "UK")], true);
        expect(payload["f-country"]).toEqual(["fr"]);
    });
});

describe("source widget and notes", () => {
    const marks = { "f-country": { widgetId: "w1", dimension: "Country" } };
    const payload = { "f-country": ["uk", "fr"] };
    it("tells which filters a widget is left out of", () => {
        expect(skippedFor(marks, "w1")).toEqual(["f-country"]);
        expect(skippedFor(marks, "w2")).toEqual([]);
    });
    it("forgets a mark whose values were cleared", () => {
        const live = liveMarks({ ...marks }, { "f-country": [] });
        expect(live).toEqual({});
    });
    it("lists the labels of what the source widget has selected", () => {
        const [sel] = selectionOf(board, marks, payload, "w1");
        expect(sel!.label).toBe("Country");
        expect(sel!.values.has("UK") && sel!.values.has("fr")).toBe(true);
        expect(selectionOf(board, marks, payload, "w2")).toEqual([]);
    });
    it("marks rows of the source widget as selected, others dim", () => {
        const sel = selectionOf(board, marks, payload, "w1");
        const cols = ["Country", "Races"];
        expect(rowSelected(sel, cols, ["UK", 10])).toBe(true);
        expect(rowSelected(sel, cols, ["Germany", 4])).toBe(false);
    });
    it("a widget without the column says it is not filtered", () => {
        const withColumn = { id: "w2", type: "bar", view: { dataset: { dimensions: [{ name: "country" }] } } };
        const inQuery = { id: "w3", type: "kpi", query: "SELECT count(*) FROM races WHERE country = 'x'" };
        const without = { id: "w4", type: "bar", view: { dataset: { dimensions: [{ name: "driver" }] } }, query: "select driver from drivers" };
        expect(widgetUsesColumn(withColumn, "Country")).toBe(true);
        expect(widgetUsesColumn(inQuery, "Country")).toBe(true);
        expect(notFilteredBy(board, marks, payload, withColumn)).toEqual([]);
        expect(notFilteredBy(board, marks, payload, without)).toEqual(["Country: UK, France"]);
        expect(notFilteredBy(board, marks, payload, { id: "w5", type: "html" })).toEqual([]);
        expect(notFilteredBy(board, marks, payload, { id: "w1", type: "bar", view: { dataset: {} }, query: "q" })).toEqual([]);
        expect(notFilteredBy(board, marks, { "f-country": [] }, without)).toEqual([]);
    });
});

describe("click setting", () => {
    it("filters by default and for boards saved with no setting", () => {
        expect(clickFilters({})).toBe(true);
        expect(clickFilters({ display: { action: null } })).toBe(true);
        expect(clickFilters({ display: { action: { type: "filter" } } })).toBe(true);
    });
    it("page, link and off keep their own behaviour", () => {
        for (const type of ["page", "url", "none"]) expect(clickFilters({ display: { action: { type } } })).toBe(false);
    });
});
