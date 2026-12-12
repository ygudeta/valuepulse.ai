// W2 A9: signed in as user 13 (business user), neither the Audit log nor an agent's Activity is available.
const check = (ok, what) => { if (!ok) throw new Error("check failed: " + what); };

export default async ({ page, step, shot, web }) => {
    await step("As a business user: the Audit log is not available");
    await page.goto(web + "/access/audit");
    await page.locator(".AccessManagement main").waitFor();
    await page.waitForTimeout(2500);
    check((await page.locator("[data-audit-log]").count()) === 0, "no audit log");
    await shot("audit-refused");

    await step("The agent list and its Activity are not available either");
    await page.goto(web + "/access/integrations");
    await page.locator(".AccessManagement main").waitFor();
    await page.waitForTimeout(2500);
    check((await page.locator("[data-integration], [data-agent-activity]").count()) === 0, "no agents, no activity");
    await shot("integrations-refused");

    // the two requests behind those screens: the Audit log, and an agent's Activity (the same API, filtered to it)
    const codes = await page.evaluate(async () => [
        (await fetch("/local-api/audit/log")).status,
        (await fetch("/local-api/audit/log?UserId=115&Limit=20")).status,
    ]);
    console.error("server answered", codes.join(", "));
    check(codes.every((c) => c === 403), "403 expected, got " + codes);
};
