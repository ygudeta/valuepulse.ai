import { describe, it, expect } from "vitest";
import { columnRows } from "@modules/repositories/ColumnLineage";

const flow = (direction: string, s: string, sc: string, t: string, tc: string) => ({
    direction, sourceTable: s, sourceColumn: sc, targetTable: t, targetColumn: tc,
});

describe("columnRows", () => {
    it("groups flows by the base table's own column", () => {
        const rows = columnRows([
            flow("downstream", "industry.airlines.flight", "flight_id", "industry.airlines_silver.flight", "flight_id"),
            flow("downstream", "industry.airlines.flight", "flight_id", "industry.airlines_silver.flight", "_business_key"),
            flow("upstream", "industry.airlines.bronze_date_dim", "date", "industry.airlines.flight", "flight_date"),
            flow("downstream", "industry.airlines.flight", "Status", "industry.airlines_silver.flight", "status"),
        ]);
        expect(rows.map((r) => r.column)).toEqual(["flight_date", "flight_id", "Status"]);
        expect(rows.find((r) => r.column == "flight_id")!.to).toHaveLength(2);
        expect(rows.find((r) => r.column == "flight_date")!.from[0].sourceColumn).toBe("date");
    });

    it("handles no lineage", () => {
        expect(columnRows(undefined)).toEqual([]);
    });
});
