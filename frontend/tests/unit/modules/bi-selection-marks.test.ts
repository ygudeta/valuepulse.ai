import { readFileSync } from "fs";
import { resolve } from "path";
import { describe, expect, it } from "vitest";
import {
    DIM_OPACITY,
    linkFor,
    markAction,
    marksReachable,
    resolvePick,
    selectedRows,
    unmappedNote,
    withMarkSelection,
    type MarkPick,
    type WidgetSelection,
} from "@modules/bi/biSelection";

// The Formula 1 board: one Season filter (races.year); constructors are not a board filter.
const board: any = {
    filters: [
        {
            id: "GF_Season",
            type: "select",
            label: "Season",
            options: [
                { id: "2015", label: "2015" },
                { id: "2016", label: "2016" },
            ],
        },
    ],
    globalFilterCandidates: [{ id: "GF_Season", semanticTarget: { columnName: "year" } }],
};
const constructors: any = {
    id: "w-cons",
    type: "scatter",
    queryTemplate: "SELECT ... {{GF_Season_ACTIVE}} ...",
    view: {
        dataset: {
            dimensions: [{ name: "j_constructors_name", displayName: "Constructors name" }, { name: "points" }],
            source: [
                ["Ferrari", 7934],
                ["McLaren", 5301],
            ],
        },
    },
};

describe("unmapped click note (A6)", () => {
    it("a click on a column with no board filter leaves 'Column: value' on the clicked widget", () => {
        const picks: Array<MarkPick> = [{ dimension: "j_constructors_name", displayName: "Constructors name", value: "Ferrari" }];
        const results = picks.map((p) => resolvePick(board, undefined, p, constructors));
        expect(unmappedNote(picks, results)).toBe("Constructors name: Ferrari");
    });
    it("a value the filter does not list names the filter", () => {
        const picks: Array<MarkPick> = [{ dimension: "races_race_year", value: "1888" }];
        const results = picks.map((p) => resolvePick(board, undefined, p));
        expect(unmappedNote(picks, results)).toBe("Season: 1888");
    });
    it("no note when the click maps to a board filter", () => {
        const picks: Array<MarkPick> = [{ dimension: "races_race_year", value: "2016" }];
        const results = picks.map((p) => resolvePick(board, undefined, p));
        expect(unmappedNote(picks, results)).toBeNull();
    });
});

describe("keyboard marks on every chart (A12)", () => {
    it("charts that filter, go to a page or open a link list their marks; Off does not", () => {
        expect(marksReachable({})).toBe(true);
        expect(marksReachable({ display: { action: { type: "filter" } } })).toBe(true);
        expect(marksReachable({ display: { action: { type: "page", page: "p2" } } })).toBe(true);
        // the board's "Top 10 Constructors" bar chart is set to Open link: it was left without a strip before
        expect(
            marksReachable({ display: { action: { type: "url", url: "https://www.google.com/search?q={value}" } } }),
        ).toBe(true);
        expect(marksReachable({ display: { action: { type: "none" } } })).toBe(false);
    });
    it("the action a mark runs follows the widget's setting (unknown settings do nothing)", () => {
        expect(markAction(undefined)).toBe("filter");
        expect(markAction({ display: { action: { type: "url" } } })).toBe("url");
        expect(markAction({ display: { action: { type: "page" } } })).toBe("page");
        expect(markAction({ display: { action: { type: "something" } } })).toBe("none");
    });
    it("Open link puts the clicked value in the link and refuses non-web links", () => {
        const w = { display: { action: { type: "url", url: "https://example.com/search?q={value}+F1" } } };
        expect(linkFor(w, "Red Bull")).toBe("https://example.com/search?q=Red%20Bull+F1");
        expect(linkFor({ display: { action: { type: "url", url: "javascript:alert({value})" } } }, "x")).toBeNull();
        expect(linkFor(w, "")).toBeNull();
    });
    it("the strip floats inside the chart area (not over the footer) with a strong focus ring", () => {
        const css = readFileSync(resolve(__dirname, "../../../src/styles/bi.css"), "utf8");
        const strip = css.slice(css.indexOf("[data-mark-strip] {"), css.indexOf("[data-widget-note] {"));
        expect(css).toMatch(/\[data-widget-content\]:has\(> \[data-mark-strip\]\)\s*\{\s*@apply vp:relative;/);
        expect(strip).toMatch(/&:focus-within \{[^}]*vp:top-0/);
        expect(strip).not.toMatch(/vp:static/);
        expect(strip).toMatch(/&:focus,\s*&:focus-visible \{[^}]*outline: 3px solid var\(--color-primary\)/);
    });
});

describe("chart dimming (A2)", () => {
    const selection: WidgetSelection = [{ dimension: "season", label: "Season", values: new Set(["2016"]) }];
    const option = (type: string, extra: any = {}) => ({
        dataset: [
            {
                dimensions: [{ name: "season" }, { name: "points" }],
                source: [
                    [2015, 10],
                    [2016, 20],
                    [2017, 30],
                ],
            },
        ],
        series: [{ type, ...extra }],
    });

    it("finds the selected rows", () => {
        expect(selectedRows(option("bar"), selection)).toEqual([1]);
    });
    it("bars, points and slices fade; the selected mark is full strength with an outline", () => {
        for (const type of ["bar", "scatter", "pie"]) {
            const s = withMarkSelection(option(type), selection).series[0];
            expect(s.itemStyle.opacity).toBe(DIM_OPACITY);
            expect(s.select.itemStyle).toMatchObject({ opacity: 1, borderWidth: 2 });
            expect(s.selectedMode).toBe("multiple");
        }
    });
    it("a line fades its stroke, points and area, and rings the picked point at full strength", () => {
        const s = withMarkSelection(option("line", { areaStyle: {} }), selection).series[0];
        expect(s.lineStyle.opacity).toBe(DIM_OPACITY);
        expect(s.itemStyle.opacity).toBe(DIM_OPACITY);
        expect(s.areaStyle.opacity).toBeLessThan(DIM_OPACITY);
        expect(s.markPoint.data).toEqual([{ coord: [2016, 20] }]);
        expect(s.markPoint.itemStyle.opacity).toBe(1);
    });
    it("nothing selected: the chart is drawn as saved", () => {
        const o = option("line");
        expect(withMarkSelection(o, []).series[0]).toEqual({ type: "line" });
    });
});
