// quick test: the 4-table join on each engine, then Save to source (screenshots, no video)
import { open, click, moveTo } from "./harness.mjs";
const [tok, out] = process.argv.slice(2);
const BASE = "https://azure.valuepulse.ai";
const { browser, page } = await open({ base: BASE, tokenFile: tok, width: 1440, height: 810 });
const shot = (n) => page.screenshot({ path: `${out}/e-${n}.png` });
const labels = async () => [...new Set(await page.evaluate(() => [...document.querySelectorAll("button, a, li, label, [role=option]")].filter((b) => b.offsetParent && b.textContent.trim()).map((b) => b.textContent.trim().replace(/\s+/g, " ").slice(0, 50))))];
const SQL = `SELECT c.SEGMENT, p.CATEGORY, COUNT(DISTINCT o.ORDER_ID) AS orders, SUM(oi.UNIT_PRICE * oi.QUANTITY) AS revenue
FROM VALUEPULSE_DEV.ACME_SALES.ORDERS o JOIN VALUEPULSE_DEV.ACME_SALES.CUSTOMERS c ON o.CUSTOMER_ID = c.CUSTOMER_ID
JOIN VALUEPULSE_DEV.ACME_SALES.ORDER_ITEMS oi ON o.ORDER_ID = oi.ORDER_ID JOIN VALUEPULSE_DEV.ACME_SALES.PRODUCTS p ON oi.SKU = p.SKU
WHERE o.STATUS = 'completed' GROUP BY c.SEGMENT, p.CATEGORY ORDER BY revenue DESC`;
await page.goto(BASE + "/explorer", { waitUntil: "domcontentloaded" });
await page.waitForTimeout(6000);
await click(page, page.locator("button:has(i[class*='plus']), button:has(i[class*='add'])").filter({ hasNotText: /./ }).first());
await page.waitForTimeout(1000);
await click(page, page.getByText("Connection", { exact: true }).last());
await page.waitForTimeout(1500);
await click(page, page.getByText("Snowflake · Acme sales (Iceberg)").first());
await page.waitForTimeout(6000);
await click(page, page.locator(".view-lines").first());
await page.keyboard.press("Meta+A"); await page.keyboard.press("Backspace");
await page.evaluate((s) => navigator.clipboard?.writeText?.(s).catch(() => {}), SQL).catch(() => {});
await page.keyboard.insertText(SQL);
await page.waitForTimeout(800);
const tabs = await page.locator("button:visible, [role=tab]:visible").filter({ hasText: /^\s*Results\s*$/ }).count();
console.log("results tabs:", tabs);
page.on("request", (q) => !/\.(js|css|png|svg|woff2?)(\?|$)/.test(q.url()) && /\/api\//.test(q.url()) && console.log("REQ", q.method(), q.url().replace(/^.*\/api/, "").slice(0, 100), (q.postData() || "").slice(0, 300).replace(/\s+/g, " ")));
page.on("response", async (r) => /writeback/.test(r.url()) && console.log("WB", r.status(), (await r.text().catch(() => "")).slice(0, 400)));
for (const eng of ["Compute pushdown"]) {
  await click(page, page.locator("button[title='Where this query runs']:visible").filter({ hasText: /DuckDB|Compute|Spark|Trino/ }).first());
  await page.waitForTimeout(900);
  await click(page, page.getByText(new RegExp("^" + eng)).last());
  await page.waitForTimeout(700);
  await moveTo(page, 640, 600);
  await page.getByText("Run this query on").first().waitFor({ state: "hidden", timeout: 5000 }).catch(async () => { await page.keyboard.press("Escape"); await page.waitForTimeout(500); });
  console.log("chip:", (await page.locator("button[title='Where this query runs']:visible").filter({ hasText: /DuckDB|Compute|Spark|Trino/ }).first().innerText()).trim());
  const t0 = Date.now();
  const resp = page.waitForResponse((r) => /query\/arrow/.test(r.url()) && r.request().method() == "POST", { timeout: 180000 });
  await click(page, page.getByRole("button", { name: "Run", exact: true }).first());
  await page.waitForTimeout(2500); await shot("after-run-" + eng.replace(/\W+/g, "_"));
  const r = await resp.catch(() => null);
  await page.waitForTimeout(2500);
  const st = await page.locator("text=/\\d+ rows · /").first().innerText().catch(() => "?");
  const top = await page.evaluate(() => document.querySelector("[data-grid-scroll]")?.closest("[data-data-grid]")?.innerText?.slice(0, 0));
  console.log("engine", eng, "→", r && decodeURIComponent(r.headers()["x-vp-engine"] || "pushdown"), r && r.status(), ((Date.now() - t0) / 1000).toFixed(1) + "s |", st.replace(/\s+/g, " "));
  await shot(eng.replace(/\W+/g, "_"));
}
await click(page, page.locator("button[title='Save to source']:visible").first());
await page.waitForTimeout(2500);
await shot("save");
const nm = page.locator("input[value='customers_saved']:visible, input:visible").filter({ hasNot: page.locator("xpath=..//*") }).first();
const nameIn = (await page.evaluateHandle(() => [...document.querySelectorAll("input")].find((i) => i.offsetParent && /_saved$/.test(i.value)))).asElement();
await nameIn.fill("REVENUE_BY_SEGMENT_TEST");
await page.waitForTimeout(1200);
await click(page, page.getByRole("button", { name: /Create view/ }).first());
await page.waitForTimeout(12000);
await shot("saved");
console.log("after save:", (await page.evaluate(() => document.body.innerText)).replace(/\s+/g, " ").match(/.{0,200}(REVENUE_BY_SEGMENT_TEST|Created|created|lineage|Lineage).{0,300}/)?.[0]);
console.log("save ui:", (await labels()).slice(-30).join(" | "));
await browser.close(); process.exit(0);
