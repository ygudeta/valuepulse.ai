// PulseBI chapter, step by step (screenshots, no video)
import { open, click } from "./harness.mjs";
const [tok, out] = process.argv.slice(2);
const BASE = "https://azure.valuepulse.ai";
const { browser, page } = await open({ base: BASE, tokenFile: tok, width: 1440, height: 810 });
const shot = (n) => page.screenshot({ path: `${out}/b-${n}.png` });
const labels = async () => [...new Set(await page.evaluate(() => [...document.querySelectorAll("button, a, [role=tab], [role=option]")].filter((b) => b.offsetParent && b.textContent.trim()).map((b) => (b.title ? `[${b.title}] ` : "") + b.textContent.trim().replace(/\s+/g, " ").slice(0, 40))))];
await page.goto(BASE + "/", { waitUntil: "domcontentloaded" });
await page.waitForTimeout(5000);
await click(page, page.getByText("PulseBI", { exact: true }).first());
await page.waitForTimeout(5000);
await shot("0-list");
console.log("url", page.url());
console.log("labels:", (await labels()).slice(0, 60).join(" | "));
const nb = page.getByRole("button", { name: /New (dashboard|board)|Create/i }).first();
if (await nb.count()) { await click(page, nb); await page.waitForTimeout(3000); await shot("1-new"); console.log("new:", (await labels()).slice(-40).join(" | ")); }
await click(page, page.getByRole("button", { name: /Add source/ }).first());
await page.waitForTimeout(2500);
await shot("2-source");
console.log("source:", (await labels()).slice(-30).join(" | "));
await click(page, page.getByText("Product", { exact: true }).last());
await page.waitForTimeout(2500);
await shot("3-products");
console.log("products:", (await labels()).filter((l) => /360|Air/i.test(l)).slice(0, 20).join(" | "));
// the picker entry (its subtitle is the domain), not the list's filter chip of the same name
await click(page, page.locator("li, [role=option], button, a").filter({ hasText: /US Airline Operations 360\s*Network & Sched/ }).last());
await page.waitForTimeout(4000);
await shot("4-picked");
const PROMPT = process.env.PROMPT || "An operations dashboard for the COO. An Overview tab with flights, on-time rate, cancellation rate and average departure delay, and on-time rate by month. Then detail tabs: Airports (a map of airports by average departure delay, on-time rate by state, the worst 10 airports), Network (the busiest routes on a map, flights by airline), and Aircraft & ground events (ground stops and delay programs by airport and cause, aircraft by type).";
const box = page.getByPlaceholder(/Describe the dashboard/).first();
await click(page, box);
await box.fill(PROMPT);
await click(page, page.getByRole("button", { name: /Generate Agentic BI/ }).first());
const t0 = Date.now();
for (let i = 0; i < 40; i++) {
  await page.waitForTimeout(30000);
  const tabs = await page.evaluate(() => [...document.querySelectorAll("button, [role=tab], a")].filter((b) => b.offsetParent && b.getBoundingClientRect().top < 200 && b.getBoundingClientRect().left > 780).map((b) => b.textContent.trim().replace(/\s+/g, " ")).filter((t) => t && t.length < 40).join(" | "));
  const busy = await page.getByRole("button", { name: /Generate Agentic BI/ }).first().isDisabled().catch(() => "?");
  console.log(((Date.now() - t0) / 1000).toFixed(0) + "s", "busy:", busy, "| tabs:", tabs);
  await shot("5-build-" + String(i).padStart(2, "0"));
  if (i > 1 && busy === false) break;
}
await shot("6-built");
await click(page, page.getByRole("button", { name: "Save", exact: true }).first());
await page.waitForTimeout(3000);
await shot("8-save");
await click(page, page.getByRole("button", { name: "Save", exact: true }).last());
await page.waitForTimeout(6000);
console.log("save ui:", (await labels()).slice(-25).join(" | "));
await browser.close(); process.exit(0);
