/**
 * A database error in words: what went wrong (headline), the database's own message without the wrapper text, its code,
 * where in the statement (line and column), a hint when the database offers one ("did you mean …"), and the vendor
 * details (SQLSTATE, query and job ids, a docs link) kept aside for "Details". Built from the real messages of
 * Databricks, PostgreSQL, MySQL, SQL Server, Oracle, BigQuery and Snowflake.
 */
export type SqlErrorKind = "column" | "table" | "syntax" | "readonly" | "permission" | "reload" | "other";

export type SqlError = {
    kind: SqlErrorKind;
    /** "Column not found", "Table not found", "Syntax error", … */
    title: string;
    /** the name the error is about (a column or table), when there is one */
    subject?: string;
    /** the database's message, cleaned of wrappers and ids */
    message: string;
    code?: string;
    /** 1-based, inside the statement */
    line?: number;
    column?: number;
    hint?: string;
    link?: string;
    details: Array<[string, string]>;
    raw: string;
};

const TITLES: Record<SqlErrorKind, string> = {
    column: "Column not found",
    table: "Table not found",
    syntax: "Syntax error",
    readonly: "Read-only",
    reload: "ValuePulse was updated",
    permission: "No access",
    other: "Query failed",
};

/** line and column (1-based) of a 1-based character position in the statement */
const lineCol = (sql: string, pos: number) => {
    const before = sql.slice(0, Math.max(0, pos - 1)).split("\n");
    return { line: before.length, column: (before.at(-1)?.length ?? 0) + 1 };
};

