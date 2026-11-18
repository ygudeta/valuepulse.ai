/**
 * Spreadsheet-style formulas for calculated grid columns, with Sigma's function names and operators:
 * `Margin = [Revenue] - [Cost]`, `If([Delay] > 15, "Late", "On time")`, `CumulativeSum([Revenue])`,
 * `PercentOfTotal([Revenue])`, `DateDiff("day", [Booked], [Flown])`, `[Payload].customer.name`.
 *
 * The formula is parsed (not pasted into SQL) and compiled to a DuckDB expression. Aggregates and window functions run
 * over the current grouping (PARTITION BY the group columns) in the grid's row order, so `Sum([Revenue])` next to a row
 * is that row's group total and `Rank([Revenue], "desc")` ranks within the group. SQLGlot later turns the same
 * expression into the source's dialect when the result is saved back as a view or table.
 */
const ident = (name: string) => `"${name.replace(/"/g, '""')}"`;
const lit = (s: string) => `'${s.replace(/'/g, "''")}'`;

export type Node =
    | { k: "num"; v: string }
    | { k: "str"; v: string }
    | { k: "bool"; v: boolean }
    | { k: "null" }
    | { k: "col"; name: string }
    | { k: "path"; e: Node; keys: Array<string> }
    | { k: "call"; fn: string; args: Array<Node> }
    | { k: "bin"; op: string; l: Node; r: Node }
    | { k: "un"; op: string; e: Node };

/** Where a formula runs: the group columns it partitions by and the row order windows follow. */
export interface FormulaContext {
    partition: Array<string>;
    /** an ORDER BY list (SQL), e.g. `"order_date" ASC, "__vp_row"` */
    order: string;
}
export const DEFAULT_CONTEXT: FormulaContext = { partition: [], order: ident("__vp_row") };

export interface Formula {
    name: string;
    /** the formula as typed (without the name) */
    text: string;
    ast: Node;
    /** DuckDB SQL expression, compiled with the default context */
    sql: string;
    /** uses an aggregate or window function (its value depends on grouping and order) */
    windowed: boolean;
}

// ---------------------------------------------------------------- tokens

type Tok = { t: "num" | "str" | "col" | "id" | "op" | "end"; v: string; at: number };

const tokenize = (src: string): Array<Tok> => {
    const out: Array<Tok> = [];
    let i = 0;
    while (i < src.length) {
        const c = src[i]!;
        if (/\s/.test(c)) {
            i++;
            continue;
        }
        const at = i;
        if (c == '"' || c == "'") {
            let v = "";
            i++;
            for (;;) {
                if (i >= src.length) throw new Error(`A text value starting at ${at + 1} is not closed with ${c}`);
                if (src[i] == c && src[i + 1] == c) ((v += c), (i += 2));
                else if (src[i] == c) {
                    i++;
                    break;
                } else v += src[i++];
            }
            out.push({ t: "str", v, at });
        } else if (c == "[") {
            const end = src.indexOf("]", i);
            if (end < 0) throw new Error(`A column name starting at ${at + 1} is not closed with ]`);
            out.push({ t: "col", v: src.slice(i + 1, end).trim(), at });
            i = end + 1;
        } else if (/[0-9]/.test(c) || (c == "." && /[0-9]/.test(src[i + 1] ?? ""))) {
            const m = /^(\d*\.?\d+(?:[eE][+-]?\d+)?)/.exec(src.slice(i))!;
            out.push({ t: "num", v: m[1]!, at });
            i += m[1]!.length;
        } else if (/[A-Za-z_]/.test(c)) {
            const m = /^[A-Za-z_][A-Za-z0-9_]*/.exec(src.slice(i))!;
            out.push({ t: "id", v: m[0], at });
            i += m[0].length;
        } else {
            const two = src.slice(i, i + 2);
            if (["<=", ">=", "!=", "<>", "=="].includes(two)) {
                out.push({ t: "op", v: two == "==" ? "=" : two, at });
                i += 2;
            } else if ("+-*/^%&=<>(),.".includes(c)) {
                out.push({ t: "op", v: c, at });
                i++;
            } else throw new Error(`Formulas cannot contain ${c}`);
        }
    }
    out.push({ t: "end", v: "", at: src.length });
    return out;
};

// ---------------------------------------------------------------- parser (precedence climbing)

