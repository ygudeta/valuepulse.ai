import { test, expect } from "@playwright/test";
import { gotoApp } from "./helpers";

test.describe("Auth page", () => {
    test.beforeEach(async ({ page }) => {
        await gotoApp(page, "/auth");
        await expect(page.locator(".AuthPage")).toBeVisible({ timeout: 15_000 });
    });

    test("shows OAuth provider buttons", async ({ page }) => {
        await expect(page.locator("[data-providers] button")).toHaveCount(2);
    });

    test("brand link points to public site", async ({ page }) => {
        await expect(page.locator("[data-brand]")).toHaveAttribute("href", /valuepulse/i);
    });

    test("privacy dialog opens from footer", async ({ page }) => {
        await page.locator("[data-footer] button").click();
        await expect(page.locator("dialog, [role=dialog], .DialogPanel").first()).toBeVisible({
            timeout: 10_000,
        });
    });
});
