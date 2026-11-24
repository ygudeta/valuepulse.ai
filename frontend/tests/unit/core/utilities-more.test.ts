import { describe, test, expect, beforeEach } from "vitest";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { mockLoggedInUser, mockRouteContext } from "../../helpers/mockAuth";
import { setupMockHttp } from "../../helpers/mockHttp";

describe("$U.routes.filter", () => {
    beforeEach(async () => {
        await setupMockHttp();
        mockLoggedInUser();
        mockRouteContext("/products", {});
    });

    test("isFiltered is true when route args include a filter field", () => {
        $V.routes.resolved.args = { status: ["active"] };
        const params = { status: ["active"] };
        const filter = $U.routes.filter(params, [{ field: "status" }]);
        expect(filter.isFiltered()).toBe(true);
    });

    test("isFiltered is false with no matching route args", () => {
        $V.routes.resolved.args = {};
        const params = { status: [] };
        const filter = $U.routes.filter(params, [{ field: "status" }]);
        expect(filter.isFiltered()).toBe(false);
    });

    test("apply copies selected values into params", () => {
        const params = { status: [] as string[] };
        const options = [{ field: "status", selected: ["active"] as string[] }];
        const filter = $U.routes.filter(params, options);
        filter.apply();
        expect(params.status).toEqual(["active"]);
    });
});

describe("$U.text helpers", () => {
    test("ellipsis truncates long strings", () => {
        expect($U.text.ellipsis("abcdefghij", 8)).toBe("abcde...");
        expect($U.text.ellipsis("abc", 8)).toBe("abc");
    });

    test("supplant replaces token placeholders", () => {
        const parts = $U.text.supplant("Hello %name%!", { name: "World" });
        expect(parts).toContain("Hello ");
        expect(parts).toContain("World");
    });
});

describe("$U.number helpers", () => {
    test("humanized formats large counts", () => {
        expect($U.number.humanized(1500)).toBeTruthy();
    });
});

describe("$U.date helpers", () => {
    test("local formats ISO timestamps", () => {
        const formatted = $U.date.local("2026-01-15T12:00:00Z");
        expect(formatted.length).toBeGreaterThan(4);
    });

    test("duration formats milliseconds", () => {
        expect(($U.date.duration(900000) as Array<unknown>).flat(Infinity).join("")).toMatch(/15.*min/i);
    });
});

describe("$U.object helpers", () => {
    test("clone creates deep copy", () => {
        const source = { a: 1, nested: { b: 2 } };
        const copy = $U.object.clone(source);
        copy.nested.b = 99;
        expect(source.nested.b).toBe(2);
    });
});

describe("$U.auth.can", () => {
    test("returns true in proto mode", () => {
        mockLoggedInUser();
        expect($U.auth.can($A.permissions.productsList, $A.scopes.products)).toBe(true);
    });
});

describe("$U.convert", () => {
    test("remToPx converts rem sizes", () => {
        expect($U.convert.remToPx(1)).toBeGreaterThan(10);
    });
});

describe("$U.random", () => {
    test("id generates unique strings", () => {
        expect($U.random.id()).not.toBe($U.random.id());
    });

    test("between returns value in range", () => {
        const value = $U.random.between(5, 10);
        expect(value).toBeGreaterThanOrEqual(5);
        expect(value).toBeLessThanOrEqual(10);
    });
});

describe("$U.data helpers", () => {
    test("isFoundation and isContainer classify artifact types", () => {
        expect($U.data.isFoundation({ type: "file" } as any)).toBe(true);
        expect($U.data.isContainer({ type: "database" } as any)).toBe(true);
    });
});
