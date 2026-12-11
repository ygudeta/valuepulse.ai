import { test, expect } from "@playwright/test";
import { E2E_ROUTES } from "../fixtures/e2eRoutes";
import { gotoApp } from "./helpers";

test.describe("Route navigation", () => {
    for (const { path, marker } of E2E_ROUTES) {
        test(`navigates to ${path}`, async ({ page }) => {
            await gotoApp(page, path);
            await expect(page.locator(marker).first()).toBeVisible({ timeout: 20_000 });
        });
    }
});
