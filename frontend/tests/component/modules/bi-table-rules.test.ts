import { describe, expect, test } from "vitest";
import fs from "fs";
import path from "path";
import m from "mithril";
import { tableCell } from "@modules/bi/tableRules";
import { chartRules } from "@core/chartDisplay";
import { BIRulesPanel, ruleMeasures } from "@modules/bi/BIRulesPanel";
import { tablesToFill } from "@modules/bi/biLive";

/** A26: tables get the Targets and rules panel, cell rules, data bars and colour scales (A6). */
const columns = ["driver", "points", "wins"],
    rows = [
        ["Hamilton", 2510, 60],
        ["Vettel", 2343, 46],
        ["Alonso", 1842, 32],
        ["Unknown", null, 0],
    ];
const table = (display: any = {}): any => ({ id: "t1", type: "table", query: "select 1", option: { columns, rows }, display });

describe("table cells", () => {
    test("a rule on a measure column colours the cell and shows its icon, text and a spoken sentence", () => {
        const display = { rules: [{ id: "r1", measure: "points", op: "below", value: 2000, tone: "bad", label: "Low" }] };
        const hit = tableCell(display as any, columns, rows, 2, 1, "1,842");
        expect(hit.attrs["data-tone"]).toBe("bad");
        expect(hit.attrs["data-rule"]).toBe("r1");
        const root = document.createElement("table");
        m.render(root, m("tr", m("td", hit.attrs, hit.content)));
        expect(root.querySelector("[data-rule-chip] [data-rule-icon]")?.textContent).toBeTruthy();
        expect(root.querySelector("[data-rule-text]")?.textContent).toBe("Low");
        expect(root.querySelector(".vp\\:sr-only")?.textContent).toMatch(/points/i);
        // a cell outside the rule stays plain
        expect(tableCell(display as any, columns, rows, 0, 1, "2,510")).toEqual({ attrs: {}, content: "2,510" });
    });
    test("the spoken sentence reads the cell as shown and the threshold as a number, also when the board passes a vnode", () => {
        const display = { rules: [{ id: "r1", measure: "points", op: "below", value: 2000, tone: "bad", label: "Low" }] };
        const spoken = (shown: any) => {
            const root = document.createElement("table");
            m.render(root, m("tr", m("td", tableCell(display as any, columns, rows, 2, 1, shown).content)));
            return root.querySelector(".vp\\:sr-only")?.textContent ?? "";
        };
        // the board shows a measure as a clickable number (a vnode), not a string
        const asVnode = m("span", { "data-widget-number": "" }, "1,842");
        expect(spoken(asVnode)).not.toMatch(/object/);
        expect(spoken(asVnode)).toBe(", points 1,842, below 2,000");
        expect(spoken("1,842")).toBe(", points 1,842, below 2,000");
    });
    test("data bars and colour scale are set per column and scale between the column's min and max", () => {
        const display = { cellStyle: { points: "bars", wins: "scale" } };
        const top = tableCell(display as any, columns, rows, 0, 1, "2,510"),
            low = tableCell(display as any, columns, rows, 2, 1, "1,842");
        expect(top.attrs["data-cell-bars"]).toBe("");
        expect(top.attrs.style).toBe("--vp-share:100%");
        expect(low.attrs.style).toMatch(/^--vp-share:\d+%$/);
        const wins = tableCell(display as any, columns, rows, 3, 2, "0");
        expect(wins.attrs["data-cell-scale"]).toBe("");
        expect(wins.attrs.style).toBe("--vp-share-n:0.00");
        // the text column and a missing value are never styled
        expect(tableCell(display as any, columns, rows, 0, 0, "Hamilton").attrs).toEqual({});
        expect(tableCell(display as any, columns, rows, 3, 1, "").attrs).toEqual({});
    });
});

describe("Targets and rules panel on a table", () => {
    test("the measures are the table's numeric columns, never the first (label) column", () => {
        expect(ruleMeasures(table())).toEqual(["points", "wins"]);
        // a table the editor has not loaded yet has no columns to offer
        expect(ruleMeasures({ type: "table", option: { columns: [], rows: [] } } as any)).toEqual([]);
    });
    test("each numeric column offers Plain, Data bars and Colour scale, and a colour rule can be added", () => {
        const w = table(),
            sets: Array<[string, any]> = [],
            root = document.createElement("div");
        m.render(root, m(BIRulesPanel, { widget: w, display: w.display, set: (k: any, v: any) => sets.push([k, v]) }));
        const styles = root.querySelectorAll<HTMLElement>("[data-cell-style]");
        expect([...styles].map((x) => x.dataset.cellStyle)).toEqual(["points", "wins"]);
        expect([...styles[0]!.querySelectorAll("option")].map((o) => o.value)).toEqual(["", "bars", "scale"]);
        const select = styles[0]!.querySelector("select")!;
        select.value = "bars";
        select.dispatchEvent(new Event("change"));
        expect(sets).toContainEqual(["cellStyle", { points: "bars" }]);
        expect(root.querySelector("[data-rule-add]")).not.toBeNull();
        // the target-from-measure picker is for charts only
        expect(root.querySelector("[data-goal-measure]")).toBeNull();
    });
});

describe("board editor: tables without rows", () => {
    test("only live tables with no rows are fetched", () => {
        const widgets = [
            { id: "a", type: "table", query: "q", option: { columns: [], rows: [] } },
            { id: "b", type: "table", query: "q", option: { columns: ["x"], rows: [["1"]] } },
            { id: "c", type: "table", option: {} },
            { id: "d", type: "bar", query: "q", option: {} },
            { id: "e", type: "table", queryTemplate: "q" },
        ];
        expect(tablesToFill(widgets).map((w) => w.id)).toEqual(["a", "e"]);
        expect(tablesToFill(undefined)).toEqual([]);
    });
});