const parse = (src: string): Node => {
    if (/;|--|\/\*/.test(src.replace(/"(?:[^"]|"")*"|'(?:[^']|'')*'/g, ""))) throw new Error("Formulas cannot contain ; or comments");
    const toks = tokenize(src);
    let p = 0;
    const peek = () => toks[p]!;
    const next = () => toks[p++]!;
    const isOp = (v: string) => peek().t == "op" && peek().v == v;
    const isWord = (v: string) => peek().t == "id" && peek().v.toUpperCase() == v;
    const expect = (v: string) => {
        if (!isOp(v)) throw new Error(`Expected ${v} at ${peek().at + 1}${peek().t == "end" ? " (end of formula)" : ` near "${peek().v}"`}`);
        next();
    };

    const or = (): Node => {
        let l = and();
        while (isWord("OR")) (next(), (l = { k: "bin", op: "OR", l, r: and() }));
        return l;
    };
    const and = (): Node => {
        let l = not();
        while (isWord("AND")) (next(), (l = { k: "bin", op: "AND", l, r: not() }));
        return l;
    };
    const not = (): Node => (isWord("NOT") ? (next(), { k: "un", op: "NOT", e: not() }) : cmp());
    const cmp = (): Node => {
        let l = concat();
        while (peek().t == "op" && ["=", "!=", "<>", "<", "<=", ">", ">="].includes(peek().v)) {
            const op = next().v;
            l = { k: "bin", op: op == "!=" ? "<>" : op, l, r: concat() };
        }
        return l;
    };
    const concat = (): Node => {
        let l = add();
        while (isOp("&")) (next(), (l = { k: "bin", op: "&", l, r: add() }));
        return l;
    };
    const add = (): Node => {
        let l = mul();
        while (isOp("+") || isOp("-")) {
            const op = next().v;
            l = { k: "bin", op, l, r: mul() };
        }
        return l;
    };
    const mul = (): Node => {
        let l = unary();
        while (isOp("*") || isOp("/") || isOp("%")) {
            const op = next().v;
            l = { k: "bin", op, l, r: unary() };
        }
        return l;
    };
    const unary = (): Node => (isOp("-") ? (next(), { k: "un", op: "-", e: unary() }) : isOp("+") ? (next(), unary()) : pow());
    const pow = (): Node => {
        const l = postfix();
        // right-associative: 2^3^2 = 2^(3^2)
        return isOp("^") ? (next(), { k: "bin", op: "^", l, r: unary() }) : l;
    };
    const postfix = (): Node => {
        let e = primary();
        // JSON / variant navigation: [Payload].customer.name
        const keys: Array<string> = [];
        while (isOp(".")) {
            next();
            const t = next();
            if (t.t != "id" && t.t != "num" && t.t != "str") throw new Error(`Expected a key after . at ${t.at + 1}`);
            keys.push(t.v);
        }
        if (keys.length) e = { k: "path", e, keys };
        return e;
    };
    const primary = (): Node => {
        const t = next();
        if (t.t == "num") return { k: "num", v: t.v };
        if (t.t == "str") return { k: "str", v: t.v };
        if (t.t == "col") {
            if (!t.v) throw new Error(`Empty column name [] at ${t.at + 1}`);
            return { k: "col", name: t.v };
        }
        if (t.t == "op" && t.v == "(") {
            const e = or();
            expect(")");
            return e;
        }
        if (t.t == "id") {
            const u = t.v.toUpperCase();
            if (u == "TRUE" || u == "FALSE") return { k: "bool", v: u == "TRUE" };
            if (u == "NULL") return { k: "null" };
            if (!isOp("(")) throw new Error(`${t.v} is not a function or value — columns go in brackets: [${t.v}]`);
            next();
            const args: Array<Node> = [];
            if (!isOp(")")) {
                args.push(or());
                while (isOp(",")) (next(), args.push(or()));
            }
            expect(")");
            return { k: "call", fn: t.v, args };
        }
        if (t.t == "end") throw new Error("The formula ends too early");
        throw new Error(`Unexpected "${t.v}" at ${t.at + 1}`);
    };

    const e = or();
    if (peek().t != "end") throw new Error(`Unexpected "${peek().v}" at ${peek().at + 1}`);
    return e;
};

// ---------------------------------------------------------------- function library

export type FnCategory =
    | "Aggregate"
    | "Window"
    | "Logical"
    | "Math"
    | "Text"
    | "Date"
    | "Type"
    | "Financial"
    | "Geography"
    | "Array";

interface Fn {
    name: string;
    cat: FnCategory;
    sig: string;
    desc: string;
    min: number;
    max: number;
    /** aggregate / window: depends on grouping and row order */
    windowed?: boolean;
    sql: (a: Array<string>, n: Array<Node>, ctx: FormulaContext) => string;
}

const over = (ctx: FormulaContext, ordered = false, frame = "") =>
    `OVER (${[
        ctx.partition.length ? `PARTITION BY ${ctx.partition.join(", ")}` : "",
        ordered ? `ORDER BY ${ctx.order}` : "",
        frame,
    ]
        .filter(Boolean)
        .join(" ")})`;
const cond = (cs: Array<string>) => cs.map((c) => `(${c})`).join(" AND ");
const UNITS = ["year", "quarter", "month", "week", "day", "hour", "minute", "second"];
const unitOf = (n: Node | undefined, fn: string) => {
    const u = n?.k == "str" ? n.v.toLowerCase().replace(/s$/, "") : "";
    if (!UNITS.includes(u)) throw new Error(`${fn} needs a unit in quotes: ${UNITS.map((x) => `"${x}"`).join(", ")}`);
    return u;
};
const num = (n: Node | undefined, fallback: number) => (n?.k == "num" ? Number(n.v) : n ? NaN : fallback);
const dir = (n: Node | undefined) => {
    const v = n?.k == "str" ? n.v.toLowerCase() : "asc";
    if (v != "asc" && v != "desc") throw new Error('The direction is "asc" or "desc"');
    return v.toUpperCase();
};
/** Sigma strftime-style formats are already %Y-%m-%d; Excel-like yyyy-mm-dd is mapped. */
const dateFormat = (f: string) =>
    f.includes("%")
        ? f
        : f
              .replace(/yyyy/gi, "%Y")
              .replace(/yy/gi, "%y")
              .replace(/mmmm/g, "%B")
              .replace(/mmm/g, "%b")
              .replace(/MM/g, "%m")
              .replace(/dd/gi, "%d")
              .replace(/HH/g, "%H")
              .replace(/mm/g, "%M")
              .replace(/ss/g, "%S");

const FNS: Record<string, Fn> = {};
const def = (
    cat: FnCategory,
    name: string,
    sig: string,
    desc: string,
    min: number,
    max: number,
    sql: Fn["sql"],
    windowed = false,
) => (FNS[name.toUpperCase()] = { name, cat, sig, desc, min, max, sql, windowed });

// --- Aggregate: over the current group (the whole result without grouping), repeated on every row
const aggregate = (name: string, desc: string, fn: (a: Array<string>) => string, min = 1, max = 1, sig = `${name}([column])`) =>
    def("Aggregate", name, sig, desc, min, max, (a, _n, ctx) => `${fn(a)} ${over(ctx)}`, true);
const aggregateIf = (name: string, desc: string, fn: (v: string) => string) =>
    def(
        "Aggregate",
        name,
        `${name}([column], condition, [condition 2], ...)`,
        desc,
        2,
        20,
        (a, _n, ctx) => `${fn(`CASE WHEN ${cond(a.slice(1))} THEN ${a[0]} END`)} ${over(ctx)}`,
        true,
    );
aggregate("Sum", "Sum of the column over the group", (a) => `sum(${a[0]})`);
aggregate("Avg", "Average over the group", (a) => `avg(${a[0]})`);
aggregate("Min", "Smallest value in the group", (a) => `min(${a[0]})`);
aggregate("Max", "Largest value in the group", (a) => `max(${a[0]})`);
aggregate("Median", "Median of the group", (a) => `median(${a[0]})`);
aggregate("Count", "Number of non-empty values (Count() counts rows)", (a) => (a.length ? `count(${a[0]})` : "count(*)"), 0, 1, "Count([column])");
aggregate("CountDistinct", "Number of different values in the group", (a) => `count(DISTINCT ${a[0]})`);
aggregate("StdDev", "Sample standard deviation over the group", (a) => `stddev_samp(${a[0]})`);
aggregate("Variance", "Sample variance over the group", (a) => `var_samp(${a[0]})`);
aggregate("VariancePop", "Population variance over the group", (a) => `var_pop(${a[0]})`);
aggregate("Corr", "Correlation of two columns over the group", (a) => `corr(${a[0]}, ${a[1]})`, 2, 2, "Corr([y], [x])");
aggregate("SumProduct", "Sum of the row-by-row products", (a) => `sum(${a[0]} * ${a[1]})`, 2, 2, "SumProduct([a], [b])");
aggregate("PercentileCont", "Interpolated percentile (0–1) of the group", (a) => `quantile_cont(${a[0]}, ${a[1]})`, 2, 2, "PercentileCont([column], 0.9)");
aggregate("PercentileDisc", "Percentile (0–1) taken from an actual value", (a) => `quantile_disc(${a[0]}, ${a[1]})`, 2, 2, "PercentileDisc([column], 0.9)");
aggregate("RegressionSlope", "Slope of the least-squares line of y on x", (a) => `regr_slope(${a[0]}, ${a[1]})`, 2, 2, "RegressionSlope([y], [x])");
aggregate("RegressionIntercept", "Intercept of the least-squares line", (a) => `regr_intercept(${a[0]}, ${a[1]})`, 2, 2, "RegressionIntercept([y], [x])");
aggregate("RegressionR2", "R² of the least-squares line", (a) => `regr_r2(${a[0]}, ${a[1]})`, 2, 2, "RegressionR2([y], [x])");
aggregate("ListAgg", "The group's values joined into one text", (a) => `string_agg(CAST(${a[0]} AS VARCHAR), ${a[1] ?? "', '"})`, 1, 2, 'ListAgg([column], [", "])');
aggregate("ArrayAgg", "The group's values as a list", (a) => `list(${a[0]})`);
aggregateIf("SumIf", "Sum where every condition is true", (v) => `sum(${v})`);
aggregateIf("AvgIf", "Average where every condition is true", (v) => `avg(${v})`);
aggregateIf("MinIf", "Smallest value where every condition is true", (v) => `min(${v})`);
aggregateIf("MaxIf", "Largest value where every condition is true", (v) => `max(${v})`);
aggregateIf("CountDistinctIf", "Different values where every condition is true", (v) => `count(DISTINCT ${v})`);
def("Aggregate", "CountIf", "CountIf(condition, [condition 2], ...)", "Rows where every condition is true", 1, 20, (a, _n, ctx) => `count(CASE WHEN ${cond(a)} THEN 1 END) ${over(ctx)}`, true);
def("Aggregate", "PercentOfTotal", "PercentOfTotal([column])", "The row's share of the group total (0–1)", 1, 1, (a, _n, ctx) => `(${a[0]}) / NULLIF(sum(${a[0]}) ${over(ctx)}, 0)`, true);
def("Aggregate", "GrandTotal", "GrandTotal([column])", "Total over the whole result, ignoring groups", 1, 1, (a) => `sum(${a[0]}) OVER ()`, true);

// --- Window: in the grid's row order (its sort, else the date column, else as loaded), within the group
const win = (name: string, desc: string, fn: (a: Array<string>, n: Array<Node>, ctx: FormulaContext) => string, min: number, max: number, sig: string) =>
    def("Window", name, sig, desc, min, max, fn, true);
const cumulative = (name: string, f: string, desc: string) =>
    win(name, desc, (a, _n, ctx) => `${f}(${a[0]}) ${over(ctx, true, "ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW")}`, 1, 1, `${name}([column])`);
cumulative("CumulativeSum", "sum", "Running total");
cumulative("CumulativeAvg", "avg", "Running average");
cumulative("CumulativeCount", "count", "Running count of values");
cumulative("CumulativeMin", "min", "Smallest value so far");
cumulative("CumulativeMax", "max", "Largest value so far");
cumulative("CumulativeStdDev", "stddev_samp", "Running standard deviation");
cumulative("CumulativeVariance", "var_samp", "Running variance");
const moving = (name: string, f: string, desc: string) =>
    win(
        name,
        desc,
        (a, n, ctx) => {
            const above = num(n[1], 0),
                below = num(n[2], 0);
            if (!Number.isInteger(above) || !Number.isInteger(below) || above < 0 || below < 0)
                throw new Error(`${name}: the window sizes are whole numbers, e.g. ${name}([Revenue], 2)`);
            return `${f}(${a[0]}) ${over(ctx, true, `ROWS BETWEEN ${above} PRECEDING AND ${below} FOLLOWING`)}`;
        },
        2,
        3,
        `${name}([column], rows before, [rows after])`,
    );
moving("MovingAvg", "avg", "Average over a sliding window of rows (MovingAvg([x], 2) = this row and the 2 before)");
moving("MovingSum", "sum", "Sum over a sliding window of rows");
moving("MovingCount", "count", "Count over a sliding window of rows");
moving("MovingMin", "min", "Smallest value in a sliding window");
moving("MovingMax", "max", "Largest value in a sliding window");
moving("MovingStdDev", "stddev_samp", "Standard deviation in a sliding window");
moving("MovingVariance", "var_samp", "Variance in a sliding window");
win("Lag", "The value n rows before (default 1)", (a, _n, ctx) => `lag(${a[0]}, ${a[1] ?? 1}${a[2] ? `, ${a[2]}` : ""}) ${over(ctx, true)}`, 1, 3, "Lag([column], [rows], [default])");
win("Lead", "The value n rows after (default 1)", (a, _n, ctx) => `lead(${a[0]}, ${a[1] ?? 1}${a[2] ? `, ${a[2]}` : ""}) ${over(ctx, true)}`, 1, 3, "Lead([column], [rows], [default])");
win("First", "The first value in the group", (a, _n, ctx) => `first_value(${a[0]}) ${over(ctx, true, "ROWS BETWEEN UNBOUNDED PRECEDING AND UNBOUNDED FOLLOWING")}`, 1, 1, "First([column])");
win("Last", "The last value in the group", (a, _n, ctx) => `last_value(${a[0]}) ${over(ctx, true, "ROWS BETWEEN UNBOUNDED PRECEDING AND UNBOUNDED FOLLOWING")}`, 1, 1, "Last([column])");
win("FirstNonNull", "The first non-empty value in the group", (a, _n, ctx) => `first_value(${a[0]} IGNORE NULLS) ${over(ctx, true, "ROWS BETWEEN UNBOUNDED PRECEDING AND UNBOUNDED FOLLOWING")}`, 1, 1, "FirstNonNull([column])");
win("LastNonNull", "The last non-empty value in the group", (a, _n, ctx) => `last_value(${a[0]} IGNORE NULLS) ${over(ctx, true, "ROWS BETWEEN UNBOUNDED PRECEDING AND UNBOUNDED FOLLOWING")}`, 1, 1, "LastNonNull([column])");
win("FillDown", "Empty cells take the last value above them", (a, _n, ctx) => `last_value(${a[0]} IGNORE NULLS) ${over(ctx, true, "ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW")}`, 1, 1, "FillDown([column])");
win("Nth", "The nth value in the group", (a, _n, ctx) => `nth_value(${a[0]}, ${a[1]}) ${over(ctx, true, "ROWS BETWEEN UNBOUNDED PRECEDING AND UNBOUNDED FOLLOWING")}`, 2, 2, "Nth([column], n)");
win("RowNumber", "1, 2, 3 … in row order", (_a, _n, ctx) => `row_number() ${over(ctx, true)}`, 0, 0, "RowNumber()");
win("Ntile", "Bucket number 1..n in row order", (a, _n, ctx) => `ntile(${a[0]}) ${over(ctx, true)}`, 1, 1, "Ntile(n)");
win("CumeDist", "Share of rows at or before this one", (_a, _n, ctx) => `cume_dist() ${over(ctx, true)}`, 0, 0, "CumeDist()");
const ranker = (name: string, f: string, desc: string) =>
    win(
        name,
        desc,
        (a, n, ctx) =>
            `${f}() ${over({ ...ctx, order: a.length ? `${a[0]} ${dir(n[1])} NULLS LAST` : ctx.order }, true)}`,
        0,
        2,
        `${name}([column], ["asc" | "desc"])`,
    );
ranker("Rank", "rank", "Rank by a column (ties share a rank, gaps after)");
ranker("RankDense", "dense_rank", "Rank by a column, no gaps after ties");
ranker("RankPercentile", "percent_rank", "Percentile rank 0–1 by a column");

// --- Logical
def("Logical", "If", "If(condition, value, [condition 2, value 2], ..., [else])", "The first value whose condition is true", 2, 41, (a) => {
    let s = "CASE";
    for (let i = 0; i + 1 < a.length; i += 2) s += ` WHEN ${a[i]} THEN ${a[i + 1]}`;
    return `${s}${a.length % 2 ? ` ELSE ${a.at(-1)}` : ""} END`;
});
def("Logical", "Switch", "Switch([column], match 1, value 1, ..., [else])", "The value paired with the first match", 3, 41, (a) => {
    let s = `CASE ${a[0]}`;
    for (let i = 1; i + 1 < a.length; i += 2) s += ` WHEN ${a[i]} THEN ${a[i + 1]}`;
    return `${s}${a.length % 2 == 0 ? ` ELSE ${a.at(-1)}` : ""} END`;
});
def("Logical", "Choose", "Choose(index, value 1, value 2, ...)", "The value at the index (1-based)", 2, 41, (a) => `CASE ${a[0]} ${a.slice(1).map((v, i) => `WHEN ${i + 1} THEN ${v}`).join(" ")} END`);
// Excel-style logic as functions (the operators AND / OR / NOT do the same)
def("Logical", "And", "And(condition 1, condition 2, ...)", "True when every condition is true", 1, 40, (a) => `(${a.map((x) => `(${x})`).join(" AND ")})`);
def("Logical", "Or", "Or(condition 1, condition 2, ...)", "True when any condition is true", 1, 40, (a) => `(${a.map((x) => `(${x})`).join(" OR ")})`);
def("Logical", "Not", "Not(condition)", "True when the condition is false", 1, 1, (a) => `(NOT (${a[0]}))`);
def("Logical", "Coalesce", "Coalesce(value 1, value 2, ...)", "The first value that is not empty", 1, 40, (a) => `coalesce(${a.join(", ")})`);
def("Logical", "Zn", "Zn([column])", "0 when empty (so sums with empty cells aren't empty)", 1, 1, (a) => `coalesce(${a[0]}, 0)`);
def("Logical", "IsNull", "IsNull([column])", "True when empty", 1, 1, (a) => `(${a[0]} IS NULL)`);
def("Logical", "IsNotNull", "IsNotNull([column])", "True when not empty", 1, 1, (a) => `(${a[0]} IS NOT NULL)`);
def("Logical", "Between", "Between([column], low, high)", "True when low ≤ value ≤ high", 3, 3, (a) => `(${a[0]} BETWEEN ${a[1]} AND ${a[2]})`);
def("Logical", "In", "In([column], value 1, value 2, ...)", "True when the value is one of the list", 2, 200, (a) => `(${a[0]} IN (${a.slice(1).join(", ")}))`);

// --- Math
const m1 = (name: string, f: string, desc: string) => def("Math", name, `${name}(number)`, desc, 1, 1, (a) => `${f}(${a[0]})`);
m1("Abs", "abs", "Absolute value");
m1("Ceiling", "ceil", "Round up to a whole number");
m1("Floor", "floor", "Round down to a whole number");
m1("Sqrt", "sqrt", "Square root");
m1("Exp", "exp", "e to the power of the number");
m1("Ln", "ln", "Natural logarithm");
m1("Sign", "sign", "-1, 0 or 1");
m1("Sin", "sin", "Sine (radians)");
m1("Cos", "cos", "Cosine (radians)");
m1("Tan", "tan", "Tangent (radians)");
m1("Asin", "asin", "Arc sine");
m1("Acos", "acos", "Arc cosine");
m1("Atan", "atan", "Arc tangent");
m1("Cot", "cot", "Cotangent");
m1("Degrees", "degrees", "Radians to degrees");
m1("Radians", "radians", "Degrees to radians");
def("Math", "Int", "Int(number)", "The whole-number part (toward zero)", 1, 1, (a) => `CAST(trunc(${a[0]}) AS BIGINT)`);
def("Math", "Trunc", "Trunc(number, [decimals])", "Cut off decimals without rounding", 1, 2, (a) => (a[1] ? `trunc(${a[0]} * pow(10, ${a[1]})) / pow(10, ${a[1]})` : `trunc(${a[0]})`));
def("Math", "Round", "Round(number, [decimals])", "Round to the given decimals (default 0)", 1, 2, (a) => `round(${a[0]}, ${a[1] ?? 0})`);
def("Math", "RoundUp", "RoundUp(number, [decimals])", "Round away from zero", 1, 2, (a) => `ceil(${a[0]} * pow(10, ${a[1] ?? 0})) / pow(10, ${a[1] ?? 0})`);
def("Math", "RoundDown", "RoundDown(number, [decimals])", "Round toward zero", 1, 2, (a) => `floor(${a[0]} * pow(10, ${a[1] ?? 0})) / pow(10, ${a[1] ?? 0})`);
def("Math", "MRound", "MRound(number, multiple)", "Round to the nearest multiple", 2, 2, (a) => `round(${a[0]} / ${a[1]}) * ${a[1]}`);
def("Math", "Power", "Power(number, power)", "Number raised to a power", 2, 2, (a) => `power(${a[0]}, ${a[1]})`);
def("Math", "Mod", "Mod(number, divisor)", "Remainder after division", 2, 2, (a) => `(${a[0]} % ${a[1]})`);
def("Math", "Div", "Div(number, divisor)", "Whole-number division", 2, 2, (a) => `(${a[0]} // ${a[1]})`);
def("Math", "Log", "Log(number, [base])", "Logarithm (base 10 by default)", 1, 2, (a) => (a[1] ? `(ln(${a[0]}) / ln(${a[1]}))` : `log10(${a[0]})`));
def("Math", "Pi", "Pi()", "3.14159…", 0, 0, () => "pi()");
def("Math", "Atan2", "Atan2(y, x)", "Angle of the point (x, y)", 2, 2, (a) => `atan2(${a[0]}, ${a[1]})`);
def("Math", "Greatest", "Greatest(value 1, value 2, ...)", "The largest of the values", 1, 40, (a) => `greatest(${a.join(", ")})`);
def("Math", "Least", "Least(value 1, value 2, ...)", "The smallest of the values", 1, 40, (a) => `least(${a.join(", ")})`);
def("Math", "IsEven", "IsEven(number)", "True for even numbers", 1, 1, (a) => `(CAST(trunc(${a[0]}) AS BIGINT) % 2 = 0)`);
def("Math", "IsOdd", "IsOdd(number)", "True for odd numbers", 1, 1, (a) => `(CAST(trunc(${a[0]}) AS BIGINT) % 2 <> 0)`);
def("Math", "RowAvg", "RowAvg(value 1, value 2, ...)", "Average of the values on this row (empty ones skipped)", 1, 40, (a) =>
    `(${a.map((x) => `coalesce(${x}, 0)`).join(" + ")}) / NULLIF(${a.map((x) => `(CASE WHEN ${x} IS NULL THEN 0 ELSE 1 END)`).join(" + ")}, 0)`,
);
def("Math", "BinFixed", "BinFixed([column], min, max, bins)", "Bucket 1..bins of equal width between min and max (0 below, bins+1 above)", 4, 4, (a) =>
    `CASE WHEN ${a[0]} < ${a[1]} THEN 0 WHEN ${a[0]} >= ${a[2]} THEN ${a[3]} + 1 ELSE CAST(floor((${a[0]} - ${a[1]}) / ((${a[2]} - ${a[1]}) / ${a[3]})) AS BIGINT) + 1 END`,
);

// --- Text
const t1 = (name: string, f: string, desc: string) => def("Text", name, `${name}(text)`, desc, 1, 1, (a) => `${f}(${a[0]})`);
t1("Lower", "lower", "lower case");
t1("Upper", "upper", "UPPER CASE");
t1("Trim", "trim", "Spaces removed at both ends");
t1("LTrim", "ltrim", "Spaces removed at the start");
t1("RTrim", "rtrim", "Spaces removed at the end");
t1("Reverse", "reverse", "Characters in reverse order");
t1("MD5", "md5", "MD5 hash");
t1("SHA256", "sha256", "SHA-256 hash");
def("Text", "Len", "Len(text)", "Number of characters", 1, 1, (a) => `length(CAST(${a[0]} AS VARCHAR))`);
def("Text", "Proper", "Proper(text)", "Capitalize Each Word", 1, 1, (a) =>
    `array_to_string(list_transform(string_split(lower(${a[0]}), ' '), w -> upper(w[1]) || w[2:]), ' ')`,
);
def("Text", "Concat", "Concat(text 1, text 2, ...)", "Texts joined (empty ones skipped)", 1, 40, (a) => `concat(${a.join(", ")})`);
def("Text", "Left", "Left(text, n)", "The first n characters", 2, 2, (a) => `left(CAST(${a[0]} AS VARCHAR), ${a[1]})`);
def("Text", "Right", "Right(text, n)", "The last n characters", 2, 2, (a) => `right(CAST(${a[0]} AS VARCHAR), ${a[1]})`);
def("Text", "Mid", "Mid(text, start, [length])", "Characters from start (1-based)", 2, 3, (a) => `substring(CAST(${a[0]} AS VARCHAR), ${a[1]}${a[2] ? `, ${a[2]}` : ""})`);
def("Text", "Substring", "Substring(text, start, [length])", "Characters from start (1-based)", 2, 3, (a) => `substring(CAST(${a[0]} AS VARCHAR), ${a[1]}${a[2] ? `, ${a[2]}` : ""})`);
def("Text", "Contains", "Contains(text, search)", "True when the text contains the search (case-sensitive)", 2, 2, (a) => `contains(CAST(${a[0]} AS VARCHAR), ${a[1]})`);
def("Text", "StartsWith", "StartsWith(text, prefix)", "True when the text starts with the prefix", 2, 2, (a) => `starts_with(CAST(${a[0]} AS VARCHAR), ${a[1]})`);
def("Text", "EndsWith", "EndsWith(text, suffix)", "True when the text ends with the suffix", 2, 2, (a) => `ends_with(CAST(${a[0]} AS VARCHAR), ${a[1]})`);
def("Text", "Find", "Find(text, search)", "Position of the search (1-based, 0 = not found)", 2, 2, (a) => `strpos(CAST(${a[0]} AS VARCHAR), ${a[1]})`);
def("Text", "Like", "Like(text, pattern)", "SQL pattern match: % any text, _ one character", 2, 2, (a) => `(CAST(${a[0]} AS VARCHAR) LIKE ${a[1]})`);
def("Text", "ILike", "ILike(text, pattern)", "Like, ignoring case", 2, 2, (a) => `(CAST(${a[0]} AS VARCHAR) ILIKE ${a[1]})`);
def("Text", "Replace", "Replace(text, search, replacement)", "Every occurrence replaced", 3, 3, (a) => `replace(CAST(${a[0]} AS VARCHAR), ${a[1]}, ${a[2]})`);
def("Text", "Repeat", "Repeat(text, n)", "The text n times", 2, 2, (a) => `repeat(${a[0]}, ${a[1]})`);
def("Text", "LPad", "LPad(text, length, [pad])", "Padded on the left to a length", 2, 3, (a) => `lpad(CAST(${a[0]} AS VARCHAR), ${a[1]}, ${a[2] ?? "' '"})`);
def("Text", "RPad", "RPad(text, length, [pad])", "Padded on the right to a length", 2, 3, (a) => `rpad(CAST(${a[0]} AS VARCHAR), ${a[1]}, ${a[2] ?? "' '"})`);
def("Text", "SplitPart", "SplitPart(text, delimiter, n)", "The nth piece when split by the delimiter", 3, 3, (a) => `split_part(CAST(${a[0]} AS VARCHAR), ${a[1]}, ${a[2]})`);
def("Text", "RegexpMatch", "RegexpMatch(text, pattern)", "True when the regular expression matches", 2, 2, (a) => `regexp_matches(CAST(${a[0]} AS VARCHAR), ${a[1]})`);
def("Text", "RegexpExtract", "RegexpExtract(text, pattern, [group])", "The part matching the regular expression", 2, 3, (a) => `regexp_extract(CAST(${a[0]} AS VARCHAR), ${a[1]}${a[2] ? `, ${a[2]}` : ""})`);
def("Text", "RegexpReplace", "RegexpReplace(text, pattern, replacement)", "Every match replaced", 3, 3, (a) => `regexp_replace(CAST(${a[0]} AS VARCHAR), ${a[1]}, ${a[2]}, 'g')`);
def("Text", "RegexpCount", "RegexpCount(text, pattern)", "Number of matches", 2, 2, (a) => `len(regexp_extract_all(CAST(${a[0]} AS VARCHAR), ${a[1]}))`);
def("Text", "UrlPart", "UrlPart(url, part)", 'Part of a URL: "host", "path", "query", "protocol"', 2, 2, (a, n) => {
    const part = n[1]?.k == "str" ? n[1].v.toLowerCase() : "";
    const re: Record<string, string> = {
        protocol: "^([a-zA-Z][a-zA-Z0-9+.-]*):",
        host: "^[a-zA-Z][a-zA-Z0-9+.-]*://([^/:?#]+)",
        path: "^[a-zA-Z][a-zA-Z0-9+.-]*://[^/?#]*([^?#]*)",
        query: "\\?([^#]*)",
    };
    if (!re[part]) throw new Error('UrlPart: the part is "host", "path", "query" or "protocol"');
    return `regexp_extract(${a[0]}, ${lit(re[part]!)}, 1)`;
});

// --- Date
const d1 = (name: string, f: string, desc: string) => def("Date", name, `${name}(date)`, desc, 1, 1, (a) => `${f}(${a[0]})`);
d1("Year", "year", "The year");
d1("Quarter", "quarter", "1–4");
d1("Month", "month", "1–12");
d1("Day", "day", "Day of the month");
d1("DayOfYear", "dayofyear", "1–366");
d1("Hour", "hour", "0–23");
d1("Minute", "minute", "0–59");
d1("Second", "second", "0–59");
d1("MonthName", "monthname", "January … December");
d1("WeekdayName", "dayname", "Monday … Sunday");
d1("LastDay", "last_day", "Last day of the month");
d1("EndOfMonth", "last_day", "Last day of the month");
def("Date", "Weekday", "Weekday(date)", "1 = Sunday … 7 = Saturday", 1, 1, (a) => `(dayofweek(${a[0]}) + 1)`);
def("Date", "Today", "Today()", "Today's date", 0, 0, () => "current_date");
def("Date", "Now", "Now()", "The current date and time", 0, 0, () => "now()");
def("Date", "MakeDate", "MakeDate(year, month, day)", "A date from its parts", 3, 3, (a) => `make_date(CAST(${a[0]} AS BIGINT), CAST(${a[1]} AS BIGINT), CAST(${a[2]} AS BIGINT))`);
def("Date", "DateTrunc", 'DateTrunc("month", date)', "Start of the year / quarter / month / week / day …", 2, 2, (a, n) => `date_trunc('${unitOf(n[0], "DateTrunc")}', ${a[1]})`);
def("Date", "DatePart", 'DatePart("month", date)', "A part of the date as a number", 2, 2, (a, n) => `date_part('${unitOf(n[0], "DatePart")}', ${a[1]})`);
def("Date", "DateDiff", 'DateDiff("day", start, end)', "Boundaries crossed between two dates (end − start)", 3, 3, (a, n) => `date_diff('${unitOf(n[0], "DateDiff")}', ${a[1]}, ${a[2]})`);
def("Date", "DateAdd", 'DateAdd("month", n, date)', "The date moved by n units (negative = back)", 3, 3, (a, n) => {
    const u = unitOf(n[0], "DateAdd");
    const amount = u == "quarter" ? `to_months(CAST(${a[1]} AS INTEGER) * 3)` : `to_${u}s(CAST(${a[1]} AS INTEGER))`;
    return `(${a[2]} + ${amount})`;
});
def("Date", "DateFormat", 'DateFormat(date, "%Y-%m")', "The date as text (%Y %m %d %H %M %S, or yyyy-mm-dd)", 2, 2, (a, n) =>
    `strftime(${a[0]}, ${n[1]?.k == "str" ? lit(dateFormat(n[1].v)) : a[1]})`,
);
def("Date", "DateParse", 'DateParse(text, "%Y-%m-%d")', "Text read as a date with a format", 2, 2, (a, n) =>
    `try_strptime(CAST(${a[0]} AS VARCHAR), ${n[1]?.k == "str" ? lit(dateFormat(n[1].v)) : a[1]})`,
);
def("Date", "DateFromUnix", "DateFromUnix(seconds)", "A timestamp from Unix seconds", 1, 1, (a) => `to_timestamp(${a[0]})`);
def("Date", "DateFromUnixMs", "DateFromUnixMs(milliseconds)", "A timestamp from Unix milliseconds", 1, 1, (a) => `epoch_ms(CAST(${a[0]} AS BIGINT))`);
def("Date", "BusinessDays", "BusinessDays(start, end)", "Weekdays (Mon–Fri) from start up to end", 2, 2, (a) =>
    `(SELECT count(*) FROM range(CAST(${a[0]} AS DATE), CAST(${a[1]} AS DATE), INTERVAL 1 DAY) AS r(d) WHERE dayofweek(d) BETWEEN 1 AND 5)`,
);
def("Date", "InDateRange", 'InDateRange(date, "month", [offset])', "True when the date is in the current (offset 0) or an earlier/later period", 2, 3, (a, n) => {
    const u = unitOf(n[1], "InDateRange"),
        off = num(n[2], 0);
    const start = `date_trunc('${u}', current_date)${off ? ` + to_${u == "quarter" ? "month" : u}s(${u == "quarter" ? off * 3 : off})` : ""}`;
    return `(${a[0]} >= ${start} AND ${a[0]} < ${start} + to_${u == "quarter" ? "month" : u}s(${u == "quarter" ? 3 : 1}))`;
});
def("Date", "ConvertTimezone", 'ConvertTimezone(timestamp, "America/New_York")', "A UTC time shown in another time zone", 2, 2, (a) => `timezone(${a[1]}, CAST(${a[0]} AS TIMESTAMPTZ))`);

// --- Type
def("Type", "Number", "Number(value)", "As a number (empty when it isn't one)", 1, 1, (a) => `try_cast(${a[0]} AS DOUBLE)`);
def("Type", "Text", "Text(value)", "As text", 1, 1, (a) => `CAST(${a[0]} AS VARCHAR)`);
def("Type", "Date", "Date(value)", "As a date (empty when it isn't one)", 1, 1, (a) => `try_cast(${a[0]} AS DATE)`);
def("Type", "Datetime", "Datetime(value)", "As a date and time", 1, 1, (a) => `try_cast(${a[0]} AS TIMESTAMP)`);
def("Type", "Logical", "Logical(value)", "As true / false", 1, 1, (a) => `try_cast(${a[0]} AS BOOLEAN)`);
def("Type", "Json", "Json(text)", "Text read as JSON (then [Col].key navigates it)", 1, 1, (a) => `try_cast(${a[0]} AS JSON)`);

// --- Financial
def("Financial", "CAGR", "CAGR(start value, end value, periods)", "Compound annual growth rate", 3, 3, (a) => `(power(${a[1]} / NULLIF(${a[0]}, 0), 1.0 / ${a[2]}) - 1)`);
def("Financial", "Pmt", "Pmt(rate, periods, present value, [future value], [type])", "Payment per period of a loan", 3, 5, (a) => {
    const [r, n, pv, fv = "0", type = "0"] = a;
    return `CASE WHEN ${r} = 0 THEN -(${pv} + ${fv}) / ${n} ELSE -(${r}) * (${pv} * power(1 + ${r}, ${n}) + ${fv}) / ((1 + ${r} * ${type}) * (power(1 + ${r}, ${n}) - 1)) END`;
});
def("Financial", "FV", "FV(rate, periods, payment, [present value], [type])", "Future value", 3, 5, (a) => {
    const [r, n, pmt, pv = "0", type = "0"] = a;
    return `CASE WHEN ${r} = 0 THEN -(${pv} + ${pmt} * ${n}) ELSE -(${pv} * power(1 + ${r}, ${n}) + ${pmt} * (1 + ${r} * ${type}) * (power(1 + ${r}, ${n}) - 1) / ${r}) END`;
});
def("Financial", "PV", "PV(rate, periods, payment, [future value], [type])", "Present value", 3, 5, (a) => {
    const [r, n, pmt, fv = "0", type = "0"] = a;
    return `CASE WHEN ${r} = 0 THEN -(${fv} + ${pmt} * ${n}) ELSE -(${fv} + ${pmt} * (1 + ${r} * ${type}) * (power(1 + ${r}, ${n}) - 1) / ${r}) / power(1 + ${r}, ${n}) END`;
});
def("Financial", "Effect", "Effect(nominal rate, periods per year)", "Effective annual rate", 2, 2, (a) => `(power(1 + ${a[0]} / ${a[1]}, ${a[1]}) - 1)`);
def("Financial", "Nominal", "Nominal(effective rate, periods per year)", "Nominal annual rate", 2, 2, (a) => `(${a[1]} * (power(1 + ${a[0]}, 1.0 / ${a[1]}) - 1))`);

// --- Geography (great-circle on lat/lon degrees)
def("Geography", "DistanceGlobe", "DistanceGlobe(lat 1, lon 1, lat 2, lon 2, [\"km\" | \"mi\"])", "Great-circle distance between two points", 4, 5, (a, n) => {
    const r = n[4]?.k == "str" && /^mi/i.test(n[4].v) ? 3958.8 : 6371.0;
    return `(2 * ${r} * asin(sqrt(power(sin(radians(${a[2]} - ${a[0]}) / 2), 2) + cos(radians(${a[0]})) * cos(radians(${a[2]})) * power(sin(radians(${a[3]} - ${a[1]}) / 2), 2))))`;
});
def("Geography", "DistancePlane", "DistancePlane(x1, y1, x2, y2)", "Straight-line distance", 4, 4, (a) => `sqrt(power(${a[2]} - ${a[0]}, 2) + power(${a[3]} - ${a[1]}, 2))`);

// --- Array
def("Array", "SplitToArray", "SplitToArray(text, delimiter)", "Text split into a list", 2, 2, (a) => `string_split(CAST(${a[0]} AS VARCHAR), ${a[1]})`);
def("Array", "ArrayLength", "ArrayLength(list)", "Number of items", 1, 1, (a) => `len(${a[0]})`);
def("Array", "ArrayContains", "ArrayContains(list, value)", "True when the list holds the value", 2, 2, (a) => `list_contains(${a[0]}, ${a[1]})`);
def("Array", "ArrayJoin", "ArrayJoin(list, [delimiter])", "The items joined into text", 1, 2, (a) => `array_to_string(${a[0]}, ${a[1] ?? "', '"})`);
def("Array", "ArrayDistinct", "ArrayDistinct(list)", "The list without repeats", 1, 1, (a) => `list_distinct(${a[0]})`);
def("Array", "ArraySlice", "ArraySlice(list, start, end)", "Items start..end (1-based)", 3, 3, (a) => `list_slice(${a[0]}, ${a[1]}, ${a[2]})`);

/** The library, for the formula bar's suggestions and help. */
export const FUNCTIONS = Object.values(FNS)
    .map(({ name, cat, sig, desc, windowed }) => ({ name, cat, sig, desc, windowed: !!windowed }))
    .sort((x, y) => x.name.localeCompare(y.name));
export const CATEGORIES: Array<FnCategory> = ["Aggregate", "Window", "Logical", "Math", "Text", "Date", "Type", "Financial", "Geography", "Array"];
export const functionInfo = (name: string) => FUNCTIONS.find((f) => f.name.toUpperCase() == name.toUpperCase());

const closest = (name: string) => {
    const d = (a: string, b: string) => {
        const row = Array.from({ length: b.length + 1 }, (_, i) => i);
        for (let i = 1; i <= a.length; i++) {
            let prev = row[0]!;
            row[0] = i;
            for (let j = 1; j <= b.length; j++) {
                const tmp = row[j]!;
                row[j] = Math.min(row[j]! + 1, row[j - 1]! + 1, prev + (a[i - 1] == b[j - 1] ? 0 : 1));
                prev = tmp;
            }
        }
        return row[b.length]!;
    };
    const best = FUNCTIONS.map((f) => ({ f, s: d(name.toLowerCase(), f.name.toLowerCase()) })).sort((a, b) => a.s - b.s)[0];
    return best && best.s <= 3 ? best.f.name : undefined;
};

// ---------------------------------------------------------------- compiler

const OPS: Record<string, string> = { "+": "+", "-": "-", "*": "*", "/": "/", "%": "%", AND: "AND", OR: "OR" };

export const compile = (n: Node, columns: Array<string>, ctx: FormulaContext = DEFAULT_CONTEXT): string => {
    const c = (x: Node): string => compile(x, columns, ctx);
    switch (n.k) {
        case "num":
            return n.v;
        case "str":
            return lit(n.v);
        case "bool":
            return n.v ? "TRUE" : "FALSE";
        case "null":
            return "NULL";
        case "col": {
            const found = columns.find((x) => x.toLowerCase() == n.name.toLowerCase());
            if (!found) throw new Error(`There is no column [${n.name}]`);
            return ident(found);
        }
        case "path":
            return `json_extract_string(${c(n.e)}, ${lit("$." + n.keys.join("."))})`;
        case "un":
            return n.op == "NOT" ? `(NOT ${c(n.e)})` : `(-${c(n.e)})`;
        case "bin":
            if (n.op == "^") return `power(${c(n.l)}, ${c(n.r)})`;
            if (n.op == "&") return `${c(n.l)} || ${c(n.r)}`;
            if (["=", "<>", "<", "<=", ">", ">="].includes(n.op)) return `${c(n.l)} ${n.op} ${c(n.r)}`;
            return n.op == "AND" || n.op == "OR" ? `(${c(n.l)} ${OPS[n.op]} ${c(n.r)})` : `${wrap(n.l, c)} ${OPS[n.op]} ${wrap(n.r, c)}`;
        case "call": {
            const f = FNS[n.fn.toUpperCase()];
            if (!f) {
                const hint = closest(n.fn);
                throw new Error(`Unknown function ${n.fn}${hint ? ` — did you mean ${hint}?` : ""}`);
            }
            if (n.args.length < f.min || n.args.length > f.max)
                throw new Error(`${f.name} takes ${f.min == f.max ? f.min : `${f.min}–${f.max}`} value${f.max == 1 ? "" : "s"}: ${f.sig}`);
            return f.sql(n.args.map(c), n.args, ctx);
        }
    }
};
/** Parentheses only where precedence needs them (keeps simple formulas readable: "Revenue" - "Cost"). */
const wrap = (n: Node, c: (x: Node) => string) => (n.k == "bin" && n.op != "^" ? `(${c(n)})` : c(n));

const windowedIn = (n: Node): boolean =>
    n.k == "call"
        ? !!FNS[n.fn.toUpperCase()]?.windowed || n.args.some(windowedIn)
        : n.k == "bin"
          ? windowedIn(n.l) || windowedIn(n.r)
          : n.k == "un" || n.k == "path"
            ? windowedIn(n.e)
            : false;

/** Columns a formula reads (to order calculated columns that use each other). */
export const columnsIn = (n: Node): Array<string> =>
    n.k == "col"
        ? [n.name]
        : n.k == "call"
          ? n.args.flatMap(columnsIn)
          : n.k == "bin"
            ? [...columnsIn(n.l), ...columnsIn(n.r)]
            : n.k == "un" || n.k == "path"
              ? columnsIn(n.e)
              : [];

/** Parses `Name = formula` (or just a formula, named `fallbackName`) against the grid's columns. Throws a readable error. */
export const parseFormula = (text: string, columns: Array<string>, fallbackName: string, editing?: string): Formula => {
    const named = text.match(/^\s*([A-Za-z_][\w %-]*?)\s*=(?!=)\s*([\s\S]+)$/);
    const name = named ? named[1]!.trim() : fallbackName;
    const body = (named ? named[2]! : text).trim().replace(/^=/, "").trim();
    if (!body) throw new Error("Write a formula, e.g. Margin = [Revenue] - [Cost]");
    if (columns.some((c) => c.toLowerCase() == name.toLowerCase() && c != editing)) throw new Error(`A column named ${name} already exists`);
    const ast = parse(body);
    const usable = columns.filter((c) => c != editing && c.toLowerCase() != name.toLowerCase());
    return { name, text: body, ast, sql: compile(ast, usable), windowed: windowedIn(ast) };
};
