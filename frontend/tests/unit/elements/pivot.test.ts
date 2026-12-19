import { describe, expect, test } from "vitest";
import {
    PIVOT_CAP,
    assemble,
    cardinalitySql,
    colItems,
    diffLayouts,
    drillWhere,
    emptyLayout,
    fitLayout,
    matrix,
    pivotSql,
    rowItems,
    type Labels,
    type PivotLayout,
    type PivotRow,
} from "../../../src/elements/DataGrid/pivotModel";
import { crc32, xlsx, zip } from "../../../src/elements/DataGrid/xlsx";

const L: Labels = {
    blank: "(blank)",
    grand: "Grand total",
    subtotal: "Subtotal",
    rowsCount: "Count of rows",
    of: "of",
    quarter: "Q",
    aggs: { sum: "Sum", count: "Count", countDistinct: "Distinct", avg: "Average", min: "Min", max: "Max" },
};
const columns = [
    { name: "region", type: "VARCHAR" },
    { name: "city", type: "VARCHAR" },
    { name: "year", type: "INTEGER" },
    { name: "sold", type: "DATE" },
    { name: "amount", type: "DOUBLE" },
];
/** the source rows: a null region, a null amount, and two cities per region */
const source = [
    { region: "East", city: "A", year: 2023, amount: 10 },
    { region: "East", city: "A", year: 2024, amount: 20 },
    { region: "East", city: "B", year: 2024, amount: null },
    { region: "West", city: "C", year: 2023, amount: 5 },
    { region: "West", city: "D", year: 2024, amount: 7 },
    { region: null, city: "E", year: 2024, amount: 1 },
] as Array<Record<string, any>>;

/** a stand-in for the database: evaluates the layout's grouping sets over `source` and returns what pivotSql selects */
const evaluate = (l: PivotLayout): Array<PivotRow> => {
    const out: Array<PivotRow> = [];
    const n = l.rows.length,
        m = l.cols.length;
    for (let d = 0; d <= n; d++)
        for (let e = 0; e <= m; e++) {
            const groups = new Map<string, Array<Record<string, any>>>();
            for (const r of source) {
                const key = JSON.stringify([...l.rows.slice(0, d).map((f) => r[f.name]), ...l.cols.slice(0, e).map((f) => r[f.name])]);
                groups.set(key, [...(groups.get(key) ?? []), r]);
            }
            for (const [key, rs] of groups) {
                const vals = JSON.parse(key) as Array<unknown>;
                const row: PivotRow = {};
                l.rows.forEach((_, i) => {
                    row[`__r${i}`] = i < d ? vals[i] : null;
                    row[`__rt${i}`] = i < d && vals[i] !== null ? String(vals[i]) : null;
                    row[`__rg${i}`] = i < d ? 0 : 1;
                });
                l.cols.forEach((_, j) => {
                    row[`__c${j}`] = j < e ? vals[d + j] : null;
                    row[`__ct${j}`] = j < e && vals[d + j] !== null ? String(vals[d + j]) : null;
                    row[`__cg${j}`] = j < e ? 0 : 1;
                });
                l.values.forEach((v, i) => {
                    const xs = rs.map((r) => (v.field === "" ? 1 : r[v.field])).filter((x) => x !== null);
                    row[`__v${i}`] =
                        v.field === ""
                            ? rs.length
                            : v.agg == "sum"
                              ? xs.length ? xs.reduce((s, x) => s + x, 0) : null
                              : v.agg == "count"
                                ? xs.length
                                : v.agg == "countDistinct"
                                  ? new Set(xs).size
                                  : v.agg == "avg"
                                    ? xs.length ? xs.reduce((s, x) => s + x, 0) / xs.length : null
                                    : v.agg == "min"
                                      ? xs.length ? Math.min(...xs) : null
                                      : xs.length ? Math.max(...xs) : null;
                });
                out.push(row);
            }
        }
    return out;
};
const layout = (over: Partial<PivotLayout>): PivotLayout => ({ ...emptyLayout(), ...over });

