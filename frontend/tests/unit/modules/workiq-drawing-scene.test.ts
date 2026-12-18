import { describe, expect, it } from "vitest";
import {
    blockedDialog,
    cleanElements,
    cleanFiles,
    keepLayout,
    safeMermaid,
    withHandDrawn,
} from "../../../src/modules/workiq/drawingScene";

const box = (id: string, x: number, y: number, text: string) => ({
    id,
    type: "rectangle",
    x,
    y,
    width: 100,
    height: 50,
    label: { text },
});
const stored = (id: string, x: number, y: number, extra: object = {}) => ({
    id,
    type: "rectangle",
    x,
    y,
    width: 100,
    height: 50,
    ...extra,
});

describe("redrawn Mermaid keeps the layout people set", () => {
    const skeleton = [
        box("A", 0, 0, "CEO"),
        box("B", 0, 100, "Agent registry"),
        box("C", 0, 200, "Audit"),
        { id: "A_B", type: "arrow", x: 50, y: 50, points: [[0, 0], [0, 50]], start: { id: "A" }, end: { id: "B" } },
    ];
    const previous = [stored("A", 0, 0), stored("B", 400, 100, { backgroundColor: "#ffec99" })];

    it("leaves a moved box where it was put, with its colour", () => {
        const b = keepLayout(skeleton, previous).find((e) => e.id == "B")!;
        expect([b.x, b.y, b.backgroundColor]).toEqual([400, 100, "#ffec99"]);
    });

    it("places a new box clear of the others and re-routes the moved arrow", () => {
        const out = keepLayout(skeleton, previous);
        const c = out.find((e) => e.id == "C")!;
        for (const other of out.filter((e) => e.type == "rectangle" && e.id != "C"))
            expect(Math.abs(other.x - c.x) >= 100 || Math.abs(other.y - c.y) >= 50).toBe(true);
        const arrow = out.find((e) => e.type == "arrow")!;
        expect(arrow.x + arrow.points[1][0]).toBeGreaterThan(300);
    });

    it("does not change a first drawing, and gives repeated arrows their own ids", () => {
        const twice = [...skeleton, { ...skeleton[3] }];
        const out = keepLayout(twice, []);
        expect(out.map((e) => e.id)).toEqual(["A", "B", "C", "A_B", "A_B_2"]);
        expect(out[1]).toMatchObject({ x: 0, y: 100 });
    });

    it("keeps what was drawn by hand and drops redrawn boxes that are gone", () => {
        const before = [
            stored("A", 0, 0, { customData: { mermaid: true } }),
            stored("gone", 0, 300, { customData: { mermaid: true } }),
            stored("note", 500, 500),
            { id: "mine", type: "arrow", startBinding: { elementId: "A" }, endBinding: { elementId: "gone" } },
        ];
        const out = withHandDrawn([stored("A", 0, 0)], before);
        expect(out.map((e) => e.id)).toEqual(["A", "note", "mine"]);
        const mine = out.find((e) => e.id == "mine")!;
        expect(mine.endBinding).toBeNull();
        expect(out[0].boundElements).toEqual([{ id: "mine", type: "arrow" }]);
    });
});

describe("nothing in a drawing reaches another host", () => {
    it("drops links, embedded pages and remote pictures", () => {
        const out = cleanElements([
            { id: "1", type: "rectangle", link: "https://example.com" },
            { id: "2", type: "embeddable" },
            { id: "3", type: "iframe" },
        ]);
        expect(out).toEqual([{ id: "1", type: "rectangle", link: null }]);
        expect(Object.keys(cleanFiles({ a: { dataURL: "data:image/png;base64,AA" }, b: { dataURL: "https://x/y.png" } }))).toEqual(["a"]);
    });

    it("strips what Mermaid could fetch while it renders, and keeps the diagram", () => {
        const text = safeMermaid(
            '---\nconfig:\n  themeCSS: "x"\n---\n%%{init: {"themeCSS": "a{background:url(https://x)}"}}%%\nflowchart LR\n  A["<img src=https://x/p.png> CEO<br/>Office"] --> B@{ img: "https://x/q.png" }\n  click A "https://x"',
        );
        expect(text).not.toMatch(/themeCSS|<img|\bimg:|click |url\(/);
        expect(text).toContain("CEO<br/>Office");
        expect(safeMermaid("classDiagram\n  Animal <|-- Duck\n  class Shape\n  <<interface>> Shape")).toContain("<<interface>>");
    });

    it("removes media tags until none is left, also when removing one joins the halves of another", () => {
        const text = safeMermaid('flowchart LR\n  A["<scr<script>ipt>x</scr</script>ipt> <im<a>g src=https://x/p.png> <<i<img>mg>"] --> B');
        expect(text).not.toMatch(/<\/?(script|img|a)\b/i);
        expect(text).toContain("flowchart LR");
        expect(text).toContain("--> B");
    });

    it("closes the editor's help and other dialogs, which link to outside sites", () => {
        for (const name of ["help", "ttd", "imageExport", "jsonExport", "commandPalette"])
            expect(blockedDialog({ openDialog: { name } })).toBe(true);
        expect(blockedDialog({ openDialog: { name: "elementLinkSelector" } })).toBe(false);
        expect(blockedDialog({ openDialog: null })).toBe(false);
    });
});
