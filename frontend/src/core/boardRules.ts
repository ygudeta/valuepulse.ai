/**
 * Targets, reference lines and colour rules (A26). The rules live in the widget's display JSON, by meaning and not
 * by chart type: `display.rules[]`, `display.goalMeasure` (a target taken from another measure) and
 * `display.cellStyle[measure]` ("bars" | "scale") for table columns. Everything here is plain functions, so the board,
 * story view and the tests share one evaluation. A signal is never colour alone: each rule has an icon and a text.
 */

export type RuleTone = "good" | "bad" | "warn" | "neutral";
export type RuleOp = "above" | "below" | "between";
export type RuleIcon = "check" | "cross" | "up" | "down" | "warn" | "dot";

export type Rule = {
    id: string;
    /** the measure the rule looks at (its name in the data) */
    measure: string;
    op: RuleOp;
    /** above / below: the threshold. between: `from` and `to` (inclusive). */
    value?: number | null;
    from?: number | null;
    to?: number | null;
    /** When set, the numbers are percentages of this reference: "goal" (the widget target) or another measure's name. */
    of?: string | null;
    tone: RuleTone;
    icon?: RuleIcon;
    label?: string;
};

export const RULE_TYPES = new Set(["bar", "line", "area", "combo", "table"]);

/** Theme tokens: one colour per tone and theme, all at least 4.5:1 on the board background of their theme. */
export const TONE_TOKENS: Record<RuleTone, { light: string; dark: string }> = {
    good: { light: "#15803d", dark: "#4ade80" },
    bad: { light: "#b91c1c", dark: "#f87171" },
    warn: { light: "#b45309", dark: "#fbbf24" },
    neutral: { light: "#475569", dark: "#cbd5e1" },
};

export const isDarkTheme = () => typeof document != "undefined" && document.documentElement?.dataset?.theme == "dark";

export const toneColor = (tone: RuleTone, dark = isDarkTheme()) => (TONE_TOKENS[tone] ?? TONE_TOKENS.neutral)[dark ? "dark" : "light"];

export const ICON_GLYPH: Record<RuleIcon, string> = { check: "✔", cross: "✖", up: "▲", down: "▼", warn: "⚠", dot: "●" };

const finite = (v: unknown): v is number => v !== null && v !== undefined && v !== "" && Number.isFinite(Number(v));

/** Which tone is good for a direction: "below target" is bad when higher is better, and good when lower is better. */
export const defaultTone = (op: RuleOp, better: "higher" | "lower" = "higher"): RuleTone =>
    op == "between" ? "warn" : (op == "above") == (better == "higher") ? "good" : "bad";

export const defaultIcon = (tone: RuleTone, op: RuleOp): RuleIcon =>
    tone == "good" ? "check" : tone == "bad" ? "cross" : tone == "warn" ? "warn" : op == "above" ? "up" : op == "below" ? "down" : "dot";

export const defaultLabel = (rule: Pick<Rule, "op" | "of">) => {
    const to = rule.of ? (rule.of == "goal" ? "target" : rule.of) : "";
    return rule.op == "between" ? (to ? `In range of ${to}` : "In range") : `${rule.op == "above" ? "Above" : "Below"}${to ? " " + to : ""}`.trim();
};

/** The threshold(s) in the data's units: percentages of the reference when the rule has one. */
const bounds = (rule: Rule, ref?: number | null): [number, number] | null => {
    const scale = rule.of ? (finite(ref) ? Number(ref) / 100 : NaN) : 1,
        n = (v: unknown) => (finite(v) ? Number(v) * scale : NaN);
    if (rule.op == "between") {
        const a = n(rule.from),
            b = n(rule.to);
        return Number.isNaN(a) || Number.isNaN(b) ? null : [Math.min(a, b), Math.max(a, b)];
    }
    const t = n(rule.value);
    return Number.isNaN(t) ? null : [t, t];
};

/** Does the value meet the rule? Missing, non-numeric and NaN values never match; a rule without a usable reference never matches. */
export const ruleMatches = (rule: Rule, value: unknown, ref?: number | null): boolean => {
    if (!finite(value)) return false;
    const b = bounds(rule, ref);
    if (!b) return false;
    const v = Number(value);
    return rule.op == "above" ? v > b[0] : rule.op == "below" ? v < b[0] : v >= b[0] && v <= b[1];
};

/** The first rule of the measure that matches (rules are checked in the order they are listed). */
export const firstMatch = (rules: Array<Rule> | undefined, measure: string, value: unknown, refOf: (rule: Rule) => number | null | undefined) =>
    (rules ?? []).find((r) => r.measure == measure && ruleMatches(r, value, refOf(r)));

export const ruleIcon = (rule: Rule) => ICON_GLYPH[rule.icon ?? defaultIcon(rule.tone, rule.op)];
export const ruleText = (rule: Rule) => (rule.label?.trim() ? rule.label.trim() : defaultLabel(rule));

/** "Revenue 12% below target" for a screen reader: the words come from the numbers, not from the colour. */
export const ruleSentence = (rule: Rule, name: string, value: number, ref?: number | null, fmt: (v: number) => string = String) => {
    if (finite(ref) && Number(ref) !== 0 && rule.of) {
        const pct = Math.round((Math.abs(value - Number(ref)) / Math.abs(Number(ref))) * 100),
            word = value < Number(ref) ? "below" : value > Number(ref) ? "above" : "at",
            to = rule.of == "goal" ? "target" : rule.of;
        return word == "at" ? `${name} at ${to}` : `${name} ${pct}% ${word} ${to}`;
    }
    const b = bounds(rule, ref);
    if (!b) return `${name} ${fmt(value)}`;
    return rule.op == "between" ? `${name} ${fmt(value)}, between ${fmt(b[0])} and ${fmt(b[1])}` : `${name} ${fmt(value)}, ${rule.op} ${fmt(b[0])}`;
};

