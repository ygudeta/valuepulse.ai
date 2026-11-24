import { describe, test, expect } from "vitest";
import { $V } from "@core/values";
import { APP_ROUTES } from "../fixtures/appRoutes";
import { E2E_ROUTES } from "../fixtures/e2eRoutes";

describe("Route registry parity", () => {
    test("APP_ROUTES paths match registered client routes", () => {
        const registered = new Set(Object.values($V.routes.list));
        const fixturePaths = APP_ROUTES.map((r) => r.route);
        for (const path of fixturePaths) {
            expect(registered.has(path), `missing route: ${path}`).toBe(true);
        }
        expect(APP_ROUTES.length).toBe(20);
    });

    test("E2E navigation covers every APP_ROUTES path except parameterized board view", () => {
        const e2ePaths = new Set<string>(E2E_ROUTES.map((r) => r.path));
        const skipped = new Set([$V.routes.list.biboard]);
        for (const { route } of APP_ROUTES) {
            if (skipped.has(route)) continue;
            expect(e2ePaths.has(route), `E2E missing: ${route}`).toBe(true);
        }
    });
});
