import m from "mithril";
import { describe, test, expect, afterEach, vi } from "vitest";
import { flushRedraw } from "../../helpers/render";
import { ResponseChunks } from "@modules/aichats/ResponseChunks";

vi.mock("@elements/SyntaxHighlighter", () => ({ SyntaxHighlighter: { view: () => null } }));

describe("answer KPI card without a computed comparison", () => {
    let root: HTMLElement | undefined;
    afterEach(() => {
        if (!root) return;
        m.mount(root, null);
        root.remove();
    });
    const mount = async (data: Array<unknown>) => {
        const host = document.createElement("div");
        root = host;
        document.body.appendChild(host);
        m.mount(host, { view: () => m(ResponseChunks as any, { chunks: [{ id: "k", type: "kpis", title: "Net revenue", data }] }) });
        await flushRedraw();
        return host;
    };

    test("a model trend word alone shows no good/bad change", async () => {
        const host = await mount([{ name: "Net revenue", value: 1200, trend: "up", sign: "positive" }]);
        expect(host.querySelector("[data-kpi-compare]")).toBeNull();
        expect(host.querySelector("[data-kpi-value]")!.textContent).toContain("1,2");
    });

    test("a computed comparison still shows a signed change", async () => {
        const compare = { current: 110, previous: 100, days: 30, betterWhen: "higher", asOf: "2025-03-01" };
        const host = await mount([{ name: "Net revenue", value: 110, trend: "up", sign: "positive", compare }]);
        expect(host.querySelector("[data-kpi-compare]")!.textContent).toContain("10.0%");
    });
});
