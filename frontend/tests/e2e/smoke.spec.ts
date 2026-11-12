import { test, expect } from "@playwright/test";
import { gotoApp, waitForAppReady } from "./helpers";

test.describe("Application smoke", () => {
    test("loads home route", async ({ page }) => {
        await gotoApp(page, "/");
        await expect(page.locator("body")).not.toBeEmpty();
    });

    test("loads auth route", async ({ page }) => {
        await gotoApp(page, "/auth");
        await expect(page.locator(".AuthPage")).toBeVisible({ timeout: 15_000 });
    });

    test("exposes debug globals on window", async ({ page }) => {
        await page.goto("/");
        await waitForAppReady(page);
    });
});