describe("pivot SQL", () => {
    test("one grouping set per row depth and column depth, flags and aggregates from raw rows", () => {
        const sql = pivotSql(
            layout({ rows: [{ name: "region" }, { name: "city" }], cols: [{ name: "year" }], values: [{ field: "amount", agg: "avg" }] }),
            columns,
            "__vp_source__",
        );
        expect(sql).toContain("GROUP BY GROUPING SETS (");
        // 3 row depths x 2 column depths
        expect((sql.match(/\(("__r|"__c|\))/g) ?? []).length).toBeGreaterThan(5);
        expect(sql).toContain('GROUPING("__r0") AS "__rg0"');
        expect(sql).toContain('CAST(avg("__m0") AS DOUBLE) AS "__v0"');
        expect(sql).toContain("FROM __vp_source__ AS s");
        expect(sql).toMatch(/\(\)/); // the grand total set
    });
    test("distinct count, min and max use the raw column (totals are never summed from cells)", () => {
        const sql = pivotSql(
            layout({ values: [{ field: "city", agg: "countDistinct" }, { field: "amount", agg: "min" }, { field: "sold", agg: "max" }] }),
            columns,
            '"t"',
        );
        expect(sql).toContain('count(DISTINCT "__m0")');
        expect(sql).toContain('CAST(min("__m1") AS DOUBLE)');
        expect(sql).toContain('CAST(max("__m2") AS VARCHAR)');
    });
    test("dates are grouped by year, quarter or month with portable functions", () => {
        const q = pivotSql(layout({ rows: [{ name: "sold", by: "quarter" }], values: [{ field: "", agg: "count" }] }), columns, '"t"');
        expect(q).toContain('EXTRACT(YEAR FROM "sold")');
        expect(q).toContain('EXTRACT(QUARTER FROM "sold")');
        const mth = pivotSql(layout({ rows: [{ name: "sold", by: "month" }], values: [{ field: "", agg: "count" }] }), columns, '"t"');
        expect(mth).toContain('EXTRACT(MONTH FROM "sold")');
        expect(pivotSql(layout({ rows: [{ name: "sold", by: "year" }], values: [{ field: "", agg: "count" }] }), columns, '"t"')).toContain("EXTRACT(YEAR");
    });
    test("filters keep the blank group and quote values", () => {
        const sql = pivotSql(
            layout({ values: [{ field: "", agg: "count" }], filters: { region: ["East", null, "O'Neil"] } }),
            columns,
            '"t"',
        );
        expect(sql).toContain(`IN ('East', 'O''Neil')`);
        expect(sql).toContain('"region" IS NULL');
    });
    test("top N groups the rest as Other, and the cardinality check counts the distinct column groups", () => {
        const l = layout({ cols: [{ name: "city" }], values: [{ field: "", agg: "count" }], top: { field: "city", n: 2 } });
        expect(cardinalitySql(l, '"t"', ["A", "B"])).toContain("SELECT DISTINCT CASE WHEN");
        expect(pivotSql(l, columns, '"t"', ["A", "B"])).toContain("ELSE 'Other'");
        expect(PIVOT_CAP).toBe(200);
    });
    test("the cell's rows are filtered by its groups and by the rows its value counted", () => {
        const l = layout({ rows: [{ name: "region" }], cols: [{ name: "year" }], values: [{ field: "amount", agg: "sum" }] });
        const w = drillWhere(l, ["East"], [null], 0);
        expect(w).toContain(`CAST("region" AS VARCHAR) = 'East'`);
        expect(w).toContain('"year" IS NULL');
        expect(w).toContain('"amount" IS NOT NULL');
    });
});

