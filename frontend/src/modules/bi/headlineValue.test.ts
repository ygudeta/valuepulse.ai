import { describe, expect, it } from "vitest";
import { headlineValue } from "./headlineValue";

describe("headlineValue", () => {
    it("shows positive currency with the symbol first", () => {
        expect(headlineValue(1234567, "currency")).toBe("$1.2M");
        expect(headlineValue(340, "currency")).toBe("$340");
        expect(headlineValue(0, "currency")).toBe("$0");
    });
    it("puts the minus sign before the currency symbol", () => {
        expect(headlineValue(-1234567, "currency")).toBe("-$1.2M");
        expect(headlineValue(-340, "currency")).toBe("-$340");
    });
    it("shows a dash for missing values in every format", () => {
        for (const f of ["currency", "percent", "percent100", undefined]) {
            expect(headlineValue(null, f)).toBe("–");
            expect(headlineValue(undefined, f)).toBe("–");
            expect(headlineValue(NaN, f)).toBe("–");
        }
    });
    it("leaves percent and plain numbers unchanged", () => {
        expect(headlineValue(-0.123, "percent")).toBe("-12.3%");
        expect(headlineValue(45.67, "percent100")).toBe("45.7%");
        expect(headlineValue(-1234567)).toBe("-1.2M");
        expect(headlineValue(50700000)).toBe("50.7M");
    });
});
