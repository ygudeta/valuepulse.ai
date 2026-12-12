// W8 drawings. What exists on screen today, then the part of the journey that does not (it must fail, visibly).
// The drawing is created through the API by the signed-in test user, not by the Meridian agent (untested).
const NAME = "factory-test Org chart architecture";

export default async ({ page, step, shot, web }) => {
    const call = (method, url, body) =>
        page.evaluate(async ([m, u, b]) => {
            const r = await fetch("/local-api" + u, { method: m, headers: b ? { "content-type": "application/json" } : {}, body: b ? JSON.stringify(b) : undefined });
            const t = await r.text();
            return { status: r.status, body: t ? JSON.parse(t) : null };
        }, [method, url, body]);
    let id;
    try {
        await step("Open WorkIQ");
        await page.goto(web + "/workiq", { waitUntil: "networkidle" });
        const made = await call("POST", "/workiq/drawings", { name: NAME, mermaid: "flowchart TD\n  A[Org chart] --> B[Agent registry]" });
        if (made.status !== 201) throw new Error("create returned " + made.status);
        id = made.body.id;

        await step("A drawing created from Mermaid text through the API appears in WorkIQ with the drawing icon");
        await page.goto(web + "/workiq", { waitUntil: "networkidle" });
        const row = page.getByText(NAME, { exact: false }).first();
        await row.waitFor({ timeout: 30000 });
        await shot("listed");

        await step("Selecting it shows its file information");
        await row.click();
        await page.waitForTimeout(1500);
        await shot("selected");

        await step("Access management, Audit log: the create is recorded with the drawing's name and who did it");
        await page.goto(web + "/access", { waitUntil: "networkidle" });
        await page.getByText("Audit log", { exact: false }).first().click();
        await page.getByText(NAME, { exact: false }).first().waitFor({ timeout: 30000 });
        await shot("audit");

        await step("NOT BUILT: open the drawing and move the Agent registry box");
        await page.goto(web + "/workiq/file/" + id, { waitUntil: "networkidle" });
        await page.waitForTimeout(2500);
        await shot("open");
        if (!(await page.locator(".excalidraw canvas").count()))
            throw new Error("No drawing editor: its packages were not allowed. Move, insert into the PRD and Export are untested.");
    } finally {
        // remove the test drawing (to the trash, then for good)
        if (id) {
            await call("PATCH", `/workiq/files/${id}`, { trashed: true }).catch(() => {});
            await call("DELETE", `/workiq/files/${id}`).catch(() => {});
        }
    }
};
