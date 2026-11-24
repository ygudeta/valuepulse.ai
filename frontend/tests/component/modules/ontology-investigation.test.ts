import m from "mithril";
import { describe, test, expect, afterEach, vi } from "vitest";
import { cleanupComponent, flushRedraw, renderComponent } from "../../helpers/render";
import { $U } from "@core/utilities";
import { InvestigationAnswer } from "@modules/products/OntologyInvestigation";

const step = (over: Partial<VPTypeProducts.InvestigationStep>): VPTypeProducts.InvestigationStep => ({
    index: 0,
    entity: "e",
    entityName: "Disruption",
    filters: [],
    measures: [],
    breakdowns: [],
    columns: ["Type"],
    examples: [],
    ...over,
});

const result = (): VPTypeProducts.InvestigationResult => ({
    id: "inv1",
    question: "which passengers were affected by SLC disruptions?",
    reading: "Disruptions at SLC, the flights they hit, then bookings and passengers.",
    steps: [
        step({ index: 0, entityName: "Disruption", count: 380, filters: ["Affected Airport is SLC"], tableTotal: 7137 }),
        step({
            index: 1,
            entityName: "Flight",
            count: 4570,
            via: "Disruption impacts Flight",
            caveat: "Shared ids: Disruption disruption_id repeats ...",
            measures: [{ label: "Total delay minutes", value: 91408 }],
        }),
    ],
    notInData: ["Rebooking isn't recorded."],
    warnings: [],
    headline: "Up to 4,570 flights were hit by SLC disruptions.",
    highlights: ["2,473 were delayed."],
    nextStep: "Check the cancelled ones first.",
    followUps: ["Which routes had the most cancellations?"],
});

describe("Investigation path", () => {
    let root: HTMLElement | undefined;
    afterEach(() => {
        root && cleanupComponent(root);
        vi.restoreAllMocks();
    });

    test("leads with the bottom line, then the traced path as number cards, upper bounds, highlights and what the data can't answer", () => {
        root = renderComponent(InvestigationAnswer, { productId: 18, result: result() });
        const text = root.textContent ?? "";
        expect(root.querySelector("[data-headline] p")?.textContent).toBe("Up to 4,570 flights were hit by SLC disruptions.");
        expect(text).toContain("Disruptions at SLC, the flights they hit");
        const cards = [...root.querySelectorAll("[data-step]")];
        expect(cards.map((c) => c.querySelector("b")?.textContent)).toEqual(["380", "4,570"]);
        expect(cards[0].textContent).toContain("Affected Airport is SLC");
        expect(cards[1].hasAttribute("data-caveat")).toBe(true); // upper bound
        expect(cards[1].getAttribute("aria-pressed")).toBe("true"); // opens on the last step
        expect(text).toContain("Total delay minutes");
        expect(text).toContain("2,473 were delayed.");
        expect(text).toContain("Rebooking isn't recorded.");
    });

    test("a follow-up chip asks the next question", () => {
        const onAsk = vi.fn();
        root = renderComponent(InvestigationAnswer, { productId: 18, result: result(), onAsk });
        ([...root.querySelectorAll("[data-followups] button")][0] as HTMLButtonElement).click();
        expect(onAsk).toHaveBeenCalledWith("Which routes had the most cancellations?");
    });

    test("'Show all' loads the full list behind the selected step", async () => {
        const spy = vi.spyOn($U.http, "collection");
        root = renderComponent(InvestigationAnswer, { productId: 18, result: result() });
        const open = [...root.querySelectorAll("button")].find((b) => b.textContent?.includes("Show all")) as HTMLButtonElement;
        open.click();
        m.render(root, m(InvestigationAnswer, { productId: 18, result: result() }));
        await flushRedraw();
        expect(spy).toHaveBeenCalledWith(
            expect.objectContaining({ params: expect.objectContaining({ id: 18, investigation: "inv1", step: 1 }) }),
        );
    });
});
