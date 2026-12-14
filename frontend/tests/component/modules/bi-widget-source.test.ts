import { describe, test, expect, vi, afterEach } from "vitest";
import { $U } from "@core/utilities";
import { aggregateColumns, boardFilterText, queryTables, whereConditions, widgetProvenance } from "@modules/bi/BIWidgetSource";

const board = (value?: Array<string>): any => ({
    sources: [{ from: "product", entity: { id: 7, name: "US Airline Operations 360" } }],
    filters: [
        {
            id: "f1",
            type: "select",
            label: "Carrier",
            options: [
                { id: "DL", label: "Delta" },
                { id: "UA", label: "United" },
            ],
            value,
        },
    ],
});

const kpi: any = {
    id: "w1",
    name: "Cancelled flights",
    type: "kpi",
    query: "SELECT COUNT(*) AS n FROM flights f WHERE f.year = 2025 AND f.cancelled = 1",
    // board filter f1 (Carrier) applies to this widget: its template has the filter's token
    queryTemplate: "SELECT COUNT(*) AS n FROM flights f WHERE f.year = 2025 AND f.cancelled = 1 AND ({{f1_ACTIVE}} = 0 OR f.carrier IN ({{f1_VALUES}}))",
    option: { value: "4821" },
    metrics: { single: [{ id: "m", name: "cancelled", label: "Cancelled flights", expression: "COUNT(*)" }] },
};

const allow = (yes: boolean) => vi.spyOn($U.auth, "can").mockReturnValue(yes);

