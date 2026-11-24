import { describe, test, expect } from "vitest";
import { fillMapCoordinates } from "@modules/bi/BIWidgetModify";

const board: any = {
    semantics: [
        {
            id: "mv:F",
            type: "metric_view",
            dimensions: [
                { id: "mv:F||flight_date", name: "Flight Date" },
                { id: "mv:F|j_departure_airport|city", name: "Departure airport · City" },
                { id: "mv:F|j_departure_airport|latitude", name: "Departure airport · Latitude" },
                { id: "mv:F|j_departure_airport|longitude", name: "Departure airport · Longitude" },
                { id: "mv:F|j_arrival_airport|latitude", name: "Arrival airport · Latitude" },
                { id: "mv:F|j_arrival_airport|longitude", name: "Arrival airport · Longitude" },
            ],
        },
    ],
};

describe("map coordinates in the widget editor", () => {
    test("empty Longitude/Latitude get a matching pair", () => {
        const w: any = { semantic: "mv:F", metrics: { x: [], y: [], single: [] } };
        fillMapCoordinates(board, w);
        expect(w.metrics.x[0].id).toBe("mv:F|j_departure_airport|longitude");
        expect(w.metrics.y[0].id).toBe("mv:F|j_departure_airport|latitude");
    });

    test("the pair follows the lookup of a field already chosen", () => {
        const w: any = { semantic: "mv:F", metrics: { x: [], y: [], single: [{ id: "x", name: "Arrival airport · Flights" }] } };
        fillMapCoordinates(board, w);
        expect(w.metrics.y[0].id).toBe("mv:F|j_arrival_airport|latitude");
        expect(w.metrics.x[0].id).toBe("mv:F|j_arrival_airport|longitude");
    });

    test("an owner's own pick is kept", () => {
        const mine = { id: "mine", name: "My longitude" };
        const w: any = { semantic: "mv:F", metrics: { x: [mine], y: [{ id: "lat2", name: "My latitude" }], single: [] } };
        fillMapCoordinates(board, w);
        expect(w.metrics.x[0]).toBe(mine);
    });
});
