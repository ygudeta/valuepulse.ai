import m from "mithril";
import { describe, test, expect, afterEach } from "vitest";
import { cleanupComponent, renderComponent } from "../../helpers/render";
import { BIBuildTrace, newBuildTrace, recordTrace } from "@modules/bi/BIBuildTrace";
import flow from "../../fixtures/bi/build-trace.json";

/** Real ReceiveFlowState payloads captured from "build a dashboard for flight ops manager" on Airline 360. */
const replay = (upTo?: string) => {
    const trace = newBuildTrace();
    for (const e of flow as Array<any>) {
        recordTrace(trace, e);
        if (upTo && e?.data?.stage == upTo) break;
    }
    return trace;
};

const click = (root: HTMLElement, stage: string) =>
    (root.querySelector(`[data-stage="${stage}"] > button`) as HTMLButtonElement).click();

/** m.render doesn't auto-redraw: render again with the same attrs after an interaction. */
const rerender = (root: HTMLElement, attrs: any) => m.render(root, m(BIBuildTrace, attrs));

describe("BIBuildTrace", () => {
    let root: HTMLElement | undefined;
    afterEach(() => root && cleanupComponent(root));

    test("records structured stages and keeps the model's own notes aside", () => {
        const trace = replay();
        expect(Object.keys(trace.stages).sort()).toEqual(["data", "definitions", "model", "plan", "request", "results"]);
        expect(trace.notes.length).toBeGreaterThan(0);
        expect(trace.notes.every((n) => n.items.every((x) => typeof x == "string"))).toBe(true);
    });

    test("finished: one plain line per stage, everything collapsed, results as the headline", () => {
        root = renderComponent(BIBuildTrace, { trace: replay(), working: false });
        expect(root.querySelector("[data-head]")?.textContent).toContain("All 11 views loaded with live data");
        expect(root.querySelectorAll("[data-stage]").length).toBe(6);
        expect(root.querySelector("[data-detail]")).toBeNull();
        expect(root.textContent).not.toContain("Step 1:"); // raw model reasoning stays under "AI notes"
    });

    test("while building, the next stage spins and later stages are not shown yet", () => {
        root = renderComponent(BIBuildTrace, { trace: replay("data"), working: true });
        const active = root.querySelector('[data-state="active"]');
        expect(active?.getAttribute("data-stage")).toBe("request");
        expect(root.querySelector('[data-stage="plan"]')).toBeNull();
    });

    test("definitions show where each metric is defined, its formula, AI-composed warnings and conflicts", async () => {
        const attrs = { trace: replay(), working: false };
        root = renderComponent(BIBuildTrace, attrs);
        click(root, "definitions");
        rerender(root, attrs);
        const cards = [...root.querySelectorAll("[data-metric]")];
        expect(cards.find((c) => c.textContent?.includes("On-Time Performance"))?.getAttribute("data-metric")).toBe("business");
        expect(root.querySelector('[data-metric="composed"]')?.textContent).toContain("Review this AI-composed metric");
        expect(root.querySelector('[data-callout="warn"]')?.textContent).toContain("Two definitions of On-Time Performance");
        (cards[0].querySelector("button[data-link]") as HTMLButtonElement).click();
        rerender(root, attrs);
        expect(root.querySelector("[data-metric] code")?.textContent).toContain("delay_minutes");
        expect(root.querySelector("[data-rules]")?.textContent).toContain("Grain");
    });

    test("business model lists entities and how they relate, with the certification state", async () => {
        const attrs = { trace: replay(), working: false };
        root = renderComponent(BIBuildTrace, attrs);
        click(root, "model");
        rerender(root, attrs);
        expect(root.textContent).toContain("Draft, not yet certified");
        expect(root.querySelector(".BIOntologyGraph [data-graph-frame]")).not.toBeNull();
        // "Expand" opens the graph over the board with the relationship list
        (root.querySelector("[data-expand]") as HTMLButtonElement).click();
        // mounted on <body>, above the board's widgets
        const overlay = document.body.querySelector(".BIOntologyOverlay");
        expect(overlay).not.toBeNull();
        const rel = [...overlay!.querySelectorAll("li")].map((li) => li.textContent);
        expect(rel.some((t) => t?.includes("Disruption") && t.includes("impacts") && t.includes("Flight"))).toBe(true);
        document.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape" }));
        expect(document.body.querySelector(".BIOntologyOverlay")).toBeNull();
    });

    test("an error replaces the headline", () => {
        const trace = replay("data");
        recordTrace(trace, { step: "We ran into a problem", status: "error", data: "None of the dashboard queries could run." });
        root = renderComponent(BIBuildTrace, { trace, working: false });
        expect(root.querySelector("[data-head]")?.textContent).toContain("None of the dashboard queries could run.");
    });
});
