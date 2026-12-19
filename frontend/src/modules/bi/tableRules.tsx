import m from "mithril";
import {
    cellNumber,
    columnRange,
    firstMatch,
    rangeShare,
    ruleIcon,
    ruleSentence,
    ruleText,
    type Rule,
} from "@core/boardRules";

/**
 * Table cells with colour rules, data bars and colour scales (A26). The signal is never colour alone: a ruled cell
 * shows an icon and the rule's text next to the value, a screen reader gets the full sentence, and data bars and
 * scales keep the number visible. Thresholds compare the numbers as the table shows them.
 */

const ranges = new WeakMap<object, Map<number, { min: number; max: number } | null>>();
const rangeOf = (rows: Array<Array<any>>, c: number) => {
    let cache = ranges.get(rows);
    if (!cache) ranges.set(rows, (cache = new Map()));
    if (!cache.has(c)) cache.set(c, columnRange(rows, c));
    return cache.get(c) ?? null;
};

/** The text a cell shows: the board passes a formatted string or a vnode (a clickable number), never "[object Object]". */
const plainText = (x: any): string =>
    x == null || typeof x == "boolean"
        ? ""
        : typeof x == "string" || typeof x == "number"
          ? String(x)
          : Array.isArray(x)
            ? x.map(plainText).join("")
            : typeof x == "object"
              ? x.text != null
                  ? String(x.text)
                  : plainText(x.children)
              : "";
const plainNumber = (v: number) => v.toLocaleString([], { maximumFractionDigits: Math.abs(v) >= 100 ? 0 : 2 });

const colOf = (columns: Array<any>, name?: string | null) => (name ? columns.findIndex((x) => String(x) == name) : -1);

/** What a cell shows and how it is marked; plain cells come back untouched. */
export const tableCell = (
    display: VPTypeBI.WidgetDisplay | undefined,
    columns: Array<any>,
    rows: Array<Array<any>>,
    r: number,
    c: number,
    shown: any,
): { attrs: Record<string, any>; content: any } => {
    const name = String(columns[c] ?? ""),
        rules = (display?.rules ?? []).filter((x: Rule) => x.measure == name),
        style = display?.cellStyle?.[name],
        value = cellNumber(rows[r]?.[c]);
    if ((!rules.length && !style) || value === null) return { attrs: {}, content: shown };
    const goalCol = colOf(columns, display?.goalMeasure),
        refOf = (rule: Rule) => {
            if (!rule.of) return null;
            if (rule.of == "goal")
                return goalCol >= 0 ? cellNumber(rows[r]?.[goalCol]) : display?.goal != null ? Number(display.goal) : null;
            const k = colOf(columns, rule.of);
            return k >= 0 ? cellNumber(rows[r]?.[k]) : null;
        },
        hit = firstMatch(rules, name, value, refOf),
        attrs: Record<string, any> = {},
        range = style ? rangeOf(rows, c) : null,
        share = range ? rangeShare(value, range.min, range.max) : null;
    if (style == "bars" && share !== null) {
        attrs["data-cell-bars"] = "";
        attrs.style = `--vp-share:${Math.round(share * 100)}%`;
    }
    if (style == "scale" && share !== null) {
        attrs["data-cell-scale"] = "";
        attrs.style = `--vp-share-n:${share.toFixed(2)}`;
    }
    if (!hit) return { attrs, content: shown };
    // the cell's own value reads as shown; the rule's threshold(s) read as numbers ("1,842, below 2,000")
    const seen = plainText(shown).trim(),
        sentence = ruleSentence(hit, name, value, refOf(hit), (v) => (v === value && seen ? seen : plainNumber(v)));
    attrs["data-tone"] = hit.tone;
    attrs["data-rule"] = hit.id;
    return {
        attrs,
        content: [
            shown,
            " ",
            <span data-rule-chip aria-hidden="true">
                <span data-rule-icon>{ruleIcon(hit)}</span> <span data-rule-text>{ruleText(hit)}</span>
            </span>,
            <span class="vp:sr-only">{`, ${sentence}`}</span>,
        ],
    };
};
