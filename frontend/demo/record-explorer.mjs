// Chapter 4 · Explorer: Snowflake Iceberg tables read by DuckDB, Sigma-style steps in the grid (look up, rollup,
// AI-written column, group), PulseIQ writes a 4-table join, the same query on four engines, then save to source.
//   FFMPEG=… node demo/record-explorer.mjs <maya token file> <out dir>
import fs from "fs";
import { open, click, colMenu, hglide, zoom, moveTo } from "./harness.mjs";
const [tokFile, out] = process.argv.slice(2);
const BASE = "https://azure.valuepulse.ai";
const { browser, ctx, page, segments, fast, captions, say, finish } = await open({ base: BASE, tokenFile: tokFile, video: out, width: 1440, height: 810 });
const pause = (ms) => page.waitForTimeout(ms);
const step = (name) => console.log(new Date().toISOString().slice(11, 19), "▸", name);
const engineChip = () => page.locator("button[title='Where this query runs']:visible").filter({ hasText: /DuckDB|Compute|Spark|Trino/ }).first();
const status = () => page.locator("text=/\\d[\\d,]* (rows|groups)/").first();
/** the grid's toolbar status line (rows · time · engine) */
const statusBox = async () => (await status().evaluateHandle((e) => { let x = e; while (x.parentElement && x.getBoundingClientRect().width < 260) x = x.parentElement; return x; })).asElement();
const runAndWait = async (label, speed = 4) => {
    const resp = page.waitForResponse((r) => /query\/arrow/.test(r.url()) && r.request().method() == "POST", { timeout: 300000 });
    await click(page, page.getByRole("button", { name: "Run", exact: true }).first());
    if (label) await say(label);
    const r = await fast(speed, async () => { const x = await resp.catch(() => null); await pause(1500); return x; });
    return r && decodeURIComponent(r.headers()["x-vp-engine"] || "pushdown");
};
const pickEngine = async (name) => {
    await click(page, engineChip());
    await pause(1100);
    await click(page, page.getByText(new RegExp("^" + name)).last());
    await pause(700);
    // the menu sits over Run: make sure it's closed
    await moveTo(page, 640, 600);
    await page.getByText("Run this query on").first().waitFor({ state: "hidden", timeout: 5000 }).catch(async () => { await page.keyboard.press("Escape"); await pause(500); });
};

