import { describe, expect, it } from "vitest";
import m from "mithril";
import { ResponseChunks } from "@modules/aichats/ResponseChunks";

const IMG = "<img src=x onerror=window.__xss=1>";
const BOLD = "<b>bold</b>";

const draw = (columns: string[], rows: string[][]) => {
    const root = document.createElement("div");
    m.render(root, m(ResponseChunks, { chunks: [{ type: "table", data: { columns, rows, limit: rows.length } } as any] }));
    return root;
};

describe("answer table: warehouse values are plain text", () => {
    it("shows a markup cell and a markup column name as literal text, never as elements", () => {
        const root = draw(["region", BOLD], [[IMG, "1,234.50"]]);
        const table = root.querySelector("table")!;
        expect(table.querySelector("img")).toBeNull();
        expect(table.querySelector("b")).toBeNull();
        expect(table.querySelector("th:nth-child(2)")!.textContent).toBe(BOLD);
        expect(table.querySelector("td")!.textContent).toBe(IMG);
        expect((window as any).__xss).toBeUndefined();
    });

    it("does not encode the text a second time", () => {
        const root = draw(["a"], [["x < y & z"]]);
        const text = root.querySelector("td")!.textContent!;
        expect(text).toBe("x < y & z");
        expect(text).not.toContain("&amp;");
        expect(text).not.toContain("&lt;");
    });

    it("keeps formatted numbers and dates as they are", () => {
        const root = draw(["day", "revenue"], [["2025-01-31", "1,234.50"]]);
        const cells = [...root.querySelectorAll("td")].map((td) => td.textContent);
        expect(cells).toEqual(["2025-01-31", "1,234.50"]);
    });
});