export const describeSqlError = (raw: string, sql = ""): SqlError => {
    // not the database: this browser tab still has the previous version of the app (a part of it failed to load)
    if (
        /Failed to fetch dynamically imported module|Importing a module script failed|error loading dynamically imported module|ChunkLoadError|Loading chunk \S+ failed/i.test(
            String(raw),
        )
    )
        return {
            kind: "reload",
            title: TITLES.reload,
            message:
                "This tab is running an older version of ValuePulse and couldn't load part of it. Reload the page; your query is kept.",
            details: [],
            raw: String(raw ?? ""),
        };
    const details: Array<[string, string]> = [];
    let m = String(raw ?? "").trim(),
        code: string | undefined,
        line: number | undefined,
        column: number | undefined,
        hint: string | undefined,
        link: string | undefined;

    // wrappers
    m = m.replace(/^Databricks query failed:\s*/i, "");
    const job = /Job (\S+) contained \d+ error\(s\)\./.exec(m);
    if (job) details.push(["Job", job[1]!]);
    m = m.replace(/^The service bigquery has thrown an exception\.[\s\S]*?First error message:\s*/i, "");
    m = m.replace(/^Error:\s*/i, "").replace(/^SQL compilation error:\s*/i, "");

    // Snowflake: "error line 1 at position 7" and the SqlState / VendorCode / QueryId trailer
    const sfPos = /error line (\d+) at position (\d+)\s*/i.exec(m);
    if (sfPos) {
        line = +sfPos[1]!;
        column = +sfPos[2]! + 1;
        m = m.replace(sfPos[0], "");
    }
    const sfTail = /\s*SqlState:\s*(\w+),\s*VendorCode:\s*(\d+),\s*QueryId:\s*([\w-]+)\s*$/.exec(m);
    if (sfTail) {
        code = sfTail[2];
        details.push(["SQLSTATE", sfTail[1]!], ["Query id", sfTail[3]!]);
        m = m.replace(sfTail[0], "");
    }

    // Databricks: "[ERROR_CLASS] … SQLSTATE: 42703; line 1 pos 7", a "Did you mean" list, the "== SQL ==" echo
    const dbClass = /^\[([A-Z0-9_.]+)\]\s*/.exec(m);
    if (dbClass) {
        code = dbClass[1];
        m = m.replace(dbClass[0], "");
    }
    m = m.replace(/\s*== SQL ==[\s\S]*$/, "");
    const dbPos = /;?\s*line (\d+),? pos (\d+)\s*$/i.exec(m);
    if (dbPos) {
        line = +dbPos[1]!;
        column = +dbPos[2]! + 1;
        m = m.replace(dbPos[0], "");
    }
    const dbState = /\s*SQLSTATE:\s*(\w+)\s*\.?$/.exec(m);
    if (dbState) {
        details.push(["SQLSTATE", dbState[1]!]);
        m = m.replace(dbState[0], "");
    }
    const mean = /\s*Did you mean one of the following\?\s*\[([^\]]*)\]\.?/i.exec(m);
    if (mean) {
        hint = `Did you mean: ${mean[1]!.replace(/`/g, "")}`;
        m = m.replace(mean[0], "");
    }

    // PostgreSQL: "42703: column … does not exist" and "POSITION: 8" (a character in the statement)
    const pgCode = /^([0-9A-Z]{5}):\s+/.exec(m);
    if (pgCode && !/^ORA-/.test(m)) {
        code = pgCode[1];
        m = m.replace(pgCode[0], "");
    }
    const pgPos = /\s*POSITION:\s*(\d+)\s*$/i.exec(m);
    if (pgPos) {
        ({ line, column } = sql ? lineCol(sql, +pgPos[1]!) : { line: undefined, column: undefined });
        m = m.replace(pgPos[0], "");
    }

    // Oracle: "ORA-00904: …" and its docs link
    const ora = /^(ORA-\d{5}):\s*/.exec(m);
    if (ora) {
        code = ora[1];
        m = m.replace(ora[0], "");
    }
    const url = /\s*(https?:\/\/\S+)\s*$/.exec(m);
    if (url) {
        link = url[1];
        m = m.replace(url[0], "");
    }

    // BigQuery "at [1:8]"; our own "Syntax error at line 1, column 12"
    const bqPos = /\s*at \[(\d+):(\d+)\]\s*$/.exec(m);
    if (bqPos) {
        line = +bqPos[1]!;
        column = +bqPos[2]!;
        m = m.replace(bqPos[0], "");
    }
    const ours = /at line (\d+), column (\d+)/i.exec(m);
    if (ours && line == null) {
        line = +ours[1]!;
        column = +ours[2]!;
    }

    m = m.replace(/\s+/g, " ").trim().replace(/\.$/, "");
    const kind: SqlErrorKind = /syntax|PARSE_SYNTAX|Unexpected token|mismatched input/i.test(m + (code ?? ""))
        ? "syntax"
        : /read-only|disallowed|Unsafe SQL/i.test(m)
          ? "readonly"
          : /UNRESOLVED_COLUMN|column|invalid identifier|Unrecognized name|Unknown column/i.test(m + (code ?? ""))
            ? "column"
            : /TABLE_OR_VIEW_NOT_FOUND|relation .* does not exist|doesn't exist|Invalid object name|table or view|does not exist or not authorized|must be qualified|Not found: Table/i.test(
                    m + (code ?? ""),
                )
              ? "table"
              : /permission|not authorized|access denied|insufficient privileges/i.test(m)
                ? "permission"
                : "other";
    // the name in quotes, or after "name:" when the database doesn't quote it (BigQuery)
    const quoted = /[`'"]{1,2}([^`'"\s]+)[`'"]{1,2}/.exec(m)?.[1] ?? /\bname:\s*([\w.$]+)/i.exec(m)?.[1];
    const subject = kind == "column" || kind == "table" ? quoted : undefined;
    if (kind == "table" && !hint) hint = "Check the table's name and schema, or pick it from the schema browser.";
    if (kind == "readonly") hint = "Explorer runs read-only statements; use Save to source to write results.";
    if (link) details.push(["Docs", link]);
    return {
        kind,
        title: TITLES[kind],
        subject,
        message: m || String(raw),
        code,
        line,
        column,
        hint,
        link,
        details,
        raw: String(raw ?? ""),
    };
};
