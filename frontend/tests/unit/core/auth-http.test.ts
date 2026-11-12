import { describe, test, expect, vi, beforeEach } from "vitest";
import m from "mithril";
import { $U } from "@core/utilities";
import { $V } from "@core/values";

describe("$U.auth.can", () => {
    beforeEach(() => {
        $V.api.current = "production";
    });

    test("allows all permissions in prototype mode", () => {
        $V.api.current = "prototype";
        expect($U.auth.can("read", "users")).toBe(true);
    });

    test("returns false when permission or scope is missing", () => {
        expect($U.auth.can(undefined, "users")).toBe(false);
        expect($U.auth.can("read", undefined)).toBe(false);
    });

    test("checks role scope permissions", () => {
        $V.user.role = {
            scopes: [
                {
                    key: "products",
                    permissions: [{ key: "read" }, { key: "write" }],
                },
            ],
        } as VPTypeRoles.RoleFull;

        expect($U.auth.can("read", "products")).toBe(true);
        expect($U.auth.can("delete", "products")).toBe(false);
    });

    test("merges entity-level permissions", () => {
        $V.user.role = { scopes: [] } as never as VPTypeRoles.RoleFull;
        const entity = {
            permissions: [{ key: "share" }],
        } as VPTypeEntities.Basic;

        expect($U.auth.can("share", "products", entity)).toBe(true);
    });
});

describe("$U.http document and collection", () => {
    test("document state exposes fetch API", () => {
        const state = $U.http.document({
            path: "/users/me",
            status: {},
        });

        expect(state.path).toBe("/users/me");
        expect(state.loading).toBe(false);
        expect(typeof state.get).toBe("function");
    });

    test("collection initializes pagination params", () => {
        const state = $U.http.collection({
            path: "/users",
            status: {},
        });

        expect(state.data).toEqual([]);
        expect(state.params[$V.parameters.queries.limit]).toBe($V.sizes.collection.limit);
        expect(state.params[$V.parameters.queries.skip]).toBe($V.sizes.collection.skip);
        expect(state.selection).toBeDefined();
    });
});

describe("$U.http.fetch", () => {
    beforeEach(() => {
        vi.mocked(m.request).mockReset();
    });

    test("marks status busy and resolves payload", async () => {
        const status = { busy: false, touched: false };
        vi.mocked(m.request).mockResolvedValue({ data: { id: 1 } });

        const response = await $U.http.fetch({
            url: "/api/test",
            method: "GET",
            status,
        });

        expect(response).toEqual({ data: { id: 1 } });
        expect(status.busy).toBe(false);
        expect(status.touched).toBe(true);
        expect($V.fetching).toBe(false);
    });

    test("handles errors and sets status message", async () => {
        const status = { busy: false, error: undefined as string | undefined };
        vi.mocked(m.request).mockRejectedValue({ code: 500, message: "Server error" });

        await expect(
            $U.http.fetch({
                url: "/api/fail",
                method: "GET",
                status,
            }),
        ).rejects.toEqual({ code: 500, message: "Server error" });

        expect(status.error).toBeTruthy();
    });
});

describe("$U.http.query", () => {
    beforeEach(() => {
        vi.mocked(m.request).mockReset();
        $V.api.current = "prototype";
    });

    test("uses proto path as-is for prototype endpoints", async () => {
        vi.mocked(m.request).mockResolvedValue({ data: [] });
        await $U.http.query({ url: "/proto/data/users.collection.json" });
        expect(m.request).toHaveBeenCalledWith(
            expect.objectContaining({
                url: "/proto/data/users.collection.json",
                withCredentials: true,
            }),
        );
    });

    test("redirects to auth route on 401", async () => {
        vi.mocked(m.request).mockRejectedValue({ code: 401 });
        await expect($U.http.query({ url: "/users/me" })).rejects.toEqual({ code: 401 });
        expect(m.route.set).toHaveBeenCalledWith($V.routes.list.auth);
    });
});
