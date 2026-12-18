import m from "mithril";
import { describe, test, expect, afterEach, vi } from "vitest";
import { flushRedraw } from "../../helpers/render";
import { ResponseChunks } from "@modules/aichats/ResponseChunks";
import { TRACE_SHOW_EVENT } from "@modules/aichats/TraceableNumber";

// the code editor does not run in the test DOM; only the tab switching is under test
vi.mock("@elements/SyntaxHighlighter", () => ({ SyntaxHighlighter: { view: () => null } }));

const card = (id: string) => ({
    id,
    type: "tabs",
    title: id,
    names: ["Table", "SQL"],
    data: [
        { id: `${id}-t`, type: "table", data: { columns: ["n"], rows: [["1"]] } },
        { id: `${id}-s`, type: "sql", data: "SELECT 1" },
    ],
});

describe("View SQL from a number's popover", () => {
    let root: HTMLElement | undefined;
    afterEach(() => {
        if (!root) return;
        m.mount(root, null);
        root.remove();
    });

    // mounted in the page (not only rendered): the card listens on the document and redraws itself
    const mount = async (chunks: Array<unknown>) => {
        const host = document.createElement("div");
        root = host;
        document.body.appendChild(host);
        m.mount(host, { view: () => m(ResponseChunks as any, { chunks }) });
        await flushRedraw();
        return host;
    };
    const active = () => [...root!.querySelectorAll("[data-chunk-tabs]")].map((c) => c.querySelector("nav button[aria-pressed='true']")?.textContent?.trim());
    const show = async (from: Element) => {
        from.dispatchEvent(new CustomEvent(TRACE_SHOW_EVENT, { bubbles: true, detail: { view: "sql" } }));
        await flushRedraw();
    };

    test("switches the tab of the card that holds the number, not the first card", async () => {
        const host = await mount([card("one"), card("two")]);
        expect(active()).toEqual(["Table", "Table"]);
        await show(host.querySelectorAll("[data-chunk-tabs] ul")[1]);
        expect(active()).toEqual(["Table", "SQL"]);
    });

    test("a number in the summary text answers for the first card", async () => {
        const host = await mount([{ id: "h", type: "html", data: "<p>x</p>" }, card("one"), card("two")]);
        await show(host.querySelector("p")!);
        expect(active()).toEqual(["SQL", "Table"]);
    });
});
