/**
 * Spreadsheet-style formulas for calculated grid columns (Sigma-like): `Margin = [Revenue] - [Cost]`,
 * `IF([Delay] > 15, "Late", "On time")`, `[First] & " " & [Last]`, `ROUND([Price] * 1.1, 2)`, `YEAR([Date])`.
 * Translated to a DuckDB expression; SQLGlot later turns the same expression into the source's dialect when the
 * result is saved back as a view or table.
 */
const ident = (name: string) => `"${name.replace(/"/g, '""')}"`;

/** Excel names whose DuckDB function is called differently. */
const FUNCTIONS: Record<string, string> = {
    LEN: "length",
    MID: "substring",
    TODAY: "current_date",
    AVERAGE: "avg",
    CONCATENATE: "concat",
};

export interface Formula {
    name: string;
    /** DuckDB SQL expression */
    sql: string;
}

/** Parses `Name = formula` (or just a formula, named `fallbackName`) against the grid's columns. Throws a readable error. */
export const parseFormula = (text: string, columns: Array<string>, fallbackName: string): Formula => {
    const named = text.match(/^\s*([A-Za-z_][\w ]*?)\s*=(?!=)\s*([\s\S]+)$/);
    const name = named ? named[1]!.trim() : fallbackName;
    let body = (named ? named[2]! : text).trim().replace(/^=/, "").trim();
    if (!body) throw new Error("Write a formula, e.g. Margin = [Revenue] - [Cost]");
    if (columns.some((c) => c.toLowerCase() == name.toLowerCase()))
        throw new Error(`A column named ${name} already exists`);
    if (/;|--|\/\*/.test(body.replace(/"(?:[^"]|"")*"/g, ""))) throw new Error("Formulas cannot contain ; or comments");
    body = body.replace(
        /"((?:[^"]|"")*)"|\[([^\]]+)\]|\b([A-Za-z_][A-Za-z0-9_]*)(?=\s*\()|&/g,
        (_m, str?: string, col?: string, fn?: string) => {
            if (str !== undefined) return `'${str.replace(/""/g, '"').replace(/'/g, "''")}'`;
            if (col !== undefined) {
                const c = columns.find((x) => x.toLowerCase() == col.trim().toLowerCase());
                if (!c) throw new Error(`There is no column [${col.trim()}]`);
                return ident(c);
            }
            if (fn !== undefined) {
                return FUNCTIONS[fn.toUpperCase()] ?? fn;
            }
            return "||";
        },
    );
    return { name, sql: body };
};
