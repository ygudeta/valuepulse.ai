import { describe, expect, it } from "vitest";
import {
    carryOver,
    cellNumber,
    defaultTone,
    firstMatch,
    parseRuleSentence,
    rangeShare,
    ruleMatches,
    ruleSentence,
    toneColor,
    type Rule,
} from "@core/boardRules";

const rule = (over: Partial<Rule>): Rule => ({ id: "r1", measure: "Revenue", op: "below", value: 100, tone: "bad", ...over });

describe("rule evaluation", () => {
    it("above and below are strict", () => {
        expect(ruleMatches(rule({ op: "above", value: 10 }), 11)).toBe(true);
        expect(ruleMatches(rule({ op: "above", value: 10 }), 10)).toBe(false);
        expect(ruleMatches(rule({ op: "below", value: 10 }), 9)).toBe(true);
        expect(ruleMatches(rule({ op: "below", value: 10 }), 10)).toBe(false);
    });
    it("between is inclusive and tolerates swapped bounds", () => {
        const r = rule({ op: "between", from: 20, to: 10, value: null });
        expect(ruleMatches(r, 10)).toBe(true);
        expect(ruleMatches(r, 20)).toBe(true);
        expect(ruleMatches(r, 21)).toBe(false);
    });
    it("missing, empty, NaN and text values never match", () => {
        for (const v of [null, undefined, "", NaN, "n/a"]) expect(ruleMatches(rule({ value: 10 }), v)).toBe(false);
        expect(ruleMatches(rule({ op: "between", from: 1, to: null }), 5)).toBe(false);
    });
    it("thresholds are percentages of the target when the rule has one", () => {
        const r = rule({ op: "below", value: 100, of: "goal" });
        expect(ruleMatches(r, 80, 100)).toBe(true);
        expect(ruleMatches(r, 120, 100)).toBe(false);
        // no usable target: never matches
        expect(ruleMatches(r, 80, null)).toBe(false);
        expect(ruleMatches(r, 80, NaN)).toBe(false);
        const band = rule({ op: "between", from: 80, to: 100, of: "goal", value: null });
        expect(ruleMatches(band, 90, 200)).toBe(false);
        expect(ruleMatches(band, 170, 200)).toBe(true);
    });
    it("lower is better flips the default tone", () => {
        expect(defaultTone("below", "higher")).toBe("bad");
        expect(defaultTone("below", "lower")).toBe("good");
        expect(defaultTone("above", "higher")).toBe("good");
        expect(defaultTone("above", "lower")).toBe("bad");
        expect(defaultTone("between", "lower")).toBe("warn");
    });
    it("the first matching rule of the measure wins", () => {
        const rules = [rule({ id: "a", measure: "Other", value: 1000 }), rule({ id: "b", value: 50 }), rule({ id: "c", value: 500, tone: "warn" })];
        expect(firstMatch(rules, "Revenue", 40, () => null)?.id).toBe("b");
        expect(firstMatch(rules, "Revenue", 400, () => null)?.id).toBe("c");
        expect(firstMatch(rules, "Revenue", 900, () => null)).toBeUndefined();
    });
    it("says it in words, not colour", () => {
        expect(ruleSentence(rule({ of: "goal" }), "Revenue", 88, 100)).toBe("Revenue 12% below target");
        expect(ruleSentence(rule({ of: "Plan" }), "Revenue", 130, 100)).toBe("Revenue 30% above Plan");
        expect(ruleSentence(rule({ value: 10 }), "Revenue", 5)).toBe("Revenue 5, below 10");
    });
    it("has light and dark tokens that differ", () => {
        expect(toneColor("bad", false)).not.toBe(toneColor("bad", true));
    });
});

describe("type change carry-over", () => {
    const rules = [rule({ id: "a" }), rule({ id: "b", measure: "Gone" })];
    it("keeps rules that still apply and lists the others with a reason", () => {
        const bar = carryOver(rules, "bar", ["Revenue"]);
        expect(bar.shown.map((r) => r.id)).toEqual(["a"]);
        expect(bar.hidden).toEqual([{ rule: rules[1], reason: "measure" }]);
        const pie = carryOver(rules, "pie", ["Revenue"]);
        expect(pie.shown).toEqual([]);
        expect(pie.hidden.map((h) => h.reason)).toEqual(["type", "type"]);
    });
    it("bar to line keeps everything; going back returns all (nothing was deleted)", () => {
        expect(carryOver(rules.slice(0, 1), "line", ["Revenue"]).shown).toHaveLength(1);
        expect(carryOver(rules, "bar", ["Revenue", "Gone"]).shown).toHaveLength(2);
        expect(rules).toHaveLength(2);
    });
});

describe("table cells and the assistant sentence", () => {
    it("reads displayed numbers", () => {
        expect(cellNumber("$1.2K")).toBe(1200);
        expect(cellNumber("83.9%")).toBe(83.9);
        expect(cellNumber("-4")).toBe(-4);
        expect(cellNumber("abc")).toBeNull();
        expect(cellNumber("")).toBeNull();
    });
    it("shares of a range", () => {
        expect(rangeShare(5, 0, 10)).toBe(0.5);
        expect(rangeShare(5, 5, 5)).toBe(1);
        expect(rangeShare(null, 0, 10)).toBeNull();
    });
    it("'mark revenue below plan in red' becomes one visible below rule", () => {
        const a = parseRuleSentence("mark revenue below plan in red", ["Region", "Revenue", "Plan"], false);
        expect(a?.rule).toMatchObject({ measure: "Revenue", op: "below", of: "Plan", value: 100, tone: "bad", icon: "cross" });
        expect(a?.explanation).toContain("Revenue");
        const b = parseRuleSentence("mark revenue below plan in red", ["Revenue"], true);
        expect(b?.rule.of).toBe("goal");
        expect(parseRuleSentence("mark revenue below plan in red", ["Revenue"], false)).toBeNull();
        expect(parseRuleSentence("do something else", ["Revenue"], true)).toBeNull();
        expect(parseRuleSentence("mark revenue above 500 in purple", ["Revenue"], true)).toBeNull();
    });
});
