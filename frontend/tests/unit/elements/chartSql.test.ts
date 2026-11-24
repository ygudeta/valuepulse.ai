import { describe, expect, it, vi } from "vitest";

// the chart module reads DuckDB lazily; the SQL builder needs none of it
vi.mock("@elements/DataGrid/duck", () => ({ ident: (n: string) => `"${n}"`, rows: async () => [] }));

const { chartSql } = await import("@elements/DataGrid/AutoChart");

describe("chartSql: the Explorer chart's data as SQL for a dashboard widget", () => {
    it("groups and rolls up a cartesian chart over the query (amounts summed, rates averaged)", () => {
        const sql = chartSql(
            "SELECT * FROM flights;",
            { type: "combo", x: "flight_month", measures: ["completed_flights", "on_time_rate"] },
            "databricks",
        );
        expect(sql).toBe(
            "SELECT flight_month, SUM(completed_flights) AS completed_flights, AVG(on_time_rate) AS on_time_rate\nFROM (\nSELECT * FROM flights\n) chart_source\nGROUP BY flight_month\nORDER BY flight_month",
        );
    });

    it("keeps the colour-by column as a group", () => {
        const sql = chartSql("SELECT 1", { type: "line", x: "order_month", series: "customer_region", measures: ["net_revenue"] }, "snowflake");
        expect(sql).toContain("SELECT order_month, customer_region, SUM(net_revenue) AS net_revenue");
        expect(sql).toContain("GROUP BY order_month, customer_region");
    });

    it("quotes only names that need it, the source's way", () => {
        const s = { type: "bar" as const, x: "Loan Region", measures: ["order"] };
        expect(chartSql("SELECT 1", s, "mysql")).toContain("`Loan Region`, SUM(`order`) AS `order`");
        expect(chartSql("SELECT 1", s, "mssql")).toContain("[Loan Region], SUM([order]) AS [order]");
        expect(chartSql("SELECT 1", s, "postgresql")).toContain('"Loan Region", SUM("order") AS "order"');
        // Snowflake / Oracle store unquoted names in capitals
        expect(chartSql("SELECT 1", s, "snowflake")).toContain('SUM("ORDER") AS "ORDER"');
    });

    it("SQL Server: a WITH query gets the chart as one more step (no CTE in a derived table)", () => {
        const sql = chartSql(
            "WITH a AS (SELECT region, amount FROM loans ORDER BY 1 OFFSET 0 ROWS), b AS (SELECT * FROM a)\nSELECT region, SUM(amount) AS total FROM b GROUP BY region ORDER BY total DESC;",
            { type: "bar", x: "region", measures: ["total"] },
            "mssql",
        );
        expect(sql).toBe(
            "WITH a AS (SELECT region, amount FROM loans ORDER BY 1 OFFSET 0 ROWS), b AS (SELECT * FROM a),\nchart_source AS (\nSELECT region, SUM(amount) AS total FROM b GROUP BY region \n)\nSELECT region, SUM(total) AS total\nFROM chart_source\nGROUP BY region\nORDER BY region",
        );
    });

    it("leaves single-row charts (scatter) and tables as the query is", () => {
        expect(chartSql("SELECT a, b FROM t", { type: "scatter", x: "a", measures: ["b"] }, "mysql")).toBe("SELECT a, b FROM t");
        expect(chartSql("SELECT a FROM t", { type: "table", measures: [] }, "mysql")).toBe("SELECT a FROM t");
    });

    it("a KPI is one row of totals", () => {
        expect(chartSql("SELECT * FROM t", { type: "kpi", measures: ["revenue"] }, "bigquery")).toBe(
            "SELECT SUM(revenue) AS revenue\nFROM (\nSELECT * FROM t\n) chart_source",
        );
    });
});
