import m from "mithril";
import { describe, test, expect, afterEach, vi } from "vitest";
import { flushRedraw } from "../../helpers/render";
import { $U } from "@core/utilities";
import { ResponseChunks } from "@modules/aichats/ResponseChunks";
import { widgetKpiSentence } from "@modules/bi/BIWidgetsGrid";

vi.mock("@elements/SyntaxHighlighter", () => ({ SyntaxHighlighter: { view: () => null } }));

const widget = (option: Record<string, unknown>, display?: Record<string, unknown>) =>
    ({ name: "Net revenue", type: "kpi", option, display }) as any;

describe("KPI change: one rule for the arrow and the spoken direction", () => {
    test("equal windows are flat, never up", () => {
        expect($U.number.kpiChange({ current: 5, previous: 5 })).toMatchObject({ direction: "", tone: "flat" });
    });
    test("nothing to compare gives no change at all", () => {
        expect($U.number.kpiChange({ current: 0, previous: 0 })).toBeNull();
        expect($U.number.kpiChange({ current: "n/a", previous: 1 })).toBeNull();
        expect($U.number.kpiChange(undefined)).toBeNull();
    });
    test("lower is better turns a fall into good", () => {
        expect($U.number.kpiChange({ current: 90, previous: 100, betterWhen: "lower" })).toEqual({
            direction: "down",
            tone: "good",
            text: "10.0%",
        });
    });
    test("the sentence carries direction, size and period", () => {
        const sentence = widgetKpiSentence(widget({ value: 1240000, compare: { current: 108.2, previous: 100, days: 30 } }));
        expect(sentence).toContain("Net revenue 1.2M, up 8.2%");
        expect(sentence).toContain("30");
    });
    test("no arrow on the card means no direction in the sentence", () => {
        for (const compare of [
            { current: 0, previous: 0 },
            { current: "x", previous: 1 },
        ])
            expect(widgetKpiSentence(widget({ value: 10, compare }))).toBe("Net revenue 10");
        expect(widgetKpiSentence(widget({ value: 10, compare: { current: 2, previous: 1 } }, { compare: false }))).toBe(
            "Net revenue 10",
        );
        expect(widgetKpiSentence(widget({ value: 10, compare: { current: 5, previous: 5 } }))).not.toMatch(/\b(up|down)\b/);
    });
});

describe("KPI card in an answer", () => {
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
        m.mount(host, { view: () => m(ResponseChunks as any, { chunks: [{ id: "k", type: "kpis", data }] }) });
        await flushRedraw();
        return host;
    };

    test("label, value, signed change, note and one sentence, inside a list item", async () => {
        const host = await mount([{ name: "Net revenue", value: 1240000, trend: "down", sign: "negative", note: "vs May" }]);
        const card = host.querySelector("li > [data-kpi-card]")!;
        expect(card.getAttribute("role")).toBe("group");
        expect(card.getAttribute("aria-label")).toBe("Net revenue 1.2M, vs May");
        expect(card.querySelector("[data-kpi-value] > b")!.textContent).toBe("1.2M");
        // no computed comparison: no good/bad change is shown without a value behind it
        expect(card.querySelector("[data-kpi-compare]")).toBeNull();
        expect(card.querySelector("[data-kpi-label]")!.getAttribute("title")).toBe("Net revenue");
    });

    test("a missing value reads as a dash", async () => {
        const host = await mount([{ name: "Orders", value: "" }]);
        expect(host.querySelector("[data-kpi-value] > b")!.textContent).toBe("—");
        expect(host.querySelector("[data-kpi-compare]")).toBeNull();
    });
});
