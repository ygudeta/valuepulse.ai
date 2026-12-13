import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { DialogControls } from "@elements/DialogControls";
import { SyntaxHighlighter } from "@elements/SyntaxHighlighter";
import { TraceableNumber, isTraceable } from "@modules/aichats/TraceableNumber";

/**
 * Where a PulseBI number comes from: built in the browser from what the widget already holds (its query, its metrics,
 * its data product) and the board's active filters. Nothing is fetched and nothing is guessed: an unknown detail is
 * left out and the popover reads "Not available" for it.
 */

const unquote = (s: string) => s.replace(/[`"[\]]/g, "");

/** The conditions of the query's own WHERE, one per condition ("year = 2025"). */
export const whereConditions = (sql?: string): Array<string> => {
    if (!sql) return [];
    const text = sql.trim().replace(/;+\s*$/, "");
    let depth = 0,
        start = -1,
        end = text.length;
    for (let i = 0; i < text.length; i++) {
        const c = text[i];
        if (c == "'" || c == '"' || c == "`") {
            const j = text.indexOf(c, i + 1);
            i = j < 0 ? text.length : j;
        } else if (c == "(") depth++;
        else if (c == ")") depth--;
        else if (depth == 0 && /[A-Za-z]/.test(c) && !/[\w]/.test(text[i - 1] ?? " ")) {
            const word = /^\w+/.exec(text.slice(i))![0].toUpperCase();
            if (start < 0 && word == "WHERE") start = i + 5;
            else if (start >= 0 && ["GROUP", "ORDER", "HAVING", "LIMIT", "QUALIFY", "UNION", "WINDOW", "FETCH", "OFFSET"].includes(word)) {
                end = i;
                break;
            }
            i += word.length - 1;
        }
    }
    if (start < 0) return [];
    const clause = text.slice(start, end),
        parts: Array<string> = [];
    let last = 0,
        between = false;
    depth = 0;
    for (let i = 0; i < clause.length; i++) {
        const c = clause[i];
        if (c == "'" || c == '"' || c == "`") {
            const j = clause.indexOf(c, i + 1);
            i = j < 0 ? clause.length : j;
        } else if (c == "(") depth++;
        else if (c == ")") depth--;
        else if (depth == 0 && /[A-Za-z]/.test(c) && !/[\w]/.test(clause[i - 1] ?? " ")) {
            const word = /^\w+/.exec(clause.slice(i))![0].toUpperCase();
            if (word == "BETWEEN") between = true;
            else if (word == "AND") {
                if (between) between = false;
                else {
                    parts.push(clause.slice(last, i));
                    last = i + 3;
                }
            }
            i += word.length - 1;
        }
    }
    parts.push(clause.slice(last));
    return parts
        .map((p) =>
            // text inside single quotes is a value ('%acme.com') and stays as written
            p
                .replace(/\s+/g, " ")
                .trim()
                .split(/('(?:[^']|'')*')/)
                .map((piece, i) => (i % 2 ? piece : unquote(piece).replace(/\b[A-Za-z_]\w*\.(?=[A-Za-z_])/g, "")))
                .join(""),
        )
        .map((p) => (p.startsWith("(") && p.endsWith(")") && !p.slice(1, -1).includes("(") ? p.slice(1, -1).trim() : p))
        // a board filter nobody has picked stays in the SQL as "0 = 0 OR …" (or its token): it filters nothing
        .filter((p) => p && !/^\(?\s*(0\s*=\s*0|\{\{\w+_ACTIVE\}\}\s*=\s*0)\s+OR\b/i.test(p));
};

/** The query without its comments and quoted values: words inside them are not SQL. */
const withoutLiterals = (sql: string) =>
    sql.replace(/'(?:[^'\\]|\\.|'')*'|--[^\n]*|\/\*[\s\S]*?\*\//g, (m) => (m.startsWith("'") ? "''" : " "));

