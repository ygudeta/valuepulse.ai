import { describe, test, expect, afterEach, beforeEach } from "vitest";
import { APP_ROUTES } from "../../fixtures/appRoutes";
import { mockLoggedInUser, mockLoggedOutUser, mockRouteContext } from "../../helpers/mockAuth";
import { setupMockHttp } from "../../helpers/mockHttp";
import { cleanupComponent, renderComponentAsync } from "../../helpers/render";

describe("All app routes render", () => {
    let root: HTMLElement | undefined;

    beforeEach(async () => {
        await setupMockHttp();
    });

    afterEach(() => {
        if (root) cleanupComponent(root);
        root = undefined;
    });

    test.each(APP_ROUTES)("$name ($route) mounts and paints DOM", async (routeDef) => {
        if (routeDef.auth === "logged-out") {
            mockLoggedOutUser();
        } else {
            mockLoggedInUser();
        }

        mockRouteContext(routeDef.route, routeDef.route.includes(":id") ? { id: "demo-board" } : {});
        routeDef.prepare?.();

        root = await renderComponentAsync(routeDef.component);
        expect(root.innerHTML.length).toBeGreaterThan(0);

        if (routeDef.className && routeDef.auth !== "logged-out") {
            expect(root.querySelector(`.${routeDef.className}`) || root.querySelector(".PageWrapper")).toBeTruthy();
        }
        if (routeDef.className === "AuthPage") {
            expect(root.querySelector(".AuthPage")).toBeTruthy();
        }
    });
});

describe("Route resolver covers every registered path", () => {
    test("APP_ROUTES matches app.ts route count", () => {
        expect(APP_ROUTES.length).toBe(20);
    });
});