/**
 * Which stored rules a chart type shows. Nothing is deleted on a type change: a rule that cannot apply (the type
 * draws no per-mark colour, or its measure is not in the data) is listed with the reason, and returns when the type
 * is switched back.
 */
export const carryOver = (rules: Array<Rule> | undefined, type: string, measures: Array<string>) => {
    const shown: Array<Rule> = [],
        hidden: Array<{ rule: Rule; reason: "type" | "measure" }> = [];
    for (const rule of rules ?? []) {
        if (!RULE_TYPES.has(type)) hidden.push({ rule, reason: "type" });
        else if (measures.length && !measures.includes(rule.measure)) hidden.push({ rule, reason: "measure" });
        else shown.push(rule);
    }
    return { shown, hidden };
};

/* ------------------------------------------------------------------------------ table cells: bars and scales */

/** "$1.2K", "83.9%", "1,325", "-4" as a number; anything else (text, empty) as null. */
export const cellNumber = (cell: unknown): number | null => {
    if (typeof cell == "number") return Number.isFinite(cell) ? cell : null;
    const s = String(cell ?? "").trim().replace(/[−–]/g, "-");
    const m = /^(-?)[$€£]?\s?(\d[\d,]*\.?\d*|\.\d+)\s?(%|[KMBkmb]|pts)?$/.exec(s);
    if (!m) return null;
    const n = Number(m[2]!.replace(/,/g, "")) * (m[1] ? -1 : 1),
        mult = { k: 1e3, m: 1e6, b: 1e9 }[String(m[3] ?? "").toLowerCase() as "k"] ?? 1;
    return Number.isFinite(n) ? n * mult : null;
};

/** Share of the column's range (0..1) for a data bar or a colour scale; one value only fills the whole cell. */
export const rangeShare = (value: number | null, min: number, max: number) => {
    if (value === null || !Number.isFinite(value) || !Number.isFinite(min) || !Number.isFinite(max)) return null;
    return max == min ? 1 : Math.max(0, Math.min(1, (value - min) / (max - min)));
};

export const columnRange = (rows: Array<Array<any>> | undefined, c: number) => {
    const v = (rows ?? []).map((r) => cellNumber(r?.[c])).filter((n): n is number => n !== null);
    return v.length ? { min: Math.min(...v), max: Math.max(...v) } : null;
};

/* ------------------------------------------------------------------------------------- the assistant sentence */

const COLORS: Record<string, RuleTone> = { red: "bad", green: "good", amber: "warn", yellow: "warn", orange: "warn", grey: "neutral", gray: "neutral" };
const norm = (s: string) => s.toLowerCase().replace(/[^a-z0-9 ]+/g, " ").replace(/\s+/g, " ").trim();
const REF_WORDS = /^(plan|target|goal|budget|forecast)$/;

const findMeasure = (phrase: string, measures: Array<string>) => {
    const p = norm(phrase);
    if (!p) return undefined;
    return (
        measures.find((m) => norm(m) == p) ??
        measures.find((m) => norm(m).includes(p) || p.includes(norm(m))) ??
        measures.find((m) => p.split(" ").some((w) => w.length > 2 && norm(m).split(" ").includes(w)))
    );
};

/**
 * "mark revenue below plan in red" → a rule, with a one-line explanation. No model is called: the sentence is read
 * locally, so the result is always a visible rule the author can preview, undo, edit and remove.
 */
export const parseRuleSentence = (text: string, measures: Array<string>, hasGoal: boolean, better: "higher" | "lower" = "higher") => {
    const m = /^\s*(?:please\s+)?(?:mark|highlight|colou?r|flag|show)\s+(.+?)\s+(below|under|less than|above|over|more than|greater than)\s+(.+?)(?:\s+(?:in|as|with)\s+([a-z]+))?\s*$/i.exec(text);
    if (!m) return null;
    const measure = findMeasure(m[1]!, measures);
    if (!measure) return null;
    const op: RuleOp = /below|under|less/i.test(m[2]!) ? "below" : "above",
        refPhrase = norm(m[3]!),
        colour = (m[4] ?? "").toLowerCase(),
        tone: RuleTone = COLORS[colour] ?? defaultTone(op, better);
    if (m[4] && !COLORS[colour]) return null;
    let of: string | null = null,
        value: number | null = null;
    const asNumber = cellNumber(m[3]!.trim());
    if (asNumber !== null) value = asNumber;
    else if (REF_WORDS.test(refPhrase)) {
        // "plan" / "target": the widget target, or a measure of that name
        const named = measures.find((x) => norm(x).includes(refPhrase) && x != measure);
        if (named) (of = named), (value = 100);
        else if (hasGoal) (of = "goal"), (value = 100);
        else return null;
    } else {
        const named = findMeasure(m[3]!, measures);
        if (!named || named == measure) return null;
        (of = named), (value = 100);
    }
    const rule: Rule = { id: `r${Date.now().toString(36)}${Math.random().toString(36).slice(2, 5)}`, measure, op, value, of, tone };
    rule.icon = defaultIcon(tone, op);
    rule.label = defaultLabel(rule);
    const to = of ? (of == "goal" ? "the target" : of) : String(value),
        explanation = `${rule.label}: ${measure} ${op} ${to} is marked ${colour || tone} with ${ICON_GLYPH[rule.icon]} and the text "${rule.label}".`;
    return { rule, explanation };
};