describe("pivot assembly", () => {
    const l = layout({
        rows: [{ name: "region" }, { name: "city" }],
        cols: [{ name: "year" }],
        values: [
            { field: "amount", agg: "sum" },
            { field: "city", agg: "countDistinct" },
        ],
    });
    const model = assemble(l, evaluate(l));
    test("grand total equals the hand-written GROUP BY, nulls ignored by sum", () => {
        const g = model.cells.get(`${JSON.stringify([])}|${JSON.stringify([])}`)!;
        expect(g[0]).toBe(43); // 10+20+5+7+1; the null amount adds nothing
        expect(g[1]).toBe(5); // distinct cities, not a sum of the group counts
    });
    test("a null group is its own (blank) group, with its subtotal", () => {
        const rows = rowItems(l, model, L);
        const blank = rows.find((r) => r.depth == 1 && r.texts[0] === null)!;
        expect(blank.label).toBe("(blank)");
        expect(model.cells.get(`${blank.id}|[]`)![0]).toBe(1);
    });
    test("subtotals are per outer group and distinct counts are not summed", () => {
        const east = rowItems(l, model, L).find((r) => r.label == "East")!;
        expect(east.kind).toBe("group");
        const c = model.cells.get(`${east.id}|[]`)!;
        expect(c[0]).toBe(30);
        expect(c[1]).toBe(2); // A and B
    });
    test("collapsing a group hides its children and leaves the grand total alone", () => {
        const east = rowItems(l, model, L).find((r) => r.label == "East")!;
        const before = rowItems(l, model, L);
        const after = rowItems({ ...l, collapsed: [east.id] }, model, L);
        expect(after.length).toBe(before.length - 2);
        expect(after.find((r) => r.id == east.id)!.collapsed).toBe(true);
        expect(after.at(-1)!.kind).toBe("grand");
        expect(model.cells.get("[]|[]")![0]).toBe(43);
    });
    test("sort by a value orders groups by their totals and keeps children under their parent", () => {
        const sorted = rowItems({ ...l, sort: { colId: "[]", vi: 0, dir: "DESC" } }, model, L);
        const top = sorted.filter((r) => r.depth == 1).map((r) => r.label);
        expect(top).toEqual(["East", "West", "(blank)"]);
        const east = sorted.findIndex((r) => r.label == "East");
        expect(sorted[east + 1]!.depth).toBe(2);
        expect(sorted[east + 1]!.texts[0]).toBe("East");
        // children sort by their own values too: A (30) before B (blank sum)
        expect(sorted[east + 1]!.label).toBe("A");
    });
    test("columns: a leaf per year, then the grand total", () => {
        expect(colItems(l, model, L).map((c) => c.label)).toEqual(["2023", "2024", "Grand total"]);
    });
    test("the exported matrix has the same numbers, bold group rows and a grand total last", () => {
        const { header, body } = matrix(l, model, L);
        expect(header.length).toBe(2);
        expect(body.at(-1)!.cells[0]).toBe("Grand total");
        const east = body.find((r) => r.cells[0] == "East")!;
        expect(east.bold).toBe(true);
        expect(body.at(-1)!.cells.slice(1)).toContain(43);
    });
});

describe("pivot layout", () => {
    test("a re-run with other columns drops only the fields that are gone, and says which", () => {
        const l = layout({ rows: [{ name: "region" }, { name: "gone" }], values: [{ field: "amount", agg: "sum" }, { field: "gone2", agg: "sum" }] });
        const fit = fitLayout(l, columns);
        expect(fit.layout.rows.map((f) => f.name)).toEqual(["region"]);
        expect(fit.layout.values.map((v) => v.field)).toEqual(["amount"]);
        expect(fit.dropped).toEqual(["gone", "gone2"]);
    });
    test("sum on a text field falls back to count; date grouping on a non-date is dropped", () => {
        const fit = fitLayout(layout({ rows: [{ name: "region", by: "year" }], values: [{ field: "city", agg: "sum" }] }), columns);
        expect(fit.layout.values[0]!.agg).toBe("count");
        expect(fit.layout.rows[0]!.by).toBeUndefined();
    });
    test("the history diff names what an edit added and removed", () => {
        const a = layout({ rows: [{ name: "region" }] });
        const b = layout({ rows: [{ name: "city" }], values: [{ field: "amount", agg: "sum" }] });
        expect(diffLayouts(a, b)).toEqual(["+ Rows: city", "- Rows: region", "+ Values: sum of amount"]);
    });
});

describe("xlsx", () => {
    test("a zip with the right signatures and a CRC that matches", () => {
        expect(crc32(new TextEncoder().encode("123456789"))).toBe(0xcbf43926);
        const z = zip([{ name: "a.txt", data: new TextEncoder().encode("hi") }]);
        expect(Array.from(z.slice(0, 4))).toEqual([0x50, 0x4b, 0x03, 0x04]);
        expect(Array.from(z.slice(-22, -18))).toEqual([0x50, 0x4b, 0x05, 0x06]);
    });
    test("numbers stay numbers, group rows are bold and nested rows are indented", () => {
        const bytes = xlsx("Pivot", [["Region", "Sum"]], [
            { cells: ["East", 30], bold: true },
            { cells: ["A", 10.5], indent: 1 },
        ]);
        const text = new TextDecoder().decode(bytes);
        expect(text).toContain("<v>30</v>");
        expect(text).toContain("<v>10.5</v>");
        expect(text).toContain('indent="1"');
        expect(text).toContain("xl/worksheets/sheet1.xml");
    });
});
