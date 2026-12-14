import { describe, test, expect } from "vitest";
import { provenanceRows } from "../../../src/modules/aichats/TraceableNumber";

const calculation = (metrics: Array<any>) => provenanceRows({ metrics } as any).find((r) => r.key == "calculation")!;

describe("a metric whose name was withheld", () => {
    test("reads as not available when nothing else is left to show", () => {
        const row = calculation([{ name: "", kind: "composed" }]);
        expect(row.values).toEqual([]);
        expect(row.known).toBe(false);
    });

    test("leaves no blank entry beside the metrics that can be shown", () => {
        expect(calculation([{ name: "" }, { name: "Cancelled flights" }]).values).toEqual(["Cancelled flights"]);
    });
});
