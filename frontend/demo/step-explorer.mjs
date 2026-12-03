// Explorer chapter, step by step with screenshots (no video): new query on the Acme Snowflake Iceberg connection,
// ORDERS, engine → DuckDB, run.
import { open, click, colMenu, hglide } from "./harness.mjs";
const [tok, out, upto = "run"] = process.argv.slice(2);
const BASE = "https://azure.valuepulse.ai";
const { browser, page } = await open({ base: BASE, tokenFile: tok, width: 1440, height: 810 });
const shot = (n) => page.screenshot({ path: `${out}/s-${n}.png` });
const labels = async () => [...new Set(await page.evaluate(() => [...document.querySelectorAll("button, a, li, [role=option], [role=menuitem]")].filter((b) => b.offsetParent && b.textContent.trim()).map((b) => b.textContent.trim().replace(/\s+/g, " ").slice(0, 40))))];
page.on("response", (r) => r.url().includes("/query/arrow") && console.log("arrow:", decodeURIComponent(r.headers()["x-vp-engine"] || "source (pushdown)"), r.status()));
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
await click(page, page.getByRole("button", { name: /^Add \d+ columns?/ }).last());
await page.waitForTimeout(3000);
await shot("7-lookup-added");
// Rollup: ORDER_ID → ORDER_ITEMS (many rows per order: summed)
await colMenu(page, "ORDER_ID");
await page.waitForTimeout(1200);
await click(page, page.getByText("Look up", { exact: true }).last());
await page.waitForTimeout(2000);
await click(page, page.getByText("ORDER_ITEMS", { exact: true }).last());
await page.waitForTimeout(6000);
await shot("8-rollup");
const p2 = await page.locator("text=/Look up ·/").first().evaluate((e) => { let x = e; for (let i = 0; i < 4; i++) x = x.parentElement || x; return x.innerText.replace(/\s+/g, " ").slice(0, 600); }).catch(() => "?");
// untick LINE (not useful summed), keep SKU count + QUANTITY sum
const lineRow = page.locator("label, div, li").filter({ hasText: /^\s*LINE\s*decimal/ }).last();
await click(page, page.getByText("LINE", { exact: true }).last());
await page.waitForTimeout(800);
await click(page, page.getByRole("button", { name: /^Add \d+ columns?/ }).last());
await page.waitForTimeout(3000);
await shot("9-rollup-added");
// Column: the calculated column with its formula bar
const colBtn = page.locator("button[title='Add a calculated column']:visible").first();

await click(page, colBtn);
await page.waitForTimeout(2500);
await shot("10-column");
// the new column's name box (its value, not an attribute, is "Column 1")
const nameBox = (await page.evaluateHandle(() => [...document.querySelectorAll("input")].find((i) => i.value == "Column 1" && i.offsetParent))).asElement();
await nameBox.fill("Avg item price");
await page.getByPlaceholder(/Describe the column/).first().fill("average price per item: the order amount divided by the total quantity");
await click(page, page.getByRole("button", { name: "Write formula" }).first());
await page.waitForTimeout(15000);
await shot("11-formula");
const formula = await page.locator("textarea:visible, input:visible").evaluateAll((els) => els.map((e) => e.value).filter((v) => v && v.includes("[")).join(" || "));
console.log("formula:", formula);
await click(page, page.getByRole("button", { name: "Add column" }).first());
await page.waitForTimeout(3000);
await shot("12-column-added");
await hglide(page, 900);
await page.waitForTimeout(800);
await shot("13-scrolled");
// Group: by SEGMENT, then CHANNEL
await click(page, page.locator("button[title='Group']:visible").first());
await page.waitForTimeout(1500);
await shot("14-group");
const sels = page.locator("select:visible");
console.log("selects:", await sels.count(), await sels.first().evaluate((e) => [...e.options].map((o) => o.textContent).join(",")).catch(() => "?"));
await sels.nth(0).selectOption({ label: "SEGMENT" }).catch((e) => console.log("sel0", String(e).slice(0, 80)));
await page.waitForTimeout(1500);
await page.locator("select:visible").nth(1).selectOption({ label: "CHANNEL" }).catch((e) => console.log("sel1", String(e).slice(0, 80)));
await page.waitForTimeout(2500);
await shot("15-grouped");
// PulseIQ writes the 4-table join
const ask = page.locator("textarea:visible").last();
console.log("ask placeholder:", await ask.getAttribute("placeholder"), "disabled:", await ask.isDisabled());
await page.waitForFunction(() => { const t = [...document.querySelectorAll("textarea")].filter((x) => x.offsetParent).pop(); return t && !t.disabled && /Ask to generate/.test(t.placeholder); }, null, { timeout: 60000, polling: 500 }).catch(() => console.log("ask box not ready"));
await click(page, ask);
await ask.pressSequentially("Revenue by customer segment and product category for completed orders: join orders, customers, order items and products", { delay: 10 });
await page.keyboard.press("Enter");
await page.waitForFunction(() => /JOIN/i.test([...document.querySelectorAll(".view-lines")].map((e) => e.textContent).join(" ")), null, { timeout: 120000, polling: 1000 }).catch(() => console.log("no join in editor"));
await page.waitForTimeout(2500);
await page.waitForFunction(() => { const t = [...document.querySelectorAll("textarea")].filter((x) => x.offsetParent).pop(); return t && /Ask to generate/.test(t.placeholder); }, null, { timeout: 120000, polling: 500 }).catch(() => {});
await page.waitForTimeout(4000);
await shot("16-ai-sql");

console.log("sql:", (await page.locator(".view-lines").first().innerText()).replace(/\s+/g, " ").slice(0, 700));
await click(page, page.getByText("Results", { exact: true }).first());
await page.waitForTimeout(800);
for (const eng of (process.env.ENGINES || "").split(",").filter(Boolean)) {
  await click(page, page.locator("button[title='Where this query runs']:visible").filter({ hasText: /DuckDB|Compute|Spark|Trino/ }).first());
  await page.waitForTimeout(900);
  await click(page, page.getByText(new RegExp("^" + eng)).last());
  await page.waitForTimeout(700);
  const t0 = Date.now();
  const resp = page.waitForResponse((r) => /query\/arrow/.test(r.url()) && r.request().method() == "POST", { timeout: 300000 });
  await click(page, page.getByRole("button", { name: "Run", exact: true }).first());
  const r = await resp.catch(() => null);
  await page.waitForTimeout(2500);
  const status = await page.locator("text=/\\d+ rows · /").first().innerText().catch(() => "?");
  console.log("engine", eng, "→", r && r.headers()["x-vp-engine"], ((Date.now() - t0) / 1000).toFixed(1) + "s |", status.replace(/\s+/g, " "));
  await shot("17-" + eng.replace(/\W+/g, "_"));
}
// Save to source
await click(page, page.locator("button[title='Save to source']:visible").first());
await page.waitForTimeout(2500);
await shot("18-save");
console.log("save ui:", (await labels()).slice(-25).join(" | "));
await browser.close(); process.exit(0);
