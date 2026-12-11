import { test, expect } from "@playwright/test";
import { gotoApp } from "./helpers";

test.describe("BI module", () => {
    test("boards list route renders", async ({ page }) => {
        await gotoApp(page, "/bi");
        await expect(page.locator(".PageWrapper").first()).toBeVisible({ timeout: 20_000 });
        await expect(page.locator(".BIBoardsList, .NoData, [data-biboards]").first()).toBeVisible({
            timeout: 20_000,
        });
    });

    test("board detail route renders skeleton or content", async ({ page }) => {
        await gotoApp(page, "/bi/demo-board");
        await expect(page.locator(".PageWrapper, .BIBoardView, .NoData").first()).toBeVisible({
            timeout: 25_000,
        });
    });
});
