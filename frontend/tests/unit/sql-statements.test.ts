import { describe, expect, it } from "vitest";
import { splitStatements, statementAt, withoutLeadingComments } from "@core/sqlStatements";

const sqls = (t: string) => splitStatements(t).map((s) => s.sql);

describe("splitStatements", () => {
    it("splits on top-level semicolons and drops the semicolons", () => {
        expect(sqls("SELECT 1; SELECT 2;")).toEqual(["SELECT 1", "SELECT 2"]);
        expect(sqls("SELECT 1")).toEqual(["SELECT 1"]);
        expect(sqls("SELECT 1;\n\n  SELECT 2\n")).toEqual(["SELECT 1", "SELECT 2"]);
    });
    it("keeps semicolons inside strings, quoted names and brackets", () => {
        expect(sqls("SELECT 'a;b'; SELECT \"x;y\" FROM t")).toEqual(["SELECT 'a;b'", 'SELECT "x;y" FROM t']);
        expect(sqls("SELECT 'it''s; fine'; SELECT 2")).toEqual(["SELECT 'it''s; fine'", "SELECT 2"]);
        expect(sqls("SELECT `a;b` FROM t; SELECT [c;d] FROM u")).toEqual(["SELECT `a;b` FROM t", "SELECT [c;d] FROM u"]);
        expect(sqls("SELECT 'a\\';b'; SELECT 2")).toEqual(["SELECT 'a\\';b'", "SELECT 2"]);
    });
    it("ignores semicolons in comments and drops comment-only statements", () => {
        expect(sqls("-- one; two\nSELECT 1; /* a; b */ SELECT 2;")).toEqual(["-- one; two\nSELECT 1", "/* a; b */ SELECT 2"]);
        expect(sqls("SELECT 1; -- done;\n")).toEqual(["SELECT 1"]);
        expect(sqls(";;  ;")).toEqual([]);
        expect(sqls("")).toEqual([]);
    });
    it("keeps Postgres dollar-quoted blocks whole", () => {
        const fn = "CREATE FUNCTION f() RETURNS int AS $$ SELECT 1; SELECT 2; $$ LANGUAGE sql";
        expect(sqls(`${fn}; SELECT f()`)).toEqual([fn, "SELECT f()"]);
        expect(sqls("SELECT $tag$a;b$tag$; SELECT 2")).toEqual(["SELECT $tag$a;b$tag$", "SELECT 2"]);
    });
    it("keeps a CTE with its final SELECT as one statement", () => {
        const cte = "WITH a AS (SELECT 1 AS x)\nSELECT x FROM a";
        expect(sqls(`${cte};\nSELECT 2`)).toEqual([cte, "SELECT 2"]);
    });
    it("reports offsets of each statement in the text", () => {
        const text = "SELECT 1;\n  SELECT 2;";
        const [a, b] = splitStatements(text);
        expect(text.slice(a!.start, a!.end)).toBe("SELECT 1");
        expect(text.slice(b!.start, b!.end)).toBe("SELECT 2");
    });
});

describe("statementAt", () => {
    const text = "SELECT 1;\nSELECT 2;\n\nSELECT 3";
    it("picks the statement under the cursor", () => {
        expect(statementAt(text, 3)?.sql).toBe("SELECT 1");
        expect(statementAt(text, 13)?.sql).toBe("SELECT 2");
        expect(statementAt(text, text.length)?.sql).toBe("SELECT 3");
    });
    it("right after a semicolon, the statement it ends", () => {
        expect(statementAt(text, 9)?.sql).toBe("SELECT 1");
    });
    it("in blank lines after a statement, that statement", () => {
        expect(statementAt("SELECT 1;\n\n\n", 11)?.sql).toBe("SELECT 1");
    });
    it("nothing to run in empty text", () => {
        expect(statementAt("  -- only a comment", 3)).toBeNull();
    });
});

describe("withoutLeadingComments", () => {
    it("drops the comment lines above a statement, keeps the SQL", () => {
        expect(withoutLeadingComments("-- in order; it stops\n-- 1. A few rows\nSELECT 1;")).toBe("SELECT 1;");
        expect(withoutLeadingComments("/* a; b */\n  SELECT 'x;y' -- trailing\n")).toBe("SELECT 'x;y' -- trailing");
    });
});
