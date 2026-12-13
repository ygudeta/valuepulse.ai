import { describe, expect, it } from "vitest";
import { assetForTables } from "@modules/workiq/LineageUsage";

const product = {
    kit: "360",
    assets: [
        { name: "Airports", repository: { id: "r1", name: "airport" } },
        { name: "Flights", repository: { id: "r2", name: "flight" } },
    ],
};

describe("lineage opened from a number", () => {
    it("picks the 360's asset that holds the number's table, schema-qualified or not", () => {
        expect(assetForTables(product, ["flight"])?.repository.id).toBe("r2");
        expect(assetForTables(product, ["public.Flight", "airport"])?.repository.id).toBe("r2");
    });
    it("leaves the choice to the reader when no asset holds a table, or the product is not a 360", () => {
        expect(assetForTables(product, ["crew"])).toBeUndefined();
        expect(assetForTables(product, undefined)).toBeUndefined();
        expect(assetForTables({ ...product, kit: "asset" }, ["flight"])).toBeUndefined();
    });
});