describe("rule legend layout", () => {
    const css = fs.readFileSync(path.resolve(__dirname, "../../../src/styles/bi.css"), "utf8");
    test("a chart with a rule legend shrinks so the legend sits on its own line above the status line", () => {
        expect(css).toMatch(/\[data-widget-content\]:has\(> \[data-rule-legend\]\)\s*\{[^}]*flex-direction:\s*column/);
        expect(css).toMatch(/\[data-story-canvas\]:has\(> \[data-rule-legend\]\)\s*\{[^}]*flex-direction:\s*column/);
    });
});

describe("sentence note", () => {
    test("the explanation and Undo show only on the widget the sentence was about", async () => {
        const { applySentence, said } = await import("@modules/bi/BIRulesPanel");
        const chart = table(),
            other = { ...table(), id: "t2" };
        expect(applySentence(chart, "mark points below 2000 in red", (r) => (chart.display.rules = r))).toBe(true);
        const render = (w: any) => {
            const root = document.createElement("div");
            m.render(root, m(BIRulesPanel, { widget: w, display: w.display, set: () => {} }));
            return root;
        };
        expect(render(chart).querySelector("[data-rule-explain]")).not.toBeNull();
        expect(render(other).querySelector("[data-rule-explain]")).toBeNull();
        said.undo?.();
        expect(chart.display.rules).toEqual([]);
    });
});

describe("board editor: fetched table rows are never saved", () => {
    /** the board's save copy, built the way BIBoardUpsert builds it (without _temp, rows the editor fetched put back) */
    const savedJson = async (board: any) => {
        const { $U } = await import("@core/utilities");
        const { stripFetchedRows } = await import("@modules/bi/biLive");
        return JSON.stringify(
            $U.object.deepCleanClone(board, ["_temp"], (cloned: any) => {
                cloned.widgets = board.widgets.map((w: any) =>
                    $U.object.deepCleanClone(w, ["_temp", "owner", "created"], (c: any) => stripFetchedRows(w, c)),
                );
            }),
        );
    };
    // stands in for the live fetch (Arrow into DuckDB): a table gets its rows, as biLive's apply does
    const fakeLoad = async (b: any) => {
        for (const w of b.widgets) w.option = { ...(w.option ?? {}), columns: ["driver", "points"], rows: [["Hamilton", 2510]] };
        return { widgets: 1, live: 1, ms: 1, rows: 1, bytes: 1 };
    };

    test("a board saved after the editor filled its live table stores the query only, as before", async () => {
        const { fillTables, storedOption } = await import("@modules/bi/biLive");
        const live = { id: "t1", type: "table", query: "select driver, points", option: { columns: [], rows: [] }, display: {} as any },
            pasted = { id: "t2", type: "table", option: { columns: ["a"], rows: [["typed by hand"]] } },
            board = { id: "b1", widgets: [live, pasted] };
        await fillTables("b1", tablesToFill(board.widgets), fakeLoad as any);
        expect(live.option.rows).toEqual([["Hamilton", 2510]]); // the canvas and the panel have the rows
        // a display change after the fill is still saved
        live.display.cellStyle = { points: "bars" };
        const saved = JSON.parse(await savedJson(board));
        expect(saved.widgets[0].option).toEqual({ columns: [], rows: [] });
        expect(JSON.stringify(saved)).not.toContain("Hamilton");
        expect(saved.widgets[0].display.cellStyle).toEqual({ points: "bars" });
        expect(saved.widgets[0].query).toBe("select driver, points");
        // a static table keeps the rows it was saved with
        expect(saved.widgets[1].option.rows).toEqual([["typed by hand"]]);
        // a table the editor did not fill (or one re-queried since) saves its own option
        expect(storedOption(pasted)).toBe(pasted.option);
        const requeried = { ...live, option: { columns: ["x"], rows: [["new"]] } };
        expect(storedOption(requeried)).toBe(requeried.option);
    });

    test("a live table saved with no option at all is saved without one again", async () => {
        const { fillTables } = await import("@modules/bi/biLive");
        const live: any = { id: "t3", type: "table", queryTemplate: "q" },
            board = { id: "b1", widgets: [live] };
        await fillTables("b1", [live], fakeLoad as any);
        expect(live.option.rows.length).toBe(1);
        expect(JSON.parse(await savedJson(board)).widgets[0].option).toBeUndefined();
    });
});

describe("the same rule twice on a chart", () => {
    test("counts once: the legend never lists the copy again with 0 marks", () => {
        const dataset = {
            dimensions: [{ name: "team" }, { name: "points", displayName: "Points" }],
            source: [["A", 500], ["B", 1500], ["C", 900]],
        };
        const below = { measure: "points", op: "below", value: 1000, tone: "bad", icon: "cross", label: "Below" };
        const { out, find } = chartRules(dataset, { rules: [{ id: "r1", ...below }, { id: "r2", ...below }] } as any);
        expect(out.length).toBe(1);
        expect(out[0].rows).toEqual([0, 2]);
        expect(find(1, 0)?.id).toBe("r1");
        // a different threshold is a different rule
        expect(chartRules(dataset, { rules: [{ id: "r1", ...below }, { id: "r3", ...below, value: 600 }] } as any).out.length).toBe(2);
    });
});