describe("PulseBI widget provenance", () => {
    afterEach(() => vi.restoreAllMocks());

    test("reads the where conditions and the tables from the widget's own query", () => {
        expect(whereConditions(kpi.query)).toEqual(["year = 2025", "cancelled = 1"]);
        expect(queryTables(kpi.query)).toEqual(["flights"]);
        expect(whereConditions("SELECT 1 FROM t WHERE d BETWEEN 1 AND 7 AND c = 'a AND b' GROUP BY x")).toEqual([
            "d BETWEEN 1 AND 7",
            "c = 'a AND b'",
        ]);
    });

    test("names a WITH clause defines are not listed as tables", () => {
        const sql = "WITH cte_cleaning AS (SELECT * FROM db.flight), cte_agg AS (SELECT n FROM cte_cleaning) SELECT * FROM cte_agg JOIN airport a ON 1=1";
        expect(queryTables(sql)).toEqual(["flight", "airport"]);
    });

    test("FROM inside EXTRACT, SUBSTRING or TRIM is not a table", () => {
        expect(queryTables("SELECT EXTRACT(year FROM flight_date) AS y, SUBSTRING(code FROM 2), TRIM(BOTH ' ' FROM name) FROM db.flight JOIN airport a ON 1=1")).toEqual(["flight", "airport"]);
    });

    test("a value in quotes keeps its dots", () => {
        expect(whereConditions("SELECT 1 FROM u WHERE u.email LIKE '%acme.com'")).toEqual(["email LIKE '%acme.com'"]);
    });

    test("words inside quoted values and comments are not tables", () => {
        expect(queryTables("SELECT 'FROM secret_a' AS s /* JOIN secret_b */ FROM safe -- FROM secret_c\n WHERE x = 'it''s from d'")).toEqual(["safe"]);
    });

    test("a WHERE inside a subquery or CTE marks the filter list incomplete", () => {
        allow(true);
        const nested: any = { ...kpi, query: "SELECT SUM(x) FROM (SELECT * FROM t WHERE region = 1) s WHERE year = 2025" };
        const p = widgetProvenance(nested, board());
        expect(p.filters).toEqual(["year = 2025"]);
        expect(p.filtersKnown).toBe(false);
        const quoted: any = { ...kpi, query: "SELECT COUNT(*) FROM t WHERE note = 'where now'" };
        expect(widgetProvenance(quoted, board()).filtersKnown).toBe(true);
    });

    test("a KPI shows product, tables, filters, metric definition, row count and the SQL", () => {
        allow(true);
        const p = widgetProvenance(kpi, board());
        expect(p.product).toBe("US Airline Operations 360");
        expect(p.tables).toEqual(["flights"]);
        expect(p.filters).toEqual(["year = 2025", "cancelled = 1"]);
        expect(p.metrics?.[0]).toMatchObject({ name: "Cancelled flights", formula: "COUNT(*)" });
        expect(p.metrics?.[0].certification).toBeUndefined();
        expect(p.rowCount).toBe(4821);
        expect(p.sql).toBe(kpi.query);
    });

    test("a change to a board filter shows in the popover's filter list", () => {
        allow(true);
        expect(widgetProvenance(kpi, board()).filters).not.toContain("Carrier = Delta");
        expect(widgetProvenance(kpi, board(["DL"])).filters).toContain("Carrier = Delta");
        expect(boardFilterText(board(["DL", "UA"]), kpi)).toEqual(["Carrier = Delta, United"]);
    });

    test("what the viewer picks on screen is listed, not the board's saved value; a date range reads as bounds", () => {
        allow(true);
        // the board view keeps the choice apart from the board: the board itself has no value
        expect(widgetProvenance(kpi, board(), { f1: ["UA"] }).filters).toContain("Carrier = United");
        // cleared on screen: the saved value is not applied, so it is not listed
        expect(boardFilterText(board(["DL"]), kpi, { f1: [] })).toEqual([]);
        expect(boardFilterText(board(), kpi, { f1: { min: "2025-01-01", max: null } })).toEqual(["Carrier between 2025-01-01 and …"]);
        expect(boardFilterText(board(), kpi, { f1: { min: null, max: null } })).toEqual([]);
    });

    test("a board filter the widget's query does not apply is not listed for it", () => {
        allow(true);
        const other: any = { ...kpi, queryTemplate: "SELECT COUNT(*) AS n FROM bookings WHERE ({{f9_ACTIVE}} = 0 OR fare IN ({{f9_VALUES}}))" };
        expect(boardFilterText(board(["DL"]), other)).toEqual([]);
        expect(widgetProvenance(other, board(["DL"])).filters).toEqual(["year = 2025", "cancelled = 1"]);
        // no template: the query itself is what the server puts the values into
        const plain: any = { ...kpi, queryTemplate: undefined };
        expect(boardFilterText(board(["DL"]), plain)).toEqual([]);
    });

    test("a board filter nobody picked is not listed as a condition of the query", () => {
        expect(
            whereConditions("SELECT 1 FROM t WHERE year = 2025 AND (0 = 0 OR carrier IN (NULL /*inactive*/)) AND ({{f1_ACTIVE}} = 0 OR city IN ({{f1_VALUES}}))"),
        ).toEqual(["year = 2025"]);
    });

    test("columns the query aggregates are measures; dimensions, casts and computed years are not", () => {
        const sql =
            "WITH r AS (SELECT route, carrier_code, ROUND(SUM(amount), 2) AS total_revenue, COUNT(*) AS `flights`, MAX(year) AS latest_year FROM t GROUP BY 1, 2) " +
            "SELECT route AS route_name, carrier_code, CAST(distance AS INT64) AS distance, total_revenue, flights, 'SUM(x) AS fake' AS note FROM r";
        expect(aggregateColumns(sql)).toEqual(["total_revenue", "flights"]);
        expect(aggregateColumns("SELECT AVG(delay) AS avg_delay FROM t")).toEqual(["avg_delay"]);
        allow(true);
        const table: any = { ...kpi, type: "table", metrics: {}, query: sql, option: {} };
        expect(widgetProvenance(table, board()).measureColumns).toEqual(["total_revenue", "flights"]);
        allow(false);
        expect(widgetProvenance(table, board()).measureColumns).toEqual([]);
    });

    test("a table widget's row count is not claimed (browser rows may be capped); an unknown count is left out", () => {
        allow(true);
        const table: any = { ...kpi, type: "table", option: { columns: ["a"], rows: [["1"], ["2"], ["3"]] } };
        expect(widgetProvenance(table, board()).rowCount).toBeUndefined();
        const sum: any = { ...kpi, query: "SELECT SUM(x) FROM flights", option: { value: "10" } };
        expect(widgetProvenance(sum, board()).rowCount).toBeUndefined();
    });

    test("a computed, grouped or distinct count claims no row count", () => {
        allow(true);
        const rows = (query: string) => widgetProvenance({ ...kpi, query }, board()).rowCount;
        expect(rows("SELECT COUNT(*) FROM flights WHERE year = 2025")).toBe(4821);
        for (const query of [
            "SELECT COUNT(*) + 1 FROM flights",
            "SELECT COUNT(*) * 100.0 / 7 AS share FROM flights",
            "SELECT COUNT(*), SUM(x) FROM flights",
            "SELECT COUNT(*) FROM (SELECT DISTINCT carrier FROM flights) c",
            "SELECT COUNT(*) FROM flights UNION SELECT COUNT(*) FROM trips",
        ])
            expect(rows(query), query).toBeUndefined();
    });

    test("a reader who cannot read the board's details gets no SQL, tables, query filters or formulas", () => {
        allow(false);
        const p = widgetProvenance(kpi, board(["DL"]));
        expect(p.sql).toBeUndefined();
        expect(p.tables).toEqual([]);
        // board filters (their labels and picked values) are board details too: not listed for this reader
        expect(p.filters).toEqual([]);
        expect(p.filtersKnown).toBe(false);
        expect(p.metrics?.[0].formula).toBeUndefined();
        expect(p.rowCount).toBeUndefined();
        expect(p.product).toBe("US Airline Operations 360");
    });
});
