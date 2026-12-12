// removes the "factory-test Scribe" agent left behind by a run that stopped before its clean-up step
export default async ({ page, step, shot, web }) => {
    await step("Remove the leftover factory-test agent");
    await page.goto(web + "/access/integrations");
    await page.locator("[data-integrations] tbody tr").first().waitFor();
    const rows = page.locator("[data-integration]").filter({ hasText: "factory-test Scribe (AI agent)" });
    for (let left = await rows.count(); left > 0; left--) {
        await rows.first().click();
        page.once("dialog", (d) => d.accept());
        await page.locator("[data-integration-actions] .vp\\:btn-error").click();
        await page.waitForTimeout(1500);
    }
    if (await rows.count()) throw new Error("check failed: leftover agent still there");
    await shot("removed");
};
