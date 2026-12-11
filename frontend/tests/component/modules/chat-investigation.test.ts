import m from "mithril";
import { describe, test, expect, afterEach, vi } from "vitest";
import { cleanupComponent, flushRedraw, renderComponent } from "../../helpers/render";
import { ResponseChunks } from "@modules/aichats/ResponseChunks";

const step = (index: number, entity: string, entityName: string, count: number, filters: Array<string> = []) => ({
    index, entity, entityName, via: index ? "LINK" : null, purpose: "", filters, count,
    measures: [], breakdowns: [], columns: [], examples: [], tableTotal: count * 10, caveat: null, rankedBy: null, sql: "SELECT 1",
});
const node = (key: string, entity: string, entityName: string, s: number) =>
    ({ key, name: key, entity, entityName, step: s, columns: [], values: [], fields: {}, kind: "row" });
const result = (steps: Array<any>) => ({
    id: "inv1",
    question: "How did the September hurricane affect flights in Florida?",
    reading: "Hurricane ground stops at Florida airports, then the flights they hit.",
    headline: "14 hurricane ground stops in Florida hit 3,827 flights; 3,541 were cancelled.",
    highlights: [], followUps: ["Now only for Miami"], summary: "", notInData: [], warnings: [],
    steps,
    graph: { nodes: [node("MCO stop", "ge", "Ground Event", 0), node("AA 100", "fl", "Flight", 1)], edges: [{ source: "MCO stop", target: "AA 100", label: "CAUSES" }] },
    source: "BigQuery",
    timings: { total: 9000 },
});

describe("PulseIQ answer traced through the ontology", () => {
    let root: HTMLElement | undefined;
    afterEach(() => {
        root && cleanupComponent(root);
        vi.restoreAllMocks();
    });
    const render = async (data: any, action = vi.fn()) => {
        const attrs = { chunks: [{ id: "c1", type: "investigation", productId: "295", productName: "Airline Ops 360", data }, { id: "c2", type: "html", data: "<p>x</p>" }] as any, action };
        root = renderComponent(ResponseChunks as any, attrs);
        await flushRedraw();
        expect(() => m.render(root!, m(ResponseChunks as any, attrs))).not.toThrow();
        return action;
    };

    test("shows the headline, a KPI card per step and the answer graph", async () => {
        await render(result([step(0, "ge", "Ground Event", 14, ["Cause is Hurricane"]), step(1, "fl", "Flight", 3827)]));
        const card = root!.querySelector("[data-chunk-investigation]")!;
        expect(card.querySelector("[data-traced]")?.textContent).toContain("Airline Ops 360");
        expect(card.textContent).toContain("3,827 flights");
        expect(card.querySelectorAll("[data-step]").length).toBe(2);
        expect(card.querySelector("[data-answer-graph]")).not.toBeNull();
        expect(card.querySelectorAll("[data-answer-graph-path] button").length).toBe(2);
    });

    test("a single-table answer keeps the KPI card but skips the graph", async () => {
        await render(result([step(0, "fl", "Flight", 1289, ["Cancellation Code is B"])]));
        expect(root!.querySelectorAll("[data-step]").length).toBe(1);
        expect(root!.querySelector("[data-answer-graph]")).toBeNull();
    });
});