try {
    // ---------------------------------------------------------------- 0. a clean Explorer (cut from the video)
    await fast(0, async () => {
        await page.goto(BASE + "/explorer", { waitUntil: "domcontentloaded" });
        await pause(6000);
        // close the open tabs (saved queries stay saved)
        for (let i = 0; i < 30; i++) {
            const x = page.locator("[data-query-tabs] button[title='Close']:visible").first();
            if (!(await x.count())) break;
            await x.click({ force: true }).catch(() => {});
            await pause(250);
        }
        await pause(1000);
    });

    // ---------------------------------------------------------------- 1. Snowflake Iceberg, read by DuckDB
    step("open");
    await say("Explorer: query any connected source. Here, Acme's sales tables in Snowflake, stored as Iceberg", 600);
    await click(page, page.locator("button:has(i[class*='plus']), button:has(i[class*='add'])").filter({ hasNotText: /./ }).first());
    await pause(1100);
    await click(page, page.getByText("Connection", { exact: true }).last());
    await pause(1500);
    await click(page, page.getByText("Snowflake · Acme sales (Iceberg)").first());
    await fast(3, () => pause(5000));
    await click(page, page.getByText("ORDERS", { exact: true }).first());
    await fast(3, () => pause(5000));
    await say("Choose where the query runs: Snowflake itself, or DuckDB, Spark or Trino through the Iceberg REST catalog", 300);
    await click(page, engineChip());
    await pause(1200);
    const menu = page.getByText("Run this query on").first();
    await zoom(page, (await menu.evaluateHandle((e) => e.parentElement)).asElement(), 1.5);
    await pause(3800);
    await zoom(page, null);
    await click(page, page.getByText(/^DuckDB/).last());
    await pause(800);
    const eng1 = await runAndWait("⏩ DuckDB reads the Iceberg files directly with vended credentials (sped up)");
    console.log("orders on", eng1);
    await say("3,000 orders, read by DuckDB: no Snowflake warehouse used", 300);
    await zoom(page, await statusBox(), 1.8);
    await pause(3200);
    await zoom(page, null);

    // ---------------------------------------------------------------- 2. Look up (a join without SQL)
    step("lookup");
    await say("Join without SQL: look up each order's customer from the CUSTOMERS table", 300);
    await colMenu(page, "CUSTOMER_ID");
    await pause(1200);
    await click(page, page.getByText("Look up", { exact: true }).last());
    await pause(1800);
    await click(page, page.getByText("CUSTOMERS", { exact: true }).last());
    await fast(3, () => page.getByText(/rows match/).first().waitFor({ timeout: 60000 }).catch(() => {}));
    await pause(800);
    await say("The key is matched for you: 100% of orders find their customer", 300);
    await zoom(page, page.getByText(/rows match/).first(), 1.6);
    await pause(3200);
    await zoom(page, null);
    await click(page, page.getByRole("button", { name: /^Add \d+ columns?/ }).last());
    await pause(2500);

    // ---------------------------------------------------------------- 3. Rollup
    step("rollup");
    await say("Rollup: several items per order, so the item lines are summed per order", 300);
    await colMenu(page, "ORDER_ID");
    await pause(1100);
    await click(page, page.getByText("Look up", { exact: true }).last());
    await pause(1600);
    await click(page, page.getByText("ORDER_ITEMS", { exact: true }).last());
    await fast(3, () => page.getByText(/values are rolled up/).first().waitFor({ timeout: 60000 }).catch(() => {}));
    await pause(1000);
    await zoom(page, page.getByText(/values are rolled up/).first(), 1.5);
    await pause(2800);
    await zoom(page, null);
    await click(page, page.getByText("LINE", { exact: true }).last());
    await pause(700);
    await click(page, page.getByRole("button", { name: /^Add \d+ columns?/ }).last());
    await pause(2500);
    await say("Customer name, segment and country, item count and quantity, now beside each order", 300);
    await hglide(page, 900, 2200);
    await pause(2600);

    // ---------------------------------------------------------------- 4. AI-written calculated column
    step("column");
    await click(page, page.locator("button[title='Add a calculated column']:visible").first());
    await pause(1200);
    await say("A calculated column, described in plain words; PulseIQ writes the formula", 300);
    const nameBox = (await page.evaluateHandle(() => [...document.querySelectorAll("input")].find((i) => i.value == "Column 1" && i.offsetParent))).asElement();
    await click(page, nameBox);
    await nameBox.fill("");
    await nameBox.type("Avg item price", { delay: 45 });
    const describe = page.getByPlaceholder(/Describe the column/).first();
    await click(page, describe);
    await describe.pressSequentially("average price per item: the order amount divided by the total quantity", { delay: 28 });
    await click(page, page.getByRole("button", { name: "Write formula" }).first());
    await fast(4, () => page.waitForFunction(() => [...document.querySelectorAll("input, textarea")].some((e) => e.offsetParent && /\[AMOUNT\]/i.test(e.value)), null, { timeout: 90000, polling: 400 }).catch(() => {}));
    await pause(1200);
    await say("A readable formula you can check and edit, then add", 300);
    const formula = (await page.evaluateHandle(() => [...document.querySelectorAll("input, textarea")].find((e) => e.offsetParent && /\[AMOUNT\]/i.test(e.value)))).asElement();
    if (formula) { await zoom(page, formula, 1.7); await pause(3400); await zoom(page, null); }
    await click(page, page.getByRole("button", { name: "Add column" }).first());
    await pause(2200);
    await hglide(page, 800, 1600);
    await pause(2500);

    // ---------------------------------------------------------------- 5. Group
    step("group");
    await click(page, page.locator("button[title='Group']:visible").first());
    await pause(1200);
    await say("Group by customer segment, then sales channel: totals at every level", 300);
    await page.locator("select:visible").nth(0).selectOption({ label: "SEGMENT" });
    await pause(1500);
    await page.locator("select:visible").nth(1).selectOption({ label: "CHANNEL" });
    await pause(2500);
    await say("Every step is a chip you can remove, and all of it runs in DuckDB in the browser", 300);
    const chips = page.locator("text=/SEGMENT › CHANNEL/").first();
    await zoom(page, (await chips.evaluateHandle((e) => { let x = e; while (x.parentElement && x.getBoundingClientRect().width < 700) x = x.parentElement; return x; })).asElement(), 1.4);
    await pause(3600);
    await zoom(page, null);

    // ---------------------------------------------------------------- 6. PulseIQ writes the 4-table join
    step("ai join");
    await say("Or ask PulseIQ to write the SQL: a join across all four tables", 300);
    const ask = page.locator("textarea:visible").last();
    await page.waitForFunction(() => { const t = [...document.querySelectorAll("textarea")].filter((x) => x.offsetParent).pop(); return t && !t.disabled && /Ask to generate/.test(t.placeholder); }, null, { timeout: 60000, polling: 500 }).catch(() => {});
    await click(page, ask);
    await ask.pressSequentially("Revenue by customer segment and product category for completed orders", { delay: 32 });
    await page.keyboard.press("Enter");
    await say("⏩ PulseIQ reads the schema and writes the query (sped up)");
    await fast(5, async () => {
        await page.waitForFunction(() => /JOIN[\s\S]*JOIN[\s\S]*JOIN/i.test([...document.querySelectorAll(".view-lines")].map((e) => e.textContent).join(" ")), null, { timeout: 150000, polling: 800 }).catch(() => {});
        await page.waitForFunction(() => { const t = [...document.querySelectorAll("textarea")].filter((x) => x.offsetParent).pop(); return t && /Ask to generate/.test(t.placeholder); }, null, { timeout: 120000, polling: 600 }).catch(() => {});
    });
    await pause(1000);
    // the answer's start (its title and steps) rather than its closing notes
    await page.evaluate(() => {
        const k = [...document.querySelectorAll("*")].find((e) => e.children.length == 0 && /^Keep exploring$/.test(e.textContent?.trim() || ""));
        let x = k?.parentElement;
        while (x && !(x.scrollHeight > x.clientHeight + 20 && /auto|scroll/.test(getComputedStyle(x).overflowY))) x = x.parentElement;
        if (x) x.scrollTo({ top: 0, behavior: "smooth" });
    });
    await pause(1200);
    await say("ORDERS → CUSTOMERS → ORDER_ITEMS → PRODUCTS, completed orders only", 300);
    await zoom(page, page.locator(".view-lines").first(), 1.35);
    await pause(4200);
    await zoom(page, null);

    // ---------------------------------------------------------------- 7. the same query on four engines
    step("engines");
    await click(page, page.getByText("Results", { exact: true }).first());
    await pause(600);
    const results = [];
    for (const [eng, label] of [["DuckDB", "DuckDB"], ["Local Trino", "Trino"], ["Local Spark", "Spark"], ["Compute pushdown", "Snowflake"]]) {
        await pickEngine(eng);
        const served = await runAndWait(`⏩ Running the join on ${label} (sped up)`, label == "DuckDB" || label == "Snowflake" ? 2 : 6);
        results.push(`${label}:${served}`);
        await say(`${label}: the same 9 rows, the same revenue`, 300);
        await zoom(page, await statusBox(), 1.7);
        await pause(2400);
        await zoom(page, null);
    }
    console.log("engines", results.join(" "));
    await say("Four engines, one answer: $1,683,036.80 of completed revenue", 300);
    const total = page.locator("[data-grid-scroll]").first();
    await zoom(page, total, 1.25);
    await pause(3500);
    await zoom(page, null);

    // ---------------------------------------------------------------- 8. chart + save to source
    step("chart");
    await click(page, page.getByText("Visualization", { exact: true }).first());
    await pause(2200);
    await say("Two categories and a value: the chart picks a heatmap by itself", 3800);
    await click(page, page.getByText("Results", { exact: true }).first());
    await pause(900);
    await click(page, page.locator("button[title='Save to source']:visible").first());
    await pause(2000);
    await say("Save it back to Snowflake as a view: the query is checked read-only first", 300);
    const nameIn = (await page.evaluateHandle(() => [...document.querySelectorAll("input")].find((i) => i.offsetParent && /_saved$/i.test(i.value)))).asElement();
    await click(page, nameIn);
    await nameIn.fill("");
    await nameIn.type("REVENUE_BY_SEGMENT", { delay: 45 });
    await pause(1500);
    await click(page, page.getByRole("button", { name: /Create view/ }).first());
    await fast(3, () => page.getByText("Saved as a view").first().waitFor({ timeout: 60000 }).catch(() => {}));
    await pause(800);
    await say("Saved in Snowflake, and recorded in the audit log", 300);
    await zoom(page, page.getByText(/REVENUE_BY_SEGMENT$/).first(), 1.6);
    await pause(3200);
    await zoom(page, null);
    await say("Any engine, Sigma-style steps or SQL written for you, on the same Iceberg tables", 4200);
} catch (e) {
    console.log("FAILED:", String(e.message || e).split("\n")[0]);
    await page.screenshot({ path: `${out}/failed.png` }).catch(() => {});
}
await say("");
fs.writeFileSync(`${out}/segments.json`, JSON.stringify(segments, null, 1));
fs.writeFileSync(`${out}/captions.json`, JSON.stringify(captions, null, 1));
console.log("video", await finish(process.env.FFMPEG));
await ctx.close().catch(() => {});
await browser.close();
process.exit(0);
