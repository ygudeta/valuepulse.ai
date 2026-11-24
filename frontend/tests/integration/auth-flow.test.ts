import { describe, test, expect, beforeEach, vi } from "vitest";
import m from "mithril";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { mockLoggedInUser, mockLoggedOutUser } from "../helpers/mockAuth";
import { setupMockHttp } from "../helpers/mockHttp";
import { loadProtoFile } from "../fixtures/protoLoader";

describe("Auth integration flow", () => {
    beforeEach(async () => {
        await setupMockHttp();
        mockLoggedOutUser();
    });

    test("login hydrates user, role, and logged flag", async () => {
        const user = loadProtoFile("users.document.json");
        const role = loadProtoFile("roles.document.json");
        vi.mocked(m.request)
            .mockResolvedValueOnce({ data: user })
            .mockResolvedValueOnce({ data: role });

        await $U.auth.login();

        expect($V.user.logged).toBe(true);
        expect($V.user.me).toEqual(user);
        expect($V.user.role).toEqual(role);
    });
});

describe("Collection integration flow", () => {
    beforeEach(async () => {
        await setupMockHttp();
        mockLoggedInUser();
    });

    test("products collection loads proto data into state", async () => {
        const state = $U.http.collection<{ id: string; name: string }>({
            path: $V.api.endpoints.products.collection,
            status: {},
        });

        const rows = await state.get({ drop: true });
        expect(rows.length).toBeGreaterThan(0);
        expect(state.data?.length).toBe(rows.length);
    });

    test("pagination params reset on filter apply", () => {
        $V.routes.resolved.route = $V.routes.list.products;
        const params = { skip: 24, status: [] as string[] };
        const filter = $U.routes.filter(params, [
            { field: "status", selected: ["active"], entities: [], target: params },
        ]);
        filter.apply();
        expect(params.skip).toBe(0);
    });
});
