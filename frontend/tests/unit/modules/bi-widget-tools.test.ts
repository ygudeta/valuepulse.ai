import { describe, test, expect } from "vitest";
import {
    chartShape,
    isGridChart,
    cloneChartDataset,
    cloneChartView,
    stashTable,
    chartTableFromView,
    radarFromDataset,
    sankeySource,
    stashOutgoing,
    restoreIncoming,
    materializeIncoming,
    prepareChartView,
    flushWidgetHtml,
    widgetHtmlMarkup,
} from "@modules/bi/BIWidgetTools";

const gridDataset = {
    dimensions: [{ name: "Category" }, { name: "A" }, { name: "B" }],
    source: [
        ["Row1", 10, 20],
        ["Row2", 30, 40],
    ],
};

const gridView = {
    type: "bar" as const,
    dataset: gridDataset,
    tree: [],
    graph: { nodes: [], links: [], categories: [] },
};

const widgetShell = (): VPTypeBI.WidgetCompound =>
    ({
        type: "bar",
        option: {},
        view: cloneChartView(gridView),
        _temp: { stash: {} },
    }) as unknown as VPTypeBI.WidgetCompound;

describe("BIWidgetTools chart shape", () => {
    test("isGridChart detects category x metrics layout", () => {
        expect(isGridChart(gridDataset)).toBe(true);
        expect(isGridChart({ dimensions: [{ name: "Only" }], source: [[1]] })).toBe(false);
    });

    test("chartShape classifies chart families", () => {
        expect(chartShape("bar")).toBe("grid");
        expect(chartShape("tree")).toBe("tree");
        expect(chartShape("graph")).toBe("graph");
        expect(chartShape("gauge")).toBe("scalar");
        expect(chartShape(undefined)).toBe("other");
    });
});

describe("BIWidgetTools cloning", () => {
    test("cloneChartDataset deep clones dimensions and source", () => {
        const clone = cloneChartDataset(gridDataset);
        expect(clone).toEqual(gridDataset);
        expect(clone).not.toBe(gridDataset);
        expect(clone.source).not.toBe(gridDataset.source);
    });

    test("cloneChartView preserves chart type", () => {
        const clone = cloneChartView(gridView);
        expect(clone.type).toBe("bar");
        expect(clone.dataset?.source).toEqual(gridDataset.source);
    });

    test("stashTable clones tabular option", () => {
        const table = stashTable({
            columns: ["id", "name"],
            rows: [["1", "Alpha"]],
        });
        expect(table?.rows).toEqual([["1", "Alpha"]]);
        expect(table?.columns).toEqual(["id", "name"]);
    });
});

describe("BIWidgetTools bridges", () => {
    test("chartTableFromView exports grid columns and rows", () => {
        const table = chartTableFromView(gridView, "bar");
        expect(table.columns).toEqual(["Category", "A", "B"]);
        expect(table.rows).toHaveLength(2);
    });

    test("sankeySource removes cycles and self-links", () => {
        const rows = sankeySource([
            ["A", "B", 1],
            ["B", "C", 2],
            ["C", "A", 3],
            ["A", "A", 4],
        ]);
        expect(rows).toEqual([
            ["A", "B", 1],
            ["B", "C", 2],
        ]);
    });

    test("radarFromDataset pivots grid data for radar charts", () => {
        const radar = radarFromDataset(gridDataset, "bar");
        expect(radar.dimensions.length).toBeGreaterThan(1);
        expect(radar.source.length).toBeGreaterThan(0);
    });
});

describe("BIWidgetTools widget stash lifecycle", () => {
    test("stashOutgoing and restoreIncoming preserve chart view", () => {
        const widget = widgetShell();
        stashOutgoing(widget, "line");
        widget.view = undefined;

        expect(restoreIncoming(widget, "line")).toBe(true);
        expect(widget.view?.type).toBe("line");
        expect(widget.view?.dataset?.source).toHaveLength(2);
    });

    test("materializeIncoming converts bar stash to table widget", () => {
        const widget = widgetShell();
        stashOutgoing(widget, "bar");

        materializeIncoming(widget, "table", "bar", {
            table: { columns: [], rows: [] },
            kpi: { value: 0 },
            html: { value: "" },
            map: { static: [] },
        });

        expect((widget as VPTypeBI.WidgetTable).option.columns).toEqual(["Category", "A", "B"]);
    });

    test("prepareChartView deduplicates sankey links", () => {
        const widget = widgetShell();
        widget.type = "sankey";
        widget.view = {
            ...gridView,
            type: "sankey",
            dataset: {
                dimensions: [{ name: "from" }, { name: "to" }, { name: "value" }],
                source: [
                    ["A", "B", 1],
                    ["B", "A", 2],
                ],
            },
        };

        prepareChartView(widget);
        expect(widget.view?.dataset?.source).toEqual([["A", "B", 1]]);
    });
});

describe("BIWidgetTools html helpers", () => {
    test("flushWidgetHtml persists option value", () => {
        const widget = {
            type: "html",
            option: { value: "<p>Stored</p>" },
            _temp: {},
        } as unknown as VPTypeBI.WidgetCompound;

        expect(flushWidgetHtml(widget)).toBe("<p>Stored</p>");
        expect((widget.option as VPTypeBI.WidgetHTML["option"]).value).toBe("<p>Stored</p>");
    });

    test("widgetHtmlMarkup reads stored html by default", () => {
        const widget = {
            type: "html",
            option: { value: "<b>Hello</b>" },
            _temp: {},
        } as unknown as VPTypeBI.WidgetCompound;
        expect(widgetHtmlMarkup(widget)).toBe("<b>Hello</b>");
    });
});
