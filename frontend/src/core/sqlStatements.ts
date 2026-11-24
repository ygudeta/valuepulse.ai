/**
 * SQL editor statements: the text split on top-level semicolons, the way DBeaver, DataGrip and the warehouse
 * consoles do it. A semicolon inside a string ('…', "…", `…`), a [bracketed] name, a comment (-- … and /* … *\/) or a
 * Postgres dollar-quoted block ($$ … $$, $tag$ … $tag$) does not end a statement. Statements with no SQL in them
 * (blank, or only comments) are dropped.
 */
export type SqlStatement = {
    /** the statement without its trailing semicolon, trimmed */
    sql: string;
    /** offsets in the text: [start, end) of the statement, end at its semicolon (or the end of the text) */
    start: number;
    end: number;
};

const hasSql = (s: string) =>
    s
        .replace(/--[^\n]*/g, "")
        .replace(/\/\*[\s\S]*?\*\//g, "")
        .trim().length > 0;

export const splitStatements = (text: string): Array<SqlStatement> => {
    const out: Array<SqlStatement> = [];
    let start = 0,
        i = 0;
    const push = (end: number) => {
        const raw = text.slice(start, end);
        if (hasSql(raw)) {
            const lead = raw.length - raw.trimStart().length;
            out.push({ sql: raw.trim(), start: start + lead, end });
        }
    };
    while (i < text.length) {
        const c = text[i]!,
            n = text[i + 1];
        if (c == "-" && n == "-") {
            const nl = text.indexOf("\n", i);
            i = nl < 0 ? text.length : nl + 1;
        } else if (c == "/" && n == "*") {
            const close = text.indexOf("*/", i + 2);
            i = close < 0 ? text.length : close + 2;
        } else if (c == "'" || c == '"' || c == "`") {
            // a quote ends at its unescaped twin; doubled quotes ('it''s') stay inside
            let j = i + 1;
            while (j < text.length) {
                if (text[j] == "\\" && c == "'") j += 2;
                else if (text[j] == c && text[j + 1] == c) j += 2;
                else if (text[j] == c) break;
                else j++;
            }
            i = j + 1;
        } else if (c == "[") {
            const close = text.indexOf("]", i + 1);
            i = close < 0 ? text.length : close + 1;
        } else if (c == "$") {
            const tag = /^\$[A-Za-z_]*\$/.exec(text.slice(i))?.[0];
            if (tag) {
                const close = text.indexOf(tag, i + tag.length);
                i = close < 0 ? text.length : close + tag.length;
            } else i++;
        } else if (c == ";") {
            push(i);
            start = i + 1;
            i++;
        } else i++;
    }
    push(text.length);
    return out;
};

/**
 * The statement to run when nothing is selected: the one the cursor is in, or the one just before it when the cursor
 * sits after a semicolon on the same line or in the blank lines that follow (as in DataGrip). Null for empty text.
 */
export const statementAt = (text: string, offset: number): SqlStatement | null => {
    const list = splitStatements(text);
    if (!list.length) return null;
    const inside = list.find((s) => offset >= s.start && offset <= s.end + 1);
    if (inside) return inside;
    // after the last statement, or between two: the one before the cursor
    const before = [...list].reverse().find((s) => s.end < offset);
    return before ?? list[0]!;
};

/** the statement without the comment lines above it (they describe it; they never reach the database's result) */
export const withoutLeadingComments = (sql: string) =>
    sql.replace(/^(?:\s+|--[^\n]*(?:\n|$)|\/\*[\s\S]*?\*\/)*/, "").trim();
