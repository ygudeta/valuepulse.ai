import { describe, test, expect } from "vitest";
import { $U } from "@core/utilities";

describe("$U.random", () => {
    test("generates unique IDs with app slang prefix", () => {
        const id1 = $U.random.id();
        const id2 = $U.random.id();

        expect(id1).toMatch(/^vp_/);
        expect(id2).toMatch(/^vp_/);
        expect(id1).not.toBe(id2);
    });

    test("generates numbers within inclusive range", () => {
        for (let i = 0; i < 20; i++) {
            const value = $U.random.between(5, 10);
            expect(value).toBeGreaterThanOrEqual(5);
            expect(value).toBeLessThanOrEqual(10);
        }
    });

    test("picks random items from array", () => {
        const source = [1, 2, 3, 4, 5];
        const picked = $U.random.items(source, 2, 3);
        expect(picked.length).toBeGreaterThanOrEqual(2);
        expect(picked.length).toBeLessThanOrEqual(3);
        picked.forEach((item) => expect(source).toContain(item));
    });
});

describe("$U.convert", () => {
    test("converts rem to px using root font size", () => {
        expect($U.convert.remToPx(1)).toBe(16);
        expect($U.convert.remToPx(0.625)).toBe(10);
    });
});

describe("$U.wait", () => {
    test("resolves after given milliseconds", async () => {
        const start = Date.now();
        await $U.wait(30);
        expect(Date.now() - start).toBeGreaterThanOrEqual(25);
    });
});
