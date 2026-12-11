import { describe, test, expect, afterEach } from "vitest";
import { cleanupComponent, renderComponent } from "../../helpers/render";
import { OntologyPathGraph } from "@modules/aichats/OntologyPathGraph";

const graph: VPTypeAIChats.OntologyPath = {
    ranking: "Delayed flights worked",
    nodes: [
        { id: "crew", name: "Crew Member", table: "airline.crew", step: 0 },
        { id: "cfa", name: "Crew Flight Assignment", table: "airline.crew_flight", step: 1 },
        { id: "flight", name: "Flight", table: "airline.flight", step: 2 },
        { id: "sched", name: "Crew Schedule" },
        { id: "aircraft", name: "Aircraft" },
        { id: "booking", name: "Booking" },
        { id: "csf", name: "Crew Schedule Flight" },
    ],
    edges: [
        { from: "crew", to: "cfa", label: "receives", keys: "crew_flight.crew_id = crew.crew_id", onPath: true },
        { from: "flight", to: "cfa", label: "is staffed by", onPath: true },
        { from: "crew", to: "sched", label: "has" },
        { from: "aircraft", to: "flight", label: "operates" },
        { from: "booking", to: "flight", label: "books" },
        { from: "csf", to: "flight", label: "covers" },
    ],
};

describe("OntologyPathGraph", () => {
    let root: HTMLElement;
    afterEach(() => root && cleanupComponent(root));

    test("draws the path entities, their relationships and the neighbours", () => {
        root = renderComponent(OntologyPathGraph, { graph });
        expect(root.querySelectorAll('[data-onto-node="path"]').length).toBe(3);
        expect(root.querySelectorAll('[data-onto-node="context"]').length).toBe(4);
        expect(root.querySelectorAll('[data-onto-edge="path"]').length).toBe(2);
        expect(root.textContent).toContain("receives");
        expect(root.querySelector("figcaption")?.textContent).toContain("Delayed flights worked");
    });

    test("neighbouring entities never overlap", () => {
        root = renderComponent(OntologyPathGraph, { graph });
        const boxes = [...root.querySelectorAll('[data-onto-node="context"] rect')].map((r) => ({
            x: +r.getAttribute("x")!,
            y: +r.getAttribute("y")!,
            w: +r.getAttribute("width")!,
        }));
        for (let i = 0; i < boxes.length; i++)
            for (let j = i + 1; j < boxes.length; j++) {
                const a = boxes[i],
                    b = boxes[j];
                if (a.y != b.y) continue;
                expect(a.x + a.w <= b.x || b.x + b.w <= a.x).toBe(true);
            }
    });

    test("renders nothing without nodes", () => {
        root = renderComponent(OntologyPathGraph, { graph: { nodes: [], edges: [] } });
        expect(root.querySelector("[data-onto-path]")).toBeNull();
    });

    test("path entities carry their ontology icon and colour", () => {
        const g: VPTypeAIChats.OntologyPath = {
            nodes: [
                { id: "a", name: "Aircraft", step: 0, symbol: "vp:i-[mdi--airplane]", color: "#3B82F6" },
                { id: "m", name: "Maintenance Event", step: 1, symbol: "vp:i-[mdi--wrench]", color: "#10B981" },
            ],
            edges: [{ from: "a", to: "m", label: "undergoes", onPath: true }],
        };
        root = renderComponent(OntologyPathGraph, { graph: g });
        const icons = root.querySelectorAll("[data-onto-icon]");
        expect(icons.length).toBe(2);
        // an HTML element (an SVG <i> would show no icon)
        expect(icons[0].namespaceURI).toBe("http://www.w3.org/1999/xhtml");
        expect(root.querySelector('[data-onto-node="path"]')?.hasAttribute("data-colored")).toBe(true);
    });
});
