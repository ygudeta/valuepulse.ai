// board ⋯ → Alerts & subscriptions: open the new-subscription and new-alert forms (no save unless SAVE=1)
import { open, click } from "./harness.mjs";
const [tok, out, url] = process.argv.slice(2);
const { browser, page } = await open({ base: "https://azure.valuepulse.ai", tokenFile: tok, width: 1440, height: 810 });
const at = async (xy) => { await page.mouse.move(xy[0], xy[1]); await page.mouse.down(); await page.mouse.up(); };
const shot = (n) => page.screenshot({ path: `${out}/s-${n}.png` });
const controls = () => page.evaluate(() => [...document.querySelectorAll("select, input, textarea, button, label")].filter((e) => e.offsetParent && e.getBoundingClientRect().left > 300).map((e) => e.tagName + (e.type ? "[" + e.type + "]" : "") + ":" + (e.textContent.trim() || e.placeholder || e.value || "").replace(/\s+/g, " ").slice(0, 40)).slice(-45).join(" | "));
await page.goto(url, { waitUntil: "domcontentloaded" }); await page.waitForTimeout(10000);
const dots = await page.evaluate(() => { const b = [...document.querySelectorAll("button")].filter((x) => x.offsetParent && !x.textContent.trim() && x.getBoundingClientRect().top < 90 && x.getBoundingClientRect().left > 1300).pop(); const r = b.getBoundingClientRect(); return [r.x + r.width / 2, r.y + r.height / 2]; });
await at(dots); await page.waitForTimeout(2000);
const item = await page.evaluate(() => { const e = [...document.querySelectorAll("*")].filter((e) => /^Alerts & subscriptions/.test(e.textContent.trim()) && e.offsetParent && e.children.length < 3).pop(); const r = e.getBoundingClientRect(); return [r.x + r.width / 2, r.y + r.height / 2]; });
await at(item); await page.waitForTimeout(3000); await shot("0-dialog");
await click(page, page.getByText("New subscription", { exact: true }).first()); await page.waitForTimeout(2500); await shot("1-sub");
console.log("SUB:", await controls());

await click(page, page.locator("button", { hasText: "KPI alerts" }).last()); await page.waitForTimeout(1500);
await click(page, page.getByText("New alert", { exact: true }).first()); await page.waitForTimeout(4000); await shot("2-alert");
console.log("ALERT:", await controls());
await browser.close(); process.exit(0);
