import { describe, test, expect, afterEach } from "vitest";
import { cleanupComponent, renderComponent } from "../../helpers/render";
import { InvestigationAnswer, rankingMap, rankViewFor } from "@modules/products/OntologyInvestigation";

const ranking = {
    step: 0,
    by: 1,
    entityName: "Airport",
    label: "Delayed departures",
    agg: "count",
    rows: [
        { key: "airport-DTW", name: "Detroit Metropolitan Wayne County", value: 3932, fields: { latitude: "42.2124", longitude: "-83.3534" } },
        { key: "airport-MSP", name: "Minneapolis-St Paul Intl", value: 3801, fields: { latitude: "44.8848", longitude: "-93.2223" } },
        { key: "airport-XXX", name: "No coordinates", value: 10, fields: { latitude: null, longitude: "" } },
    ],
} as any;

const result = (question: string) =>
    ({
        id: "r1",
        question,
        reading: "",
        headline: "Detroit leads.",
        highlights: [],
        followUps: [],
        steps: [],
        warnings: [],
        notInData: [],
        ranking,
    }) as any;

describe("traced answers: ranked places on a map", () => {
    let root: HTMLElement;
    afterEach(() => root && cleanupComponent(root));

    test("rows with latitude/longitude become map points sized by the measure", () => {
        const map = rankingMap(ranking)!;
        expect(map.static!.map((p) => p.name)).toEqual(["Detroit Metropolitan Wayne County", "Minneapolis-St Paul Intl"]);
        expect(map.static![0].latlon).toEqual(["42.2124", "-83.3534"]);
        expect(map.static![0].m![0]).toBe(1);
        expect(map.measures![0].name).toBe("Delayed departures");
    });

    test("no coordinates, no map", () => {
        expect(rankingMap({ ...ranking, rows: ranking.rows.map((r: any) => ({ ...r, fields: { code: r.key } })) })).toBeNull();
        expect(rankingMap({ ...ranking, rows: ranking.rows.slice(0, 1) })).toBeNull();
    });

    test("a question asking for a map opens on the map", () => {
        expect(rankViewFor("show the 10 airports with the most delays on a map")).toBe("map");
        expect(rankViewFor("where are our busiest stores?")).toBe("map");
        expect(rankViewFor("which airports have the most delays")).toBe("list");
    });

    // (the map itself is Leaflet on a canvas: not drawable in the test DOM, so the list view is rendered here)
    test("the list view offers the List / Map toggle when the rows have coordinates", () => {
        root = renderComponent(InvestigationAnswer, { productId: 1, result: result("which airports have the most delays") });
        expect(root.querySelector("[data-ranking]")?.getAttribute("data-ranking-view")).toBe("list");
        expect(root.querySelectorAll("[data-ranking-toggle] button").length).toBe(2);
        expect(root.querySelectorAll("[data-ranking] ol li").length).toBe(3);
    });
});
