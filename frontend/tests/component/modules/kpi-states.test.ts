import m from "mithril";
import { describe, test, expect, afterEach, vi } from "vitest";
import { flushRedraw } from "../../helpers/render";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { effectiveFormat } from "@core/chartDisplay";
import { KpiError, KpiSkeleton } from "@elements/KpiStates";
import { ResponseChunks } from "@modules/aichats/ResponseChunks";
import { widgetKpiSentence } from "@modules/bi/BIWidgetsGrid";

vi.mock("@elements/SyntaxHighlighter", () => ({ SyntaxHighlighter: { view: () => null } }));

describe("the widget editor's format choice keeps winning on a KPI card", () => {
    test("Number writes the value out in full", () => {
        const format = effectiveFormat("number", { format: "number" } as any);
        expect($U.number.kpi(18402, format)).toBe((18402).toLocaleString());
        expect($U.number.kpi(-1240000, format)).toBe(`−${(1240000).toLocaleString()}`);
    });
    test("Compact stays short, and under 10,000 keeps every digit", () => {
        const format = effectiveFormat("number", { format: "compact" } as any);
        expect($U.number.kpi(18402, format)).toBe("18.4K");
        expect($U.number.kpi(8402, format)).toBe((8402).toLocaleString());
    });
});

describe("shared KPI states", () => {
    let root: HTMLElement | undefined;
    afterEach(() => {
        if (!root) return;
        m.mount(root, null);
        root.remove();
    });
    const mount = async (view: () => m.Children) => {
        const host = document.createElement("div");
        root = host;
        document.body.appendChild(host);
        m.mount(host, { view });
        await flushRedraw();
        return host;
    };
    const answer = (data?: Array<unknown>) => () =>
        m(ResponseChunks as any, { chunks: [{ id: "k", type: "kpis", title: "Orders", data }] });

    test("loading is one announced skeleton card", async () => {
        const host = await mount(() => m(KpiSkeleton));
        const card = host.querySelector("[data-kpi-card][data-state='loading']")!;
        expect(card.getAttribute("role")).toBe("status");
        expect(card.getAttribute("aria-busy")).toBe("true");
    });

    test("an error shows the shared message and Try again does not select the widget", async () => {
        const onretry = vi.fn(),
            select = vi.fn();
        const host = await mount(() => m("div", { onclick: select }, m(KpiError, { onretry })));
        expect(host.querySelector("[role='alert'] p")!.textContent).toBe($L.l104);
        host.querySelector("button")!.click();
        expect(onretry).toHaveBeenCalledOnce();
        expect(select).not.toHaveBeenCalled();
    });

    test("an answer tile with no rows shows the shared empty card", async () => {
        const host = await mount(answer([]));
        expect(host.querySelector("[data-kpi-note='empty']")!.textContent).toBe($L.l6788);
    });

    test("an answer tile with a missing value says there is no data and shows no arrow", async () => {
        const host = await mount(answer([{ name: "Orders", value: null, trend: "up" }]));
        expect(host.querySelector("[data-kpi-note='empty']")!.textContent).toBe($L.l6788);
        expect(host.querySelector("[data-kpi-compare]")).toBeNull();
    });

    test("a board widget with no value says the same to a screen reader", () => {
        const widget = { name: "Orders", type: "kpi", option: { value: "", trend: "up" } } as any;
        expect(widgetKpiSentence(widget)).toBe(`Orders —, ${$L.l6788}`);
    });
});
