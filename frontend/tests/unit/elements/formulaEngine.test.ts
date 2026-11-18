import { describe, expect, it } from "vitest";
import { compile, columnsIn, CATEGORIES, FUNCTIONS, parseFormula } from "@elements/DataGrid/formula";

const cols = ["Revenue", "Cost", "Region", "Order Date", "Payload", "Delay"];
const sql = (f: string) => parseFormula(f, cols, "X").sql;

describe("formula engine: Sigma operators", () => {
    it("follows precedence: ^ before * before + before & before comparison before NOT/AND/OR", () => {
        expect(sql("1 + 2 * 3")).toBe("1 + (2 * 3)");
        expect(sql("2 ^ 3 ^ 2")).toBe("power(2, power(3, 2))");
        expect(sql("-[Revenue] ^ 2")).toBe('(-power("Revenue", 2))');
        expect(sql('[Region] & "-" & [Revenue] + 1')).toBe(`"Region" || '-' || "Revenue" + 1`);
        expect(sql("[Revenue] > 10 AND NOT [Cost] != 3 OR [Delay] % 2 = 0")).toBe(
            '(("Revenue" > 10 AND (NOT "Cost" <> 3)) OR "Delay" % 2 = 0)',
        );
    });
    it("knows TRUE, FALSE, NULL and both quote styles", () => {
        expect(sql("If([Delay] > 0, TRUE, NULL)")).toBe('CASE WHEN "Delay" > 0 THEN TRUE ELSE NULL END');
        expect(sql("'it''s' & \"ok\"")).toBe(`'it''s' || 'ok'`);
    });
    it("navigates JSON with dots", () => {
        expect(sql("[Payload].customer.name")).toBe(`json_extract_string("Payload", '$.customer.name')`);
    });
    it("explains mistakes", () => {
        expect(() => sql("Sum([Revenue]")).toThrow(/Expected \)/);
        expect(() => sql("Revnue + 1")).toThrow(/columns go in brackets/);
        expect(() => sql("SumIff([Revenue], [Delay] > 1)")).toThrow(/did you mean SumIf/);
        expect(() => sql("Round()")).toThrow(/Round takes 1–2 values/);
        expect(() => sql('DateDiff("fortnight", [Order Date], Today())')).toThrow(/unit in quotes/);
        expect(() => sql("1 +")).toThrow(/ends too early/);
    });
});

describe("formula engine: functions", () => {
    it("has the Sigma library in every category", () => {
        expect(FUNCTIONS.length).toBeGreaterThan(150);
        for (const c of CATEGORIES) expect(FUNCTIONS.some((f) => f.cat == c)).toBe(true);
    });
    it("runs aggregates over the group and windows in row order", () => {
        const ctx = { partition: ['"Region"'], order: '"Order Date" ASC' };
        const p = parseFormula("PercentOfTotal([Revenue])", cols, "X");
        expect(compile(p.ast, cols, ctx)).toBe('("Revenue") / NULLIF(sum("Revenue") OVER (PARTITION BY "Region"), 0)');
        expect(p.windowed).toBe(true);
        expect(compile(parseFormula("CumulativeSum([Revenue])", cols, "X").ast, cols, ctx)).toBe(
            'sum("Revenue") OVER (PARTITION BY "Region" ORDER BY "Order Date" ASC ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW)',
        );
        expect(compile(parseFormula("MovingAvg([Revenue], 2)", cols, "X").ast, cols, ctx)).toContain("ROWS BETWEEN 2 PRECEDING AND 0 FOLLOWING");
        expect(compile(parseFormula('Rank([Revenue], "desc")', cols, "X").ast, cols, ctx)).toBe(
            'rank() OVER (PARTITION BY "Region" ORDER BY "Revenue" DESC NULLS LAST)',
        );
        expect(parseFormula("[Revenue] * 2", cols, "X").windowed).toBe(false);
    });
    it("conditional aggregates, logic and dates", () => {
        expect(sql("SumIf([Revenue], [Region] = \"EU\", [Delay] > 5)")).toBe(
            `sum(CASE WHEN ("Region" = 'EU') AND ("Delay" > 5) THEN "Revenue" END) OVER ()`,
        );
        expect(sql('If([Delay] > 30, "Severe", [Delay] > 0, "Late", "On time")')).toBe(
            `CASE WHEN "Delay" > 30 THEN 'Severe' WHEN "Delay" > 0 THEN 'Late' ELSE 'On time' END`,
        );
        expect(sql('Switch([Region], "EU", 1, "US", 2, 0)')).toBe(`CASE "Region" WHEN 'EU' THEN 1 WHEN 'US' THEN 2 ELSE 0 END`);
        expect(sql("Zn([Cost])")).toBe('coalesce("Cost", 0)');
        expect(sql('DateDiff("days", [Order Date], Today())')).toBe(`date_diff('day', "Order Date", current_date)`);
        expect(sql('DateAdd("quarter", -1, [Order Date])')).toBe('("Order Date" + to_months(CAST((-1) AS INTEGER) * 3))');
        expect(sql('DateFormat([Order Date], "yyyy-MM")')).toBe(`strftime("Order Date", '%Y-%m')`);
    });
    it("accepts Excel-style And / Or / Not as functions", () => {
        expect(sql("AND([Revenue] > 1, [Cost] < 2)")).toBe('(("Revenue" > 1) AND ("Cost" < 2))');
        expect(sql("Or([Delay] > 30, IsNull([Delay]))")).toBe('(("Delay" > 30) OR (("Delay" IS NULL)))');
        expect(sql("NOT([Delay] > 30)")).toBe('(NOT "Delay" > 30)');
        expect(sql("[Revenue] > 1 AND [Cost] < 2")).toBe('("Revenue" > 1 AND "Cost" < 2)');
    });
    it("lists the columns a formula reads", () => {
        expect(columnsIn(parseFormula("[Revenue] - Zn([Cost])", cols, "X").ast)).toEqual(["Revenue", "Cost"]);
    });
    it("edits a column in place without a self reference", () => {
        expect(parseFormula("Margin = [Revenue] - [Cost]", [...cols, "Margin"], "X", "Margin").name).toBe("Margin");
        expect(() => parseFormula("Margin = [Margin] + 1", [...cols, "Margin"], "X", "Margin")).toThrow(/no column \[Margin\]/);
    });
});
