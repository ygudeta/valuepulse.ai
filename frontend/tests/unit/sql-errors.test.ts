import { describe, expect, it } from "vitest";
import { describeSqlError } from "@core/sqlErrors";

/** real messages from the seven databases ValuePulse connects to */
const RAW: Record<string, string> = {
    "databricks/column":
        "Databricks query failed: [UNRESOLVED_COLUMN.WITH_SUGGESTION] A column, variable, or function parameter with name `no_such_column` cannot be resolved. Did you mean one of the following? [`source_file`, `staff_count`, `status`, `equipment`, `zone_id`]. SQLSTATE: 42703; line 1 pos 7",
    "databricks/table":
        "Databricks query failed: [TABLE_OR_VIEW_NOT_FOUND] The table or view `no_such_table_xyz` cannot be found. Verify the spelling and correctness of the schema and catalog.\nSearch path: [`system`.`session`, `system`.`builtin`, `system`.`ai`, `valuepulse`.`default`].\nIf you did not qualify the name with a schema, verify the current_schema() output, or qualify the name with the correct schema and catalog.\nTo tolerate the error on drop use DROP VIEW IF EXISTS or DROP TABLE IF EXISTS. SQLSTATE: 42P01; line 1 pos 14",
    "postgresql/column": '42703: column "no_such_column" does not exist\n\nPOSITION: 8',
    "postgresql/table": '42P01: relation "no_such_table_xyz" does not exist\n\nPOSITION: 15',
    "mysql/column": "Unknown column 'no_such_column' in 'field list'",
    "mysql/table": "Table 'superhero.no_such_table_xyz' doesn't exist",
    "mssql/column": "Invalid column name 'no_such_column'.",
    "mssql/table": "Invalid object name 'no_such_table_xyz'.",
    "oracledb/column":
        'ORA-00904: "no_such_column": invalid identifier\nhttps://docs.oracle.com/error-help/db/ora-00904/',
    "oracledb/table":
        'ORA-00942: table or view "EUROPEAN_FOOTBALL_2"."no_such_table_xyz" does not exist\nhttps://docs.oracle.com/error-help/db/ora-00942/',
    "bigquery/column":
        "The service bigquery has thrown an exception. No HttpStatusCode was specified. Job electric-tesla-442818-t2/US/job_a7463f5a_9557_4029_ab63_c72c5f32cf7e contained 1 error(s). First error message: Unrecognized name: no_such_column at [1:8]",
    "bigquery/table":
        'The service bigquery has thrown an exception. No HttpStatusCode was specified. Job electric-tesla-442818-t2/US/job_3c43b2fa_cd6a_4fb8_9a0c_c37ffd61797a contained 1 error(s). First error message: Table "no_such_table_xyz" must be qualified with a dataset (e.g. dataset.table).',
    "snowflake/column":
        "Error: SQL compilation error: error line 1 at position 7\ninvalid identifier '\"no_such_column\"' SqlState: 42000, VendorCode: 904, QueryId: 01c8921c-010a-ed29-0000-2aef01a58122",
    "snowflake/table":
        'Error: SQL compilation error:\nObject \'"no_such_table_xyz"\' does not exist or not authorized. Your primary role VALUEPULSE_DEV or one of your secondary roles must have at least one privilege granted on TABLE "no_such_table_xyz". SqlState: 42S02, VendorCode: 2003, QueryId: 01c8921c-010a-ed90-0000-2aef01a59006',
};
const d = (k: string, sql = "SELECT no_such_column FROM t") => describeSqlError(RAW[k]!, sql);

describe("describeSqlError: column not found", () => {
    it("Databricks: class, position, suggestions, no wrapper", () => {
        const e = d("databricks/column");
        expect(e).toMatchObject({
            kind: "column",
            title: "Column not found",
            subject: "no_such_column",
            code: "UNRESOLVED_COLUMN.WITH_SUGGESTION",
            line: 1,
            column: 8,
        });
        expect(e.message).not.toMatch(/Databricks query failed|SQLSTATE|Did you mean/);
        expect(e.hint).toMatch(/^Did you mean: source_file, staff_count/);
        expect(e.details).toContainEqual(["SQLSTATE", "42703"]);
    });
    it("PostgreSQL: SQLSTATE code and POSITION as line and column", () => {
        const e = d("postgresql/column");
        expect(e).toMatchObject({ kind: "column", subject: "no_such_column", code: "42703", line: 1, column: 8 });
        expect(e.message).toBe('column "no_such_column" does not exist');
    });
    it("MySQL and SQL Server", () => {
        expect(d("mysql/column")).toMatchObject({ kind: "column", subject: "no_such_column" });
        expect(d("mssql/column")).toMatchObject({
            kind: "column",
            subject: "no_such_column",
            message: "Invalid column name 'no_such_column'",
        });
    });
    it("Oracle: ORA code, docs link moved to details", () => {
        const e = d("oracledb/column");
        expect(e).toMatchObject({
            kind: "column",
            code: "ORA-00904",
            subject: "no_such_column",
            message: '"no_such_column": invalid identifier',
        });
        expect(e.link).toMatch(/^https:\/\/docs\.oracle\.com/);
    });
    it("BigQuery: no service wrapper, job id in details, [line:col]", () => {
        const e = d("bigquery/column");
        expect(e).toMatchObject({
            kind: "column",
            subject: "no_such_column",
            message: "Unrecognized name: no_such_column",
            line: 1,
            column: 8,
        });
        expect(e.details[0]?.[0]).toBe("Job");
    });
    it("Snowflake: position, vendor code, query id in details", () => {
        const e = d("snowflake/column");
        expect(e).toMatchObject({ kind: "column", subject: "no_such_column", code: "904", line: 1, column: 8 });
        expect(e.message).toBe(`invalid identifier '"no_such_column"'`);
        expect(e.details.map((x) => x[0])).toEqual(["SQLSTATE", "Query id"]);
    });
});

describe("describeSqlError: table not found", () => {
    it.each([
        "databricks/table",
        "postgresql/table",
        "mysql/table",
        "mssql/table",
        "oracledb/table",
        "bigquery/table",
        "snowflake/table",
    ])("%s", (k) => {
        const e = d(k, "SELECT * FROM no_such_table_xyz");
        expect(e.kind).toBe("table");
        expect(e.title).toBe("Table not found");
        expect(e.message).not.toMatch(/^Error:|The service bigquery|Databricks query failed|QueryId/);
    });
});

describe("describeSqlError: syntax and read-only", () => {
    it("our syntax message gives line and column", () => {
        expect(describeSqlError('Syntax error at line 1, column 12, near "FROM".')).toMatchObject({
            kind: "syntax",
            line: 1,
            column: 12,
        });
    });
    it("a write is read-only, with a hint", () => {
        const e = describeSqlError(
            "Only read-only statements (SELECT, WITH …) can run here; this one would change data or the schema.",
        );
        expect(e.kind).toBe("readonly");
        expect(e.hint).toMatch(/Save to source/);
    });
    it("unknown messages pass through", () => {
        expect(describeSqlError("Something odd")).toMatchObject({
            kind: "other",
            title: "Query failed",
            message: "Something odd",
        });
    });
});

describe("describeSqlError: a stale app, not the database", () => {
    it("a module that fails to load asks for a reload", () => {
        const e = describeSqlError("Failed to fetch dynamically imported module: https://localhost:7771/node_modules/.vite/deps/apache-arrow.js?v=1");
        expect(e.kind).toBe("reload");
        expect(e.title).toBe("ValuePulse was updated");
    });
});
