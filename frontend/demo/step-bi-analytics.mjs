// open a saved board in edit mode, open a time chart's widget editor, screenshot the analytics panel (no video)
import { open, click } from "./harness.mjs";
const [tok, out, url] = process.argv.slice(2);
const { browser, page } = await open({ base: "https://azure.valuepulse.ai", tokenFile: tok, width: 1440, height: 810 });
const shot = (n) => page.screenshot({ path: `${out}/a-${n}.png` });
const at = async (xy) => { await page.mouse.move(xy[0], xy[1]); await page.mouse.down(); await page.mouse.up(); };
await page.goto(url, { waitUntil: "domcontentloaded" });
await page.waitForTimeout(9000);
const dots = await page.evaluate(() => { const b = [...document.querySelectorAll("button")].filter((x) => x.offsetParent && !x.textContent.trim() && x.getBoundingClientRect().top < 90 && x.getBoundingClientRect().left > 1300).pop(); const r = b?.getBoundingClientRect(); return r ? [r.x + r.width / 2, r.y + r.height / 2] : null; });
await at(dots); await page.waitForTimeout(2000);
const ed = await page.evaluate(() => { const e = [...document.querySelectorAll("*")].filter((e) => e.textContent.trim() == "Edit" && e.offsetParent).pop(); const r = e?.getBoundingClientRect(); return r ? [r.x + r.width / 2, r.y + r.height / 2] : null; });
await at(ed); await page.waitForTimeout(8000);
// the monthly chart: a card title with "Month"
const title = process.env.WIDGET || "Month";
for (let i = 0; i < 12; i++) {
  const seen = await page.evaluate((t) => [...document.querySelectorAll("*")].some((e) => e.children.length < 3 && e.offsetParent && new RegExp(t, "i").test(e.textContent || "") && e.getBoundingClientRect().height < 50 && e.getBoundingClientRect().left > 400), title);
  if (seen) break;
  await page.mouse.move(1100, 600); await page.mouse.wheel(0, 500); await page.waitForTimeout(1200);
}
const card = await page.evaluate((t) => { const h = [...document.querySelectorAll("*")].filter((e) => e.children.length < 3 && e.offsetParent && new RegExp(t, "i").test(e.textContent || "") && e.getBoundingClientRect().height < 50 && e.getBoundingClientRect().left > 400).shift(); if (!h) return null; h.scrollIntoView({ block: "center" }); const r = h.getBoundingClientRect(); return { text: h.textContent.trim().slice(0, 80), x: r.x, y: r.y }; }, title);
console.log("card:", JSON.stringify(card));
await page.waitForTimeout(1500);
await shot("0-card");
// the card's ⋯ button: nearest button right of the title on the same row
const more = await page.evaluate((t) => { const h = [...document.querySelectorAll("*")].filter((e) => e.children.length < 3 && e.offsetParent && new RegExp(t, "i").test(e.textContent || "") && e.getBoundingClientRect().height < 50 && e.getBoundingClientRect().left > 400).shift(); const hr = h.getBoundingClientRect(); const b = [...document.querySelectorAll("button")].filter((x) => { const r = x.getBoundingClientRect(); return x.offsetParent && Math.abs(r.y - hr.y) < 30 && r.x > hr.x; }).sort((a, b) => a.getBoundingClientRect().x - b.getBoundingClientRect().x); return b.map((x) => { const r = x.getBoundingClientRect(); return { t: (x.title || x.getAttribute("aria-label") || x.textContent).trim().slice(0, 30), xy: [r.x + r.width / 2, r.y + r.height / 2] }; }); }, title);
console.log("row buttons:", JSON.stringify(more));
if (more?.[0]) { await at(more[0].xy); await page.waitForTimeout(2000); await shot("1-menu"); }
console.log("menu:", (await page.evaluate(() => [...document.querySelectorAll("li, [role=menuitem], button")].filter((b) => b.offsetParent && b.textContent.trim()).map((b) => b.textContent.trim().replace(/\s+/g, " ").slice(0, 30)))).slice(-25).join(" | "));
const mod = await page.evaluate(() => { const e = [...document.querySelectorAll("li, button, [role=menuitem]")].filter((x) => x.offsetParent && x.textContent.trim() == "Modify").pop(); const r = e?.getBoundingClientRect(); return r ? [r.x + r.width / 2, r.y + r.height / 2] : null; });
console.log("modify at", mod);
if (mod) { await at(mod); await page.waitForTimeout(6000); await shot("2-modify"); }
const an = page.getByText("Analytics", { exact: true }).first();
if (await an.count()) { await an.scrollIntoViewIfNeeded(); await page.waitForTimeout(1000); await shot("3-analytics"); }
console.log("fields:", (await page.evaluate(() => [...document.querySelectorAll("[data-field] > span")].filter((e) => e.offsetParent).map((e) => e.textContent.trim()))).join(" | "));
if (process.env.APPLY) {
  const field = (name) => page.locator("[data-field]").filter({ has: page.locator(":scope > span", { hasText: new RegExp("^" + name + "$") }) }).first();
  await click(page, field("Trend line").getByText("Linear", { exact: true }));
  await field("Forecast").locator("select").selectOption("3");
  const ref = field("Reference line");
  await ref.locator("input[type=number]").fill(process.env.REF || "0.8"); await ref.locator("input[type=number]").press("Tab");
  await ref.locator("input[type=text]").fill("Target 80%"); await ref.locator("input[type=text]").press("Tab");
  await field("What-if").locator("select").selectOption("__new");
  await page.waitForTimeout(1500); await shot("4-set");
  await click(page, page.getByRole("button", { name: "Apply" }).last());
  await page.waitForTimeout(6000); await shot("5-applied");
  const chart = page.getByText("On-Time Performance by Month", { exact: true }).last();
  await chart.scrollIntoViewIfNeeded(); await page.waitForTimeout(2500); await shot("6-chart");
}
await browser.close(); process.exit(0);
