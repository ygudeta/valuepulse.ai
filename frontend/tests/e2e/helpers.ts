import type { Page } from "@playwright/test";

/** Wait until the SPA bootstraps and exposes debug globals (`src/core/app.ts`). */
export async function waitForAppReady(page: Page, timeout = 20_000) {
    await page.waitForFunction(
        () => typeof (window as any).$V === "object" && typeof (window as any).$U === "object",
        { timeout },
    );
}

/** Navigate and wait for the app shell to be ready before asserting. */
export async function gotoApp(page: Page, path: string) {
    await page.goto(path);
    await waitForAppReady(page);
}
