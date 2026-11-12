import { test, expect } from "@playwright/test";
import { gotoApp } from "./helpers";

test.describe("Products module", () => {
    test.beforeEach(async ({ page }) => {
        await gotoApp(page, "/products");
        await expect(page.locator(".PageWrapper").first()).toBeVisible({ timeout: 20_000 });
    });

    test("renders products list shell", async ({ page }) => {
        await expect(page.locator(".ProductsList, [data-products-cards], .NoData").first()).toBeVisible({
            timeout: 20_000,
        });
    });

    test("search input accepts text", async ({ page }) => {
        const search = page.locator("[data-list-search] input, input[type=search]").first();
        if (await search.count()) {
            await search.fill("youth");
            await expect(search).toHaveValue("youth");
        }
    });
});