// each part starts with a letter or "_", so a number such as 1.5 is not read as a column
const COLUMN = /[`"]?[A-Za-z_]\w*[`"]?(?:\.[`"]?[A-Za-z_]\w*[`"]?)+/.source;
const MATCHING_COLUMNS = `${COLUMN}\\s*=\\s*${COLUMN}(?:\\s+AND\\s+${COLUMN}\\s*=\\s*${COLUMN})*`;
// a join condition that only matches columns ("a.id = b.id AND a.year = b.year"), bracketed as a whole or not at all,
// up to the next clause: "(a.id = b.id) AND a.state = 'TX'" is a filter
const MATCHING_JOIN = new RegExp(
    `\\bON\\b\\s*(?:\\(\\s*${MATCHING_COLUMNS}\\s*\\)|${MATCHING_COLUMNS})\\s*` +
        `(?=$|[;),]|\\b(?:JOIN|LEFT|RIGHT|INNER|FULL|CROSS|NATURAL|WHERE|GROUP|ORDER|HAVING|LIMIT|QUALIFY|WINDOW|FETCH|OFFSET|UNION|INTERSECT|EXCEPT)\\b)`,
    "gi",
);

/** True when the query may filter outside a WHERE: HAVING, QUALIFY, a set operation, or a JOIN ON that does more than match columns. */
const filtersOutsideWhere = (sql: string) => {
    const code = withoutLiterals(sql);
    return /\b(HAVING|QUALIFY|UNION|INTERSECT|EXCEPT)\b/i.test(code) || (code.match(/\bON\b/gi)?.length ?? 0) != (code.match(MATCHING_JOIN)?.length ?? 0);
};

/**
 * True when the query's number is the count itself: the SELECT list is one COUNT(*) (optionally named) with nothing
 * around it, and no grouping, distinct rows or set operation anywhere (a count over a grouped subquery counts groups).
 */
const isPlainCount = (sql: string) => {
    const code = withoutLiterals(sql);
    return (
        /^\s*SELECT\s+COUNT\s*\(\s*\*\s*\)(\s+(AS\s+)?[`"]?\w+[`"]?)?\s+FROM\b/i.test(code) &&
        !/\b(GROUP\s+BY|SELECT\s+DISTINCT|UNION|INTERSECT|EXCEPT)\b/i.test(code)
    );
};

/** A column named like an identifier or a time part is not a measure, even when it is computed (MAX(year)). */
const NOT_A_MEASURE = /(^|_|\s)(id|key|code|year|month|day|date|zip|zipcode|rank|number)$|^(id|year|month|date)(_|\s|$)/i;

