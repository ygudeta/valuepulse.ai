// Explorer chapter, step by step with screenshots (no video): new query on the Acme Snowflake Iceberg connection,
// ORDERS, engine → DuckDB, run.
import { open, click, colMenu } from "./harness.mjs";
const [tok, out, upto = "run"] = process.argv.slice(2);
const BASE = "https://azure.valuepulse.ai";
const { browser, page } = await open({ base: BASE, tokenFile: tok, width: 1440, height: 810 });
const shot = (n) => page.screenshot({ path: `${out}/s-${n}.png` });
const labels = async () => [...new Set(await page.evaluate(() => [...document.querySelectorAll("button, a, li, [role=option], [role=menuitem]")].filter((b) => b.offsetParent && b.textContent.trim()).map((b) => b.textContent.trim().replace(/\s+/g, " ").slice(0, 40))))];
await page.goto(BASE + "/explorer", { waitUntil: "domcontentloaded" });
await page.waitForTimeout(6000);
await click(page, page.locator("button:has(i[class*='plus']), button:has(i[class*='add'])").filter({ hasNotText: /./ }).first());
await page.waitForTimeout(1200); await shot("0a-plus");
await click(page, page.getByText("Connection", { exact: true }).last());
await page.waitForTimeout(2000); await shot("0b-connection");
await click(page, page.getByText("Snowflake · Acme sales (Iceberg)").first());
await page.waitForTimeout(5000); await shot("0c-acme");
// ORDERS from the tree
await click(page, page.getByText("ORDERS", { exact: true }).first());
await page.waitForTimeout(5000);
await shot("1-orders");
// engine chip → DuckDB
await click(page, page.getByRole("button", { name: /Compute pushdo/ }).first());
await page.waitForTimeout(1500);
await shot("2-engines");
console.log("menu:", (await labels()).filter((l) => /DuckDB|Trino|Spark|pushdown/i.test(l)).join(" | "));
if (process.env.ENGINE != "pushdown") await click(page, page.getByText(/DuckDB/).last()); else await page.keyboard.press("Escape");
await page.waitForTimeout(1500);
await click(page, page.getByRole("button", { name: "Run", exact: true }).first());
await page.waitForTimeout(12000);
await shot("3-duckdb");
console.log("status:", await page.locator("text=/rows ·/").first().textContent().catch(() => "?"));
// ---- Look up: CUSTOMER_ID's column menu → Look up
await colMenu(page, "CUSTOMER_ID");
await page.waitForTimeout(1500);
await shot("4-colmenu");
console.log("col menu:", (await labels()).filter((l) => l.length < 30).slice(-25).join(" | "));
await click(page, page.getByText("Look up", { exact: true }).last());
await page.waitForTimeout(2500);
await shot("5-lookup");
await click(page, page.getByText("CUSTOMERS", { exact: true }).last());
await page.waitForTimeout(6000);
await shot("6-lookup-table");
page.on("console", (m) => /error|lookup/i.test(m.text()) && console.log("console:", m.text().slice(0, 200)));
const panelText = await page.locator("text=/Look up ·/").first().evaluate((e) => { let x = e; for (let i = 0; i < 4; i++) x = x.parentElement || x; return x.innerText.replace(/\s+/g, " ").slice(0, 700); }).catch(() => "?");
console.log("panel:", panelText);
await browser.close(); process.exit(0);
