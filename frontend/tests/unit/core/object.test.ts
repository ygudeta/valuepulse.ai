import { describe, test, expect } from "vitest";
import { $U } from "@core/utilities";

describe("$U.object", () => {
    test("deep clones nested structures", () => {
        const original = { a: 1, b: { c: 2 }, d: [3, 4] };
        const cloned = $U.object.clone(original);

        expect(cloned).toEqual(original);
        expect(cloned).not.toBe(original);
        expect(cloned.b).not.toBe(original.b);
    });

    test("applies clone callback", () => {
        const cloned = $U.object.clone({ count: 1 }, (value) => {
            value.count = 2;
        });
        expect(cloned.count).toBe(2);
    });

    test("filters target keys not present in source", () => {
        const target = { a: 1, b: 2, c: 3 };
        $U.object.filter(target, { a: 1, b: 2 });
        expect(target).toEqual({ a: 1, b: 2 });
    });

    test("preserves exception keys during filter", () => {
        const target = { a: 1, keep: true };
        $U.object.filter(target, {}, ["keep"]);
        expect(target).toEqual({ keep: true });
    });

    test("clears object while keeping exceptions", () => {
        const target = { a: 1, b: 2, keep: 3 };
        $U.object.clear(target, ["keep"]);
        expect(target).toEqual({ keep: 3 });
    });

    test("populates target from source", () => {
        const target = { a: 0, b: 0 };
        $U.object.populate(target, { a: 1, b: 2, c: 3 });
        expect(target).toEqual({ a: 1, b: 2 });
    });

    test("merges objects preserving target precedence", () => {
        const merged = $U.object.merge({ a: 1, b: 1 }, { b: 2, c: 3 });
        expect(merged).toEqual({ a: 1, b: 1, c: 3 });
    });

    test("deepCleanClone strips functions and ignored keys", () => {
        const source = {
            id: 1,
            secret: "hidden",
            nested: { value: 2, fn: () => "x" },
            onClick: () => undefined,
        };
        const cleaned = $U.object.deepCleanClone(source, ["secret"]);
        expect(cleaned).toEqual({ id: 1, nested: { value: 2 } });
    });
});
