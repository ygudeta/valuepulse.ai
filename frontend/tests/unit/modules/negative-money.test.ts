import { describe, expect, it } from "vitest";
import { shown as alertShown } from "@modules/bi/BIBoardDeliveries";
import { shown as calcShown } from "@modules/bi/BICalcEditor";
import { money } from "@modules/decisioniq/DecisionIqPage";
import { headlineValue } from "@modules/bi/headlineValue";
import { paramValue } from "@modules/bi/paramValue";

describe("alert values (BIBoardDeliveries shown)", () => {
    it("puts the sign before the symbol", () => {
        expect(alertShown(-1200000, "currency")).toBe("-$1.2M");
        expect(alertShown(1200000, "currency")).toBe("$1.2M");
    });
    it("leaves zero, empty and other formats unchanged", () => {
        expect(alertShown(0, "currency")).toBe("$0");
        expect(alertShown(null, "currency")).toBe("—");
        expect(alertShown(-0.123, "percent")).toBe("-12.3%");
        expect(alertShown(-1200000)).toBe("-1.2M");
    });
});

describe("calculated KPI check value (BICalcEditor shown)", () => {
    it("puts the sign before the symbol", () => {
        expect(calcShown(-1234.5, "currency")).toBe("-$1,234.5");
        expect(calcShown(1234.5, "currency")).toBe("$1,234.5");
    });
    it("leaves zero, empty and other formats unchanged", () => {
        expect(calcShown(0, "currency")).toBe("$0");
        expect(calcShown("", "currency")).toBe("—");
        expect(calcShown(-0.5, "percent")).toBe("-50%");
        expect(calcShown(-1234.5)).toBe("-1,234.5");
    });
});

describe("DecisionIQ money", () => {
    it("puts the sign before the symbol", () => {
        expect(money(-211600, "$")).toBe("-$211.6K");
        expect(money(211600, "$")).toBe("$211.6K");
    });
    it("leaves zero, empty and other units unchanged", () => {
        expect(money(0, "$")).toBe("$0");
        expect(money(null, "$")).toBe("–");
        expect(money(-211600, "kg")).toBe("-211.6K kg");
        expect(money(-5)).toBe("-5");
    });
});

describe("board list headline (S12211)", () => {
    it("still reads -$1.2M", () => {
        expect(headlineValue(-1234567, "currency")).toBe("-$1.2M");
        expect(headlineValue(1234567, "currency")).toBe("$1.2M");
    });
});

describe("board parameter value", () => {
    it("puts the sign before the symbol", () => {
        expect(paramValue(-500, "currency")).toBe("-$500");
        expect(paramValue(500, "currency")).toBe("$500");
    });
    it("leaves zero, percent and plain numbers unchanged", () => {
        expect(paramValue(0, "currency")).toBe("$0");
        expect(paramValue(10, "percent")).toBe("+10%");
        expect(paramValue(-10, "percent")).toBe("-10%");
        expect(paramValue(-1500)).toBe("-1,500");
    });
});