/** The columns the query itself computes with an aggregate ("ROUND(SUM(x), 2) AS total"): measures by construction. */
export const aggregateColumns = (sql?: string): Array<string> => {
    const code = withoutLiterals(sql ?? ""),
        found = new Set<string>();
    for (const match of code.matchAll(/\bAS\s+[`"[]?([A-Za-z_]\w*)/gi)) {
        // back to the start of this item of the SELECT list
        let depth = 0,
            from = match.index! - 1;
        for (; from >= 0; from--) {
            const c = code[from];
            if (c == ")") depth++;
            else if (c == "(") {
                if (!depth) break;
                depth--;
            } else if (!depth && (c == "," || (/^SELECT\b/i.test(code.slice(from, from + 7)) && !/\w/.test(code[from - 1] ?? "")))) break;
        }
        const item = code.slice(from + 1, match.index);
        if (/\b(SUM|COUNT|COUNTIF|AVG|MIN|MAX)\s*\(/i.test(item) && !NOT_A_MEASURE.test(match[1])) found.add(match[1]);
    }
    return [...found];
};

/** Tables a query reads (the last part of each FROM / JOIN name). */
export const queryTables = (sql?: string): Array<string> => {
    const found = new Set<string>();
    const code = withoutLiterals(sql ?? "");
    // names a WITH clause defines are steps of the query, not tables
    const ctes = new Set([...code.matchAll(/(?:\bWITH\s+(?:RECURSIVE\s+)?|,\s*)([`"\w]+)\s+AS\s*\(/gi)].map((m) => unquote(m[1]).toLowerCase()));
    // EXTRACT(year FROM d), SUBSTRING(x FROM 2), TRIM(BOTH ' ' FROM x) use FROM inside a function: not a table
    const text = code.replace(/\b(EXTRACT|SUBSTRING|SUBSTR|TRIM|OVERLAY|POSITION)\s*\(([^()]*(?:\([^()]*\)[^()]*)*)\)/gi, "$1()");
    for (const match of text.matchAll(/\b(?:FROM|JOIN)\s+([`"[\w][\w.`"[\]-]*)/gi)) {
        const name = unquote(match[1]).split(".").pop() ?? "";
        if (name && !/^(select|lateral|unnest)$/i.test(name) && !ctes.has(name.toLowerCase())) found.add(name);
    }
    return [...found];
};

/**
 * The board's active filters that apply to this widget, as readable conditions ("Carrier = Delta, United"). `picked`
 * holds what the viewer has chosen on screen (the board view keeps it apart from the saved board); without it the
 * board's own values are read. The shape of a value says how to read it: a date column shown as a range holds bounds
 * even on a list filter. A filter applies to a widget only when the widget's query has that filter's token: the
 * server puts the picked values there and nowhere else, so a widget over another dataset is not filtered by it.
 */
export const boardFilterText = (board: VPTypeBI.BoardFull, widget: VPTypeBI.WidgetCompound, picked?: Record<string, any>): Array<string> =>
    (board.filters ?? [])
        .filter((f) => !f.page || !widget.page || f.page == widget.page)
        .filter((f) => {
            const template: string = (widget as any).queryTemplate || widget.query || "";
            return template.includes(`{{${f.id}_ACTIVE}}`) || template.includes(`{{${f.id}_VALUES}}`);
        })
        .flatMap((f): Array<string> => {
            const value: any = picked ? picked[f.id] : f.value,
                filled = (v: unknown) => v != null && v !== "";
            if (Array.isArray(value)) {
                const options: Array<any> = (f as any).options ?? [],
                    labels = value.filter(filled).map((id) => options.find((o) => o.id == id)?.label ?? id);
                return labels.length ? [`${f.label} = ${labels.join(", ")}`] : [];
            }
            if (value && typeof value == "object") {
                const { min, max } = value;
                return filled(min) || filled(max) ? [`${f.label} between ${filled(min) ? min : "…"} and ${filled(max) ? max : "…"}`] : [];
            }
            return value ? [`${f.label} = ${value}`] : [];
        });

const numeric = (cell: unknown) => /^-?[\d,]+(\.\d+)?$/.test(String(cell ?? "").trim());

// per loaded board: the widgets whose query details the server says this reader may see
const queryAccess = new WeakMap<object, Array<string>>();

/**
 * Whether the reader may see this widget's query details. The browser cannot tell which tables or columns they may see,
 * so the server decides; until it has answered, and if it cannot, the answer is no.
 */
export const mayShowQuery = (board: VPTypeBI.BoardFull, widget: VPTypeBI.WidgetCompound): boolean => {
    let allowed = queryAccess.get(board);
    if (!allowed) {
        const none: Array<string> = [],
            id = (board as any).key ?? (board as any).id;
        queryAccess.set(board, (allowed = none));
        if (id)
            $U.http
                .query<any>({ url: `/bi/${id}/provenance-access`, background: true } as any)
                .then((r: any) => {
                    queryAccess.set(board, (r?.data ?? r)?.widgets ?? none);
                    m.redraw();
                })
                .catch(() => undefined);
    }
    return allowed.includes((widget as any).id);
};

/** What the popover of a widget's numbers shows. Unknown parts stay out (the popover then says "Not available"). */
export const widgetProvenance = (
    widget: VPTypeBI.WidgetCompound,
    board: VPTypeBI.BoardFull,
    picked?: Record<string, any>,
    withheld = false,
): VPTypeAIChats.Provenance => {
    // The widget's query text (SQL, tables, WHERE conditions, metric formulas) is shown only to people allowed to read
    // the board's details, and not when the server withholds it (a table or column the reader may not see). Everyone
    // else sees the product and the metric names only.
    const readsDetails = $U.auth.can($A.permissions.biBoardDetailsRead, $A.scopes.bi, board),
        canSeeQuery = !withheld && readsDetails,
        sql = canSeeQuery ? widget.query?.trim() || undefined : undefined,
        products = (board.sources ?? [])
            .filter((s) => s.from == "product")
            .map((s) => (s.entity as any)?.name as string | undefined)
            .filter(Boolean) as Array<string>,
        defined = [...(widget.metrics?.single ?? []), ...(widget.metrics?.y ?? [])],
        option: any = widget.option,
        wheres = withoutLiterals(sql ?? "").match(/\bWHERE\b/gi)?.length ?? 0,
        // only the query's own WHERE is listed: one in a subquery or CTE, or a condition elsewhere, makes it incomplete
        allListed = (wheres == 0 || (wheres == 1 && whereConditions(sql).length > 0)) && !filtersOutsideWhere(sql ?? "");
    let rowCount: number | undefined, rowCountLabel: string | undefined;
    // A table widget's rows in the browser may be capped or paged, so its row count is not claimed (reads "Not available").
    if (widget.type == "kpi" && sql && isPlainCount(sql) && numeric(option?.value)) {
        // one COUNT(*) alone, with no grouping or distinct rows: the number is the rows it counted
        rowCount = Number(String(option.value).replace(/,/g, ""));
        rowCountLabel = "rows aggregated";
    }
    // Board filter labels and picked values can be restricted values too, so they are listed only for people allowed to
    // read the board's details. For everyone else no filter is listed and filters read "Not available". When only the
    // query is withheld, the viewer's own picks (already on screen) are still listed, marked as possibly incomplete.
    const filters = canSeeQuery
        ? [...whereConditions(sql), ...boardFilterText(board, widget, picked)]
        : readsDetails && picked
          ? boardFilterText(board, widget, picked)
          : [];
    return {
        product: products.length ? products.join(", ") : undefined,
        tables: queryTables(sql),
        filters,
        // a WHERE we could not read is not "no filters"
        filtersKnown: !!sql && allListed,
        metrics: defined.map((d) => ({
            name: d.label || d.name,
            kind: "semantic" as const,
            formula: canSeeQuery ? d.expression : undefined,
            meaning: canSeeQuery ? d.description : undefined,
        })),
        // measures: the columns the widget defines as metrics and those its query aggregates; a numeric dimension
        // (carrier code) is neither. A withheld query still says which columns it aggregates: those names are the table's
        // own headers, already on screen
        measureColumns: [...(defined.flatMap((d) => [d.label, d.name]).filter(Boolean) as Array<string>), ...aggregateColumns(readsDetails ? widget.query : undefined)],
        rowCount,
        rowCountLabel,
        sql,
        // rows loaded live (`_temp.live`) were filtered on the server from a copy of the query, so the SQL the browser holds
        // lacks the picks; a board filtered as a whole comes back with the executed SQL and no `_temp.live`
        sqlOmits: sql && picked && (widget as any)._temp?.live ? boardFilterText(board, widget, picked) : undefined,
    };
};

interface WidgetSqlDialog extends VPTypeApp.DialogAttributes {
    title: string;
    sql: string;
    /** filters picked on the board that this SQL does not contain */
    omits?: Array<string>;
}

/** The SQL behind a widget's number, opened from its popover. */
export const BIWidgetSql: m.ClosureComponent<WidgetSqlDialog> = ({ attrs }) => {
    (attrs as Required<VPTypeApp.DialogAttributes>)._screen.size = "medium" as any;
    return {
        view: () => (
            <article data-widget-sql>
                <header>
                    <h3 class="vp:text-xl">{$L.l6799}</h3>
                    {m(DialogControls, { dialog: attrs })}
                </header>
                <div>
                    <p>{attrs.title}</p>
                    {!!attrs.omits?.length && (
                        <div data-sql-omits role="note">
                            <p>{$L.l6919}</p>
                            <ul>
                                {attrs.omits.map((f) => (
                                    <li>{f}</li>
                                ))}
                            </ul>
                        </div>
                    )}
                    {m(SyntaxHighlighter, { value: attrs.sql })}
                </div>
            </article>
        ),
    };
};

/** A widget's number with its source popover (View SQL opens the SQL, Lineage the data product's lineage). */
export const widgetNumber = (
    widget: VPTypeBI.WidgetCompound,
    board: VPTypeBI.BoardFull,
    text: string,
    content: m.Children,
    // a table's cells share one provenance: built once per render by the caller
    provenance: VPTypeAIChats.Provenance = widgetProvenance(widget, board, undefined, !mayShowQuery(board, widget)),
): m.Children => {
    if (!isTraceable(provenance)) return content;
    return m(
        TraceableNumber,
        {
            provenance,
            text,
            lineage: (board.sources ?? []).some((s) => s.from == "product"),
            onShow: async (view: "sql" | "lineage") => {
                if (view == "sql" && provenance.sql) return $U.dialog.open(BIWidgetSql, { title: widget.name, sql: provenance.sql, omits: provenance.sqlOmits } as any);
                const id = (board.sources ?? []).find((s) => s.from == "product")?.entity?.id;
                if (id != null) (await import("@modules/workiq/LineageUsage")).openProductLineage(String(id), provenance.tables);
            },
        },
        content,
    );
};
