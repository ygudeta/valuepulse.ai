import { describe, expect, it } from "vitest";
import { orgTrapTarget } from "@modules/collab/CollabOrg";

const card = document.createElement("div");
const [a, b, c] = ["a", "b", "c"].map((n) => {
    const el = document.createElement("button");
    el.id = n;
    card.appendChild(el);
    return el;
});
document.body.appendChild(card);
const outside = document.createElement("button");
document.body.appendChild(outside);
const items = [a, b, c];

describe("profile card focus trap", () => {
    it("wraps from the last item to the first and from the first to the last", () => {
        expect(orgTrapTarget(items, c, card, false)).toBe(a);
        expect(orgTrapTarget(items, a, card, true)).toBe(c);
    });
    it("lets the browser move focus between inner items", () => {
        expect(orgTrapTarget(items, b, card, false)).toBeNull();
        expect(orgTrapTarget(items, b, card, true)).toBeNull();
    });
    it("Shift+Tab from the card container itself goes to the last item, Tab to the first", () => {
        expect(orgTrapTarget(items, card, card, true)).toBe(c);
        expect(orgTrapTarget(items, card, card, false)).toBe(a);
    });
    it("brings focus back when it is outside the card", () => {
        expect(orgTrapTarget(items, outside, card, false)).toBe(a);
        expect(orgTrapTarget(items, outside, card, true)).toBe(c);
        expect(orgTrapTarget(items, null, card, false)).toBe(a);
    });
    it("does nothing when the card has no focusable item", () => {
        expect(orgTrapTarget([], card, card, false)).toBeNull();
    });
});
