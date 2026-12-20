import m from "mithril";
import { describe, test, expect, vi } from "vitest";

const loaded = vi.fn();
vi.mock("@elements/ChartBoard", () => {
    loaded();
    return { ChartBoard: { view: (v: any) => m("figure", { "data-chart": v.attrs.name }, "chart") } };
});

const flush = () => new Promise((r) => setTimeout(r, 0));

describe("heavy parts load where they are used", () => {
    test("the chart component is not loaded until a chart is first shown, and shows a labelled placeholder meanwhile", async () => {
        const { ChartBoard } = await import("@elements/lazyViews");
        expect(loaded).not.toHaveBeenCalled(); // importing the screen's code did not load the chart code

        const root = document.createElement("div");
        vi.spyOn(m, "redraw").mockImplementation((() => m.render(root, m(ChartBoard as any, { name: "sales" }))) as any);
        m.render(root, m(ChartBoard as any, { name: "sales" }));
        expect(root.querySelector("[role=status][aria-busy=true]")).not.toBeNull();

        await flush();
        await flush();
        expect(loaded).toHaveBeenCalledTimes(1);
        expect(root.querySelector("figure[data-chart=sales]")).not.toBeNull();
        expect(root.querySelector("[role=status]")).toBeNull();
        vi.restoreAllMocks();
    });

    test("the app's first script does not name the code editor, charts, rich-text editor or grid", async () => {
        const { readFileSync } = await import("node:fs");
        const { resolve } = await import("node:path");
        const first = ["core/app.ts", "core/utilities.ts", "core/monacoHost.ts"].map((f) => readFileSync(resolve(__dirname, "../../../src", f), "utf8")).join("\n");
        for (const heavy of ["monaco-editor", "monaco-sql-languages", "echarts", "@tiptap", "gridstack", "@excalidraw"]) {
            expect(first, heavy).not.toMatch(new RegExp(`^import (?!type)[^\\n]*from "${heavy}`, "m"));
        }
    });
});
