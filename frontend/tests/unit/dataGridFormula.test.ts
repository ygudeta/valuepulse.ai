import { describe, expect, it } from "vitest";
import { parseFormula } from "@elements/DataGrid/formula";

const cols = ["Revenue", "Cost", "first name", "Delay", "Date"];

describe("parseFormula", () => {
    it("names and references columns", () => {
        expect(parseFormula("Margin = [Revenue] - [Cost]", cols, "Column 1")).toMatchObject({
            name: "Margin",
            sql: '"Revenue" - "Cost"',
        });
    });
    it("uses the fallback name and accepts a leading =", () => {
        expect(parseFormula("=[revenue] * 1.1", cols, "Column 1")).toMatchObject({
            name: "Column 1",
            sql: '"Revenue" * 1.1',
        });
    });
    it("translates strings, & and functions", () => {
        expect(parseFormula('Label = IF([Delay] > 15, "Late", "On time")', cols, "x").sql).toBe(
            `CASE WHEN "Delay" > 15 THEN 'Late' ELSE 'On time' END`,
        );
        expect(parseFormula('Who = [first name] & " it\'s"', cols, "x").sql).toBe(`"first name" || ' it''s'`);
        expect(parseFormula("N = LEN([first name])", cols, "x").sql).toBe(`length(CAST("first name" AS VARCHAR))`);
        expect(parseFormula("Y = YEAR([Date])", cols, "x").sql).toBe('year("Date")');
    });
    it("keeps comparisons that are not a name", () => {
        expect(parseFormula("[Revenue] = [Cost]", cols, "Same").sql).toBe('"Revenue" = "Cost"');
    });
    it("rejects unknown columns, duplicates and statements", () => {
        expect(() => parseFormula("X = [Nope] + 1", cols, "x")).toThrow(/no column \[Nope\]/);
        expect(() => parseFormula("Revenue = 1", cols, "x")).toThrow(/already exists/);
        expect(() => parseFormula("X = 1; drop table t", cols, "x")).toThrow(/cannot contain/);
    });
});
